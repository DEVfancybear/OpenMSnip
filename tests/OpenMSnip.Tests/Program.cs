using System.Diagnostics;
using OpenMSnip.Tests;

if (args is ["--icon", var iconPath]) { IconFile.Write(iconPath); return 0; }
if (args is ["--preview", var toolbar, var folder]) { IconFile.WritePreview(toolbar, folder); return 0; }

// Arguments: an optional part of the name, "--out <folder>" to keep the rendered screens, "--part 2/4" to share the work
// between several runs, "--times" for the slowest tests, and "--live" for the tests on the real desktop.
bool live = false, times = false;
for (int i = 0; i < args.Length; i++)
    switch (args[i])
    {
        case "--live": live = true; break;
        case "--times": times = true; break;
        case "--out": T.Output = args[++i]; break;
        case "--part":
            var part = args[++i].Split('/');
            (T.Part, T.Parts) = (int.Parse(part[0]) - 1, int.Parse(part[1]));
            break;
        default: T.Filter = args[i]; break;
    }

var clock = Stopwatch.StartNew();
TestHome.Open(live ? "openmsnip-live" : "openmsnip-test");
if (live)
{
    // Like the program itself: drag and drop needs a single-threaded apartment.
    // The thread waits for the end of the process, as the main thread of the program does. If it ended before, COM would take
    // down its apartment, with objects in it that other programs still hold.
    using var done = new ManualResetEventSlim();
    var ui = new Thread(() => { try { LiveTests.Run(); } finally { done.Set(); } Thread.Sleep(Timeout.Infinite); }) { IsBackground = true };
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    done.Wait();
    Console.WriteLine($"\n{T.Passed} passed, {T.Failed} failed{(T.Skipped > 0 ? $", {T.Skipped} skipped" : "")} in {clock.Elapsed.TotalSeconds:0.0} s");
    return T.Failed == 0 ? 0 : 1;
}
CoreTests.Run();
ScrollTests.Run();
ScrollPageTests.Run();
ScrollPilotTests.Run();
TextTests.Run();
await ShellTests.RunAsync();
TranslationTests.Run();
RecognitionTests.Run();
FormulaTests.Run();
BarcodeTests.Run();
EngineTests.Run();
RecordingTests.Run();
LibraryTests.Run();
UpdateTests.Run();
DisplayTests.Run();
SelectionTests.Run();
PinTests.Run();
CropTests.Run();
DrawingTests.Run();
await MemoryTests.RunAsync();
await UiTests.RunAsync();
Directory.Delete(TestHome.Folder, true);
if (times) foreach (var (name, seconds) in T.Times.OrderByDescending(t => t.Seconds).Take(25)) Console.WriteLine($"{seconds,6:0.0} s  {name}");
Console.WriteLine($"\n{T.Passed} passed, {T.Failed} failed in {clock.Elapsed.TotalSeconds:0.0} s");
return T.Failed == 0 ? 0 : 1;

namespace OpenMSnip.Tests
{
    public static class T
    {
        public static int Passed, Failed, Skipped;
        public static int Part, Parts = 1;
        public static string? Filter, Output;
        public static readonly List<(string Name, double Seconds)> Times = [];
        static int s_wanted;

        /// <summary>"one|two" runs what contains either, "!text" everything that does not begin with it, which lets two runs share the work.</summary>
        public static bool Wants(string name) =>
            (Filter is null || (Filter.StartsWith('!') ? !name.StartsWith(Filter[1..], StringComparison.OrdinalIgnoreCase) : Filter.Split('|').Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase))))
            && s_wanted++ % Parts == Part;

        public static void Test(string name, Action body)
        {
            if (!Wants(name)) return;
            var clock = Stopwatch.StartNew();
            try { body(); Passed++; }
            catch (Exception e) { Fail(name, e); }
            Times.Add((name, clock.Elapsed.TotalSeconds));
        }

        /// <summary>Puts back what a test may have left behind.</summary>
        public static Action? Before;

        public static async Task TestAsync(string name, Func<Task> body)
        {
            if (!Wants(name)) return;
            Before?.Invoke();
            var clock = Stopwatch.StartNew();
            try { await body(); Passed++; }
            catch (SkipException e) { Skipped++; Console.WriteLine($"SKIP {name}\n     {e.Message}"); }
            catch (Exception e) { Fail(name, e); }
            Times.Add((name, clock.Elapsed.TotalSeconds));
        }

        static void Fail(string name, Exception e)
        {
            Failed++;
            Console.WriteLine($"FAIL {name}\n     {(e is AssertException ? e.Message : e.ToString())}");
        }

        public static void True(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? what = null)
        {
            if (!condition) throw new AssertException($"expected true: {what}");
        }

        public static void Equal<TValue>(TValue expected, TValue actual, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(actual))] string? what = null)
        {
            if (!EqualityComparer<TValue>.Default.Equals(expected, actual)) throw new AssertException($"{what}: expected <{expected}>, got <{actual}>");
        }

        public static void Near(double expected, double actual, double tolerance = 0.01, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(actual))] string? what = null)
        {
            if (Math.Abs(expected - actual) > tolerance) throw new AssertException($"{what}: expected {expected} ± {tolerance}, got {actual}");
        }
    }

    public sealed class AssertException(string message) : Exception(message);

    /// <summary>The surroundings do not allow this test. It says so instead of failing or passing.</summary>
    public sealed class SkipException(string message) : Exception(message);
}
