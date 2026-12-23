using System.Diagnostics;
using System.Text;
using AwAUI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Translation;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>
/// Selected text in programs that everybody has. They are started by the test with files and a profile of their own, so that
/// nothing of the user is opened, and end with it.
/// </summary>
public static partial class LiveTests
{
    sealed class Started : IDisposable
    {
        readonly Process _process;
        public nint Window { get; private init; }

        Started(Process process) => _process = process;

        public static async Task<Started> StartAsync(string program, string title, params string[] arguments)
        {
            var started = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false })!;
            try
            {
                nint window = await Until("the window of " + Path.GetFileName(program), () => WindowNamed(title), 20_000);
                // In front of the window of the other tests, at a place that is the same every time.
                Win32.SetWindowPos(window, Win32.HWND_TOPMOST, 240, 160, 760, 520, Win32.SWP_SHOWWINDOW);
                await Task.Delay(700);
                return new Started(started) { Window = window };
            }
            catch { Stop(started); throw; }
        }

        /// <summary>The titles of the tests are unique. A program may show its window through another one of its processes.</summary>
        static nint WindowNamed(string title) => WindowFinder.Snapshot(includeChildren: false).FirstOrDefault(w => w.Title.Contains(title, StringComparison.Ordinal))?.Handle ?? 0;

        public async Task Focus()
        {
            OtherProgram.PressUnassignedKey();
            // Edge places its window once more after the start, below the one of the tests.
            Win32.SetWindowPos(Window, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOMOVE);
            Win32.SetForegroundWindow(Window);
            await Until("the focus of the program", () => Win32.GetForegroundWindow() == Window);
            await Task.Delay(200);
        }

        static void Stop(Process process) { try { process.Kill(entireProcessTree: true); process.WaitForExit(3000); } catch (InvalidOperationException) { } process.Dispose(); }
        public void Dispose() => Stop(_process);
    }

    /// <summary>
    /// The person who runs the tests often has OpenMSnip running as well. It would see the same drag, take the text first and show
    /// its own bar. While this exists, the clicks of the tests reach the hooks that are installed later, which are those of the test,
    /// but none that was there before. The program under the pointer and the real mouse notice nothing.
    /// </summary>
    sealed class Alone : IDisposable
    {
        const uint Injected = 1;
        readonly Thread _thread;
        uint _id;

        public Alone()
        {
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "Only this test" };
            _thread.Start();
            ready.Wait();
        }

        unsafe void Loop(ManualResetEventSlim ready)
        {
            _id = Win32.GetCurrentThreadId();
            nint hook = Win32.SetWindowsHookExW(14, &OnMouse, Win32.GetModuleHandleW(0), 0);
            ready.Set();
            Win32.MSG msg;
            while (Win32.GetMessageW(&msg, 0, 0, 0) > 0) { }
            if (hook != 0) Win32.UnhookWindowsHookEx(hook);
        }

        [System.Runtime.InteropServices.UnmanagedCallersOnly]
        static unsafe nint OnMouse(int code, nuint message, nint data) =>
            code >= 0 && (((Win32.MSLLHOOKSTRUCT*)data)->flags & Injected) != 0 ? 0 : Win32.CallNextHookEx(0, code, message, data);

        public void Dispose() { Win32.PostThreadMessageW(_id, 0x12, 0, 0); _thread.Join(2000); }
    }

    static async Task SelectionTests()
    {
        const string first = "Selected words in a program\nand a second line", second = "Đã thay bằng tiếng Việt\nvà dòng thứ hai";
        var folder = Directory.CreateDirectory(Path.Combine(s_home, "programs")).FullName;
        string Unique(string name) => $"openmsnip-{name}-{Environment.ProcessId}";

        static string? Lines(SelectionReading.Selected? selection) => selection?.Text.Trim().ReplaceLineEndings("\n");

        async Task Check(string name, (int X, int Y) start, Func<string, Task<Started>> open) => await Live($"live mouse: {name} gives its selected text and takes another one", async () =>
        {
            s_movedMouse = true;
            var raw = OtherPrograms.Current.Clipboard!;
            // More than a text: what is put back must have every format.
            ClipboardItem[] mine = [BorrowedClipboard.TextItem("kept"), new(raw.Format("HTML Format"), Encoding.UTF8.GetBytes("<b>kept</b>")), new(raw.Format("OpenMSnip Test"), [1, 2, 3])];
            void Kept()
            {
                True(raw.Use(c => { foreach (var item in mine) True(c.TryRead(item.Format, 1 << 20, out var data) && data is not null && data.AsSpan().StartsWith(item.Data), "a format of the clipboard is gone"); }), "the clipboard is in use");
            }

            using var program = await open(first);
            await program.Focus();
            True(raw.Use(c => c.Replace(mine)));
            await PressIn(program.Window, Ctrl, (ushort)'A');
            var selection = await SelectionReader.ReadAsync(allowClipboard: true);
            Console.WriteLine($"     {name}: {(selection?.Bounds is { } at ? $"asked, at {at.X},{at.Y} {at.Width}x{at.Height}" : "copied")}, editable {selection?.Editable}");
            Equal(first, Lines(selection)); Kept();

            Equal(null, await TextReplacement.PutAsync(program.Window, selection!, second), "replacing"); Kept();
            await PressIn(program.Window, Ctrl, (ushort)'A');
            Equal(second, Lines(await SelectionReader.ReadAsync(allowClipboard: true)), "the text afterwards");
            // The old selection is not there any more, so nothing may happen.
            True(await TextReplacement.PutAsync(program.Window, selection!, "wrong") is not null, "a changed selection is refused"); Kept();
            await PressIn(program.Window, Ctrl, (ushort)'A');
            Equal(second, Lines(await SelectionReader.ReadAsync(allowClipboard: true)), "the text stays"); Kept();

            // The bar for text that is selected with the mouse.
            await program.Focus();
            using var alone = new Alone();
            using var bar = new SelectionBar();
            var origin = new POINT { X = start.X, Y = start.Y };
            ClientToScreen(program.Window, ref origin);
            await RealDrag((origin.X, origin.Y), (origin.X + 170, origin.Y), w => w == program.Window);
            nint window = await Until("the bar", () => OwnWindow("OpenMSnip Selection"));
            Win32.GetWindowRect(window, out var r);
            True(Win32.GetForegroundWindow() == program.Window, "the bar must not take the keyboard");
            True(Displays.UnderCursor().WorkArea is var area && r.Left >= area.X - 40 && r.Top >= area.Y - 40, "the bar is on the display"); Kept();
            await PressIn(program.Window, 0x23);
            await Until("the end of the bar after a key", () => OwnWindow("OpenMSnip Selection") == 0);
        });

        await Check("Notepad", (6, 10), text =>
        {
            var name = Unique("notepad");
            var file = Path.Combine(folder, name + ".txt");
            File.WriteAllText(file, text.ReplaceLineEndings());
            return Started.StartAsync(Path.Combine(Environment.SystemDirectory, "notepad.exe"), name, file);
        });

        var edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        if (!File.Exists(edge)) { Console.WriteLine("     no Edge on this computer"); return; }
        await Check("Edge", (43, 90), text =>
        {
            var name = Unique("edge");
            var file = Path.Combine(folder, name + ".html");
            File.WriteAllText(file, $"<!doctype html><meta charset=utf-8><title>{name}</title><textarea autofocus style='position:fixed;inset:0;border:0;padding:40px;font:24px sans-serif'>{text}</textarea>");
            return Started.StartAsync(edge, name, "--user-data-dir=" + Path.Combine(folder, "profile"), "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-extensions", "--window-size=700,500", "--window-position=300,200", "--app=" + new Uri(file).AbsoluteUri);
        });
    }
}
