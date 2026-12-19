using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Exhaustive invariant and disposition tests for <see cref="BentoGridPackingSolver"/>.
/// </summary>
public sealed class BentoGridPackingSolverTests
{
    private static readonly DashboardTileId[] BaseTileSet =
    [
        DashboardTileId.Cpu,
        DashboardTileId.Gpu,
        DashboardTileId.Memory,
        DashboardTileId.ThermalsPower,
        DashboardTileId.Storage,
        DashboardTileId.Network
    ];

    private static readonly DashboardTileId[] FullTileSetWithNpu =
    [
        DashboardTileId.Cpu,
        DashboardTileId.Gpu,
        DashboardTileId.Memory,
        DashboardTileId.ThermalsPower,
        DashboardTileId.Storage,
        DashboardTileId.Network,
        DashboardTileId.Npu
    ];

    public static IEnumerable<object[]> ViewportMatrix()
    {
        (double W, double H, PackingDisposition Expected)[] cases =
        [
            // Wide / Landscape -> LeftAnchored
            (1920, 1080, PackingDisposition.LeftAnchored),
            (1440, 900, PackingDisposition.LeftAnchored),
            (1080, 720, PackingDisposition.LeftAnchored),
            (800, 480, PackingDisposition.LeftAnchored),

            // Square & Tall (>= 380w, >= 340h, not LeftAnchored) -> TopAnchored
            (1080, 1080, PackingDisposition.TopAnchored),
            (1080, 1400, PackingDisposition.TopAnchored),
            (800, 800, PackingDisposition.TopAnchored),
            (720, 960, PackingDisposition.TopAnchored),
            (500, 800, PackingDisposition.TopAnchored),
            (380, 720, PackingDisposition.TopAnchored),
            (380, 340, PackingDisposition.TopAnchored),

            // Narrow (< 380w) -> MiniStrip
            (379, 720, PackingDisposition.MiniStrip),
            (320, 640, PackingDisposition.MiniStrip),
            (240, 320, PackingDisposition.MiniStrip),

            // Short-Wide (< 340h, >= 380w) -> HorizontalRibbon
            (1920, 300, PackingDisposition.HorizontalRibbon),
            (1080, 339, PackingDisposition.HorizontalRibbon),
            (680, 300, PackingDisposition.HorizontalRibbon),
            (380, 320, PackingDisposition.HorizontalRibbon),

            // Boundary & invalid inputs (sanitized to >= 1.0)
            (0, 0, PackingDisposition.MiniStrip),
            (-10, 500, PackingDisposition.MiniStrip),
            (double.NaN, 800, PackingDisposition.MiniStrip),
            (800, double.NaN, PackingDisposition.HorizontalRibbon)
        ];

        foreach ((double w, double h, PackingDisposition expected) in cases)
        {
            yield return [w, h, false, expected];
            yield return [w, h, true, expected];
        }
    }

    [Theory]
    [MemberData(nameof(ViewportMatrix))]
    public void Solve_AllViewportsAndNpuStates_SatisfiesPartitionAndLayoutInvariants(
        double viewportWidth,
        double viewportHeight,
        bool includeNpu,
        PackingDisposition expectedDisposition)
    {
        BentoPackingPlan plan = BentoGridPackingSolver.Solve(viewportWidth, viewportHeight, includeNpu);
        AssertPlanInvariants(plan, viewportWidth, viewportHeight, includeNpu, expectedDisposition);
    }

    [Theory]
    [InlineData(376.0, 316.0, false, PackingDisposition.HorizontalRibbon)]
    [InlineData(376.0, 316.0, true, PackingDisposition.HorizontalRibbon)]
    [InlineData(376.0, 500.0, false, PackingDisposition.TopAnchored)]
    [InlineData(376.0, 500.0, true, PackingDisposition.TopAnchored)]
    public void Solve_AllowMiniStripFalse_StaysOutOfMiniStripAndSatisfiesInvariants(
        double viewportWidth,
        double viewportHeight,
        bool includeNpu,
        PackingDisposition expectedDisposition)
    {
        BentoPackingPlan plan = BentoGridPackingSolver.Solve(
            viewportWidth,
            viewportHeight,
            includeNpu,
            allowMiniStrip: false);

        AssertPlanInvariants(plan, viewportWidth, viewportHeight, includeNpu, expectedDisposition);
    }

