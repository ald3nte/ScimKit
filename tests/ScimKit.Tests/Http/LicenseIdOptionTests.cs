using ScimKit.AspNetCore;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class LicenseIdOptionTests
{
    [Fact]
    public void LicenseId_IsAvailableOnOptions_AsInformationalSetting()
    {
        var licenseId = "SCK-2026-0001";

        var options = new ScimKitOptions { LicenseId = licenseId };

        Assert.Equal(licenseId, options.LicenseId);
    }
}
