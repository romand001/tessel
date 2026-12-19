using System.Text.Json;
using Tessel.Core;
using Xunit;

namespace Tessel.Core.Tests;

/// <summary>
/// Headless unit tests verifying <see cref="MockSnapshotLoader"/> CLI parsing, fixture path resolution,
/// JSON deserialization, and safe error degradation across all <c>shared/mock-snapshots/*.json</c> fixtures.
/// </summary>
public sealed class MockSnapshotLoaderTests
{
    [Theory]
    [InlineData(new[] { "--mock-snapshot", "peak-npu-load" }, true, "peak-npu-load")]
    [InlineData(new[] { "Tessel.exe", "--mock-snapshot", "nominal-desktop.json" }, true, "nominal-desktop.json")]
    [InlineData(new[] { "--mock-snapshot=apple-silicon-unified" }, true, "apple-silicon-unified")]
    [InlineData(new[] { "--other", "--MOCK-SNAPSHOT", "missing-sensors" }, true, "missing-sensors")]
    [InlineData(new[] { "--mock-snapshot" }, false, null)]
    [InlineData(new[] { "--mock-snapshot=" }, false, null)]
    [InlineData(new[] { "--mock-snapshot", "--another-flag" }, false, null)]
    [InlineData(new string[0], false, null)]
    public void TryParseMockSnapshotArgument_HandlesValidAndInvalidCliForms(
        string[] args,
        bool expectedResult,
        string? expectedValue)
    {
        bool parsed = MockSnapshotLoader.TryParseMockSnapshotArgument(args, out string? actualValue);

        Assert.Equal(expectedResult, parsed);
        Assert.Equal(expectedValue, actualValue);
    }

    [Theory]
    [InlineData("nominal-desktop", 6, false, 3)]
    [InlineData("peak-npu-load", 7, true, 2)]
    [InlineData("missing-sensors", 6, false, 1)]
    [InlineData("apple-silicon-unified", 7, false, 3)]
    public void TryLoad_ResolvesByNameFilenameAndExplicitPath(
        string fixtureName,
        int expectedTileCount,
        bool expectedSharedApuPower,
        int expectedProcessCount)
    {
        // Resolve by bare fixture name
        Assert.True(MockSnapshotLoader.TryLoad(fixtureName, out MockSnapshotFixture? byName));
        Assert.NotNull(byName);
        Assert.Equal(fixtureName, byName!.Name);
        Assert.Equal(expectedTileCount == 7, byName.Snapshot.Npu.IsAvailable);
        Assert.Equal(expectedSharedApuPower, byName.Snapshot.Gpu.IsSharedPackagePower);
        Assert.Equal(expectedProcessCount, byName.Processes.Count);

        // Resolve by <name>.json filename
        Assert.True(MockSnapshotLoader.TryLoad($"{fixtureName}.json", out MockSnapshotFixture? byFileName));
        Assert.NotNull(byFileName);
        Assert.Equal(byName.Name, byFileName!.Name);

        // Resolve by explicit full path
        string? fullPath = MockSnapshotLoader.ResolveFixturePath(fixtureName);
        Assert.NotNull(fullPath);
        Assert.True(File.Exists(fullPath));
        MockSnapshotFixture byPath = MockSnapshotLoader.Load(fullPath!);
        Assert.Equal(byName.Name, byPath.Name);
        Assert.Equal(byName.Snapshot.TimestampUtc, byPath.Snapshot.TimestampUtc);
    }

    [Fact]
    public void TryLoad_ReturnsFalseCleanlyOnMissingOrCorruptFile()
    {
        Assert.False(MockSnapshotLoader.TryLoad("does-not-exist-fixture", out MockSnapshotFixture? missing));
        Assert.Null(missing);

        string tempFile = Path.Combine(Path.GetTempPath(), $"tessel-corrupt-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, "{ not valid json");
            Assert.False(MockSnapshotLoader.TryLoad(tempFile, out MockSnapshotFixture? corrupt));
            Assert.Null(corrupt);

            Assert.ThrowsAny<JsonException>(() => MockSnapshotLoader.Load(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
