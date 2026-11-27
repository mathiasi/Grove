using Grove.Core.Config;

namespace Grove.Core.Tests.Config;

public class PatternListTests
{
    [Theory]
    [InlineData("*.sln;*.slnx")]
    [InlineData("*.sln; *.slnx")]
    [InlineData("*.sln, *.slnx")]
    [InlineData(" *.sln ;; *.slnx ; ")]
    public void Parse_splits_on_semicolons_and_commas(string text)
    {
        Assert.Equal(["*.sln", "*.slnx"], PatternList.Parse(text).Patterns);
    }

    [Theory]
    [InlineData("Foo.sln", true)]
    [InlineData("FOO.SLN", true)]
    [InlineData("Foo.slnx", true)]
    [InlineData("Foo.sln.bak", false)]
    [InlineData("Foo.csproj", false)]
    public void Matches_is_case_insensitive_and_whole_name(string name, bool expected)
    {
        Assert.Equal(expected, PatternList.Parse("*.sln;*.slnx").Matches(name));
    }

    [Fact]
    public void Empty_text_gives_empty_list()
    {
        Assert.True(PatternList.Parse(null).IsEmpty);
        Assert.True(PatternList.Parse("  ").IsEmpty);
        Assert.False(PatternList.Parse("").Matches("a.sln"));
    }
}
