using FluentAssertions;
using PixelForge.App.Services;
using Xunit;

namespace PixelForge.App.Tests;

public class FileAssociationServiceTests
{
    [Fact]
    public void IsWindows_ShouldMatchOperatingSystem()
    {
        FileAssociationService.IsWindows.Should().Be(OperatingSystem.IsWindows());
    }

    [Fact]
    public void RegisterAssociation_OnWindows_ShouldExecuteSafely()
    {
        if (OperatingSystem.IsWindows())
        {
            var act = () => FileAssociationService.RegisterAssociation();
            act.Should().NotThrow();
        }
    }

    [Theory]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe", true)]
    [InlineData("/usr/bin/dotnet", true)]
    [InlineData(@"C:\Program Files\PixelForge\PixelForge.App.exe", false)]
    [InlineData("", false)]
    public void IsDotNetHostExecutable_IdentifiesDotNetHost(string exePath, bool expected)
    {
        // Act & Assert
        FileAssociationService.IsDotNetHostExecutable(exePath).Should().Be(expected);
    }
}
