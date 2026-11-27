using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Grove.Core.VisualStudio;

/// <summary>A Visual Studio IDE installation found by vswhere.</summary>
public sealed record VsInstallation(
    string InstanceId,
    string DisplayName,
    Version Version,
    string InstallationPath,
    string DevenvPath,
    bool IsPrerelease)
{
    /// <summary>"Visual Studio Professional 2026 (18.8)".</summary>
    public string Label => $"{DisplayName} ({Version.Major}.{Version.Minor}){(IsPrerelease ? " Preview" : string.Empty)}";
}

/// <summary>Finds Visual Studio installations with vswhere.exe.</summary>
public static class VsWhere
{
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        "Microsoft Visual Studio",
        "Installer",
        "vswhere.exe");

    /// <summary>Runs vswhere and returns IDE installations, newest first. Empty if vswhere is missing or fails.</summary>
    public static IReadOnlyList<VsInstallation> FindInstallations(string? vswherePath = null, TimeSpan? timeout = null)
    {
        vswherePath ??= DefaultPath;
        if (!File.Exists(vswherePath))
        {
            return [];
        }

        var start = new ProcessStartInfo(vswherePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var arg in new[] { "-all", "-prerelease", "-format", "json", "-utf8" })
        {
            start.ArgumentList.Add(arg);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return [];
            }

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout ?? TimeSpan.FromSeconds(10)))
            {
                process.Kill();
                return [];
            }

            return process.ExitCode == 0 ? Parse(output.Result) : [];
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return [];
        }
    }

    /// <summary>Parses vswhere's JSON. Keeps launchable IDE installations (those with devenv.exe), newest first.</summary>
    public static IReadOnlyList<VsInstallation> Parse(string json)
    {
        VsWhereInstance[]? instances;
        try
        {
            instances = JsonSerializer.Deserialize(json, VsJsonContext.Default.VsWhereInstanceArray);
        }
        catch (JsonException)
        {
            return [];
        }

        return (instances ?? [])
            .Where(i => i.ProductPath?.EndsWith("devenv.exe", StringComparison.OrdinalIgnoreCase) == true
                && i.IsLaunchable != false
                && i.InstallationPath is not null)
            .Select(i => new VsInstallation(
                i.InstanceId ?? string.Empty,
                i.DisplayName ?? "Visual Studio",
                Version.TryParse(i.InstallationVersion, out var v) ? v : new Version(0, 0),
                i.InstallationPath!,
                i.ProductPath!,
                i.IsPrerelease))
            .OrderByDescending(i => i.Version)
            .ThenBy(i => i.IsPrerelease)
            .ToList();
    }
}

internal sealed class VsWhereInstance
{
    public string? InstanceId { get; set; }

    public string? DisplayName { get; set; }

    public string? InstallationVersion { get; set; }

    public string? InstallationPath { get; set; }

    public string? ProductPath { get; set; }

    public bool IsPrerelease { get; set; }

    public bool? IsLaunchable { get; set; }
}

/// <summary>Visual Studio's recent list stores this JSON inside ApplicationPrivateSettings.xml.</summary>
internal sealed class CodeContainer
{
    public string? Key { get; set; }

    public CodeContainerValue? Value { get; set; }
}

internal sealed class CodeContainerValue
{
    public CodeContainerLocalProperties? LocalProperties { get; set; }

    public DateTimeOffset? LastAccessed { get; set; }

    public bool IsFavorite { get; set; }
}

internal sealed class CodeContainerLocalProperties
{
    public string? FullPath { get; set; }

    /// <summary>0 = file (solution or project), 1 = folder.</summary>
    public int Type { get; set; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(VsWhereInstance[]))]
[JsonSerializable(typeof(CodeContainer[]))]
internal sealed partial class VsJsonContext : JsonSerializerContext
{
}
