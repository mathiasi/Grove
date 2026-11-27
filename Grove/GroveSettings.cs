using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Grove.Core.VisualStudio;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Grove;

/// <summary>
/// The simple settings shown on Command Palette's settings page. Lists (catalog, skip names,
/// open-with rules) live in grove.json instead, because the settings page cannot edit lists.
/// </summary>
internal sealed partial class GroveSettings : JsonSettingsManager
{
    private const string NewestValue = "newest";

    private readonly ToggleSetting _includeVsRecent = new(
        "includeVsRecent",
        "Include Visual Studio recent solutions",
        "Adds solutions from Visual Studio's recent list, even outside the catalog folders.",
        true);

    private readonly ChoiceSetSetting _preferredVs = new(
        "preferredVs",
        "Preferred Visual Studio",
        "Which Visual Studio opens .sln and .slnx files when you press Enter.",
        [new ChoiceSetSetting.Choice("Newest installed", NewestValue)]);

    public GroveSettings(string directory)
    {
        FilePath = Path.Combine(directory, "settings.json");
        _preferredVs.IgnoreUnknownValue = true;
        Settings.Add(_includeVsRecent);
        Settings.Add(_preferredVs);
        LoadSettings();
        Settings.SettingsChanged += (_, _) =>
        {
            SaveSettings();
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? Changed;

    public bool IncludeVsRecent => _includeVsRecent.Value;

    /// <summary>The chosen installation's instance id, or null for the newest.</summary>
    public string? PreferredVsInstanceId =>
        string.IsNullOrEmpty(_preferredVs.Value) || _preferredVs.Value == NewestValue ? null : _preferredVs.Value;

    /// <summary>Fills the dropdown once vswhere has answered (it runs in the background at startup).</summary>
    public void SetVisualStudioChoices(IEnumerable<VsInstallation> installations)
    {
        _preferredVs.Choices =
        [
            new ChoiceSetSetting.Choice("Newest installed", NewestValue),
            .. installations.Select(vs => new ChoiceSetSetting.Choice(vs.Label, vs.InstanceId)),
        ];
    }
}