    private static void AssertPlanInvariants(
        BentoPackingPlan plan,
        double viewportWidth,
        double viewportHeight,
        bool includeNpu,
        PackingDisposition expectedDisposition)
    {
        double expectedW = double.IsFinite(viewportWidth) ? Math.Max(1.0, viewportWidth) : 1.0;
        double expectedH = double.IsFinite(viewportHeight) ? Math.Max(1.0, viewportHeight) : 1.0;

        Assert.Equal(expectedDisposition, plan.Disposition);
        Assert.Equal(expectedW, plan.ViewportWidth);
        Assert.Equal(expectedH, plan.ViewportHeight);

        // Exact visible tile set without duplicates or missing entries
        DashboardTileId[] expectedTiles = includeNpu ? FullTileSetWithNpu : BaseTileSet;
        Assert.Equal(expectedTiles.Length, plan.Placements.Count);

        var actualIds = plan.Placements.Select(p => p.TileId).ToList();
        Assert.Equal(expectedTiles.Length, actualIds.Distinct().Count());
        foreach (DashboardTileId expectedTile in expectedTiles)
        {
            Assert.Contains(expectedTile, actualIds);
        }
        Assert.Equal(includeNpu, actualIds.Contains(DashboardTileId.Npu));

        // Bounds, zero overlap, and 100% viewport area coverage
        double areaSum = 0.0;
        for (int i = 0; i < plan.Placements.Count; i++)
        {
            TilePlacement a = plan.Placements[i];
            Assert.True(a.Width > 0.0, $"{a.TileId} Width <= 0 at {expectedW}x{expectedH}");
            Assert.True(a.Height > 0.0, $"{a.TileId} Height <= 0 at {expectedW}x{expectedH}");
            Assert.True(a.X >= -1e-9 && a.Y >= -1e-9, $"{a.TileId} origin negative at {expectedW}x{expectedH}");
            Assert.True(a.X + a.Width <= expectedW + 1e-6, $"{a.TileId} exceeds right bound");
            Assert.True(a.Y + a.Height <= expectedH + 1e-6, $"{a.TileId} exceeds bottom bound");

            areaSum += a.Width * a.Height;

            for (int j = i + 1; j < plan.Placements.Count; j++)
            {
                TilePlacement b = plan.Placements[j];
                double overlapW = Math.Max(0.0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
                double overlapH = Math.Max(0.0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
                double intersectionArea = overlapW * overlapH;

                Assert.True(
                    intersectionArea <= 1e-6,
                    $"Overlap ({intersectionArea}) between {a.TileId} and {b.TileId} at {expectedW}x{expectedH}");
            }
        }

        double expectedArea = expectedW * expectedH;
        Assert.True(
            Math.Abs(areaSum - expectedArea) <= 1e-4,
            $"Area mismatch at {expectedW}x{expectedH} (NPU={includeNpu}): sum={areaSum}, expected={expectedArea}");

        // Disposition-specific geometric anchors and proportional NPU sizing
        TilePlacement cpu = plan.Placements.Single(p => p.TileId == DashboardTileId.Cpu);
        TilePlacement gpu = plan.Placements.Single(p => p.TileId == DashboardTileId.Gpu);

        switch (expectedDisposition)
        {
            case PackingDisposition.LeftAnchored:
                Assert.Equal(0.0, cpu.X, precision: 6);
                Assert.Equal(0.0, cpu.Y, precision: 6);
                Assert.Equal(expectedH, cpu.Height, precision: 6);
                break;

            case PackingDisposition.TopAnchored:
                Assert.Equal(0.0, cpu.X, precision: 6);
                Assert.Equal(0.0, cpu.Y, precision: 6);
                Assert.Equal(expectedW, cpu.Width, precision: 6);
                break;

            case PackingDisposition.HorizontalRibbon:
                Assert.All(plan.Placements, p =>
                {
                    Assert.Equal(0.0, p.Y, precision: 6);
                    Assert.Equal(expectedH, p.Height, precision: 6);
                });
                break;

            case PackingDisposition.MiniStrip:
                Assert.All(plan.Placements, p =>
                {
                    Assert.Equal(0.0, p.X, precision: 6);
                    Assert.Equal(expectedW, p.Width, precision: 6);
                });
                break;
        }

        if (includeNpu)
        {
            TilePlacement npu = plan.Placements.Single(p => p.TileId == DashboardTileId.Npu);
            double npuArea = npu.Width * npu.Height;
            double cpuArea = cpu.Width * cpu.Height;
            double gpuArea = gpu.Width * gpu.Height;

            Assert.True(npuArea <= cpuArea + 1e-6, $"NPU area ({npuArea}) exceeded CPU area ({cpuArea})");
            Assert.True(npuArea <= gpuArea + 1e-6, $"NPU area ({npuArea}) exceeded GPU area ({gpuArea})");
        }
    }
}
