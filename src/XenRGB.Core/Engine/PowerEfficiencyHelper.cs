using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XenRGB.Core.Engine;

/// <summary>
/// Configures Windows EcoQoS (Power Throttling) and process priority
/// so the CPU can downclock to idle state (e.g. 0.8 GHz) instead of holding turbo frequencies.
/// </summary>
public static class PowerEfficiencyHelper
{
    private const int ProcessPowerThrottling = 4;
    private const int ThreadPowerThrottling = 9;

    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
    private const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;

    private const uint THREAD_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint THREAD_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct THREAD_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        uint processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetThreadInformation(
        IntPtr hThread,
        int threadInformationClass,
        ref THREAD_POWER_THROTTLING_STATE threadInformation,
        uint threadInformationSize);

    private const int RelationProcessorCore = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(
        int relationshipType,
        IntPtr buffer,
        ref int returnedLength);

    private static long? _cachedECoreMask;
    private static long? _cachedAllCoresMask;

    /// <summary>
    /// Detects if the current system has heterogeneous CPU cores (e.g. Intel P-cores and E-cores)
    /// and returns the affinity bitmask for the Efficiency cores (E-cores).
    /// Returns 0 if the system does not have hybrid cores.
    /// </summary>
    public static long GetEfficiencyCoresMask()
    {
        if (_cachedECoreMask.HasValue)
            return _cachedECoreMask.Value;

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            _cachedECoreMask = 0;
            return 0;
        }

        try
        {
            int length = 0;
            GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
            if (length == 0)
            {
                _cachedECoreMask = 0;
                return 0;
            }

            IntPtr buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length))
                {
                    int offset = 0;
                    long eCores = 0;
                    long pCores = 0;
                    long allCores = 0;

                    while (offset < length)
                    {
                        IntPtr current = IntPtr.Add(buffer, offset);
                        int size = Marshal.ReadInt32(current, 4);
                        byte effClass = Marshal.ReadByte(current, 9);
                        long mask = Marshal.ReadInt64(current, 32);

                        allCores |= mask;
                        if (effClass == 0)
                        {
                            eCores |= mask;
                        }
                        else
                        {
                            pCores |= mask;
                        }

                        offset += size;
                    }

                    _cachedAllCoresMask = allCores;

                    // Only consider it hybrid if both E-cores and P-cores are present
                    if (eCores > 0 && pCores > 0)
                    {
                        _cachedECoreMask = eCores;
                        return eCores;
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            // Fallback gracefully on any system query error
        }

        _cachedECoreMask = 0;
        return 0;
    }

    /// <summary>
    /// Returns true if the system has Intel E-cores (Efficiency cores).
    /// </summary>
    public static bool HasEfficiencyCores() => GetEfficiencyCoresMask() > 0;

    /// <summary>
    /// Assigns the current application process affinity to Intel E-cores if available.
    /// When enabled, P-cores remain 100% free for gaming and heavy workloads,
    /// while XenRGB executes on low-power E-cores.
    /// </summary>
    public static bool AssignToEfficiencyCores(bool enable)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            long eMask = GetEfficiencyCoresMask();
            if (eMask > 0 && enable)
            {
                Process.GetCurrentProcess().ProcessorAffinity = (IntPtr)eMask;
                Debug.WriteLine($"[PowerEfficiencyHelper] Assigned process affinity to E-cores: 0x{eMask:X}");
                return true;
            }
            else
            {
                // Reset affinity to all logical cores
                long allMask = _cachedAllCoresMask ?? -1L;
                if (allMask != 0)
                {
                    Process.GetCurrentProcess().ProcessorAffinity = (IntPtr)allMask;
                }
                return false;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PowerEfficiencyHelper] Failed to set processor affinity: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Configures process and thread priority appropriately.
    /// Does not enable execution speed throttling or timer resolution degradation
    /// to avoid starvation during heavy 3D game workloads.
    /// </summary>
    public static void EnableEcoQoS()
    {
        try
        {
            // Ensure process stays at Normal priority
            if (Process.GetCurrentProcess().PriorityClass != ProcessPriorityClass.Normal)
            {
                Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
            }
        }
        catch { }
    }

    /// <summary>
    /// No-op to avoid Windows thread execution speed throttling during game sessions.
    /// </summary>
    public static void EnableThreadEcoQoS()
    {
    }
}
