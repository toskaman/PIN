using System;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace FirefallServerManager.Services;

public class ProcessTelemetrySampler
{
    private class SampleHistory
    {
        public DateTime LastTimeUtc { get; set; }
        public TimeSpan LastCpuTime { get; set; }
    }

    private readonly ConcurrentDictionary<int, SampleHistory> _histories = new();
    private readonly int _processorCount = Math.Max(1, Environment.ProcessorCount);

    public (double cpuPercent, double workingSetMb, double peakWorkingSetMb, int threads, DateTime? startTime) Sample(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                _histories.TryRemove(process.Id, out _);
                return (0, 0, 0, 0, null);
            }

            process.Refresh();

            var nowUtc = DateTime.UtcNow;
            var currentCpu = process.TotalProcessorTime;
            var workingSetMb = process.WorkingSet64 / (1024.0 * 1024.0);
            var peakWorkingSetMb = process.PeakWorkingSet64 / (1024.0 * 1024.0);
            var threads = process.Threads.Count;
            DateTime? startTime = null;
            try
            {
                startTime = process.StartTime;
            }
            catch
            {
                // Access denied or unprivileged on some processes
            }

            var cpuPercent = 0.0;
            if (_histories.TryGetValue(process.Id, out var history))
            {
                var timeDelta = (nowUtc - history.LastTimeUtc).TotalMilliseconds;
                var cpuDelta = (currentCpu - history.LastCpuTime).TotalMilliseconds;

                if (timeDelta > 150) // Ignore micro samples
                {
                    cpuPercent = (cpuDelta / (timeDelta * _processorCount)) * 100.0;
                    cpuPercent = Math.Clamp(cpuPercent, 0.0, 100.0);
                    history.LastTimeUtc = nowUtc;
                    history.LastCpuTime = currentCpu;
                }
            }
            else
            {
                _histories[process.Id] = new SampleHistory
                {
                    LastTimeUtc = nowUtc,
                    LastCpuTime = currentCpu
                };
            }

            return (cpuPercent, workingSetMb, peakWorkingSetMb, threads, startTime);
        }
        catch
        {
            _histories.TryRemove(process.Id, out _);
            return (0, 0, 0, 0, null);
        }
    }

    public void Remove(int pid)
    {
        _histories.TryRemove(pid, out _);
    }
}
