using System.Runtime.InteropServices;

namespace Sadk.Presentation.Diagnostics;

/// <summary>
/// The processor time the calling thread has used, from the operating system: what of a span of real time a thread worked,
/// the rest being waits (for the graphics processor, a lock, the frame limit, another thread). The performance display
/// reads it for the main thread; the runtime has no call for a single thread's time.
/// <para>
/// Linux and macOS answer to the nanosecond (<c>clock_gettime</c> with the thread's clock). Windows counts a thread's time
/// in steps of its timer interrupt (<c>GetThreadTimes</c>, up to 15.6 ms a step), so a reading over half a second is good
/// to a few percent and one over a single frame is not.
/// </para>
/// </summary>
static class ThreadCpuTime
{
    [StructLayout(LayoutKind.Sequential)]
    struct Timespec
    {
        public long Seconds, Nanoseconds;
    }

    // CLOCK_THREAD_CPUTIME_ID: 3 in Linux's <time.h>, 16 in macOS's
    const int LinuxThreadClock = 3, MacThreadClock = 16;

    [DllImport("libc", EntryPoint = "clock_gettime")]
    static extern int ClockGetTimeLinux(int clock, out Timespec time);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "clock_gettime")]
    static extern int ClockGetTimeMac(int clock, out Timespec time);

    [DllImport("kernel32.dll")]
    static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    static extern int GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);

    static bool unavailable;

    /// <summary>
    /// The calling thread's processor time so far in milliseconds, or null where the system does not answer.
    /// </summary>
    public static double? Milliseconds()
    {
        if (unavailable) return null;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // kernel and user time in units of 100 ns
                if (GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user) != 0)
                    return (kernel + user) / 10000.0;
            }
            else if (OperatingSystem.IsLinux())
            {
                if (ClockGetTimeLinux(LinuxThreadClock, out var t) == 0) return t.Seconds * 1000.0 + t.Nanoseconds / 1e6;
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (ClockGetTimeMac(MacThreadClock, out var t) == 0) return t.Seconds * 1000.0 + t.Nanoseconds / 1e6;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
        }
        unavailable = true;
        return null;
    }
}
