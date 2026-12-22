using System.Diagnostics;
using OpenMSnip.Tests;

// Arguments: an optional name filter, and "--out <folder>" to keep the rendered screens.
int outIndex = Array.IndexOf(args, "--out");
T.Output = outIndex >= 0 ? args[outIndex + 1] : null;
bool live = args.Contains("--live");
T.Filter = args.Where((a, i) => i != outIndex && (outIndex < 0 || i != outIndex + 1) && a != "--live").FirstOrDefault();

if (args is ["--icon", var iconPath]) { IconFile.Write(iconPath); return 0; }

var clock = Stopwatch.StartNew();
if (live)
{
    // Like the program itself: drag and drop needs a single-threaded apartment.
    var ui = new Thread(LiveTests.Run);
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ui.Join();
    Console.WriteLine($"\n{T.Passed} passed, {T.Failed} failed in {clock.Elapsed.TotalSeconds:0.0} s");
    return T.Failed == 0 ? 0 : 1;
}
CoreTests.Run();
ScrollTests.Run();
TextTests.Run();
RecognitionTests.Run();
FormulaTests.Run();
BarcodeTests.Run();
EngineTests.Run();
RecordingTests.Run();
LibraryTests.Run();
UpdateTests.Run();
DisplayTests.Run();
await UiTests.RunAsync();
Console.WriteLine($"\n{T.Passed} passed, {T.Failed} failed in {clock.Elapsed.TotalSeconds:0.0} s");
return T.Failed == 0 ? 0 : 1;

namespace OpenMSnip.Tests
{
    public static class T
    {
        public static int Passed, Failed;
        public static string? Filter, Output;

        /// <summary>"!text" runs everything else, which lets two runs share the work.</summary>
        public static bool Wants(string name) => Filter is null || (Filter.StartsWith('!') ? !name.StartsWith(Filter[1..], StringComparison.OrdinalIgnoreCase) : name.Contains(Filter, StringComparison.OrdinalIgnoreCase));

        public static void Test(string name, Action body)
        {
            if (!Wants(name)) return;
            try { body(); Interlocked.Increment(ref Passed); }
            catch (Exception e) { Fail(name, e); }
        }

        public static async Task TestAsync(string name, Func<Task> body)
        {
            if (!Wants(name)) return;
            try { await body(); Interlocked.Increment(ref Passed); }
            catch (Exception e) { Fail(name, e); }
        }

        static void Fail(string name, Exception e)
        {
            Interlocked.Increment(ref Failed);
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
}
