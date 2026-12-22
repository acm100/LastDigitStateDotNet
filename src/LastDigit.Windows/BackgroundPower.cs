using System.Runtime.InteropServices;

namespace LastDigit.Windows;

/// <summary>
/// Keeps Windows 11 from throttling the app when none of its windows is in front ("efficiency mode"): the bar and
/// the Strategy must keep up with every tick, and their timers must fire on time, while the user works elsewhere.
/// </summary>
internal static partial class BackgroundPower
{
    private const int ProcessPowerThrottling = 4;
    private const uint ThrottlingCurrentVersion = 1;
    private const uint ExecutionSpeed = 0x1;
    private const uint IgnoreTimerResolution = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    /// <summary>Opts the process out of execution-speed and timer throttling. Best effort: false if Windows refused.</summary>
    public static bool KeepFullSpeed()
    {
        var state = new PowerThrottlingState
        {
            Version = ThrottlingCurrentVersion,
            ControlMask = ExecutionSpeed | IgnoreTimerResolution,
            StateMask = 0,   // controlled and off: never throttled
        };
        return SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>());
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessInformation(nint process, int informationClass, ref PowerThrottlingState information, uint size);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();
}
