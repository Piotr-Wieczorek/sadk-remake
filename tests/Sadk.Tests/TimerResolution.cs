using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Sadk.Tests;

/// <summary>
/// A timer of one millisecond for the test process on Windows, whose own is 15.6 ms: the network tests' rounds wait with
/// <c>Thread.Sleep(1)</c>, which lasts a tick of the timer, so they take about four times as long there without it. The
/// request is the process's own (Windows 10 2004 and later) and ends with it.
/// </summary>
static class TimerResolution
{
    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    static extern uint TimeBeginPeriod(uint milliseconds);

    [ModuleInitializer]
    internal static void Raise()
    {
        if (OperatingSystem.IsWindows()) _ = TimeBeginPeriod(1);
    }
}
