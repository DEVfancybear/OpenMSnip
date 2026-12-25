using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Pictures;
using OpenMSnip.Pins;
using OpenMSnip.Recording;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Every shortcut and mouse action, one by one, checked by its result.</summary>
public static partial class UiTests
{
    const KeyModifiers None = KeyModifiers.None, Ctrl = KeyModifiers.Control, Shift = KeyModifiers.Shift, Alt = KeyModifiers.Alt;
    static readonly Point s_from = new(200, 150), s_to = new(500, 350);
    static readonly PixelRect s_region = new(200, 150, 300, 200);

    /// <summary>A key as the keyboard sends it: the modifiers go down first and up last.</summary>
    static async Task Stroke(HeadlessWindow w, PhysicalKey key, KeyModifiers m = KeyModifiers.None)
    {
        (KeyModifiers Modifier, PhysicalKey Key)[] held = [.. new[] { (Ctrl, PhysicalKey.ControlLeft), (Alt, PhysicalKey.AltLeft), (Shift, PhysicalKey.ShiftLeft) }.Where(h => m.HasFlag(h.Item1))];
        var down = KeyModifiers.None;
        foreach (var (modifier, k) in held) { down |= modifier; Send(RawKeyEventType.Down, k, down); }
        if (key != PhysicalKey.Unknown && !w.IsClosed) w.TypeKey(key, m);
        foreach (var (modifier, k) in held.Reverse()) { down &= ~modifier; Send(RawKeyEventType.Up, k, down); }
        // At least two frames: the next key may be for something that this one has opened or closed.
        await Frames(50);
        void Send(RawKeyEventType type, PhysicalKey k, KeyModifiers now) { if (!w.IsClosed) w.SendKey(new RawKeyEvent(type, k, now, false, 0, TimeSpan.Zero)); }
    }

    static async Task Twice(HeadlessWindow w, Point at) { await Click(w, at); if (!w.IsClosed) await Click(w, at); }

    static async Task Turn(HeadlessWindow w, Point at, int clicks, KeyModifiers m = KeyModifiers.None)
    {
        for (int i = 0; i < Math.Abs(clicks); i++) { s_time += TimeSpan.FromMilliseconds(80); w.SendPointer(RawPointerEvent.CreateWheel(at, 0, clicks > 0 ? 100 : -100, WheelDeltaMode.Line, false, ScrollPhase.None, ScrollPhase.None, PointerButtons.None, m, s_time)); }
        await Frames();
    }

    static uint[] Picture(HeadlessWindow w) => System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(ImageActions.OpaqueBgra(w.Framebuffer!)).ToArray();
    static async Task<string?> Copied() { await Frames(80); return await s_platform.Clipboard.GetTextAsync(); }

    /// <summary>Opens a capture, drags the region, presses the keys and hands back what the capture delivered.</summary>
    static async Task<CaptureResult?> After(Func<HeadlessWindow, Task> act, bool select = true)
    {
        var (w, result) = await OpenCapture();
        if (select) await Drag(w, s_from, s_to);
        await act(w);
        CaptureSession.CancelCurrent();
        await Frames(20);
        return result();
    }

