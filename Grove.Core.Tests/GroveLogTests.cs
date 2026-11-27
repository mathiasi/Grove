namespace Grove.Core.Tests;

public class GroveLogTests
{
    [Fact]
    public void Writes_timestamped_lines_and_rolls_over_when_large()
    {
        using var temp = new TempDir();
        var log = temp.Combine("grove.log");

        GroveLog.WriteTo(log, "first");
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[\d+\] first\r?\n$", File.ReadAllText(log));

        File.WriteAllText(log, new string('x', 600 * 1024));
        GroveLog.WriteTo(log, "after roll");

        Assert.True(File.Exists(temp.Combine("grove.old.log")));
        Assert.EndsWith("after roll" + Environment.NewLine, File.ReadAllText(log), StringComparison.Ordinal);
    }
}
