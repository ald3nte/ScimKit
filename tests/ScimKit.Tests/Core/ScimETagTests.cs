using ScimKit;
using Xunit;

namespace ScimKit.Tests.Core;

public sealed class ScimETagTests
{
    [Theory]
    [InlineData("W/\"abc\"", "W/\"abc\"")]
    [InlineData("W/\"abc\"", "\"abc\"")]
    [InlineData("\"abc\"", "W/\"abc\"")]
    [InlineData(" W/\"abc\" ", "W/\"abc\"")]
    [InlineData("w/\"abc\"", "W/\"abc\"")]
    public void Matches_HandlesWeakAndStrongTags(string header, string current)
    {
        Assert.True(ScimETag.Matches(header, current));
    }

    [Fact]
    public void Matches_SupportsWildcardAndLists()
    {
        Assert.True(ScimETag.Matches("*", "W/\"abc\""));
        Assert.True(ScimETag.Matches("\"x\", W/\"abc\", \"y\"", "W/\"abc\""));
        Assert.False(ScimETag.Matches("\"x\", \"y\"", "W/\"abc\""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Matches_ReturnsFalse_WhenHeaderMissingOrBlank(string? header)
    {
        Assert.False(ScimETag.Matches(header, "W/\"abc\""));
    }

    [Fact]
    public void Matches_DoesNotMatchEmptyCurrentVersion()
    {
        Assert.False(ScimETag.Matches("W/\"abc\"", ""));
        Assert.False(ScimETag.Matches("*", ""));
    }

    [Fact]
    public void Normalize_StripsWeakPrefixAndQuotes()
    {
        Assert.Equal("abc", ScimETag.Normalize(" W/\"abc\" "));
        Assert.Equal("abc", ScimETag.Normalize("w/abc"));
        Assert.Equal("abc", ScimETag.Normalize("\"abc\""));
    }

    [Fact]
    public void NewIdentifiers_HaveExpectedFormat()
    {
        var id = ScimId.New();
        Assert.Matches("^[0-9a-f]{32}$", id);
        Assert.NotEqual(id, ScimId.New());

        var version = ScimVersion.New();
        Assert.Matches("^W/\"[0-9a-f]{32}\"$", version);
        Assert.NotEqual(version, ScimVersion.New());
    }
}
