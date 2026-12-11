using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PlasmaBuild.Distributed.Server;

/// <summary>
/// Samples whole-machine CPU utilisation so an agent reports the resources
/// consumed by compiler child processes as well as by the agent host itself.
/// </summary>
internal sealed class SystemCpuUsageSampler
{
    private ulong _previousIdle;
    private ulong _previousTotal;
    private TimeSpan _previousProcessTime;
    private long _previousProcessTimestamp;
    private bool _hasSystemSample;

    public double Sample()
    {
        if (TryReadSystemTimes(out var idle, out var total))
        {
            if (!_hasSystemSample)
            {
                _previousIdle = idle;
                _previousTotal = total;
                _hasSystemSample = true;
                return 0;
            }

            var idleDelta = idle - _previousIdle;
            var totalDelta = total - _previousTotal;
            _previousIdle = idle;
            _previousTotal = total;
            if (totalDelta == 0) return 0;
            return Math.Clamp(100.0 * (totalDelta - Math.Min(idleDelta, totalDelta)) / totalDelta, 0, 100);
        }

        return SampleCurrentProcess();
    }

    private static bool TryReadSystemTimes(out ulong idle, out ulong total)
    {
        if (OperatingSystem.IsWindows()) return TryReadWindowsSystemTimes(out idle, out total);
        if (OperatingSystem.IsLinux()) return TryReadLinuxSystemTimes(out idle, out total);
        idle = 0;
        total = 0;
        return false;
    }

    private static bool TryReadWindowsSystemTimes(out ulong idle, out ulong total)
    {
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            idle = 0;
            total = 0;
            return false;
        }

        idle = idleTime.Value;
        total = kernelTime.Value + userTime.Value;
        return true;
    }

    private static bool TryReadLinuxSystemTimes(out ulong idle, out ulong total)
    {
        try
        {
            var line = File.ReadLines("/proc/stat").FirstOrDefault();
            if (line == null || !line.StartsWith("cpu ", StringComparison.Ordinal))
                throw new InvalidDataException("The aggregate CPU line is unavailable.");
            var values = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Skip(1)
                .Select(value => ulong.Parse(value, CultureInfo.InvariantCulture))
                .ToArray();
            if (values.Length < 4) throw new InvalidDataException("The aggregate CPU line is incomplete.");
            idle = values[3] + (values.Length > 4 ? values[4] : 0);
            total = values.Aggregate(0UL, (sum, value) => sum + value);
            return true;
        }
        catch
        {
            idle = 0;
            total = 0;
            return false;
        }
    }

    private double SampleCurrentProcess()
    {
        using var process = Process.GetCurrentProcess();
        var timestamp = Stopwatch.GetTimestamp();
        var processTime = process.TotalProcessorTime;
        if (_previousProcessTimestamp == 0)
        {
            _previousProcessTimestamp = timestamp;
            _previousProcessTime = processTime;
            return 0;
        }

        var elapsed = (timestamp - _previousProcessTimestamp) / (double)Stopwatch.Frequency;
        var cpu = (processTime - _previousProcessTime).TotalSeconds;
        _previousProcessTimestamp = timestamp;
        _previousProcessTime = processTime;
        if (elapsed <= 0) return 0;
        return Math.Clamp(100.0 * cpu / (elapsed * Math.Max(1, Environment.ProcessorCount)), 0, 100);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out NativeFileTime idleTime,
        out NativeFileTime kernelTime,
        out NativeFileTime userTime);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeFileTime
    {
        private readonly uint _low;
        private readonly uint _high;
        public ulong Value => ((ulong)_high << 32) | _low;
    }
}