    static async Task KeyScenarios()
    {
        await TestAsync("ui keys: every way to finish a capture", async () =>
        {
            Equal(new KeyCombo(PhysicalKey.KeyT, Alt), App.Config.HotKey(GlobalAction.Pin)!.Value);
            (PhysicalKey Key, KeyModifiers Modifiers, CaptureAction Action, bool Alternate)[] keys =
            [
                (PhysicalKey.Enter, None, CaptureAction.Copy, false), (PhysicalKey.NumpadEnter, None, CaptureAction.Copy, false), (PhysicalKey.KeyC, None, CaptureAction.Copy, false), (PhysicalKey.KeyC, Ctrl, CaptureAction.Copy, false),
                (PhysicalKey.Enter, Alt, CaptureAction.CopyPath, false), (PhysicalKey.KeyC, Ctrl | Shift, CaptureAction.CopyPath, false),
                (PhysicalKey.KeyS, None, CaptureAction.QuickSave, false), (PhysicalKey.KeyS, Ctrl, CaptureAction.QuickSave, false), (PhysicalKey.KeyS, Shift, CaptureAction.SaveAs, false), (PhysicalKey.KeyS, Ctrl | Shift, CaptureAction.SaveAs, false),
                (PhysicalKey.KeyP, None, CaptureAction.Pin, false), (PhysicalKey.KeyT, Alt, CaptureAction.Pin, false),
                (PhysicalKey.KeyT, None, CaptureAction.Ocr, false), (PhysicalKey.KeyO, Ctrl, CaptureAction.Ocr, false), (PhysicalKey.KeyT, Shift, CaptureAction.Latex, false),
                (PhysicalKey.KeyY, None, CaptureAction.Translate, false),
                (PhysicalKey.KeyL, None, CaptureAction.LongShot, false), (PhysicalKey.KeyV, None, CaptureAction.Record, false),
            ];
            // The translation leaves the capture only for the window. In place it has tests of its own.
            App.Config.PictureTranslation = PictureTranslationView.SideBySide;
            foreach (var (key, modifiers, action, alternate) in keys)
            {
                var r = await After(w => Stroke(w, key, modifiers)) ?? throw new AssertException($"{modifiers}+{key} did not finish the capture");
                Equal((action, alternate, s_region), (r.Action, r.Alternate, r.Region), $"{modifiers}+{key}");
            }
            App.Config.PictureTranslation = PictureTranslationView.InPlace;
            var other = (await After(w => Stroke(w, PhysicalKey.KeyY, Alt)))!; Equal((CaptureAction.Translate, true, s_region), (other.Action, other.Alternate, other.Region), "Alt shows the other view");
            Equal(CaptureAction.Pin, (await After(w => Click(w, new Point(300, 250), PointerButtons.Middle)))!.Action);
            var twice = (await After(w => Twice(w, new Point(300, 250))))!; Equal((CaptureAction.Copy, s_region), (twice.Action, twice.Region), "double click");
            // The click that chooses a window counts for nothing, nor do two clicks with a pause.
            Equal(null, await After(w => Twice(w, new Point(900, 400)), select: false));
            Equal(null, await After(async w => { await Click(w, new Point(300, 250)); await Frames(700); await Click(w, new Point(300, 250)); }));
            foreach (var key in new[] { PhysicalKey.KeyQ, PhysicalKey.Escape })
            {
                var (w, result) = await OpenCapture();
                await Stroke(w, key);
                True(!CaptureSession.IsActive && result() is null, $"{key} leaves the capture");
            }
        });

        await TestAsync("ui keys: every tool by its letter and its digit", async () =>
        {
            (PhysicalKey Key, KeyModifiers Modifiers, ToolKind Tool)[] keys =
            [
                (PhysicalKey.KeyR, None, ToolKind.Rect), (PhysicalKey.KeyR, Shift, ToolKind.Ellipse), (PhysicalKey.KeyA, None, ToolKind.Arrow), (PhysicalKey.KeyA, Shift, ToolKind.Line), (PhysicalKey.KeyD, None, ToolKind.Pen),
                (PhysicalKey.KeyD, Shift, ToolKind.Highlighter), (PhysicalKey.KeyW, None, ToolKind.Text), (PhysicalKey.KeyN, None, ToolKind.Step), (PhysicalKey.KeyM, None, ToolKind.Mosaic), (PhysicalKey.KeyM, Shift, ToolKind.Blur),
                .. Enumerable.Range(0, 10).Select(i => (PhysicalKey.Digit0 + (ushort)i, None, (ToolKind)i)),
            ];
            foreach (var (key, modifiers, tool) in keys)
            {
                var r = await After(async w => { await Stroke(w, key, modifiers); await Mark(w, tool); await Stroke(w, PhysicalKey.Enter); });
                Equal(tool, (r ?? throw new AssertException($"{key} finished nothing")).Items.SingleOrDefault()?.Tool, $"{modifiers}+{key}"); Equal(s_region, r.Region);
            }
            // The same key puts the tool away, so the next drag moves the region.
            var moved = (await After(async w => { await Stroke(w, PhysicalKey.KeyR); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(300, 250), new Point(320, 260)); await Stroke(w, PhysicalKey.Enter); }))!;
            Equal((0, new PixelRect(220, 160, 300, 200)), (moved.Items.Count, moved.Region));
            // The eraser takes a mark away again.
            Equal(0, (await After(async w => { await Stroke(w, PhysicalKey.KeyD); await Mark(w, ToolKind.Pen); await Stroke(w, PhysicalKey.KeyE); await Drag(w, new Point(250, 200), new Point(350, 260)); await Stroke(w, PhysicalKey.Enter); }))!.Items.Count);

            static async Task Mark(HeadlessWindow w, ToolKind tool)
            {
                if (tool != ToolKind.Text) { await Drag(w, new Point(250, 200), new Point(350, 260)); return; }
                await Click(w, new Point(250, 200)); await Frames(100); w.TypeText("abc"); await Frames(); await Stroke(w, PhysicalKey.Enter);
            }
        });

