using FluentAssertions;
using Xunit;

namespace PixelForge.Core.Tests;

public class AppVersionInfoTests
{
    [Fact]
    public void CurrentVersion_ShouldNotBeNullOrEmpty()
    {
        // Act
        var version = AppVersionInfo.CurrentVersion;

        // Assert
        version.Should().NotBeNullOrWhiteSpace();
        version.Should().MatchRegex(@"^\d+\.\d+\.\d+");
    }

    [Fact]
    public void FullVersionString_ShouldStartWithV()
    {
        // Act
        var fullVersion = AppVersionInfo.FullVersionString;

        // Assert
        fullVersion.Should().StartWith("v");
        fullVersion.Substring(1).Should().Be(AppVersionInfo.CurrentVersion);
    }

    [Theory]
    [InlineData("0.3.0-rc1+abcdef123", "0.3.0-rc1")]
    [InlineData("v1.2.3-beta.1+build.42", "1.2.3-beta.1")]
    [InlineData("2.0.0", "2.0.0")]
    public void ResolveVersion_WithInformationalVersion_PreservesPreReleaseAndStripsBuildMetadata(
        string informationalVersion,
        string expected)
    {
        // Act
        var resolved = AppVersionInfo.ResolveVersion(informationalVersion, new Version(0, 3, 0, 0));

        // Assert
        resolved.Should().Be(expected);
    }

    [Fact]
    public void ResolveVersion_WhenInformationalMissing_FallsBackToAssemblyVersionOrDefault()
    {
        // Act & Assert
        AppVersionInfo.ResolveVersion(null, new Version(1, 4, 2, 0)).Should().Be("1.4.2");
        AppVersionInfo.ResolveVersion("   ", null).Should().Be("0.1.0");
    }
}
