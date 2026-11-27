using System.Net;
using System.Security.Cryptography;
using FluentAssertions;
using PixelForge.App.Services;
using Xunit;

namespace PixelForge.App.Tests;

public class UpdateServiceTests
{
    private const string ValidDownloadUrl = "https://github.com/widlily-corp/PixelForge/releases/download/v9.9.9/PixelForge.exe";
    private const string ValidManifestUrl = "https://raw.githubusercontent.com/widlily-corp/PixelForge/main/latest.json";

    private class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }

    private sealed class TestableUpdateService : UpdateService
    {
        public string? LaunchedInstallerPath { get; private set; }
        public bool ShutdownCalled { get; private set; }
        public bool LaunchResult { get; set; } = true;

        public TestableUpdateService(HttpClient? httpClient = null, string? manifestUrl = null, string? currentVersion = null)
            : base(httpClient, manifestUrl, currentVersion)
        {
        }

        protected override bool LaunchInstaller(string installerPath)
        {
            LaunchedInstallerPath = installerPath;
            return LaunchResult;
        }

        protected override void ShutdownApplication()
        {
            ShutdownCalled = true;
        }
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenRemoteVersionNewer_ReturnsUpdateAvailable_AndDoesNotMutateClientHeaders()
    {
        // Arrange
        var jsonManifest = $$"""
        {
            "version": "9.9.9",
            "releaseNotes": "Major update",
            "downloadUrl": "{{ValidDownloadUrl}}",
            "sha256": "{{new string('a', 64)}}"
        }
        """;

        HttpRequestMessage? capturedRequest = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedRequest = req;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jsonManifest, System.Text.Encoding.UTF8, "application/json")
            };
        });

        using var client = new HttpClient(handler);
        using var service = new UpdateService(client, ValidManifestUrl, "1.0.0");

        // Act
        var result = await service.CheckForUpdatesAsync(silent: false);

        // Assert
        result.Success.Should().BeTrue();
        result.IsUpdateAvailable.Should().BeTrue();
        result.LatestVersion.Should().Be("9.9.9");
        result.ReleaseNotes.Should().Be("Major update");
        result.DownloadUrl.Should().Be(ValidDownloadUrl);
        client.DefaultRequestHeaders.UserAgent.Should().BeEmpty();
        capturedRequest.Should().NotBeNull();
        capturedRequest!.Headers.UserAgent.ToString().Should().Contain("PixelForge/1.0.0");
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenManifestUsesLegacyNotesField_ParsesNotes()
    {
        // Arrange
        var jsonManifest = $$"""
        {
            "version": "9.9.9",
            "notes": "Legacy notes text",
            "downloadUrl": "{{ValidDownloadUrl}}"
        }
        """;

        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(jsonManifest, System.Text.Encoding.UTF8, "application/json")
        });

        using var client = new HttpClient(handler);
        using var service = new UpdateService(client, ValidManifestUrl, "1.0.0");

        // Act
        var result = await service.CheckForUpdatesAsync(silent: false);

        // Assert
        result.Success.Should().BeTrue();
        result.ReleaseNotes.Should().Be("Legacy notes text");
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenRemoteVersionSame_ReturnsNoUpdate()
    {
        // Arrange
        var currentVer = PixelForge.Core.AppVersionInfo.CurrentVersion;
        var jsonManifest = $$"""
        {
            "version": "{{currentVer}}",
            "releaseNotes": "Current version",
            "downloadUrl": "{{ValidDownloadUrl}}"
        }
        """;

        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(jsonManifest, System.Text.Encoding.UTF8, "application/json")
        });

        using var client = new HttpClient(handler);
        using var service = new UpdateService(client, ValidManifestUrl);

        // Act
        var result = await service.CheckForUpdatesAsync(silent: false);

        // Assert
        result.Success.Should().BeTrue();
        result.IsUpdateAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WithUntrustedDownloadHost_FailsValidation()
    {
        // Arrange
        var jsonManifest = """
        {
            "version": "9.9.9",
            "releaseNotes": "Malicious",
            "downloadUrl": "https://evil.example.com/PixelForge.exe"
        }
        """;

        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(jsonManifest, System.Text.Encoding.UTF8, "application/json")
        });

        using var client = new HttpClient(handler);
        using var service = new UpdateService(client, ValidManifestUrl, "1.0.0");

        // Act
        var result = await service.CheckForUpdatesAsync(silent: false);

        // Assert
        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("https://github.com/widlily-corp/PixelForge/releases/download/v1.0.0/setup.exe", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/123", true)]
    [InlineData("https://raw.githubusercontent.com/widlily-corp/PixelForge/main/latest.json", true)]
    [InlineData("https://release-assets.githubusercontent.com/asset.exe", true)]
    [InlineData("http://github.com/widlily-corp/PixelForge/releases/download/v1.0.0/setup.exe", false)]
    [InlineData("https://github.com.evil.com/setup.exe", false)]
    [InlineData("https://user@github.com/setup.exe", false)]
    [InlineData("https://github.com:8443/setup.exe", false)]
    [InlineData("file:///C:/temp/setup.exe", false)]
    [InlineData("", false)]
    public void IsAllowedDownloadUrl_EnforcesHttpsAndGitHubHosts(string url, bool expected)
    {
        // Act & Assert
        UpdateService.IsAllowedDownloadUrl(url).Should().Be(expected);
    }

    [Theory]
    [InlineData("1.2.0", "1.2.0-beta.1", true)]
    [InlineData("1.2.0-beta.1", "1.2.0", false)]
    [InlineData("1.2.0-beta.2", "1.2.0-beta.1", true)]
    [InlineData("1.2.0-beta.10", "1.2.0-beta.2", true)]
    [InlineData("1.2.0-beta", "1.2.0-alpha.1", true)]
    [InlineData("1.2.0-alpha", "1.2.0-1", true)]
    [InlineData("1.2.0+build.99", "1.2.0", false)]
    [InlineData("v1.3.0", "1.2.9", true)]
    public void IsRemoteVersionNewer_FollowsSemVerPreReleasePrecedence(string remote, string local, bool expected)
    {
        // Act & Assert
        UpdateService.IsRemoteVersionNewer(remote, local).Should().Be(expected);
    }

    [Fact]
    public async Task DownloadAndInstallUpdateAsync_WithEmptyOrUntrustedUrl_ReturnsFalse()
    {
        // Arrange
        using var service = new UpdateService();

        // Act
        var emptyResult = await service.DownloadAndInstallUpdateAsync(string.Empty);
        var httpResult = await service.DownloadAndInstallUpdateAsync("http://github.com/a/b.exe");
        var untrustedHostResult = await service.DownloadAndInstallUpdateAsync("https://example.com/setup.exe");

        // Assert
        emptyResult.Should().BeFalse();
        httpResult.Should().BeFalse();
        untrustedHostResult.Should().BeFalse();
    }

    [Fact]
    public async Task DownloadAndInstallUpdateAsync_WithMatchingSha256_LaunchesExeDirectlyAndShutsDown()
    {
        // Arrange
        byte[] installerBytes = "MZ_FAKE_INSTALLER_PAYLOAD"u8.ToArray();
        string expectedHash = Convert.ToHexString(SHA256.HashData(installerBytes)).ToLowerInvariant();
        string manifestJson = $$"""
        {
            "version": "9.9.9",
            "releaseNotes": "Verified release",
            "downloadUrl": "{{ValidDownloadUrl}}",
            "sha256": "{{expectedHash}}"
        }
        """;

        var handler = new MockHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == ValidManifestUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifestJson, System.Text.Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(installerBytes)
            };
        });

        using var client = new HttpClient(handler);
        using var service = new TestableUpdateService(client, ValidManifestUrl, "1.0.0");

        // Act
        var check = await service.CheckForUpdatesAsync(silent: false);
        check.Success.Should().BeTrue();

        bool installed = await service.DownloadAndInstallUpdateAsync(ValidDownloadUrl);

        // Assert
        try
        {
            installed.Should().BeTrue();
            service.LaunchedInstallerPath.Should().NotBeNullOrEmpty();
            service.LaunchedInstallerPath!.Should().EndWith(".exe");
            File.Exists(service.LaunchedInstallerPath).Should().BeTrue();
            service.ShutdownCalled.Should().BeTrue();
        }
        finally
        {
            if (!string.IsNullOrEmpty(service.LaunchedInstallerPath) && File.Exists(service.LaunchedInstallerPath))
            {
                File.Delete(service.LaunchedInstallerPath);
            }
        }
    }

    [Fact]
    public async Task DownloadAndInstallUpdateAsync_WithMissingOrMismatchedSha256_FailsSecurelyAndCleansTempFile()
    {
        // Arrange
        byte[] installerBytes = "TAMPERED_PAYLOAD"u8.ToArray();
        string wrongHash = new string('f', 64);

        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(installerBytes)
        });

        using var client = new HttpClient(handler);
        using var service = new TestableUpdateService(client, ValidManifestUrl, "1.0.0");

        // Act
        bool missingHashResult = await service.DownloadAndInstallUpdateAsync(ValidDownloadUrl, string.Empty);
        bool mismatchHashResult = await service.DownloadAndInstallUpdateAsync(ValidDownloadUrl, wrongHash);

        // Assert
        missingHashResult.Should().BeFalse();
        mismatchHashResult.Should().BeFalse();
        service.LaunchedInstallerPath.Should().BeNull();
        service.ShutdownCalled.Should().BeFalse();
    }
}
