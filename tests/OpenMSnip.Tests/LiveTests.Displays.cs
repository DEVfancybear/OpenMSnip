using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class LiveTests
{
    /// <summary>
    /// Treats the real display as two displays with 100 % and 150 %, and tells every window about its scale with the same
    /// message that Windows sends. Everything else is real: windows, drawing, mouse messages and captured pixels.
    /// </summary>
    static async Task TwoDisplays(Func<Display, Display, Task> body)
    {
        var real = Displays.All().First(d => d.Primary);
        int split = Target.Bounds.X + 500;
        var (b, bottom) = (real.Bounds, real.WorkArea.Height);
        Display[] both =
        [
            new(1, "left", new PixelRect(b.X, b.Y, split - b.X, b.Height), new PixelRect(b.X, b.Y, split - b.X, bottom), 1, true),
            new(2, "right", new PixelRect(split, b.Y, b.X + b.Width - split, b.Height), new PixelRect(split, b.Y, b.X + b.Width - split, bottom), 1.5f, false),
        ];
        var scales = new Dictionary<nint, float>();
        try
        {
            Displays.Placed = window =>
            {
                Win32.GetWindowRect(window, out var r);
                float scale = Displays.At((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2).Scale, before = scales.GetValueOrDefault(window, real.Scale);
                if (scale == before) return;
                scales[window] = scale;
                r.Right = r.Left + (int)((r.Right - r.Left) * scale / before);
                r.Bottom = r.Top + (int)((r.Bottom - r.Top) * scale / before);
                nint dpi = (nint)(scale * 96);
                SendMessageW(window, 0x2E0, dpi << 16 | dpi, ref r);
            };
            Displays.Simulated = both;
            await body(both[0], both[1]);
        }
        finally { (Displays.Simulated, Displays.Placed) = (null, null); }
    }

    static async Task DisplayTests()
    {
        await Live("live mouse: every connected display is captured, pinned and recorded exactly", async () =>
        {
            var start = Target.Bounds;
            try
            {
                foreach (var display in Displays.All())
                {
                    var work = display.WorkArea;
                    Win32.SetWindowPos(Target.Hwnd, 0, work.X + 80, work.Y + 60, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | 0x4);
                    await Target.Set();
                    await Task.Delay(300);
                    var region = Target.Region(20, 12, 420, 300);
                    Equal(display.Bounds, Displays.At(region.X, region.Y).Bounds, "the test window is on the display");
                    using var expected = ScreenCapture.Capture(region);
                    True(expected.Sample(400, 250) == new Rgb(255, 255, 255), "the test window is visible");

                    (s_movedMouse, s_placed) = (true, null);
                    MoveTo(region.X + region.Width / 2, region.Y + region.Height / 2);
                    App.Controller.Run(GlobalAction.Capture);
                    nint overlay = await Until("the overlay", () => Overlay());
                    Equal(display.Bounds, BoundsOf(overlay), "the overlay covers the display");
                    await Until("the keyboard on the display with the pointer", () => Win32.GetForegroundWindow() == overlay);
                    await Task.Delay(300);
                    True(Win32.GetForegroundWindow() == overlay, "it stays there");
                    await PostDrag(overlay, region);
                    uint before = Win32.GetClipboardSequenceNumber();
                    await PostKey(overlay, 13);
                    using (var copied = await ClipboardImage(before)) Equal(0.0, Difference(expected, copied), $"copied from {display.Bounds}");

                    overlay = await Select(GlobalAction.Capture, region);
                    await PostKey(overlay, 'P');
                    await Until("the pin", () => App.Controller.Pins.Count == 1);
                    await Target.Set(covered: true);
                    await Task.Delay(300);
                    using (var pinned = ScreenCapture.Capture(region)) Equal(0.0, Difference(expected, pinned), $"pinned on {display.Bounds}");
                    App.Controller.Pins.CloseAll();
                    await Target.Set();
                    await Task.Delay(200);

                    using (var recorder = new OpenMSnip.Recording.ScreenRecorder(region, 15, cursor: false, systemAudio: false, microphone: false))
                    {
                        await Task.Delay(500);
                        using var clip = recorder.Stop() ?? throw new AssertException("nothing was recorded");
                        var pixels = new uint[region.Width * region.Height];
                        clip.Frames.Read(0, pixels);
                        int different = 0;
                        for (int y = 0; y < region.Height; y++) for (int x = 0; x < region.Width; x++) if (expected.Sample(x, y) is var c && Math.Abs((int)(pixels[y * region.Width + x] >> 8 & 255) - c.G) > 3) different++;
                        Equal(0, different, $"recorded from {display.Bounds}");
                    }

                    Translation.TranslateView.Show("", region);
                    nint window = await Until("the translation window", () => OwnWindow("Translate"));
                    await Task.Delay(300);
                    var frame = Win32.ExtendedFrame(window)!.Value;
                    True(frame.X >= work.X && frame.Y >= work.Y && frame.X + frame.Width <= work.X + work.Width && frame.Y + frame.Height <= work.Y + work.Height, $"the window at {frame} is on {work}");
                    PostMessageW(window, 0x10, 0, 0);
                    await Until("closing", () => OwnWindow("Translate") == 0);
                    Console.WriteLine($"     {display.Bounds.Width} x {display.Bounds.Height} at {display.Bounds.X}, {display.Bounds.Y}, {display.Scale * 100:0} %");
                }
            }
            finally { Win32.SetWindowPos(Target.Hwnd, 0, start.X, start.Y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | 0x4); await Task.Delay(200); }
        });
        await Live("live: two displays with different scales", () => TwoDisplays(async (left, right) =>
        {
            await Target.Set(wide: true);
            PixelRect[] regions = [new(left.Bounds.X + left.Bounds.Width - 350, Target.Bounds.Y + 30, 330, 380), new(right.Bounds.X + 31, Target.Bounds.Y + 31, 421, 380)];
            foreach (var (display, region) in new[] { left, right }.Zip(regions))
            {
                using var expected = ScreenCapture.Capture(region);
                True(expected.Sample(2, 2) is var first && Enumerable.Range(0, region.Width * region.Height / 7).Count(i => expected.Sample(i * 7 % region.Width, i * 7 / region.Width) != first) > 1000, "the picture shows something");
                uint clipboard = Win32.GetClipboardSequenceNumber();
                App.Controller.Run(GlobalAction.Capture);
                await Until("both overlays", () => OwnWindows("OpenMSnip Capture").Count == 2);
                await Task.Delay(250);
                var overlays = OwnWindows("OpenMSnip Capture").ToDictionary(BoundsOf);
                True(overlays.ContainsKey(left.Bounds) && overlays.ContainsKey(right.Bounds), "overlays: " + string.Join(" ", overlays.Keys));
                await PostDrag(overlays[display.Bounds], region);
                using (var toolbar = ScreenCapture.Capture(new PixelRect(region.X - 10, region.Y - 10, region.Width + 20, region.Height + 100))) Keep(toolbar, "display-" + display.Name);
                await PostKey(overlays[display.Bounds], 'C');
                using (var copied = await ClipboardImage(clipboard))
                {
                    Equal((region.Width, region.Height), (copied.Width, copied.Height), display.Name);
                    Equal(0.0, Difference(expected, copied), "pixels on the display " + display.Name);
                }
                await Until("the end", () => !CaptureSession.IsActive);
                await Select(display, region);
                await PostKey(OwnWindows("OpenMSnip Capture").First(w => BoundsOf(w) == display.Bounds), (ushort)'P');
                nint pin = await Until("the pin", () => OwnWindow("OpenMSnip Pin"));
                await Task.Delay(300);
                using (var pinned = ScreenCapture.Capture(region)) Equal(0.0, Difference(expected, pinned), "pin on the display " + display.Name);
                Equal(display.Scale, 1f * expected.Width / App.Controller.Pins.All[0].Content.LogicalSize.Width, "scale of the pin");
                App.Controller.Pins.CloseAll();
                await Until("the pin to close", () => OwnWindow("OpenMSnip Pin") == 0);
            }
        }));
        await Live("live: a selection stays on its display, and the other one gives up its own", () => TwoDisplays(async (left, right) =>
        {
            await Target.Set(wide: true);
            App.Controller.Run(GlobalAction.Capture);
            await Until("both overlays", () => OwnWindows("OpenMSnip Capture").Count == 2);
            await Task.Delay(250);
            var overlays = OwnWindows("OpenMSnip Capture").ToDictionary(BoundsOf);
            await PostDrag(overlays[left.Bounds], new PixelRect(left.Bounds.X + left.Bounds.Width - 200, Target.Bounds.Y + 50, 100, 100));
            // From the right display far into the left one.
            await PostDrag(overlays[right.Bounds], new PixelRect(right.Bounds.X + 150, Target.Bounds.Y + 60, -400, 90));
            uint clipboard = Win32.GetClipboardSequenceNumber();
            await PostKey(overlays[right.Bounds], 'C');
            using var copied = await ClipboardImage(clipboard);
            Equal((150, 90), (copied.Width, copied.Height));
        }));
        await Live("live: windows open on the display where they are needed", () => TwoDisplays(async (left, right) =>
        {
            await Target.Set(wide: true);
            foreach (var display in new[] { left, right })
            {
                var region = new PixelRect(display == left ? display.Bounds.X + display.Bounds.Width - 300 : display.Bounds.X + 40, Target.Bounds.Y + 40, 250, 120);
                bool Inside(PixelRect r) => r.X >= display.WorkArea.X && r.Y >= display.WorkArea.Y && r.X + r.Width <= display.WorkArea.X + display.WorkArea.Width && r.Y + r.Height <= display.WorkArea.Y + display.WorkArea.Height;
                async Task Check(string title, int logicalWidth)
                {
                    nint window = await Until(title, () => OwnWindow(title));
                    await Task.Delay(300);
                    var r = Win32.ExtendedFrame(window) is { } frame ? frame : BoundsOf(window);
                    True(Inside(r), $"{title} at {r} on {display.Name} {display.WorkArea}");
                    // The border of the window grows with the scale, but Windows draws it for the real one.
                    True(Math.Abs(r.Width - logicalWidth * display.Scale) <= 12 * display.Scale, $"{title}: width {r.Width} for {logicalWidth} at {display.Scale}");
                    Win32.SetWindowDisplayAffinity(window, Win32.WDA_NONE);
                }
                Translation.TranslateView.Show("", region);
                await Check("Translate", 460);
                using (var image = ScreenCapture.Capture(Win32.ExtendedFrame(OwnWindow("Translate"))!.Value)) Keep(image, "display-window-" + display.Name);
                PostMessageW(OwnWindow("Translate"), 0x10, 0, 0);
                _ = new LongShotSession(display, region, (_, _) => { }); await Check("OpenMSnip Scrolling Screenshot", (int)LongShotBar.Size.Width); LongShotSession.CancelCurrent();
                App.Config.Recording = App.Config.Recording with { Countdown = true };
                var recording = new OpenMSnip.Recording.RecordingSession(display, region, _ => { }); Equal(display.Bounds, BoundsOf(await Until("the region of the recording", () => OwnWindow("OpenMSnip Recording Region"))));
                recording.Start(); await Check("OpenMSnip Recording Controls", 440);
                Equal(region, BoundsOf(await Until("the overlay", () => OwnWindow("OpenMSnip Recording"))));
                OpenMSnip.Recording.RecordingSession.CancelCurrent();
                await Until("closing", () => OwnWindow("Translate") == 0);
            }
        }));
    }

    static async Task Select(Display display, PixelRect region)
    {
        App.Controller.Run(GlobalAction.Capture);
        await Until("the overlays", () => OwnWindows("OpenMSnip Capture").Count == 2);
        await Task.Delay(250);
        await PostDrag(OwnWindows("OpenMSnip Capture").First(w => BoundsOf(w) == display.Bounds), region);
    }

    static PixelRect BoundsOf(nint window) => Win32.GetWindowRect(window, out var r) != 0 ? r.ToPixelRect() : default;

    static List<nint> OwnWindows(string title)
    {
        var all = new List<nint>();
        nint found = 0;
        while ((found = FindWindowExW(0, found, null, title)) != 0)
            if (Win32.GetWindowThreadProcessId(found, out uint pid) != 0 && pid == Environment.ProcessId && Win32.IsWindowVisible(found) != 0) all.Add(found);
        return all;
    }

    [DllImport("user32.dll")] static extern nint SendMessageW(nint window, uint message, nint w, ref RECT rect);
}
