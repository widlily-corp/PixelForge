using System.Reflection;
using FluentAssertions;
using PixelForge.Core.Models;
using PixelForge.Core.Services;
using Xunit;

namespace PixelForge.Core.Tests;

public class MemoryPreloadTests
{
    [Fact]
    public async Task PreloadAsync_CompletesSuccessfully_AndSetsIsPreloadedTrue()
    {
        // Arrange
        var service = new MemoryPreloadService();
        var reported = new List<PreloadProgress>();
        var progress = new Progress<PreloadProgress>(reported.Add);

        // Act
        await service.PreloadAsync(progress);

        // Assert
        service.IsPreloaded.Should().BeTrue();
    }

    [Fact]
    public async Task PreloadAsync_WhenAlreadyPreloaded_CompletesImmediately()
    {
        // Arrange
        var service = new MemoryPreloadService();
        await service.PreloadAsync();
        service.IsPreloaded.Should().BeTrue();

        var reported = new List<PreloadProgress>();
        var progress = new Progress<PreloadProgress>(reported.Add);

        // Act
        await service.PreloadAsync(progress);

        // Assert
        service.IsPreloaded.Should().BeTrue();
    }

    [Fact]
    public void PreJitType_WithValidType_ExecutesWithoutException()
    {
        // Arrange & Act
        Action act = () => MemoryPreloadService.PreJitType(typeof(PixelCanvas));

        // Assert
        act.Should().NotThrow();
    }

    [Fact]
    public async Task PreloadAsync_WithCancelledToken_ThrowsOperationCanceledException()
    {
        // Arrange
        var service = new MemoryPreloadService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await service.PreloadAsync(null, cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task PreloadAsync_ConcurrentInvocations_SynchronizeCleanlyAndCompletePreload()
    {
        // Arrange
        var service = new MemoryPreloadService();

        // Act
        var tasks = Enumerable.Range(0, 4)
            .Select(_ => service.PreloadAsync())
            .ToArray();
        await Task.WhenAll(tasks);

        // Assert
        service.IsPreloaded.Should().BeTrue();
    }

    [Fact]
    public void AdvanceRegionAddress_RegionSizeExceedingIntMaxValue_AdvancesPastFullRegion()
    {
        if (IntPtr.Size != 8)
        {
            return;
        }

        // Arrange
        var method = typeof(MemoryPreloadService).GetMethod(
            "AdvanceRegionAddress",
            BindingFlags.NonPublic | BindingFlags.Static);
        method.Should().NotBeNull();

        var baseAddress = new IntPtr(0x10000000L);
        long regionSize = (long)int.MaxValue + 4096L;

        // Act
        var nextAddress = (IntPtr)method!.Invoke(null, [baseAddress, regionSize])!;

        // Assert
        nextAddress.ToInt64().Should().Be(baseAddress.ToInt64() + regionSize);
    }

    [Theory]
    [InlineData(0UL, 1024 * 1024, 0)]
    [InlineData(16384UL, 1024 * 1024, 0)] // 16384 / 8 = 2048 < 4096
    [InlineData(65536UL, 1024 * 1024, 8192)] // 65536 / 8 = 8192
    [InlineData(268435456UL, 1024 * 1024, 1024 * 1024)] // capped at requestedBytes
    public void ComputeBoundedLockSize_RespectsWorkingSetLimits(ulong minWorkingSetBytes, int requestedBytes, int expectedBytes)
    {
        // Arrange
        var method = typeof(MemoryPreloadService).GetMethod(
            "ComputeBoundedLockSize",
            BindingFlags.NonPublic | BindingFlags.Static);
        method.Should().NotBeNull();

        // Act
        int actual = (int)method!.Invoke(null, [minWorkingSetBytes, requestedBytes])!;

        // Assert
        actual.Should().Be(expectedBytes);
    }
}
