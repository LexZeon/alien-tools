using System.Runtime.InteropServices;

namespace NightGlow.Core;

/// <summary>
/// CPU turbo while plugged in, through the active Windows power plan ("maximum processor
/// state": 100% = turbo on, 99% = turbo off). On gaming laptops the CPU and the GPU share one
/// power and cooling budget, so with the CPU turbo off NVIDIA Dynamic Boost can give the GPU
/// its full power. Measured on an x16 R2: CPU 4.3-4.8 GHz -> about 2.2 GHz, GPU power limit
/// about 155-161 W -> 175 W. A finer limit (a frequency cap) is ignored there: the "Best
/// performance" power mode overrides it. Battery settings are not touched. No admin needed.
/// </summary>
public static unsafe partial class CpuTurbo
{
    private static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid MaxState = new("bc5038f7-23e0-4960-96da-33abaf5935ec");   // all cores / class 0
    private static readonly Guid MaxState1 = new("bc5038f7-23e0-4960-96da-33abaf5935ed");  // class 1 (hybrid CPUs)

    /// <summary>Maximum processor state with turbo off.</summary>
    public const uint LimitedPercent = 99;

    /// <summary>True when the turbo is limited on AC power; null when the power plan cannot be read.</summary>
    public static bool? IsLimited
    {
        get
        {
            if (!TryActiveScheme(out var scheme)) return null;
            var sub = SubProcessor; var set = MaxState;
            return PowerReadACValueIndex(IntPtr.Zero, &scheme, &sub, &set, out uint v) == 0 ? v < 100 : null;
        }
    }

    /// <summary>Turns the CPU turbo off (limited) or back on, for AC power in the active plan.</summary>
    public static bool SetLimited(bool limited)
    {
        if (!TryActiveScheme(out var scheme)) return false;
        uint value = limited ? LimitedPercent : 100;
        var sub = SubProcessor;
        var s0 = MaxState; var s1 = MaxState1;
        if (PowerWriteACValueIndex(IntPtr.Zero, &scheme, &sub, &s0, value) != 0) return false;
        PowerWriteACValueIndex(IntPtr.Zero, &scheme, &sub, &s1, value); // absent on CPUs without core classes
        return PowerSetActiveScheme(IntPtr.Zero, &scheme) == 0; // re-apply so the change takes effect now
    }

    private static bool TryActiveScheme(out Guid scheme)
    {
        scheme = Guid.Empty;
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != 0 || ptr == IntPtr.Zero) return false;
        scheme = *(Guid*)ptr;
        LocalFree(ptr);
        return true;
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadACValueIndex(IntPtr rootPowerKey, Guid* scheme, Guid* subGroup, Guid* setting, out uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteACValueIndex(IntPtr rootPowerKey, Guid* scheme, Guid* subGroup, Guid* setting, uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(IntPtr userRootPowerKey, Guid* scheme);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr mem);
}
