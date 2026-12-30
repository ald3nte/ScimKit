using ScimKit;
using Xunit;

namespace ScimKit.Tests.Core;

public sealed class ScimPiiMaskerTests
{
    [Theory]
    [InlineData("alice@example.com", "a***@example.com")]
    [InlineData("A@B.COM", "a***@B.COM")]
    [InlineData("not-an-email", "n***")]
    [InlineData("", "***")]
    [InlineData("   ", "***")]
    [InlineData(null, "***")]
    public void MaskEmail_MasksLocalPart(string? input, string expected)
    {
        Assert.Equal(expected, ScimPiiMasker.MaskEmail(input));
    }

    [Theory]
    [InlineData("alice@example.com", "a***@example.com")]
    [InlineData("alice", "a***")]
    [InlineData("  alice  ", "a***")]
    [InlineData("x", "***")]
    [InlineData("", "***")]
    [InlineData(null, "***")]
    public void MaskUserName_MasksLogin(string? input, string expected)
    {
        Assert.Equal(expected, ScimPiiMasker.MaskUserName(input));
    }

    [Theory]
    [InlineData("Alice Adams", "A***")]
    [InlineData("bob", "B***")]
    [InlineData("  charlie", "C***")]
    [InlineData("", "***")]
    [InlineData(null, "***")]
    public void MaskName_MasksName(string? input, string expected)
    {
        Assert.Equal(expected, ScimPiiMasker.MaskName(input));
    }

    [Theory]
    [InlineData("secret", "s***")]
    [InlineData("  secret", "s***")]
    [InlineData("a", "***")]
    [InlineData("", "***")]
    [InlineData(null, "***")]
    public void MaskValue_MasksGenericValue(string? input, string expected)
    {
        Assert.Equal(expected, ScimPiiMasker.MaskValue(input));
    }

    [Fact]
    public void MaskedOutputs_NeverContainTheFullSensitiveValue()
    {
        string[] values = ["alice@example.com", "bob.smith@corp.example", "super-secret-token-123", "Jan Kowalski"];
        foreach (var value in values)
        {
            Assert.DoesNotContain(value, ScimPiiMasker.MaskEmail(value), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(value, ScimPiiMasker.MaskUserName(value), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(value, ScimPiiMasker.MaskName(value), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(value, ScimPiiMasker.MaskValue(value), StringComparison.OrdinalIgnoreCase);
        }
    }
}
