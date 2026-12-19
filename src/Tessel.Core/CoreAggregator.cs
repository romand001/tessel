namespace Tessel.Core;

/// <summary>
/// Aggregates per-logical-thread CPU readings into physical core tiles for SMT and hybrid CPUs.
/// </summary>
public static class CoreAggregator
{
    /// <summary>
    /// Groups logical processor samples into physical core samples by averaging loads, clocks,
    /// and per-core wattage while taking the peak temperature across sibling threads.
    /// </summary>
    public static IReadOnlyList<CoreSample> AggregatePhysicalCores(
        IReadOnlyList<CoreSample> logicalThreads,
        int physicalCoreCount,
        IReadOnlyList<double?>? physicalCoreClocksMHz = null,
        IReadOnlyList<double?>? physicalCoreTempsC = null,
        IReadOnlyList<double?>? physicalCorePowersWatts = null)
    {
        if (logicalThreads.Count == 0)
        {
            return Array.Empty<CoreSample>();
        }

        int targetCores = physicalCoreCount > 0
            ? Math.Min(physicalCoreCount, logicalThreads.Count)
            : logicalThreads.Count;

        // Fast path when there is no SMT (1 thread per physical core)
        if (targetCores == logicalThreads.Count)
        {
            var direct = new CoreSample[targetCores];
            for (int i = 0; i < targetCores; i++)
            {
                CoreSample src = logicalThreads[i];
                double? clock = GetAt(physicalCoreClocksMHz, i) ?? src.ClockMHz;
                double? temp = GetAt(physicalCoreTempsC, i) ?? src.TemperatureC;
                double? power = GetAt(physicalCorePowersWatts, i) ?? src.PowerWatts;
                direct[i] = new CoreSample(i, $"C{i}", src.LoadPercent, clock, temp, power);
            }

            return direct;
        }

        // Distribute logical threads evenly across physical cores (handles exact 2x SMT and hybrid splits)
        var result = new CoreSample[targetCores];
        int baseGroupSize = logicalThreads.Count / targetCores;
        int remainder = logicalThreads.Count % targetCores;
        int cursor = 0;

        for (int coreIdx = 0; coreIdx < targetCores; coreIdx++)
        {
            int groupSize = baseGroupSize + (coreIdx < remainder ? 1 : 0);
            double loadSum = 0.0;
            double clockSum = 0.0;
            int clockCount = 0;
            double powerSum = 0.0;
            int powerCount = 0;
            double? maxTemp = null;

            for (int j = 0; j < groupSize && cursor < logicalThreads.Count; j++, cursor++)
            {
                CoreSample thread = logicalThreads[cursor];
                loadSum += thread.LoadPercent;

                if (thread.ClockMHz is double c && c > 0)
                {
                    clockSum += c;
                    clockCount++;
                }

                if (thread.PowerWatts is double p && double.IsFinite(p) && p > 0)
                {
                    powerSum += p;
                    powerCount++;
                }

                if (thread.TemperatureC is double t)
                {
                    maxTemp = maxTemp is null ? t : Math.Max(maxTemp.Value, t);
                }
            }

            // Average sibling thread power when falling back so shared physical-core SMU wattage is not double-counted
            double avgLoad = groupSize > 0 ? Math.Clamp(loadSum / groupSize, 0.0, 100.0) : 0.0;
            double? clock = GetAt(physicalCoreClocksMHz, coreIdx) ?? (clockCount > 0 ? clockSum / clockCount : null);
            double? temp = GetAt(physicalCoreTempsC, coreIdx) ?? maxTemp;
            double? power = GetAt(physicalCorePowersWatts, coreIdx) ?? (powerCount > 0 ? powerSum / powerCount : null);

            result[coreIdx] = new CoreSample(coreIdx, $"C{coreIdx}", avgLoad, clock, temp, power);
        }

        return result;
    }

    private static double? GetAt(IReadOnlyList<double?>? list, int index)
    {
        if (list is null || index < 0 || index >= list.Count)
        {
            return null;
        }

        return list[index];
    }
}
