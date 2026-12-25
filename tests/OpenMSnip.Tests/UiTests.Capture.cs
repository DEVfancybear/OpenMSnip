using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;
using static OpenMSnip.Tests.TextTests;

namespace OpenMSnip.Tests;

/// <summary>Tests of the capture screen.</summary>
public static partial class UiTests
{
    static async Task CaptureScenarios()
    {
        await TestAsync("ui capture: covered places stay covered for text recognition, formulas and translation", async () =>
        {
            foreach (var (button, action) in new[] { ("Recognize text", CaptureAction.Ocr), ("Formula to LaTeX", CaptureAction.Latex), ("Translate", CaptureAction.Translate) })
            {
                (App.Config.CornerRadiusRatio, App.Config.PictureTranslation) = (0.5f, PictureTranslationView.SideBySide);
                var r = await After(async w => { await Push(w, "Mosaic"); await Drag(w, new Point(205, 160), new Point(480, 340)); await Push(w, button); });
                (App.Config.CornerRadiusRatio, App.Config.PictureTranslation) = (0, PictureTranslationView.InPlace);
                Equal(action, r!.Action);
                var (sent, plain) = (r.RenderPlain(), r.Shot.Crop(r.Region));
                Equal(new PixelSize(300, 200), new PixelSize(sent.Width, sent.Height), "the picture has the size of the region, without decoration");
                Equal(plain.Sample(0, 0), sent.Sample(0, 0), "rounded corners are left out");
                static int Dark(Bitmap b) => Enumerable.Range(10, 260).Sum(x => Enumerable.Range(15, 160).Count(y => b.Sample(x, y).Luma < 90));
                True(Dark(plain) > 200, $"the test text is not where it was expected: {Dark(plain)}");
                Equal(0, Dark(sent), "dark letters are still readable");
            }
        });

        await TestAsync("ui capture: a new mark is chosen at once, so that color, size and keys act on it", async () =>
        {
            var (width, font, block) = (App.Config.LineWidth, App.Config.FontSize, App.Config.BlockSize);
            var r = (await After(async w =>
            {
                await Push(w, "Rectangle"); await Drag(w, new Point(230, 180), new Point(300, 220)); Save(w, "mark-chosen");
                await Push(w, "Width: 10"); await Push(w, "#34c759");
                await Stroke(w, PhysicalKey.ArrowRight);
                // A click on an empty place lets go of it, and the next size is for the next mark.
                await Click(w, new Point(450, 320)); await Push(w, "Width: 2"); await Drag(w, new Point(330, 180), new Point(400, 220));
                await Stroke(w, PhysicalKey.Enter);
            }))!;
            Equal((2, 10f, 2f), (r.Items.Count, r.Items[0].Style.LineWidth, r.Items[1].Style.LineWidth));
            Equal(AnnotationStyle.Presets[3], r.Items[0].Style.Color); Equal(new Rect(231, 180, 70, 40), r.Items[0].Box);
            // Pen strokes follow each other, so the pen chooses nothing.
            r = (await After(async w => { await Push(w, "Pen"); await Drag(w, new Point(230, 180), new Point(300, 220)); await Push(w, "Width: 10"); await Stroke(w, PhysicalKey.Enter); }))!;
            Equal(2f, r.Items.Single().Style.LineWidth);
            // A finished text is chosen as well.
            r = (await After(async w =>
            {
                await Push(w, "Text ("); await Click(w, new Point(230, 180)); await Frames(100); w.TypeText("abc"); await Frames(); await Stroke(w, PhysicalKey.Enter);
                await Push(w, "Font size: 40"); await Stroke(w, PhysicalKey.Delete); await Stroke(w, PhysicalKey.KeyZ, Ctrl); await Stroke(w, PhysicalKey.Enter);
            }))!;
            Equal(40f, r.Items.Single().Style.FontSize);
            // With another tool in the hand, a click chooses a mark that the tool would draw over.
            r = (await After(async w =>
            {
                await Push(w, "Mosaic"); await Drag(w, new Point(230, 180), new Point(300, 220)); await Push(w, "Pen"); await Click(w, new Point(260, 200)); await Stroke(w, PhysicalKey.Delete); await Stroke(w, PhysicalKey.Enter);
            }))!;
            Equal(0, r.Items.Count);
            (App.Config.LineWidth, App.Config.FontSize, App.Config.BlockSize, App.Config.ColorIndex) = (width, font, block, 0);
        });

        await TestAsync("ui capture: a Ctrl+C that another program sends after a drag does not end the capture", async () =>
        {
            var (real, clock, now) = (StrayCopy.FromProgram, StrayCopy.Clock, 1000L);
            async Task<CaptureAction?> Copied(Func<HeadlessWindow, Task> before) => (await After(async w => { await before(w); await Stroke(w, PhysicalKey.KeyC, Ctrl); }, select: false))?.Action;
            try
            {
                (StrayCopy.FromProgram, StrayCopy.Clock) = (() => true, () => now);
                Equal(null, await Copied(w => Drag(w, s_from, s_to)));
                Equal(null, await Copied(async w => { await Drag(w, s_from, s_to); now += 300; await Push(w, "Rectangle"); await Drag(w, new Point(230, 180), new Point(300, 220)); }), "after a mark was drawn");
                Equal(CaptureAction.Copy, await Copied(async w => { await Drag(w, s_from, s_to); now += 300; }), "later it is meant");
                Equal(CaptureAction.Copy, await Copied(async w => { await Drag(w, s_from, s_to); now += 300; await Click(w, new Point(300, 250)); }), "a click is no drag");
                // Somebody at another computer: the keys come from a program too, but one after the other.
                Equal(CaptureAction.Copy, (await After(async w =>
                {
                    await Drag(w, s_from, s_to);
                    w.SendKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.ControlLeft, Ctrl, false, 0, TimeSpan.Zero)); now += 80; w.TypeKey(PhysicalKey.KeyC, Ctrl); await Frames();
                }, select: false))?.Action);
                StrayCopy.FromProgram = () => false;
                Equal(CaptureAction.Copy, await Copied(w => Drag(w, s_from, s_to)), "a real key is never ignored");
            }
            finally { (StrayCopy.FromProgram, StrayCopy.Clock) = (real, clock); }
        });

        await TestAsync("ui capture: marks go along when the region moves, also for undo", async () =>
        {
            async Task<CaptureResult> Moved(Func<HeadlessWindow, Task> act) => (await After(async w =>
            {
                await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(230, 180), new Point(300, 220)); await Stroke(w, PhysicalKey.KeyR);
                await act(w); await Stroke(w, PhysicalKey.Enter);
            }))!;
            var r = await Moved(w => Drag(w, new Point(400, 300), new Point(430, 320)));
            Equal((new PixelRect(230, 170, 300, 200), new Rect(260, 200, 70, 40)), (r.Region, r.Items.Single().Box));
            r = await Moved(async w => { await Stroke(w, PhysicalKey.ArrowLeft); await Stroke(w, PhysicalKey.ArrowDown); });
            Equal((new PixelRect(199, 151, 300, 200), new Rect(229, 181, 70, 40)), (r.Region, r.Items.Single().Box));
            // The screen edge stops the region, and the marks with it.
            r = await Moved(w => Drag(w, new Point(400, 300), new Point(100, 300)));
            Equal((new PixelRect(0, 150, 300, 200), new Rect(30, 180, 70, 40)), (r.Region, r.Items.Single().Box));
            r = await Moved(async w => { await Drag(w, new Point(400, 300), new Point(430, 320)); await Stroke(w, PhysicalKey.KeyZ, Ctrl); await Stroke(w, PhysicalKey.KeyY, Ctrl); });
            Equal(new Rect(260, 200, 70, 40), r.Items.Single().Box);
            // Growing the region leaves them where they are.
            Equal(new Rect(230, 180, 70, 40), (await Moved(w => Stroke(w, PhysicalKey.ArrowLeft, Ctrl))).Items.Single().Box);
            // Space moves the region with a tool in the hand.
            r = await Moved(async w =>
            {
                await Stroke(w, PhysicalKey.KeyA);
                w.SendKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.Space, None, false, 0, TimeSpan.Zero, " ")); await Drag(w, new Point(400, 300), new Point(430, 320)); w.SendKey(new RawKeyEvent(RawKeyEventType.Up, PhysicalKey.Space, None, false, 0, TimeSpan.Zero, " "));
            });
            Equal((new PixelRect(230, 170, 300, 200), new Rect(260, 200, 70, 40)), (r.Region, r.Items.Single().Box));
        });

        await TestAsync("ui capture: text size and mosaic strength are kept for the next capture", async () =>
        {
            var (font, block) = (App.Config.FontSize, App.Config.BlockSize);
            await After(async w => { await Push(w, "Text ("); await Push(w, "Font size: 40"); await Push(w, "Mosaic"); await Push(w, "Strength: 22"); });
            await WaitFor(() => AppConfig.Load() is { FontSize: 40, BlockSize: 22 }, "the sizes in the settings file");
            var r = (await After(async w =>
            {
                await Push(w, "Mosaic"); await Drag(w, new Point(230, 180), new Point(300, 220));
                await Push(w, "Text ("); await Click(w, new Point(350, 200)); await Frames(100); w.TypeText("abc"); await Frames(); await Stroke(w, PhysicalKey.Enter); await Stroke(w, PhysicalKey.Enter);
            }))!;
            Equal((22f, 40f), (r.Items[0].Style.BlockSize, r.Items[1].Style.FontSize));
            (App.Config.FontSize, App.Config.BlockSize) = (font, block);
        });

        await TestAsync("ui capture: with a tool in the hand the region is still resized and copied", async () =>
        {
            var r = await After(async w => { await Push(w, "Rectangle"); Save(w, "tool-handles"); await Drag(w, s_to, new Point(540, 380)); await Stroke(w, PhysicalKey.Enter); });
            Equal((new PixelRect(200, 150, 340, 230), 0), (r!.Region, r.Items.Count));
            foreach (var tool in new[] { "Rectangle", "Pen", "Mosaic" })
                Equal((CaptureAction.Copy, 0), (await After(async w => { await Push(w, tool); await Twice(w, new Point(300, 250)); })) is { } twice ? (twice.Action, twice.Items.Count) : default, $"double click with {tool}");
            // The second click on a new step means that step.
            Equal(1, (await After(async w => { await Push(w, "Numbered step"); await Twice(w, new Point(300, 250)); await Stroke(w, PhysicalKey.Enter); }))!.Items.Count);
        });

        await TestAsync("ui capture: arrow keys change the size of the tool, Shift keeps a mark on its row", async () =>
        {
            App.Config.LineWidth = 3;
            var r = (await After(async w =>
            {
                await Stroke(w, PhysicalKey.KeyR); await Stroke(w, PhysicalKey.ArrowUp); await Stroke(w, PhysicalKey.ArrowRight, Shift); await Stroke(w, PhysicalKey.ArrowDown);
                await Drag(w, new Point(230, 180), new Point(300, 220)); await Drag(w, new Point(248, 205), new Point(278, 215), Shift); await Stroke(w, PhysicalKey.Enter);
            }))!;
            Equal((s_region, 6f, new Rect(260, 180, 70, 40)), (r.Region, r.Items.Single().Style.LineWidth, r.Items.Single().Box));
            // A slightly unsteady click does not shift a mark.
            r = (await After(async w => { await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(230, 180), new Point(300, 220)); await Drag(w, new Point(248, 205), new Point(249.5f, 206)); await Stroke(w, PhysicalKey.Enter); }))!;
            Equal(new Rect(230, 180, 70, 40), r.Items.Single().Box);
            App.Config.LineWidth = 3;
        });

        await TestAsync("ui capture: marks show what a press would take, and their size while it changes", async () =>
        {
            await After(async w =>
            {
                await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(230, 180), new Point(300, 220)); await Stroke(w, PhysicalKey.KeyA); await Drag(w, new Point(340, 200), new Point(440, 300)); await Click(w, new Point(470, 170)); await Stroke(w, PhysicalKey.KeyA);
                Pointer(w, RawPointerEventType.Move, new Point(320, 330)); await Frames(); var idle = Picture(w);
                Pointer(w, RawPointerEventType.Move, new Point(230, 200)); await Frames(); True(!idle.AsSpan().SequenceEqual(Picture(w)), "the frame of a mark under the pointer"); Save(w, "mark-hover");
                Pointer(w, RawPointerEventType.Move, new Point(390, 250)); await Frames(); Save(w, "mark-hover-line");
                await Click(w, new Point(230, 200)); Pointer(w, RawPointerEventType.Move, new Point(300, 220)); await Frames(); Save(w, "mark-handle");
                Pointer(w, RawPointerEventType.Down, new Point(300, 220), PointerButtons.Left, PointerButtons.Left); Pointer(w, RawPointerEventType.Move, new Point(320, 240), PointerButtons.None, PointerButtons.Left); Pointer(w, RawPointerEventType.Move, new Point(330, 260), PointerButtons.None, PointerButtons.Left); await Frames(); Save(w, "mark-resizing");
                Pointer(w, RawPointerEventType.Up, new Point(330, 260), PointerButtons.Left); await Frames();
            });
            var box = new Rect(0, 0, 60, 40);
            Equal("120 × 80", new Annotation.Shape(ToolKind.Rect, box).Readout(AnnotationHandle.Right, 2)); Equal("18 pt", new Annotation.Label("text", box).Readout(AnnotationHandle.TopLeft, 1));
            Equal("100 px · 90°", new Annotation.Line(ToolKind.Arrow, new Point(10, 110), new Point(10, 10)).Readout(AnnotationHandle.End, 1));
        });

        await TestAsync("ui capture: a text keeps its style and gets a background while it is typed", async () =>
        {
            var (capsule, font) = (App.Config.TextCapsule, App.Config.FontSize);
            App.Config.TextCapsule = false;
            var r = (await After(async w =>
            {
                await Push(w, "Text ("); await Click(w, new Point(230, 180)); await Frames(100); Save(w, "text-empty");
                w.TypeText("abc"); await Frames(); await Stroke(w, PhysicalKey.KeyB, Ctrl); w.TypeText("d"); await Frames(); Save(w, "text-label"); await Stroke(w, PhysicalKey.Enter);
                // Changed again with no tool in the hand: the row of styles is there, the text stays open.
                await Push(w, "Text ("); await Twice(w, new Point(262, 192)); await Frames(100); Save(w, "text-again");
                await Push(w, "Font size: 40"); await Push(w, "#34c759"); w.TypeText("e"); await Frames(); await Stroke(w, PhysicalKey.Enter); await Stroke(w, PhysicalKey.Enter);
            }))!;
            var mark = r.Items.Single();
            True(mark.Text.Length == 5, mark.Text); Equal((true, 40f, AnnotationStyle.Presets[3]), (mark.Style.TextCapsule, mark.Style.FontSize, mark.Style.Color));
            // A click beside the box finishes the text and starts no other one.
            r = (await After(async w => { await Push(w, "Text ("); await Click(w, new Point(230, 180)); await Frames(100); w.TypeText("abc"); await Frames(); await Click(w, new Point(450, 320)); await Stroke(w, PhysicalKey.Enter); }))!;
            Equal((CaptureAction.Copy, 1), (r.Action, r.Items.Count));
            (App.Config.TextCapsule, App.Config.FontSize, App.Config.ColorIndex) = (capsule, font, 0);
        });

        await TestAsync("ui capture: Alt and a click take a color from the picture", async () =>
        {
            var r = (await After(async w =>
            {
                await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(230, 180), new Point(300, 220));
                var at = new Point(1000, 300); // the dark window, #20242c
                Pointer(w, RawPointerEventType.Move, at, m: Alt); Pointer(w, RawPointerEventType.Down, at, PointerButtons.Left, PointerButtons.Left, Alt); Pointer(w, RawPointerEventType.Up, at, PointerButtons.Left, m: Alt); await Frames();
                await Drag(w, new Point(330, 180), new Point(400, 220)); await Stroke(w, PhysicalKey.Enter);
            }))!;
            Equal("#20242c #20242c", string.Join(" ", r.Items.Select(i => AnnotationInteractor.Hex(i.Style.Color))));
        });

        await TestAsync("ui capture: codes in the region are framed and open or copy what they contain", async () =>
        {
            const string wifi = "WIFI:T:WPA;S:Cafe\\;Nord;P:pass\\:word;;", link = "https://example.com/menu";
            Task<CaptureResult?> WithCodes(Func<HeadlessWindow, Task> act) => OnPicture(dc =>
            {
                Code(dc, link, 320, 220); Code(dc, wifi, 560, 220);
            }, async w => { await Drag(w, new Point(300, 200), new Point(820, 460)); await WaitFor(() => Has(w, "Hide this label"), "the labels of the codes"); await act(w); });
            await WithCodes(async w =>
            {
                Pointer(w, RawPointerEventType.Move, Named(w, "Open link · ").GetBoundingClientRect().Center); await Frames(); Save(w, "codes");
                await Push(w, "Copy the link"); Equal(link, await Copied()); True(CaptureSession.IsActive, "copying leaves the capture open");
                await Push(w, "Copy password"); Equal("pass:word", await Copied());
                await Push(w, "Hide this label"); Equal(1, Tree(w).Count(e => e.AriaLabel == "Hide this label"), "one label is left");
                await Drag(w, new Point(800, 440), new Point(800, 470)); True(!Has(w, "Hide this label"), "the labels go while the region moves");
            });
            Launched.ClearCalls();
            True(await WithCodes(w => Push(w, "Open link · ")) is null); Equal(link, Launched.LaunchUriCalls.Single().AbsoluteUri);
        });

        Test("ui capture: what the text of a code stands for", () =>
        {
            Equal(new BarcodePayload.Wifi("WIFI:S:Home;T:nopass;;", "Home", null, null), BarcodePayload.Parse("WIFI:S:Home;T:nopass;;"));
            Equal(("a;b", "x\\y", "WPA"), BarcodePayload.Parse("wifi:T:wpa;P:x\\\\y;S:a\\;b;") is BarcodePayload.Wifi w ? (w.Name, w.Password, w.Security) : default);
            Equal("me@x.org", BarcodePayload.Parse("mailto:me@x.org?subject=Hi").Value); Equal("+84 12", BarcodePayload.Parse("tel:+84 12").Value);
            Equal("example.com", BarcodePayload.Parse("https://example.com/").Title); Equal("example.com/a-very-long-path-of-a…", BarcodePayload.Parse("https://example.com/a-very-long-path-of-a-page").Title);
            // Anything that could start a program stays text.
            foreach (var text in new[] { "file:///c:/x.exe", "javascript:alert(1)", "WIFI:T:WPA;;", "mailto:nobody", "http://", "hello" }) True(BarcodePayload.Parse(text) is BarcodePayload.Plain, text);
        });

        Test("ui capture: labels of codes stay on the screen and apart", () =>
        {
            var screen = new Rect(0, 0, 800, 600);
            Rect[] bars = [new Rect(100, 260, 400, 77)];
            foreach (var codes in new Rect[][] { [new(10, 5, 80, 80)], [new(200, 340, 60, 60), new(270, 340, 60, 60), new(340, 340, 60, 60)], [new(760, 540, 40, 60), new(0, 0, 800, 600)] })
            {
                var labels = CodeLabels.Place([.. codes.Select(c => (c, 140f))], screen, bars);
                for (int i = 0; i < labels.Count; i++)
                {
                    True(labels[i].X >= 0 && labels[i].Right <= 800 && labels[i].Y >= 0 && labels[i].Bottom <= 600, $"{labels[i]}"); True(labels[i].Intersect(bars[0]).IsEmpty, $"{labels[i]} lies under the bars");
                    for (int j = 0; j < i; j++) True(labels[i].Intersect(labels[j]).IsEmpty, $"{labels[i]} covers {labels[j]}");
                }
            }
            var one = new Rect(10, 10, 100, 100);
            Equal(2, CodeLabels.Distinct([new("a", one), new("a", one.Offset(5, 5)), new("a", one.Offset(200, 0))]).Count);
        });

        await TestAsync("ui capture: the label of the region tells its kind, level and corners", async () =>
        {
            await After(async w =>
            {
                Pointer(w, RawPointerEventType.Move, new Point(300, 95)); await Frames(); Save(w, "label-area"); var first = Picture(w);
                await Turn(w, new Point(300, 95), 1); Save(w, "label-window"); True(!first.AsSpan().SequenceEqual(Picture(w)));
            }, select: false);
            await After(async w => { await Push(w, "Rounded corners"); await Press(w, PhysicalKey.Escape); Save(w, "label-region"); });
        });

        await TestAsync("ui capture: a single window is taken with round corners and a shadow, also when it is covered", async () =>
        {
            var source = CaptureSession.WindowSource;
            try
            {
                var asked = new List<nint>();
                CaptureSession.WindowSource = w => { asked.Add(w.Handle); return (Pixels.Render(new PixelSize(w.Bounds.Width, w.Bounds.Height), 1, dc => dc.FillRect(new Rect(0, 0, 9999, 9999), Color.Parse("#c02020"))), 8); };
                var over = new Point(1000, 300);
                async Task<CaptureResult?> Alone(Func<HeadlessWindow, Task> act, bool select = false) => await After(async w => { Pointer(w, RawPointerEventType.Move, over); await Frames(); await act(w); await Frames(400); }, select);
                var r = (await Alone(w => Stroke(w, PhysicalKey.Enter, Shift)))!;
                var picture = r.Render(); Export(picture, "window-alone");
                Equal((CaptureAction.Copy, 330 + 68, 260 + 68), (r.Action, picture.Width, picture.Height));
                Equal(new PixelRect(850, 160, 330, 260), r.Region); Equal(new PixelRect(850 - 34, 160 - 24, 398, 328), r.Place);
                True(picture.GetRow(0)[3] == 0, "transparent around the shadow"); True(picture.GetRow(24)[34 * 4 + 3] < 200, "a round corner"); True(picture.GetRow(300)[200 * 4 + 3] is > 20 and < 200, "a shadow below"); Equal(255, picture.GetRow(150)[200 * 4 + 3]);
                Equal(CaptureAction.Pin, (await Alone(w => Stroke(w, PhysicalKey.Enter, Shift | Alt)))!.Action);
                Equal(330 + 68, (await Alone(w => Stroke(w, PhysicalKey.KeyF, Alt)))!.Window!.Width);
                r = (await After(async w => { Pointer(w, RawPointerEventType.Move, over, m: Alt); Pointer(w, RawPointerEventType.Down, over, PointerButtons.Left, PointerButtons.Left, Alt); Pointer(w, RawPointerEventType.Up, over, PointerButtons.Left, m: Alt); await Frames(400); }, select: false))!;
                Equal(330 + 68, r.Window!.Width); True(asked.All(h => h == 1));
                // The button beside the region fits it and offers the window alone. Marks are kept.
                r = (await After(async w =>
                {
                    await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(230, 180), new Point(300, 220)); await Push(w, "Fit to the window below"); Save(w, "window-panel");
                    await Push(w, "Copy it alone"); await Frames(400);
                }))!;
                Equal((700 + 68, new PixelRect(100, 80, 700, 480)), (r.Window!.Width, r.Region)); Equal(255, (int)r.Window.Sample(34 + 130, 24 + 100).R);
                // With a gradient the window lies on it, without a transparent border.
                r = (await Alone(async w => { await Push(w, "Gradient background"); await Push(w, "Fit to the window below"); await Push(w, "Save it"); }, select: true))!;
                Equal(CaptureAction.QuickSave, r.Action); Equal(255, r.Window!.GetRow(0)[3]); True(r.Place is null);
                // A window that refuses is cut from the screen while nothing covers it; no window at all is a message.
                CaptureSession.WindowSource = _ => null;
                Equal(330 + 68, (await Alone(w => Stroke(w, PhysicalKey.Enter, Shift)))!.Window!.Width);
                True(await After(async w => { Pointer(w, RawPointerEventType.Move, new Point(1100, 600)); await Stroke(w, PhysicalKey.Enter, Shift); True(CaptureSession.IsActive); }, select: false) is null);
            }
            finally { CaptureSession.WindowSource = source; }
        });

        await TestAsync("ui capture: panels beside the region follow keys, wheel and Alt", async () =>
        {
            var (corner, mark) = (App.Config.CornerRadiusRatio, App.Config.Watermark);
            App.Config.Watermark = new();
            async Task Wheel(HeadlessWindow w, string name, int clicks, KeyModifiers m = KeyModifiers.None) { var at = Named(w, name).GetBoundingClientRect().Center; await Turn(w, at, clicks, m); }
            async Task AltClick(HeadlessWindow w, string name) { var p = Named(w, name).GetBoundingClientRect().Center; Pointer(w, RawPointerEventType.Move, p, m: Alt); Pointer(w, RawPointerEventType.Down, p, PointerButtons.Left, PointerButtons.Left, Alt); Pointer(w, RawPointerEventType.Up, p, PointerButtons.Left, m: Alt); await Frames(); }
            await After(async w =>
            {
                await Push(w, "Rounded corners"); await Click(w, Named(w, "Corner radius in percent").GetBoundingClientRect().Center);
                await Stroke(w, PhysicalKey.KeyA, Ctrl); w.TypeText("37"); await Frames(); T.Near(0.37, App.Config.CornerRadiusRatio); Save(w, "corners-typed");
                await Stroke(w, PhysicalKey.ArrowUp); T.Near(0.38, App.Config.CornerRadiusRatio); await Stroke(w, PhysicalKey.ArrowDown); await Stroke(w, PhysicalKey.ArrowDown); T.Near(0.36, App.Config.CornerRadiusRatio);
                await Stroke(w, PhysicalKey.Escape); True(CaptureSession.IsActive && !Has(w, "Corner radius in percent"), "Esc closes the panel only");
                await Wheel(w, "Rounded corners", 1); T.Near(0.41, App.Config.CornerRadiusRatio); await AltClick(w, "Rounded corners"); Equal(0f, App.Config.CornerRadiusRatio);
                await Wheel(w, "Watermark", 1); True(App.Config.Watermark.SizeScale > 1.05f, "size"); await Wheel(w, "Watermark", -1, Alt); T.Near(0.73, App.Config.Watermark.Opacity);
                await Push(w, "Watermark"); await Push(w, "Tiled"); await Click(w, Named(w, "Watermark text").GetBoundingClientRect().Center); w.TypeText("Mine"); await Frames(); Save(w, "watermark-tiled"); await Stroke(w, PhysicalKey.Enter); True(CaptureSession.IsActive, "Enter only leaves the field");
            });
            // The style used last comes back, Alt+click turns it off.
            Equal(WatermarkStyle.Tiled, (await After(async w => { await Push(w, "Watermark"); await Push(w, "Copy to clipboard"); }))!.Options.Watermark.Style);
            Equal(WatermarkStyle.None, (await After(async w => { await Push(w, "Watermark"); await AltClick(w, "Watermark"); await Push(w, "Copy to clipboard"); }))!.Options.Watermark.Style);
            (App.Config.CornerRadiusRatio, App.Config.Watermark) = (corner, mark);
        });

        Test("ui capture: the watermark fits every size and keeps clear of round corners", () =>
        {
            Equal(1f, WatermarkSize.ToScale(40)); foreach (int level in new[] { 1, 17, 40, 73, 100 }) Equal(level, WatermarkSize.ToLevel(WatermarkSize.ToScale(level)));
            foreach (var (w, h, radius, scale) in new[] { (60, 40, 0f, 1f), (300, 200, 100f, 1f), (300, 200, 100f, 5.8f), (1600, 900, 0f, 1f), (1600, 90, 45f, 3f) })
                foreach (var style in new[] { WatermarkStyle.Corner, WatermarkStyle.Tiled })
                {
                    var plain = Pixels.Render(new PixelSize(w, h), 1, dc => dc.FillRect(new Rect(0, 0, w, h), Color.White));
                    var options = new ExportOptions { CornerRadius = radius, Watermark = new WatermarkConfig { Style = style, Text = "Nguyễn Văn", SizeScale = scale } };
                    var picture = AnnotationRenderer.Export(plain, 1, new Rect(0, 0, w, h), [], options); Export(picture, $"watermark-{style}-{w}x{h}-{radius:0}-{scale:0}".ToLowerInvariant());
                    int changed = 0; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (picture.GetRow(y)[x * 4 + 3] == 255 && picture.GetRow(y)[x * 4] < 250) changed++;
                    True(changed > 40, $"{style} on {w} × {h} shows {changed} pixels");
                    if (style == WatermarkStyle.Corner && radius > 0)
                        for (int y = 0; y < h; y++)
                        {
                            var row = MemoryMarshal.Cast<byte, uint>(picture.GetRow(y))[..w];
                            int first = row.IndexOfAnyInRange(0xFF000000u, 0xFFFFFFFFu), last = row.LastIndexOfAnyInRange(0xFF000000u, 0xFFFFFFFFu);
                            if (first >= 0) True((row[first] & 255) > 250 && (row[last] & 255) > 250, $"the rim cuts the label in row {y} of {w} × {h}");
                        }
                }
        });

        await TestAsync("ui capture: the save menu has the usual folders and closes with a click beside it", async () =>
        {
            await After(async w =>
            {
                await Push(w, "Save in another folder"); foreach (var name in new[] { "Desktop", "Pictures", "Documents" }) True(Has(w, name), name); Save(w, "save-menu");
                await Click(w, new Point(1100, 100)); True(!Has(w, "Desktop") && CaptureSession.IsActive); True(Has(w, "Save in another folder"), "the region is still there");
            });
            var r = (await After(async w => { await Push(w, "Save in another folder"); await Push(w, "Pictures"); }))!;
            Equal((CaptureAction.QuickSave, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)), (r.Action, r.Folder));
        });

        Test("ui capture: private data, misread, repeated and uncertain finds", () =>
        {
            string Kinds(string s) => string.Join(',', SensitiveText.Find(s).Select(f => f.Kind + "=" + s[f.Range]));
            foreach (var mail in new[] { "nam.tran0gmail.com", "nam.tranQ outlook.com", "nam.tran©yahoo.com.vn", "nam＠example.org" }) Equal("Email=" + mail, Kinds("to " + mail + " today"));
            Equal("", Kinds("version 100 of the plan")); Equal("ApiKey=abcdef0123456789xyz", Kinds("Authorization: Bearer abcdef0123456789xyz")); Equal("ApiKey=" + "ghu_" + "0123456789abcdef", Kinds("ghu_" + "0123456789abcdef"));
            Equal("BankCard=4111 1111 1111 1112", Kinds("order 4111 1111 1111 1112"));
            Equal(2, SensitiveText.Boxes(new OcrPage([Line("mail nam2024@example.com", 0, 0), Line("user nam2024 logged in", 0, 30), Line("name2024x is another", 0, 60)], 300, 90)).Count);
            Equal(1, SensitiveText.Boxes(new OcrPage([Line("mail an@example.com", 0, 0), Line("an apple", 0, 30)], 300, 60)).Count, "a short name is an ordinary word");
        });

        await TestAsync("ui capture: tips fit the situation and leave the way free", async () =>
        {
            await After(async w =>
            {
                True(Tree(w).Any(e => e.TextContent == "Detect windows: on / off")); Save(w, "tips-before");
                var card = Tips(w)!.Value; var at = card.Center; Pointer(w, RawPointerEventType.Move, at); await Frames(); True(Tips(w) is { } moved && !moved.Contains(at), "the card makes room for the pointer");
                await Drag(w, s_from, s_to); True(Tree(w).Any(e => e.TextContent == "Drawing tools")); Save(w, "tips-after");
                True(Tips(w)!.Value.Intersect(new Rect(200, 150, 300, 200)).IsEmpty);
                await Stroke(w, PhysicalKey.Slash); True(Tips(w) is null && !App.Config.ShowShortcutTips); await Stroke(w, PhysicalKey.KeyH); True(Tips(w) is not null && App.Config.ShowShortcutTips);
            }, select: false);
            var (record, _) = await OpenCapture(CaptureAction.Record); True(Tree(record).Any(e => e.TextContent == "Last region / window below")); Save(record, "tips-record"); CaptureSession.CancelCurrent();
        });

        await TestAsync("ui capture: the magnifier comes with Alt and tells its keys", async () =>
        {
            await After(async w =>
            {
                Pointer(w, RawPointerEventType.Move, new Point(900, 300)); await Frames(); var without = Picture(w);
                w.SendKey(new RawKeyEvent(RawKeyEventType.Down, PhysicalKey.AltLeft, Alt, false, 0, TimeSpan.Zero)); await Frames(); Save(w, "magnifier-alt"); True(!without.AsSpan().SequenceEqual(Picture(w)), "held");
                w.SendKey(new RawKeyEvent(RawKeyEventType.Up, PhysicalKey.AltLeft, KeyModifiers.None, false, 0, TimeSpan.Zero)); await Frames(); True(without.AsSpan().SequenceEqual(Picture(w)), "released");
                await Stroke(w, PhysicalKey.Backquote); True(!without.AsSpan().SequenceEqual(Picture(w)), "the other key"); await Stroke(w, PhysicalKey.Backquote);
                await Stroke(w, PhysicalKey.KeyI); Save(w, "magnifier-pick");
            });
            // Relative coordinates also count from the element under the pointer.
            await s_platform.Clipboard.SetTextAsync("");
            await After(async w => { Pointer(w, RawPointerEventType.Move, new Point(900, 300)); await Frames(); Save(w, "magnifier-before"); await Stroke(w, PhysicalKey.KeyX, Shift); await Stroke(w, PhysicalKey.KeyX); }, select: false);
            Equal("50, 140", await Copied());
        });

        await TestAsync("ui capture: the ruler shows both sides and takes the measured box", async () =>
        {
            var r = await OnPicture(dc => { dc.FillRect(new Rect(300, 600, 420, 90), Color.Parse("#ffffff")); dc.FillRect(new Rect(340, 620, 200, 40), Color.Parse("#d02060")); }, async w =>
            {
                Pointer(w, RawPointerEventType.Move, new Point(400, 640)); await Stroke(w, PhysicalKey.KeyZ); Save(w, "ruler"); await Click(w, new Point(400, 640)); await Stroke(w, PhysicalKey.Enter);
            });
            Equal(new PixelRect(340, 620, 200, 40), r!.Region);
        });

        await TestAsync("ui capture: one-purpose modes keep the last region, small regions are refused", async () =>
        {
            await After(w => Stroke(w, PhysicalKey.Enter));
            async Task<CaptureResult?> In(CaptureAction mode, Func<HeadlessWindow, Task> act) { var (w, result) = await OpenCapture(mode); await act(w); CaptureSession.CancelCurrent(); await Frames(20); return result(); }
            Equal((CaptureAction.Ocr, s_region), (await In(CaptureAction.Ocr, w => Stroke(w, PhysicalKey.KeyE))) is { } last ? (last.Action, last.Region) : default);
            Equal(new PixelRect(850, 160, 330, 260), (await In(CaptureAction.Record, async w => { Pointer(w, RawPointerEventType.Move, new Point(900, 300)); await Stroke(w, PhysicalKey.KeyF); }))!.Region);
            True(await In(CaptureAction.LongShot, async w => { await Drag(w, new Point(200, 150), new Point(300, 200)); True(CaptureSession.IsActive); }) is null, "50 points are too low to scroll");
            True(await After(async w => { await Stroke(w, PhysicalKey.Escape); await Drag(w, new Point(200, 150), new Point(240, 300)); await Push(w, "Record GIF or MP4"); True(CaptureSession.IsActive); }) is null);
        });

        await TestAsync("ui capture: a level chosen with the wheel is dropped when the pointer moves on", async () =>
        {
            Equal(new PixelRect(100, 80, 700, 480), (await After(async w => { Pointer(w, RawPointerEventType.Move, new Point(300, 95)); await Turn(w, new Point(300, 95), 1); await Click(w, new Point(305, 98)); await Stroke(w, PhysicalKey.Enter); }, select: false))!.Region);
            Equal(new PixelRect(100, 80, 700, 36), (await After(async w => { Pointer(w, RawPointerEventType.Move, new Point(300, 95)); await Turn(w, new Point(300, 95), 1); await Click(w, new Point(340, 98)); await Stroke(w, PhysicalKey.Enter); }, select: false))!.Region);
        });

        Test("ui capture: the frame glides to its goal without overshoot", () =>
        {
            var glide = new SnapGlide();
            glide.To(new Rect(0, 0, 100, 100), jump: false); True(glide.Resting && glide.Shown == new Rect(0, 0, 100, 100), "the first frame jumps");
            glide.To(new Rect(400, 0, 100, 100), jump: false); float last = 0; int steps = 0;
            for (; !glide.Resting && steps < 60; steps++) { glide.Step(SnapGlide.Hover, 0.016f); True(glide.Shown.X >= last - 0.01f && glide.Shown.X <= 400.01f, $"{glide.Shown.X}"); last = glide.Shown.X; }
            True(steps is > 3 and < 25, $"{steps} steps"); Equal(new Rect(400, 0, 100, 100), glide.Shown);
            glide.To(new Rect(0, 0, 10, 10), jump: true); True(glide.Resting);
        });

        await TestAsync("ui capture: cards and buttons are found in the picture when a program reports nothing", async () =>
        {
            void Shop(DrawingContext dc)
            {
                dc.FillRect(new Rect(100, 80, 700, 480), Color.Parse("#f3f5f9")); dc.FillRect(new Rect(100, 80, 700, 40), Color.Parse("#dfe4ee"));
                dc.FillRoundRect(new RoundRect(new Rect(180, 160, 320, 260), 12), Color.White); dc.StrokeRoundRect(new RoundRect(new Rect(180, 160, 320, 260), 12), Color.Parse("#d5dbe6"), new Stroke(1));
                TextRendering.Layout("A card with some text on it", 16, Color.Parse("#222222")).Paint(dc, new Point(204, 190));
                dc.FillRoundRect(new RoundRect(new Rect(204, 350, 130, 40), 8), Color.Parse("#2563eb")); TextRendering.Layout("Buy now", 14, Color.White, bold: true).Paint(dc, new Point(236, 360));
            }
            WindowInfo[] windows = [new(7, new PixelRect(100, 80, 700, 480), "shop", [])];
            foreach (var (at, expected) in new[] { (new Point(212, 358), new PixelRect(204, 350, 130, 40)), (new Point(420, 300), new PixelRect(180, 160, 320, 260)), (new Point(650, 500), new PixelRect(100, 120, 700, 440)) })
            {
                var r = (await OnPicture(Shop, async w => { Pointer(w, RawPointerEventType.Move, at); await Frames(600); Save(w, $"seen-{at.X}"); await Click(w, at); await Stroke(w, PhysicalKey.Enter); }, windows))!.Region;
                True(Math.Abs(r.X - expected.X) <= 1 && Math.Abs(r.Y - expected.Y) <= 1 && Math.Abs(r.Width - expected.Width) <= 2 && Math.Abs(r.Height - expected.Height) <= 2, $"at {at}: {r} instead of {expected}");
            }
            // Lines of text are no elements: there is at most the pane that they stand in.
            var page = Desktop(1280, 720);
            foreach (var (x, y) in new[] { (300, 300), (420, 210), (640, 640) })
                foreach (var r in VisualDetector.Find(page, x, y, y > 600 ? new PixelRect(0, 0, 1280, 720) : new PixelRect(100, 80, 700, 480), 1)) True(r.Width > 650 && r.Height > 400, $"at {x}, {y}: {r}");
            Export(page, "seen-page");
        });

        await TestAsync("ui capture: the menu of the upper bar has what else only keys would do", async () =>
        {
            var saved = App.Config.ShowShortcutTips;
            Task More(HeadlessWindow w, string item) => Twofold(w, "More functions", item);
            await After(w => Stroke(w, PhysicalKey.Enter));
            var over = new Point(1000, 300);
            // Colors and positions belong to the place of the next click.
            await s_platform.Clipboard.SetTextAsync("");
            await After(async w => { await Push(w, "More functions"); Save(w, "more-menu"); await Push(w, "Copy a color"); True(Tree(w).Any(e => e.TextContent == "Click a place to copy its color")); await Click(w, over); True(!CaptureSession.IsActive); }, select: false);
            Equal("#20242C", (await Copied())!.ToUpperInvariant());
            await After(async w => { await More(w, "Copy a position"); Save(w, "more-position"); await Click(w, over); }, select: false); Equal("1000, 300", await Copied());
            await After(async w => { await More(w, "Copy a color"); await Stroke(w, PhysicalKey.Escape); True(CaptureSession.IsActive && Tree(w).All(e => e.TextContent != "Click a place to copy its color"), "Esc takes it back"); }, select: false);
            Equal(s_region, (await After(async w => { await More(w, "Last region"); await Stroke(w, PhysicalKey.Enter); }, select: false))!.Region);
            var ruled = await OnPicture(dc => dc.FillRect(new Rect(900, 500, 200, 60), Color.Parse("#d02060")), async w => { await Drag(w, s_from, s_to); await Stroke(w, PhysicalKey.Escape); await More(w, "Pixel ruler"); await Click(w, new Point(1000, 530)); await Stroke(w, PhysicalKey.Enter); });
            Equal(new PixelRect(900, 500, 200, 60), ruled!.Region);
            await After(async w =>
            {
                Pointer(w, RawPointerEventType.Move, over); await Frames(400);
                await More(w, "Show shortcuts"); True(Tips(w) is null); await More(w, "Show shortcuts"); True(Tips(w) is not null);
                await Push(w, "More functions"); await Click(w, over); True(CaptureSession.IsActive && !Has(w, "Copy a color") && !Has(w, "Copy to clipboard"), "a click beside the menu only closes it");
                await More(w, "Detect windows and elements"); await Click(w, over); True(!Has(w, "Copy to clipboard"), "without detection a click takes no window");
            }, select: false);
            App.Config.ShowShortcutTips = saved;
        });

        await TestAsync("ui capture: a chosen mark is duplicated and removed with buttons, and the path of the file is copied from the save menu", async () =>
        {
            Task Mark(HeadlessWindow w) => Drag(w, new Point(230, 180), new Point(300, 220));
            var r = (await After(async w => { await Stroke(w, PhysicalKey.KeyR); await Mark(w); Save(w, "mark-buttons"); await Push(w, "Duplicate this mark"); await Stroke(w, PhysicalKey.Enter); }))!;
            Equal((2, new Rect(246, 196, 70, 40)), (r.Items.Count, r.Items[1].Box));
            r = (await After(async w => { await Stroke(w, PhysicalKey.KeyR); await Mark(w); await Push(w, "Remove this mark"); True(!Has(w, "Remove this mark")); await Stroke(w, PhysicalKey.Enter); }))!;
            Equal(0, r.Items.Count);
            Equal(CaptureAction.CopyPath, (await After(async w => { await Push(w, "Save in another folder"); await Push(w, "Save and copy the path"); }))!.Action);
        });
    }

    /// <summary>A capture of a picture that the test paints over the fake desktop.</summary>
    static async Task<CaptureResult?> OnPicture(Action<DrawingContext> paint, Func<HeadlessWindow, Task> act, IReadOnlyList<WindowInfo>? windows = null, float scale = 1, CaptureAction? immediate = null)
    {
        CaptureResult? result = null;
        s_platform.DefaultScale = scale;
        var size = new PixelRect(0, 0, (int)(1280 * scale), (int)(720 * scale));
        var desktop = Desktop(size.Width, size.Height, scale);
        CaptureSession.Start(immediate, r => result = r, [(new Display(1, "test", size, size, scale, true), Pixels.Render(new PixelSize(size.Width, size.Height), scale, dc => { dc.DrawImage(desktop, new Rect(0, 0, 1280, 720)); paint(dc); }))], windows ?? s_windows);
        await Frames(150);
        Pointer(Newest, RawPointerEventType.Move, new Point(640, 600));
        await Frames(20);
        await act(Newest);
        CaptureSession.CancelCurrent();
        s_platform.DefaultScale = 1;
        await Frames(20);
        return result;
    }

    static HeadlessLauncher Launched => (HeadlessLauncher)s_platform.Launcher;
    static void Code(DrawingContext dc, string text, float x, float y) { var code = QrEncoder.Draw(QrEncoder.Encode(text), 4, margin: 16); dc.DrawImage(code, new Rect(x, y, code.Width, code.Height)); }
    static Rect? Tips(HeadlessWindow w) => Tree(w).FirstOrDefault(e => e.HasClass("tips"))?.GetBoundingClientRect();
    static void Export(Bitmap picture, string name) { if (Output is not null) PngCodec.Save(picture, Path.Combine(Output, name + ".png")); }

    static async Task Twofold(HeadlessWindow w, string first, string second) { await Push(w, first); await Push(w, second); }
}
