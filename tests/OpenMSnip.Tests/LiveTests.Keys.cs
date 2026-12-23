using AwAUI;
using AwAUI.Platform;

using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Shortcuts pressed the way a keyboard does it: through the input of Windows, not as messages to a window.</summary>
public static partial class LiveTests
{
    const ushort Ctrl = 0x11, Alt = 0x12, Shift = 0x10;

    /// <summary>
    /// Presses the keys one after the other, holds them together and releases them. This happens on another thread: a
    /// dialog that opens meanwhile keeps the thread of the windows, and the keys would stay down until it closes.
    /// </summary>
    static async Task Press(params ushort[] keys)
    {
        await Task.Run(() =>
        {
            int down = 0;
            try { for (; down < keys.Length; down++) { Send(keys[down], up: false); Thread.Sleep(15); } }
            finally { while (--down >= 0) { Send(keys[down], up: true); Thread.Sleep(15); } }
        });
        await Task.Delay(120);

        static unsafe void Send(ushort key, bool up)
        {
            var i = new Win32.INPUT { type = 1 };
            i.u.ki.wVk = key; i.u.ki.wScan = (ushort)MapVirtualKeyW(key, 0); i.u.ki.dwFlags = up ? 2u : 0;
            Win32.SendInput(1, &i, sizeof(Win32.INPUT));
        }
    }

    /// <summary>Keys go to whoever is in front, so nothing is pressed while that is another program.</summary>
    static async Task PressIn(nint window, params ushort[] keys)
    {
        True(Win32.GetForegroundWindow() == window, "another window is in front");
        await Press(keys);
    }

