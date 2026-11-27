using System.Globalization;

namespace Grove.Core;

/// <summary>
/// A small diagnostic log at %LOCALAPPDATA%\Grove\grove.log (rolled to grove.old.log at 512 KB).
/// The extension runs out of process with no console, so this is how to see what it did.
/// </summary>
public static class GroveLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    /// <summary>Where the log goes; tests point it elsewhere.</summary>
    public static string FilePath { get; set; } = Path.Combine(GrovePaths.DataDirectory, "grove.log");

    public static void Write(string message) => WriteTo(FilePath, message);

    internal static void WriteTo(string filePath, string message)
    {
        var line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{Environment.CurrentManagedThreadId}] {message}{Environment.NewLine}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                var info = new FileInfo(filePath);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(filePath, Path.ChangeExtension(filePath, ".old.log"), overwrite: true);
                }

                File.AppendAllText(filePath, line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Logging must never break the extension.
            }
        }
    }
}