        await TestAsync("ui keys: marks are undone, copied, moved, resized and removed", async () =>
        {
            async Task<IReadOnlyList<Annotation>> Marks(Func<HeadlessWindow, Task> act) => (await After(async w =>
            {
                await Stroke(w, PhysicalKey.KeyR);
                await Drag(w, new Point(250, 200), new Point(300, 240)); await Drag(w, new Point(350, 200), new Point(400, 240));
                await act(w);
                await Stroke(w, PhysicalKey.Enter);
            }))!.Items;
            async Task Keys(HeadlessWindow w, params (PhysicalKey, KeyModifiers)[] keys) { foreach (var (k, m) in keys) await Stroke(w, k, m); }
            // Its edge selects a rectangle.
            Task Pick(HeadlessWindow w) => Click(w, new Point(250, 220));

            Equal(2, (await Marks(_ => Task.CompletedTask)).Count);
            Equal(1, (await Marks(w => Keys(w, (PhysicalKey.KeyZ, Ctrl)))).Count);
            Equal(0, (await Marks(w => Keys(w, (PhysicalKey.KeyZ, Ctrl), (PhysicalKey.KeyZ, Ctrl)))).Count);
            Equal(2, (await Marks(w => Keys(w, (PhysicalKey.KeyZ, Ctrl), (PhysicalKey.KeyZ, Ctrl), (PhysicalKey.KeyY, Ctrl), (PhysicalKey.KeyZ, Ctrl | Shift)))).Count);
            Equal(0, (await Marks(w => Keys(w, (PhysicalKey.Delete, Ctrl | Shift)))).Count);
            var left = await Marks(async w => { await Pick(w); await Keys(w, (PhysicalKey.Delete, None)); });
            Equal((1, 350f), (left.Count, left[0].Box.X));
            left = await Marks(async w => { await Pick(w); await Keys(w, (PhysicalKey.Backspace, None), (PhysicalKey.KeyZ, Ctrl)); }); Equal(2, left.Count);
            Equal(3, (await Marks(async w => { await Pick(w); await Keys(w, (PhysicalKey.KeyD, Ctrl)); })).Count);
            var pasted = await Marks(async w => { await Pick(w); await Keys(w, (PhysicalKey.KeyC, Ctrl), (PhysicalKey.KeyV, Ctrl), (PhysicalKey.KeyV, Ctrl)); });
            Equal(4, pasted.Count); True(pasted[2].Box.TopLeft != pasted[3].Box.TopLeft && pasted[2].Box.Size == pasted[0].Box.Size, "copies lie beside each other");
            var nudged = await Marks(async w => { await Pick(w); await Keys(w, (PhysicalKey.ArrowRight, None), (PhysicalKey.ArrowRight, Shift), (PhysicalKey.ArrowDown, None), (PhysicalKey.ArrowUp, Shift), (PhysicalKey.ArrowLeft, None)); });
            Equal(new Point(260, 191), nudged[0].Box.TopLeft);
            var dragged = await Marks(w => Drag(w, new Point(250, 220), new Point(270, 250))); Equal(new Point(270, 230), dragged[0].Box.TopLeft);
            var resized = await Marks(async w => { await Pick(w); await Drag(w, new Point(300, 240), new Point(330, 280)); }); Equal(new Rect(250, 200, 80, 80), resized[0].Box);
            float normal = (await Marks(_ => Task.CompletedTask))[0].Style.LineWidth;
            foreach (var (key, m, by) in new[] { (PhysicalKey.BracketRight, None, 1), (PhysicalKey.BracketRight, Shift, 3), (PhysicalKey.Equal, None, 1), (PhysicalKey.BracketLeft, None, -1), (PhysicalKey.Minus, None, -1) })
            {
                App.Config.LineWidth = normal;
                Equal(normal + by, (await Marks(async w => { await Pick(w); await Stroke(w, key, m); }))[0].Style.LineWidth, $"{m}+{key}");
            }
            App.Config.LineWidth = normal;
            Equal(normal + 2, (await Marks(async w => { await Pick(w); await Turn(w, new Point(300, 300), 2); }))[0].Style.LineWidth, "wheel");
            App.Config.LineWidth = normal;
            // Ctrl+C copies a chosen mark; with none chosen it finishes the capture as always.
            Equal(2, (await After(async w => { await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(250, 200), new Point(300, 240)); await Pick(w); await Stroke(w, PhysicalKey.KeyC, Ctrl); True(CaptureSession.IsActive); await Stroke(w, PhysicalKey.KeyV, Ctrl); await Stroke(w, PhysicalKey.Enter); }))!.Items.Count);
        });

        await TestAsync("ui keys: text is typed, broken into lines, changed and given up", async () =>
        {
            async Task<IReadOnlyList<Annotation>> Text(Func<HeadlessWindow, Task> act) => (await After(async w =>
            {
                await Stroke(w, PhysicalKey.KeyW); await Click(w, new Point(250, 200));
                await act(w);
                if (!w.IsClosed) await Stroke(w, PhysicalKey.Enter);
            }))!.Items;
            // Letters that are also shortcuts belong to the text while it is typed.
            var typed = await Text(async w => { foreach (var k in new[] { PhysicalKey.KeyC, PhysicalKey.KeyS, PhysicalKey.KeyQ, PhysicalKey.Digit1 }) await Stroke(w, k); await Stroke(w, PhysicalKey.Enter, Shift); await Stroke(w, PhysicalKey.KeyA, Shift); True(CaptureSession.IsActive); await Stroke(w, PhysicalKey.Enter); });
            Equal("csq1\nA", typed.Single().Text.ReplaceLineEndings("\n"));
            Equal(0, (await Text(async w => { w.TypeText("gone"); await Frames(); await Stroke(w, PhysicalKey.Escape); True(CaptureSession.IsActive); })).Count);
            var changed = await Text(async w =>
            {
                w.TypeText("one"); await Frames(); await Stroke(w, PhysicalKey.Enter);
                var at = new Point(256, 208);
                await Twice(w, at);
                await Stroke(w, PhysicalKey.End); w.TypeText(" two"); await Frames(); await Stroke(w, PhysicalKey.Enter);
            });
            Equal("one two", changed.Single().Text);
        });

        await TestAsync("ui actions: the region is moved, grown, shrunk and resized", async () =>
        {
            async Task<PixelRect> Region(Func<HeadlessWindow, Task> act, bool select = true) => (await After(async w => { await act(w); await Stroke(w, PhysicalKey.Enter); }, select))!.Region;
            Equal(new PixelRect(201, 150, 300, 200), await Region(w => Stroke(w, PhysicalKey.ArrowRight))); Equal(new PixelRect(199, 150, 300, 200), await Region(w => Stroke(w, PhysicalKey.ArrowLeft)));
            Equal(new PixelRect(200, 149, 300, 200), await Region(w => Stroke(w, PhysicalKey.ArrowUp))); Equal(new PixelRect(200, 151, 300, 200), await Region(w => Stroke(w, PhysicalKey.ArrowDown)));
            Equal(new PixelRect(199, 150, 301, 200), await Region(w => Stroke(w, PhysicalKey.ArrowLeft, Ctrl))); Equal(new PixelRect(200, 150, 300, 201), await Region(w => Stroke(w, PhysicalKey.ArrowDown, Ctrl)));
            Equal(new PixelRect(201, 150, 299, 200), await Region(w => Stroke(w, PhysicalKey.ArrowRight, Shift))); Equal(new PixelRect(200, 150, 300, 199), await Region(w => Stroke(w, PhysicalKey.ArrowUp, Shift)));
            Equal(new PixelRect(0, 0, 1280, 720), await Region(w => Stroke(w, PhysicalKey.KeyA, Ctrl)));
            Equal(new PixelRect(230, 170, 300, 200), await Region(w => Drag(w, new Point(300, 250), new Point(330, 270)))); Equal(new PixelRect(200, 150, 340, 230), await Region(w => Drag(w, s_to, new Point(540, 380))));
            Equal(new PixelRect(180, 150, 320, 200), await Region(w => Drag(w, new Point(200, 250), new Point(180, 250))));
            // Around the region a new one can be drawn as long as nothing is drawn on it.
            Equal(new PixelRect(600, 400, 100, 90), await Region(w => Drag(w, new Point(600, 400), new Point(700, 490))));
            Equal(s_region, await Region(async w => { await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(250, 200), new Point(300, 240)); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(600, 400), new Point(700, 490)); }));
            // Shift draws a square, and Space moves the region while it is drawn.
            Equal(new PixelRect(600, 400, 100, 100), await Region(w => Drag(w, new Point(600, 400), new Point(700, 450), Shift), select: false));
            Equal(new PixelRect(650, 430, 100, 50), await Region(async w =>
            {
                Pointer(w, RawPointerEventType.Move, new Point(600, 400)); Pointer(w, RawPointerEventType.Down, new Point(600, 400), PointerButtons.Left, PointerButtons.Left);
                Pointer(w, RawPointerEventType.Move, new Point(700, 450), PointerButtons.None, PointerButtons.Left); await Frames();
                w.SendKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.Space, None, false, 0, TimeSpan.Zero, " "));
                Pointer(w, RawPointerEventType.Move, new Point(750, 480), PointerButtons.None, PointerButtons.Left); await Frames();
                w.SendKey(new RawKeyEvent(RawKeyEventType.Up, PhysicalKey.Space, None, false, 0, TimeSpan.Zero, " "));
                Pointer(w, RawPointerEventType.Up, new Point(750, 480), PointerButtons.Left); await Frames();
            }, select: false));
            // F takes the window under the region, E the last region, a click the window under the pointer.
            Equal(new PixelRect(100, 80, 700, 480), await Region(w => Stroke(w, PhysicalKey.KeyF)));
            await Region(_ => Task.CompletedTask); Equal(s_region, await Region(w => Stroke(w, PhysicalKey.KeyE), select: false));
            var snapped = (await After(w => Stroke(w, PhysicalKey.KeyF, Alt)))!; Equal((CaptureAction.Copy, new PixelRect(100, 80, 700, 480)), (snapped.Action, snapped.Region));
            // The wheel and the brackets go through the elements under the pointer; U turns them off.
            async Task Over(HeadlessWindow w) { Pointer(w, RawPointerEventType.Move, new Point(400, 90)); await Frames(); }
            Equal(new PixelRect(100, 80, 700, 36), await Region(Over, select: false));
            Equal(new PixelRect(100, 80, 700, 480), await Region(async w => { await Over(w); await Stroke(w, PhysicalKey.BracketRight); }, select: false));
            Equal(new PixelRect(100, 80, 700, 36), await Region(async w => { await Over(w); await Stroke(w, PhysicalKey.Equal); await Stroke(w, PhysicalKey.Minus); }, select: false));
            Equal(new PixelRect(0, 0, 1280, 720), await Region(async w => { await Over(w); await Turn(w, new Point(400, 90), 2); }, select: false));
            Equal(new PixelRect(0, 0, 1280, 720), await Region(async w => { await Over(w); await Stroke(w, PhysicalKey.KeyU); }, select: false));
            Equal(new PixelRect(100, 80, 700, 36), await Region(async w => { await Over(w); await Stroke(w, PhysicalKey.KeyU); await Stroke(w, PhysicalKey.KeyU); }, select: false));
        });

        await TestAsync("ui keys: a right click goes back one step at a time", async () =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, s_from, s_to); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(250, 200), new Point(300, 240));
            var right = new Point(400, 300);
            for (int i = 0; i < 3; i++) await Click(w, right, PointerButtons.Right);
            True(CaptureSession.IsActive, "the chosen mark, the tool and the region first");
            await Click(w, right, PointerButtons.Right); True(!CaptureSession.IsActive && result() is null);
        });

        await TestAsync("ui keys: colors, coordinates and the ruler", async () =>
        {
            App.Config.ColorFormat = ColorCopyFormat.Hex;
            var over = new Point(900, 400); // the dark window, #20242c
            async Task<string?> Copy(Func<HeadlessWindow, Task> act, bool select = false)
            {
                await s_platform.Clipboard.SetTextAsync("nothing");
                await After(async w => { Pointer(w, RawPointerEventType.Move, over); await Frames(); await act(w); Equal(select, CaptureSession.IsActive, "still open"); }, select);
                return await Copied();
            }
            Equal("#20242C", (await Copy(w => Stroke(w, PhysicalKey.KeyC)))?.ToUpperInvariant());
            Equal("#20242C", (await Copy(w => Stroke(w, PhysicalKey.KeyC, Alt), select: true))?.ToUpperInvariant());
            Equal("900, 400", await Copy(w => Stroke(w, PhysicalKey.KeyX))); Equal("900, 400", await Copy(w => Stroke(w, PhysicalKey.KeyX), select: true));
            Equal("700, 250", await Copy(async w => { await Stroke(w, PhysicalKey.KeyG); await Stroke(w, PhysicalKey.KeyX); }, select: true));
            // A tap of Shift and Tab change the color format. Shift as a part of something else does not.
            await After(async w =>
            {
                await Stroke(w, PhysicalKey.Unknown, Shift); Equal(ColorCopyFormat.Rgb, App.Config.ColorFormat, "Shift");
                await Stroke(w, PhysicalKey.Tab); Equal(ColorCopyFormat.Hsl, App.Config.ColorFormat, "Tab");
                await Stroke(w, PhysicalKey.KeyR, Shift);
                w.SendKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.ShiftLeft, Shift, false, 0, TimeSpan.Zero)); await Drag(w, new Point(250, 200), new Point(350, 240), Shift); w.SendKey(new RawKeyEvent(RawKeyEventType.Up, PhysicalKey.ShiftLeft, None, false, 0, TimeSpan.Zero));
                await Frames(); Equal(ColorCopyFormat.Hsl, App.Config.ColorFormat, "Shift+R and a drag with Shift");
                await Stroke(w, PhysicalKey.Digit0); await Click(w, new Point(250, 300)); await Stroke(w, PhysicalKey.KeyA, Shift); await Stroke(w, PhysicalKey.Unknown, Shift); await Stroke(w, PhysicalKey.Escape);
                Equal(ColorCopyFormat.Hsl, App.Config.ColorFormat, "while typing");
            });
            App.Config.ColorFormat = ColorCopyFormat.Hex;
            // The eyedropper takes the color of the next mark from the picture.
            int preset = App.Config.ColorIndex;
            var picked = (await After(async w => { await Stroke(w, PhysicalKey.KeyI); await Click(w, over); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(250, 200), new Point(300, 240)); await Stroke(w, PhysicalKey.Enter); }))!;
            Equal("#20242c", AnnotationInteractor.Hex(picked.Items.Single().Style.Color)); App.Config.ColorIndex = preset;
            // Ruler, magnifier and tips are seen, not returned.
            await After(async w =>
            {
                Pointer(w, RawPointerEventType.Move, over); await Frames(500);
                foreach (var key in new[] { PhysicalKey.KeyZ, PhysicalKey.KeyO, PhysicalKey.KeyH })
                {
                    var before = Picture(w);
                    await Stroke(w, key); var on = Picture(w); True(!before.AsSpan().SequenceEqual(on), $"{key} changes the picture");
                    await Stroke(w, key); True(before.AsSpan().SequenceEqual(Picture(w)), $"{key} again puts it back");
                }
                await Stroke(w, PhysicalKey.KeyZ); await Stroke(w, PhysicalKey.Escape); True(CaptureSession.IsActive, "Esc closes the ruler first");
            }, select: false);
        });

        await TestAsync("ui keys: letters are commands unless a text is typed", async () =>
        {
            await After(async w =>
            {
                w.SendActivated(true); True(LetterKeys.IsTyping == false, "a region"); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(250, 200), new Point(300, 240)); True(LetterKeys.IsTyping == false, "a drawing tool");
                await Stroke(w, PhysicalKey.KeyW); True(LetterKeys.IsTyping == false, "the text tool alone"); await Click(w, new Point(330, 300)); await Frames(100); True(LetterKeys.IsTyping == true, "a text");
                w.TypeText("abc"); await Stroke(w, PhysicalKey.Enter); await Frames(100); True(LetterKeys.IsTyping == false, "the text is done");
                await Stroke(w, PhysicalKey.Escape); await Push(w, "Rounded corners"); True(LetterKeys.IsTyping == false, "a button");
                await Click(w, Named(w, "Corner radius in percent").GetBoundingClientRect().Center); True(LetterKeys.IsTyping == true, "a field"); await Stroke(w, PhysicalKey.Escape); await Frames(100); True(LetterKeys.IsTyping == false, "the field is closed");
            });
            True(LetterKeys.IsTyping is null, "no capture");

            // The other windows whose letters are commands: a pin, the editor, the viewer, a recording and joined pictures.
            var pins = App.Controller.Pins;
            var pin = await Opened(() => pins.Pin(Desktop(300, 200), 1, new PixelRect(400, 300, 300, 200))); pin.SendActivated(true); await Click(pin, new Point(60, 60));
            Equal(false, LetterKeys.IsTyping, "a pin"); pin.SendActivated(false); Equal(null, LetterKeys.IsTyping, "another program is in front"); pin.SendActivated(true); Equal(false, LetterKeys.IsTyping, "the pin again"); pins.CloseAll(); await Frames(200); Equal(null, LetterKeys.IsTyping, "the pin is closed");
            var editor = await Opened(() => PictureEditor.Show(Desktop(600, 400), 1)); editor.SendActivated(true); await Frames(200); Equal(false, LetterKeys.IsTyping, "the editor");
            await Stroke(editor, PhysicalKey.KeyW); await Click(editor, new Point(450, 300)); await Frames(100); Equal(true, LetterKeys.IsTyping, "a text in the editor");
            await Stroke(editor, PhysicalKey.Escape); await Frames(100); Equal(false, LetterKeys.IsTyping, "the text is left"); editor.Close(); await Frames(200); Equal(null, LetterKeys.IsTyping, "the editor is closed");
            var viewer = await Opened(() => PictureViewer.Show([new PictureItem("a", () => Task.FromResult<Bitmap?>(Desktop(300, 200)))])); viewer.SendActivated(true); await Frames(200);
            Equal(false, LetterKeys.IsTyping, "the viewer"); viewer.Close(); await Frames(200); Equal(null, LetterKeys.IsTyping, "the viewer is closed");
            var clip = await Opened(() => ClipEditor.Show(ThreeColors())); clip.SendActivated(true); await Frames(200); Equal(false, LetterKeys.IsTyping, "a recording"); clip.Close(); await Frames(200);
            var joined = await Opened(() => OpenMSnip.Shelf.CollageView.Show([])); joined.SendActivated(true); await Frames(200); Equal(false, LetterKeys.IsTyping, "joined pictures"); joined.Close(); await Frames(200); Equal(null, LetterKeys.IsTyping, "all are closed");
        });

        await TestAsync("ui actions: corners, watermark and text background", async () =>
        {
            async Task<ExportOptions> Options(params (PhysicalKey, KeyModifiers)[] keys) => (await After(async w => { foreach (var (k, m) in keys) await Stroke(w, k, m); await Stroke(w, PhysicalKey.Enter); }))!.Options;
            Equal(WatermarkStyle.Corner, (await Options((PhysicalKey.KeyJ, None))).Watermark.Style); Equal(WatermarkStyle.None, (await Options((PhysicalKey.KeyJ, None), (PhysicalKey.KeyJ, Alt))).Watermark.Style);
            App.Config.CornerRadiusRatio = 0.5f;
            Equal(50f, (await Options()).CornerRadius); Equal(0f, (await Options((PhysicalKey.KeyB, Alt))).CornerRadius);
            App.Config.CornerRadiusRatio = 0;
            bool capsule = App.Config.TextCapsule;
            await Options((PhysicalKey.KeyK, None)); Equal(!capsule, App.Config.TextCapsule); await Options((PhysicalKey.KeyB, Ctrl)); Equal(capsule, App.Config.TextCapsule);
        });

        await TestAsync("ui actions: keys that were changed in the settings", async () =>
        {
            CanvasKeys.Bind(App.Config.CanvasKeyOverrides, CanvasAction.Pin, 's');
            try
            {
                Equal(CaptureAction.Pin, (await After(w => Stroke(w, PhysicalKey.KeyS)))!.Action); Equal(CaptureAction.QuickSave, (await After(w => Stroke(w, PhysicalKey.KeyP)))!.Action);
            }
            finally { App.Config.CanvasKeyOverrides.Clear(); }
        });

        await TestAsync("ui actions: every preset registers all global shortcuts, and taken ones are reported", async () =>
        {
            var keys = s_platform.GlobalHotKeys;
            App.Config.HotKeysEnabled = true;
            var preset = App.Config.HotKeyPreset;
            try
            {
                foreach (var p in Enum.GetValues<HotKeyPreset>())
                {
                    App.Config.HotKeyPreset = p;
                    App.Controller.RegisterHotKeys();
                    var expected = Enum.GetValues<GlobalAction>().Select(a => App.Config.HotKey(a)).OfType<KeyCombo>().Select(c => c.Gesture).ToHashSet();
                    Equal(11, expected.Count, p.ToString()); True(expected.SetEquals(keys.RegisteredGestures), p.ToString()); Equal(0, App.Controller.FailedHotKeys.Count);
                }
                App.Config.HotKeyPreset = HotKeyPreset.AltLetters;
                keys.ReservedGestures.Add(new GlobalHotKeyGesture(PhysicalKey.KeyA, Alt));
                App.Controller.RegisterHotKeys();
                Equal(GlobalAction.Capture, App.Controller.FailedHotKeys.Single()); Equal(10, keys.RegisteredGestures.Count);
            }
            finally { keys.ReservedGestures.Clear(); (App.Config.HotKeysEnabled, App.Config.HotKeyPreset) = (false, preset); App.Controller.RegisterHotKeys(); }
            Equal(0, keys.RegisteredGestures.Count, "switched off");
        });

        await TestAsync("ui actions: global shortcuts during a capture use the region and never lose it", async () =>
        {
            var keys = s_platform.GlobalHotKeys;
            App.Config.HotKeysEnabled = true;
            App.Controller.RegisterHotKeys();
            async Task Global(GlobalAction action) { True(keys.Trigger(App.Config.HotKey(action)!.Value.Gesture), action.ToString()); await Frames(); }
            App.Config.PictureTranslation = PictureTranslationView.SideBySide;
            try
            {
                foreach (var (action, expected) in new[] { (GlobalAction.Pin, CaptureAction.Pin), (GlobalAction.Ocr, CaptureAction.Ocr), (GlobalAction.Translate, CaptureAction.Translate), (GlobalAction.LongShot, CaptureAction.LongShot), (GlobalAction.Record, CaptureAction.Record) })
                {
                    var r = await After(_ => Global(action)) ?? throw new AssertException($"{action} did not use the region");
                    Equal((expected, s_region), (r.Action, r.Region));
                }
                var kept = (await After(async w =>
                {
                    await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(250, 200), new Point(300, 240));
                    foreach (var action in new[] { GlobalAction.Capture, GlobalAction.FullScreen, GlobalAction.DelayedCapture, GlobalAction.ToggleShelf, GlobalAction.TextTranslate, GlobalAction.TranslateReplace }) { await Global(action); True(CaptureSession.IsActive, action.ToString()); }
                    await Stroke(w, PhysicalKey.Enter);
                }))!;
                Equal((1, s_region), (kept.Items.Count, kept.Region));
                // Nothing is chosen yet: the whole display, the window under the pointer, or another purpose for this capture.
                var all = (await After(_ => Global(GlobalAction.FullScreen), select: false))!; Equal((CaptureAction.Copy, new PixelRect(0, 0, 1280, 720)), (all.Action, all.Region));
                var under = (await After(async w => { Pointer(w, RawPointerEventType.Move, new Point(900, 400)); await Frames(); await Global(GlobalAction.Pin); }, select: false))!; Equal((CaptureAction.Pin, new PixelRect(850, 160, 330, 260)), (under.Action, under.Region));
                var changed = (await After(async w => { await Global(GlobalAction.Ocr); await Drag(w, s_from, s_to); }, select: false))!; Equal((CaptureAction.Ocr, s_region), (changed.Action, changed.Region));
                await After(async _ => { await Global(GlobalAction.Capture); True(!CaptureSession.IsActive, "the same shortcut again closes it"); }, select: false);
                await After(async _ => { await Global(GlobalAction.Ocr); await Global(GlobalAction.Ocr); True(!CaptureSession.IsActive, "also for text recognition"); }, select: false);
            }
            finally { (App.Config.HotKeysEnabled, App.Config.PictureTranslation) = (false, PictureTranslationView.InPlace); App.Controller.RegisterHotKeys(); }
        });

        await TestAsync("ui actions: a pin and its editor", async () =>
        {
            var pins = App.Controller.Pins;
            async Task<HeadlessWindow> Pin(bool translated = false)
            {
                pins.CloseAll();
                var w = await Opened(() => pins.Pin(Desktop(300, 200), 1, new PixelRect(400, 300, 300, 200)));
                await Click(w, new Point(60, 60));
                return w;
            }
            PinWindow Current() => pins.All.Single();
            var w = await Pin();
            var original = Current().Content.Image;
            await Stroke(w, PhysicalKey.KeyR); Equal((200, 300), (Current().Content.Image.Width, Current().Content.Image.Height));
            w = await Pin(); await Stroke(w, PhysicalKey.KeyF); Equal(Current().Content.Image.Sample(0, 0), Desktop(300, 200).Sample(299, 0));
            w = await Pin();
            await Stroke(w, PhysicalKey.Equal); Near(1.1f, Current().Zoom, "+"); await Stroke(w, PhysicalKey.Minus); Near(1, Current().Zoom, "-"); await Turn(w, new Point(100, 100), 2); Near(1.21f, Current().Zoom, "wheel"); await Stroke(w, PhysicalKey.Digit0); Near(1, Current().Zoom, "0");
            await Turn(w, new Point(100, 100), -2, Ctrl); Near(0.84f, (float)Current().Opacity, "Ctrl+wheel");
            w = await Pin(); var at = Current().ImageBounds;
            foreach (var (k, m) in new[] { (PhysicalKey.ArrowRight, None), (PhysicalKey.ArrowRight, Shift), (PhysicalKey.ArrowDown, None), (PhysicalKey.ArrowUp, Shift), (PhysicalKey.ArrowLeft, None) }) await Stroke(w, k, m);
            Equal((at.X + 10, at.Y - 9), (Current().ImageBounds.X, Current().ImageBounds.Y));
            await Stroke(w, PhysicalKey.KeyC, Ctrl); await Frames(200); Equal(300, (await s_platform.Clipboard.GetImageAsync())!.Width);
            // Space draws, digits choose tools, Enter keeps, Esc goes back and gives up.
            await Stroke(w, PhysicalKey.Space); await Drag(w, new Point(60, 60), new Point(160, 120)); await Stroke(w, PhysicalKey.Enter);
            True(Different(original, Current().Content.Image), "Enter keeps the drawing");
            var drawn = Current().Content.Image;
            await Stroke(w, PhysicalKey.Space); await Stroke(w, PhysicalKey.Digit3); await Drag(w, new Point(60, 60), new Point(160, 120)); await Stroke(w, PhysicalKey.KeyZ, Ctrl); await Stroke(w, PhysicalKey.KeyY, Ctrl);
            await Stroke(w, PhysicalKey.Escape); await Stroke(w, PhysicalKey.Escape); True(ReferenceEquals(drawn, Current().Content.Image) && pins.Count == 1, "Esc gives the drawing up");
            await Stroke(w, PhysicalKey.Escape); Equal(0, pins.Count);
            pins.ReopenLast(); await Frames(150); Equal(1, pins.Count);
            w = await Pin(); await Frames(600); await Click(w, new Point(60, 60)); Equal(1, pins.Count); await Click(w, new Point(60, 60)); Equal(0, pins.Count, "double click closes");
            // Tab changes between a translated picture and the original.
            using Bitmap translated = Article(), source = Desktop(620, 300);
            w = await Opened(() => pins.Pin(translated, 1, original: source)); await Click(w, new Point(60, 60));
            await Stroke(w, PhysicalKey.Tab); True(ReferenceEquals(source, Current().Content.Image)); await Stroke(w, PhysicalKey.Tab); True(ReferenceEquals(translated, Current().Content.Image));
            pins.CloseAll();
            pins.PinText("some text"); await Frames(200); w = Newest; await Click(w, new Point(40, 30)); await Stroke(w, PhysicalKey.KeyC, Ctrl); Equal("some text", await Copied());
            pins.CloseAll();

            static bool Different(Bitmap a, Bitmap b) => !ImageActions.OpaqueBgra(a).AsSpan().SequenceEqual(ImageActions.OpaqueBgra(b));
        });

        await TestAsync("ui actions: the recording editor", () => WithSaveFolder(async folder =>
        {
            App.Config.RecordingFormat = RecordingFormat.Gif;
            App.Config.FilenameTemplate = "clip";
            var spool = new FrameSpool(160, 120);
            for (int i = 0; i < 40; i++) { var p = new uint[160 * 120]; Array.Fill(p, 0xFF2060C0); for (int y = 40; y < 80; y++) p.AsSpan(y * 160 + i * 3, 30).Fill(0xFFE02020); spool.Add(p, i * 50); }
            spool.Finish(2000);
            var w = await Opened(() => ClipEditor.Show(new Clip(spool, [])));
            async Task<bool> Playing() { var a = Picture(w); await Frames(300); return !a.AsSpan().SequenceEqual(Picture(w)); }
            True(await Playing(), "it plays by itself");
            await Stroke(w, PhysicalKey.Space); await Frames(100); True(!await Playing(), "Space stops"); await Stroke(w, PhysicalKey.Space); True(await Playing(), "Space plays");
            // The button that was clicked last must not press itself again.
            var play = Named(w, "Play").GetBoundingClientRect().Center;
            await Click(w, play); await Frames(100); True(!await Playing(), "the button stops"); await Stroke(w, PhysicalKey.Space); True(await Playing(), "Space after the button"); await Stroke(w, PhysicalKey.Space); await Frames(100);
            await Stroke(w, PhysicalKey.ArrowRight); await Stroke(w, PhysicalKey.ArrowLeft); await Frames(100);
            var still = Picture(w); await Stroke(w, PhysicalKey.ArrowRight); await Frames(100); True(!still.AsSpan().SequenceEqual(Picture(w)), "one frame on"); await Stroke(w, PhysicalKey.ArrowLeft); await Frames(100); True(still.AsSpan().SequenceEqual(Picture(w)), "and back");
            // Another extension than the chosen format would make a file that nothing opens.
            Directory.CreateDirectory(folder);
            var storage = s_platform.HeadlessStorageProvider;
            var wrong = Path.Combine(folder, "mine.mp4"); File.WriteAllText(wrong, "mine");
            storage.ClearRequests(); storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(wrong));
            await Stroke(w, PhysicalKey.KeyS, Ctrl | Shift);
            await WaitFor(() => File.Exists(wrong + ".gif") && Unlocked(wrong + ".gif"), "the clip under the chosen name", 20);
            Equal(("clip.gif", "gif"), (storage.SaveFileRequests.Single().SuggestedFileName, storage.SaveFileRequests.Single().DefaultExtension)); Equal("mine", File.ReadAllText(wrong));
        }));

        await TestAsync("ui actions: text in a picture is selected and copied", async () =>
        {
            var w = await Opened(() => OcrView.Show(Article()));
            await Recognized(w);
            Save(w, "keys-ocr");
            await Twice(w, new Point(90, 117)); await Click(w, new Point(90, 117)); await Stroke(w, PhysicalKey.KeyC, Ctrl);
            Equal("Release notes for March", await Copied(), "a triple click takes the line");
            await Stroke(w, PhysicalKey.KeyA, Ctrl); await Stroke(w, PhysicalKey.KeyC, Ctrl);
            var text = await Copied(); True(text?.Contains("Release notes for March") == true && text.Contains("Download now"), text ?? "nothing");
            CloseAll();
        });

        await TestAsync("ui save: the dialog gets the type, and what cannot be written is told", () => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            App.Config.FilenameTemplate = "shot";
            var storage = s_platform.HeadlessStorageProvider;
            using var picture = Article();
            foreach (var format in s_always)
            {
                App.Config.ExportFormat = format; storage.ClearRequests();
                var target = Path.Combine(folder, "chosen." + format.Extension()); File.WriteAllText(target, "old");
                storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(target));
                Equal(target, await ImageActions.SaveAsAsync(picture)); await CheckSaved(target, picture, format);
                var asked = storage.SaveFileRequests.Single();
                Equal(("shot." + format.Extension(), format.Extension(), "*." + format.Extension(), (await PictureCodecs.WritableAsync()).Count), (asked.SuggestedFileName, asked.DefaultExtension, asked.FileTypes[0].Patterns[0], asked.FileTypes.Count));
            }
            True(await ImageActions.SaveAsAsync(picture) is null, "cancelled");
            App.Config.ExportFormat = ExportFormat.Jpeg; storage.ClearRequests();
            using var tall = Pixels.Render(new PixelSize(8, 66000), 1, _ => { }, Color.White);
            var jpeg = Path.Combine(folder, "chosen.jpg"); storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(jpeg));
            True(await ImageActions.SaveAsAsync(tall) is null, "too long"); await CheckSaved(jpeg, picture, ExportFormat.Jpeg);
            Equal(("png", (await PictureCodecs.WritableAsync()).Count - 1), (storage.SaveFileRequests.Single().DefaultExtension, storage.SaveFileRequests.Single().FileTypes.Count));
            var closed = Path.Combine(folder, "chosen.png"); File.SetAttributes(closed, FileAttributes.ReadOnly);
            storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(closed)); True(await ImageActions.SaveAsAsync(picture) is null, "write-protected"); File.SetAttributes(closed, FileAttributes.Normal);
        }));
    }

    static void Near(float expected, float actual, string what) => True(MathF.Abs(expected - actual) < 0.011f, $"{what}: expected {expected}, got {actual}");
}
