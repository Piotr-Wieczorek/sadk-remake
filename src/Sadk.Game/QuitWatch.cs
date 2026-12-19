using System.Diagnostics;
using System.Globalization;
using System.Text;
using Sadk.Engine;

namespace Sadk.Game;

/// <summary>
/// The watch over the game's end (docs/known-bugs.md, "The game hangs now and then while quitting"). The quit's steps are noted
/// as they come (<see cref="Begin"/>, <see cref="Step"/>); when the process still runs <see cref="Limit"/> after the quit began,
/// (<c>SADK_QUIT_WATCH</c> seconds, 10 without it), a background thread writes a report to the standard error and to <c>&lt;user data&gt;/logs/quit-hang-&lt;time&gt;.txt</c>:
/// the step the quit reached, every thread of the process with its state and the call it waits in (Linux: <c>/proc/self/task</c>;
/// Windows: the thread's wait reason), and the managed stack of every thread where the tool <c>dotnet-stack</c> is found
/// (<c>SADK_DOTNET_STACK</c>, the <c>PATH</c> or <c>~/.dotnet/tools</c>). A quit that ends in time writes nothing and is not
/// touched; a hang stays a hang, with its report (the tool's sampling may hold a quit that is only slow a little longer). A hang
/// without a report lies where the managed side no longer runs.
/// </summary>
static class QuitWatch
{
    /// <summary>
    /// How long a quit may take before the report is written: 10 s, or the seconds of <c>SADK_QUIT_WATCH</c>.
    /// </summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(
        double.TryParse(Environment.GetEnvironmentVariable("SADK_QUIT_WATCH"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s >= 0 ? s : 10);

    static int started;
    static long begun;
    static volatile string step = "";

    /// <summary>
    /// The quit begins (the first call counts; later ones are steps): the watch starts.
    /// </summary>
    public static void Begin(string why)
    {
        if (Interlocked.Exchange(ref started, 1) != 0)
        {
            Step(why);
            return;
        }
        begun = Stopwatch.GetTimestamp();
        Step(why);
        new Thread(Watch) { IsBackground = true, Name = "quit watch" }.Start();
    }

    /// <summary>
    /// A step of the quit was reached; the report names the last one.
    /// </summary>
    public static void Step(string what)
    {
        if (Volatile.Read(ref started) == 0) return;
        step = string.Create(CultureInfo.InvariantCulture, $"{what} (at {Stopwatch.GetElapsedTime(begun).TotalMilliseconds:0} ms)");
    }

    static void Watch()
    {
        Thread.Sleep(Limit);
        string? file = null;
        try
        {
            var folder = Path.Combine(UserData.Root, "logs");
            Directory.CreateDirectory(folder);
            file = Path.Combine(folder, $"quit-hang-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"quit: no folder for the report: {e.Message}"); }
        // the step and the threads at once, the managed stacks when the tool has them
        Write(file, Guarded(Report));
        Write(file, Guarded(ManagedStacks));
    }

    static string Guarded(Func<string> part)
    {
        try { return part(); }
        catch (Exception e) when (e is not OutOfMemoryException) { return $"quit: a part of the report failed: {e.Message}\n"; }
    }

    static void Write(string? file, string text)
    {
        Console.Error.Write(text);
        Console.Error.Flush();
        if (file is null) return;
        try { File.AppendAllText(file, text); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"quit: the report could not be written: {e.Message}"); }
    }

    static string Report()
    {
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"quit: the game has not ended {Stopwatch.GetElapsedTime(begun).TotalSeconds:0.#} s after its quit began; last step: {step}"));
        text.AppendLine("quit: the threads of the process:");
        if (OperatingSystem.IsLinux()) LinuxThreads(text);
        else OtherThreads(text);
        return text.ToString();
    }

    // every task of the process: its name, state and the system call it waits in (futex: a lock or an event; poll, epoll_wait,
    // read: input; nanosleep, clock_nanosleep: a sleep), and the kernel function, where the system lets it be read
    static void LinuxThreads(StringBuilder text)
    {
        foreach (var dir in Directory.EnumerateDirectories("/proc/self/task").OrderBy(d => int.TryParse(Path.GetFileName(d), out int id) ? id : 0))
        {
            string Read(string file)
            {
                try { return File.ReadAllText(Path.Combine(dir, file)).Trim(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "?"; }
            }
            var stat = Read("stat");
            // the state is the first field after the name in parentheses (which may hold spaces)
            int close = stat.LastIndexOf(')');
            string state = close >= 0 && close + 2 < stat.Length ? stat[(close + 2)..].Split(' ')[0] : "?";
            var call = Read("syscall").Split(' ')[0];
            text.AppendLine($"  {Path.GetFileName(dir),7} {Read("comm"),-16} state {state}, system call {SyscallName(call)}, kernel {Read("wchan")}");
        }
    }

    static string SyscallName(string number) => number switch
    {
        "0" => "read",
        "7" => "poll",
        "23" => "select",
        "35" => "nanosleep",
        "202" => "futex",
        "230" => "clock_nanosleep",
        "232" => "epoll_wait",
        "270" => "pselect6",
        "271" => "ppoll",
        "281" => "epoll_pwait",
        "running" => "none (running)",
        _ => number,
    };

    static void OtherThreads(StringBuilder text)
    {
        foreach (ProcessThread t in Process.GetCurrentProcess().Threads)
        {
            string wait;
            try { wait = t.ThreadState == System.Diagnostics.ThreadState.Wait ? t.WaitReason.ToString() : ""; }
            catch (InvalidOperationException) { wait = ""; }
            text.AppendLine($"  {t.Id,7} state {t.ThreadState} {wait}");
        }
    }

    // every managed thread's stack from dotnet-stack, where it is found; the tool reads the runtime's own stack samples through its
    // diagnostics port, so it works without a debugger's rights
    static string ManagedStacks()
    {
        var tool = Environment.GetEnvironmentVariable("SADK_DOTNET_STACK") is { Length: > 0 } given ? given : FindOnPath("dotnet-stack");
        if (tool is null || !File.Exists(tool))
            return "quit: no managed stacks: dotnet-stack was not found (dotnet tool install dotnet-stack --tool-path <folder>, then SADK_DOTNET_STACK=<folder>/dotnet-stack)\n";
        try
        {
            var start = new ProcessStartInfo(tool, ["report", "-p", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            };
            using var p = Process.Start(start)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(30_000))
            {
                p.Kill();
                return "quit: dotnet-stack did not answer in 30 s\n";
            }
            return $"quit: the managed stacks (dotnet-stack):\n{output.Result}{errors.Result}";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return $"quit: dotnet-stack failed: {e.Message}\n";
        }
    }

    static string? FindOnPath(string name)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var places = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(Path.Combine(home, ".dotnet", "tools"));
        foreach (var dir in places)
            foreach (var file in OperatingSystem.IsWindows() ? new[] { name + ".exe" } : new[] { name })
                if (File.Exists(Path.Combine(dir, file))) return Path.Combine(dir, file);
        return null;
    }
}