    static async Task KeyTests()
    {
        var region = Target.Region(20, 12, 620, 400);
        await Live("live mouse: every global shortcut reaches its function", async () =>
        {
            var pressed = new List<GlobalAction>();
            var actions = Enum.GetValues<GlobalAction>();
            // Combinations that no other program has, on the keys F1 to F12 and then the digits.
            for (int i = 0; i < actions.Length; i++)
                App.Config.HotKeys[actions[i]] = new KeyCombo(i < 12 ? (PhysicalKey)((int)PhysicalKey.F1 + i) : (PhysicalKey)((int)PhysicalKey.Digit1 + i - 12), KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift);
            App.Config.HotKeysEnabled = true;
            AppController.Started = pressed.Add;
            try
            {
                App.Controller.RegisterHotKeys();
                Equal("", string.Join(", ", App.Controller.FailedHotKeys), "shortcuts that Windows refused");
                for (int i = 0; i < actions.Length; i++) await Press(Ctrl, Alt, Shift, (ushort)(i < 12 ? 0x70 + i : 0x31 + i - 12));
                Equal(string.Join(", ", actions), string.Join(", ", pressed));
                App.Config.HotKeysEnabled = false; App.Controller.RegisterHotKeys(); pressed.Clear();
                await Press(Ctrl, Alt, Shift, 0x70);
                Equal(0, pressed.Count, "shortcuts that are turned off");
            }
            finally { AppController.Started = null; App.Config.HotKeys.Clear(); App.Config.HotKeysEnabled = false; App.Controller.RegisterHotKeys(); }
        });
        await Live("live mouse: the toolbar starts a capture, is not in the picture, and is still there afterwards", async () =>
        {
            await Target.Set();
            using var expected = ScreenCapture.Capture(region);
            App.Config.ToolbarHintSeen = true;
            App.Config.WindowPlaces["toolbar"] = new WindowPlace(region.X + 8, region.Y + 200, 817, 78);
            async Task Click(int x, int y)
            {
                s_movedMouse = true; s_placed = null;
                MoveTo(x, y); await Task.Delay(150); MoveTo(x, y);
                Mouse(2); await Task.Delay(80); Mouse(4);
            }
            try
            {
                AppController.ShowHome();
                nint bar = await Until("the toolbar", () => OwnWindow(MainBar.Title));
                await Until("the keyboard for the toolbar", () => Win32.GetForegroundWindow() == bar);
                Win32.GetWindowRect(bar, out var place);
                Win32.SetWindowDisplayAffinity(bar, Win32.WDA_NONE); await Task.Delay(400);
                int right = Math.Min(place.Right, Target.Bounds.X + Target.Bounds.Width);
                using (var seen = ScreenCapture.Capture(new PixelRect(place.Left, place.Top, right - place.Left, place.Bottom - place.Top)))
                {
                    Keep(seen, "toolbar");
                    var colors = new HashSet<Rgb>();
                    for (int y = 0; y < seen.Height; y += 2) for (int x = 0; x < seen.Width; x += 2) colors.Add(seen.Sample(x, y));
                    True(colors.Count > 30, $"{colors.Count} colors");
                }
                Win32.SetWindowDisplayAffinity(bar, Win32.WDA_EXCLUDEFROMCAPTURE);

                double scale = Displays.At(place.Left, place.Top).Scale;
                uint before = Win32.GetClipboardSequenceNumber();
                await Click(place.Left + (int)(60 * scale), (place.Top + place.Bottom) / 2);
                nint overlay = await Until("the overlay", () => Overlay());
                await Until("the keyboard for the overlay", () => Win32.GetForegroundWindow() == overlay);
                await PostDrag(overlay, region);
                await PressIn(overlay, Ctrl, (ushort)'C');
                using (var copied = await ClipboardImage(before)) Equal(0.0, Difference(expected, copied), "the toolbar is not in the picture");
                await Task.Delay(500);
                Equal(bar, OwnWindow(MainBar.Title), "the same toolbar is there again");
                await Click(place.Right - (int)(33 * scale), (place.Top + place.Bottom) / 2);
                await Until("closing the toolbar", () => OwnWindow(MainBar.Title) == 0);
            }
            finally { MainBar.CloseWindow(); App.Config.WindowPlaces.Remove("toolbar"); }
        });
        await Live("live mouse: a capture from the first key to the last", async () =>
        {
            await Target.Set();
            using var expected = ScreenCapture.Capture(region);
            App.Config.HotKeys[GlobalAction.Capture] = new KeyCombo(PhysicalKey.F9, KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift);
            App.Config.HotKeysEnabled = true;
            App.Controller.RegisterHotKeys();
            try
            {
                async Task<nint> Capture()
                {
                    // The keyboard goes to the display with the pointer.
                    s_movedMouse = true; s_placed = null; MoveTo(region.X + 30, region.Y + 30);
                    await Press(Ctrl, Alt, Shift, 0x78);
                    nint overlay = await Until("the overlay", () => Overlay());
                    await Until("the keyboard for the overlay", () => Win32.GetForegroundWindow() == overlay);
                    await PostDrag(overlay, region);
                    return overlay;
                }

                // A mark is drawn, undone, brought back and undone again: the picture is the untouched one.
                nint window = await Capture();
                uint before = Win32.GetClipboardSequenceNumber();
                await PressIn(window, (ushort)'R');
                await PostDrag(window, new PixelRect(region.X + 300, region.Y + 200, 200, 120));
                await PressIn(window, Ctrl, (ushort)'Z'); await PressIn(window, Ctrl, (ushort)'Y'); await PressIn(window, Ctrl, (ushort)'Z');
                await PressIn(window, Ctrl, (ushort)'C');
                using (var copied = await ClipboardImage(before)) Equal(0.0, Difference(expected, copied), "Ctrl+Z, Ctrl+Y, Ctrl+C");

                App.Config.FilenameTemplate = "typed";
                window = await Capture();
                await PressIn(window, Ctrl, (ushort)'S');
                var path = Path.Combine(ImageActions.SaveFolder, "typed.png");
                await Until("the file of Ctrl+S", () => File.Exists(path) && UiTests.Unlocked(path));
                await UiTests.CheckSaved(path, expected, ExportFormat.Png);

                window = await Capture();
                // The dialog keeps the thread of the windows until it closes, so somebody else has to press Esc.
                var title = L.T("Save screenshot");
                var person = Task.Run(async () =>
                {
                    nint dialog = await Until("the dialog of Ctrl+Shift+S", () => OwnWindow(title));
                    try
                    {
                        await Until("the keyboard for the dialog", () => Win32.GetForegroundWindow() == dialog);
                        // The dialog is on the screen before it listens to keys, so Esc is pressed until it is gone.
                        for (int i = 0; i < 15 && OwnWindow(title) != 0; i++) { await Task.Delay(400); if (Win32.GetForegroundWindow() == dialog) await Press(27); }
                        await Until("the end of the dialog", () => OwnWindow(title) == 0);
                    }
                    // Never leave it on the screen, whatever happened: WM_COMMAND with "Cancel".
                    finally { if (OwnWindow(title) != 0) PostMessageW(dialog, 0x111, 2, 0); }
                });
                await PressIn(window, Ctrl, Shift, (ushort)'S');
                await person;
                await Until("the end of the capture", () => !CaptureSession.IsActive || Overlay() != 0);
                CaptureSession.CancelCurrent();

                // Esc goes back one step at a time, and with Enter the picture is copied.
                window = await Capture();
                await PressIn(window, 27); True(CaptureSession.IsActive, "the first Esc only gives up the region");
                await PressIn(window, 27); await Until("the end of the capture", () => !CaptureSession.IsActive);
                window = await Capture();
                before = Win32.GetClipboardSequenceNumber();
                await PressIn(window, 13);
                using (var copied = await ClipboardImage(before)) Equal(0.0, Difference(expected, copied), "Enter");
            }
            finally { CaptureSession.CancelCurrent(); App.Config.FilenameTemplate = FilenameTemplate.Default; App.Config.HotKeys.Clear(); App.Config.HotKeysEnabled = false; App.Controller.RegisterHotKeys(); }
        });
    }
}
