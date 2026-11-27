using Grove.Core.VisualStudio;

namespace Grove.Core.Tests.VisualStudio;

public class VsParsingTests
{
    private const string VsWhereJson = """
        [
          {
            "instanceId": "aaaa1111",
            "installationName": "VisualStudio/17.14.0",
            "installationPath": "C:\\Program Files\\Microsoft Visual Studio\\2022\\Enterprise",
            "installationVersion": "17.14.36000.1",
            "productPath": "C:\\Program Files\\Microsoft Visual Studio\\2022\\Enterprise\\Common7\\IDE\\devenv.exe",
            "isPrerelease": false,
            "isLaunchable": true,
            "displayName": "Visual Studio Enterprise 2022",
            "catalog": { "productLineVersion": "2022" }
          },
          {
            "instanceId": "3d2f3dfe",
            "installationPath": "C:\\Program Files\\Microsoft Visual Studio\\18\\Professional",
            "installationVersion": "18.8.12105.206",
            "productPath": "C:\\Program Files\\Microsoft Visual Studio\\18\\Professional\\Common7\\IDE\\devenv.exe",
            "isPrerelease": false,
            "displayName": "Visual Studio Professional 2026"
          },
          {
            "instanceId": "bbbb2222",
            "installationPath": "C:\\Program Files (x86)\\Microsoft Visual Studio\\2022\\BuildTools",
            "installationVersion": "17.14.36000.1",
            "productPath": "C:\\Program Files (x86)\\Microsoft Visual Studio\\2022\\BuildTools\\Common7\\Tools\\LaunchDevCmd.bat",
            "displayName": "Visual Studio Build Tools 2022"
          },
          {
            "instanceId": "cccc3333",
            "installationPath": "C:\\Program Files\\Microsoft Visual Studio\\18\\Insiders",
            "installationVersion": "18.9.1.0",
            "productPath": "C:\\Program Files\\Microsoft Visual Studio\\18\\Insiders\\Common7\\IDE\\devenv.exe",
            "isPrerelease": true,
            "isLaunchable": false,
            "displayName": "Visual Studio Enterprise 2026 Insiders"
          }
        ]
        """;

    [Fact]
    public void VsWhere_keeps_launchable_IDEs_newest_first()
    {
        var installs = VsWhere.Parse(VsWhereJson);

        Assert.Collection(
            installs,
            vs =>
            {
                Assert.Equal("3d2f3dfe", vs.InstanceId);
                Assert.Equal(new Version(18, 8, 12105, 206), vs.Version);
                Assert.EndsWith(@"Common7\IDE\devenv.exe", vs.DevenvPath, StringComparison.Ordinal);
                Assert.Equal("Visual Studio Professional 2026 (18.8)", vs.Label);
            },
            vs => Assert.Equal("aaaa1111", vs.InstanceId));
    }

    [Fact]
    public void VsWhere_tolerates_garbage()
    {
        Assert.Empty(VsWhere.Parse("not json"));
        Assert.Empty(VsWhere.Parse("[]"));
    }

    [Fact]
    public void VsWhere_runs_against_the_real_installer_when_present()
    {
        Assert.SkipUnless(File.Exists(VsWhere.DefaultPath), "vswhere.exe is not installed.");

        var installs = VsWhere.FindInstallations();

        Assert.All(installs, vs => Assert.True(File.Exists(vs.DevenvPath), vs.DevenvPath));
    }

    private static string SettingsXml(string json) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <content>
          <indexing>
            <collection name="Something.Else"><value name="value">ignored</value></collection>
            <collection name="CodeContainers.Offline">
              <value name="value">{System.Security.SecurityElement.Escape(json)}</value>
            </collection>
          </indexing>
        </content>
        """;

    [Fact]
    public void Recent_list_keeps_solution_files_only()
    {
        var xml = SettingsXml("""
            [
              {"Key":"D:\\src\\App\\App.sln","Value":{"LocalProperties":{"FullPath":"D:\\src\\App\\App.sln","Type":0,"SourceControl":null},"Remote":null,"IsFavorite":true,"LastAccessed":"2026-11-27T09:42:03.030626+00:00","IsLocal":true}},
              {"Key":"D:\\src\\New\\New.slnx","Value":{"LocalProperties":{"FullPath":"D:\\src\\New\\New.slnx","Type":0},"LastAccessed":"2026-11-20T08:00:00+00:00"}},
              {"Key":"D:\\src\\Proj\\Proj.csproj","Value":{"LocalProperties":{"FullPath":"D:\\src\\Proj\\Proj.csproj","Type":0},"LastAccessed":"2026-11-20T08:00:00+00:00"}},
              {"Key":"D:\\src\\Folder","Value":{"LocalProperties":{"FullPath":"D:\\src\\Folder","Type":1},"LastAccessed":"2026-11-20T08:00:00+00:00"}}
            ]
            """);

        var items = VsRecentReader.Parse(xml);

        Assert.Collection(
            items,
            i =>
            {
                Assert.Equal(@"D:\src\App\App.sln", i.Path);
                Assert.True(i.IsFavorite);
                Assert.Equal(new DateTime(2026, 11, 27, 9, 42, 3, DateTimeKind.Utc), i.LastAccessedUtc, TimeSpan.FromSeconds(1));
            },
            i => Assert.Equal(@"D:\src\New\New.slnx", i.Path));
    }

    [Fact]
    public void Recent_list_reads_the_real_settings_when_present()
    {
        Assert.SkipUnless(Directory.Exists(VsRecentReader.DefaultSettingsRoot), "Visual Studio settings not found.");

        var items = VsRecentReader.ReadAll();

        Assert.All(items, i =>
        {
            Assert.True(File.Exists(i.Path), i.Path);
            Assert.Matches(@"\.slnx?$", i.Path);
        });
        Assert.Equal(items.OrderByDescending(i => i.LastAccessedUtc), items);
    }

    [Fact]
    public void Recent_list_without_the_collection_is_empty()
    {
        Assert.Empty(VsRecentReader.Parse("<content></content>"));
        Assert.Empty(VsRecentReader.Parse("not xml"));
    }

    [Fact]
    public void ReadAll_merges_instances_and_drops_missing_files()
    {
        using var temp = new TempDir();
        var exists = temp.File(@"repos\Exists.sln");
        var missing = temp.Combine(@"repos\Missing.sln");
        static string Entry(string path, string when)
        {
            var escaped = path.Replace(@"\", @"\\", StringComparison.Ordinal);
            return "{\"Key\":\"" + escaped + "\",\"Value\":{\"LocalProperties\":{\"FullPath\":\"" + escaped
                + "\",\"Type\":0},\"LastAccessed\":\"" + when + "\"}}";
        }
        temp.File(@"vs\18.0_3d2f3dfe\ApplicationPrivateSettings.xml", SettingsXml($"[{Entry(exists, "2026-11-01T00:00:00Z")},{Entry(missing, "2026-11-02T00:00:00Z")}]"));
        temp.File(@"vs\17.0_aaaa1111\ApplicationPrivateSettings.xml", SettingsXml($"[{Entry(exists, "2026-11-05T00:00:00Z")}]"));
        temp.File(@"vs\SettingsBackup_3d2f3dfe\ApplicationPrivateSettings.xml", SettingsXml($"[{Entry(missing, "2026-11-09T00:00:00Z")}]"));

        var items = VsRecentReader.ReadAll(temp.Combine("vs"));

        var only = Assert.Single(items);
        Assert.Equal(exists, only.Path);
        Assert.Equal(new DateTime(2026, 11, 5, 0, 0, 0, DateTimeKind.Utc), only.LastAccessedUtc);
    }
}
