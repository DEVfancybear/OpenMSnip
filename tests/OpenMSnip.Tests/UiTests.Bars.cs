using AwAUI;
using AwAUI.Desktop;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;

using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Buttons found by their name and pressed with the mouse.</summary>
public static partial class UiTests
{
    static IEnumerable<Element> All(Element e) => e.Children.SelectMany(All).Prepend(e);

    static IEnumerable<Element> Tree(HeadlessWindow w) => All(((DesktopApplicationLifetime)Application.Current!.Lifetime!).Windows.First(x => ReferenceEquals(x.Host?.Window, w)).Host!.Root.RootElement);

    /// <summary>The visible element whose name starts with the text.</summary>
    static Element Named(HeadlessWindow w, string name)
    {
        var found = Tree(w).Where(e => e.AriaLabel?.StartsWith(name, StringComparison.Ordinal) == true && e.GetBoundingClientRect().Width > 0).ToList();
        True(found.Count > 0, $"there is no \"{name}\". There are: {string.Join(" | ", Tree(w).Select(e => e.AriaLabel).Where(n => n is not null))}");
        return found.Find(e => e.AriaLabel == name) ?? found[0];
    }

    static bool Has(HeadlessWindow w, string name) => Tree(w).Any(e => e.AriaLabel?.StartsWith(name, StringComparison.Ordinal) == true);

    static async Task Push(HeadlessWindow w, string name)
    {
        for (int i = 0; i < 30 && Named(w, name).GetBoundingClientRect().Bottom > w.Framebuffer!.Height / s_platform.DefaultScale; i++) await Turn(w, new Point(w.Framebuffer!.Width * 0.6f, w.Framebuffer.Height * 0.5f), -1);
        await Click(w, Named(w, name).GetBoundingClientRect().Center);
    }

    static async Task BarScenarios()
    {
        await StartBarScenarios();
        await TestAsync("ui bars: every tool has a button, and its row offers the variants", async () =>
        {
            foreach (var (button, variant, tool) in new[]
            {
                ("Rectangle", null, ToolKind.Rect), ("Rectangle", "Ellipse", ToolKind.Ellipse), ("Rectangle", "Spotlight", ToolKind.Spotlight), ("Pen", null, ToolKind.Pen), ("Pen", "Highlighter", ToolKind.Highlighter),
                ("Pen", "Line", ToolKind.Line), ("Arrow", null, ToolKind.Arrow), ("Numbered step", null, ToolKind.Step), ("Mosaic", null, ToolKind.Mosaic), ("Mosaic", "Blur", ToolKind.Blur),
                // The buttons remember the last choice, and the next test starts with the first ones.
                ("Rectangle", "Rectangle", ToolKind.Rect), ("Pen", "Pen", ToolKind.Pen), ("Mosaic", "Mosaic", ToolKind.Mosaic),
            })
            {
                var r = await After(async w =>
                {
                    await Push(w, button);
                    var first = Tree(w).LastOrDefault(e => e.AriaLabel == (variant ?? button));
                    if (first is not null) await Click(w, first.GetBoundingClientRect().Center);
                    Save(w, "bar-" + tool.ToString().ToLowerInvariant());
                    await Drag(w, new Point(230, 180), new Point(400, 300));
                    await Push(w, "Copy to clipboard");
                });
                Equal(tool, r!.Items.Single().Tool);

            }
        });
        await TestAsync("ui bars: size dots, slider, colors, undo, redo and clear", async () =>
        {
            App.Config.LineWidth = 3;
            var r = await After(async w =>
            {
                // The button brings the variant used last, the row chooses the plain rectangle.
                await Push(w, "Rectangle"); await Push(w, "Rectangle");
                await Push(w, "Width: 10");
                await Click(w, Named(w, "#34c759").GetBoundingClientRect().Center);
                await Drag(w, new Point(230, 180), new Point(300, 220)); await Click(w, new Point(470, 330));
                await Push(w, "Width: 2");
                await Drag(w, new Point(330, 180), new Point(400, 220)); await Click(w, new Point(470, 330));
                var slider = Named(w, "Width").Parent!.Children.First(e => e.AriaLabel == "Width").GetBoundingClientRect();
                await Click(w, new Point(slider.X + slider.Width / 2, slider.Center.Y));
                await Drag(w, new Point(330, 240), new Point(400, 300));
                await Push(w, "Undo"); await Push(w, "Undo"); await Push(w, "Redo");
                Save(w, "bar-sizes");
            });
            True(r is null);
            r = await After(async w =>
            {
                await Push(w, "Rectangle"); await Push(w, "Rectangle"); await Push(w, "Width: 10"); await Push(w, "#34c759"); await Drag(w, new Point(230, 180), new Point(300, 220)); await Click(w, new Point(470, 330));
                await Push(w, "Width: 2"); await Drag(w, new Point(330, 180), new Point(400, 220)); await Click(w, new Point(470, 330));
                var slider = Tree(w).First(e => e.AriaLabel == "Width").GetBoundingClientRect();
                await Click(w, new Point(slider.X + slider.Width / 2, slider.Center.Y)); await Drag(w, new Point(330, 240), new Point(400, 300));
                await Push(w, "Undo"); await Push(w, "Undo"); await Push(w, "Redo"); await Push(w, "Redo");
                await Push(w, "Copy to clipboard");
            });
            var widths = r!.Items.Select(i => i.Style.LineWidth).ToArray();
            Equal(3, widths.Length); Equal(10f, widths[0]); Equal(2f, widths[1]); True(widths[2] is > 7 and < 12, $"the slider gave {widths[2]}");
            Equal(AnnotationStyle.Presets[3], r.Items[0].Style.Color);
            r = await After(async w =>
            {
                await Push(w, "Rectangle"); await Drag(w, new Point(230, 180), new Point(300, 220)); await Drag(w, new Point(330, 180), new Point(400, 220));
                await Push(w, "Eraser"); await Push(w, "Removes every mark"); Save(w, "bar-cleared");
                await Push(w, "Undo"); await Push(w, "Copy to clipboard");
            });
            Equal(2, r!.Items.Count, "one undo brings back what \"Clear all\" removed");
            (App.Config.LineWidth, App.Config.ColorIndex) = (3, 0);
        });
        await TestAsync("ui bars: the feature buttons finish the capture", async () =>
        {
            App.Config.PictureTranslation = PictureTranslationView.SideBySide;
            foreach (var (button, action) in new[]
            {
                ("Scrolling screenshot", CaptureAction.LongShot), ("Record GIF or MP4", CaptureAction.Record), ("Recognize text", CaptureAction.Ocr), ("Formula to LaTeX", CaptureAction.Latex),
                ("Translate", CaptureAction.Translate), ("Pin to desktop", CaptureAction.Pin), ("Save (", CaptureAction.QuickSave), ("Copy to clipboard", CaptureAction.Copy),
            })
                Equal(action, (await After(w => Push(w, button)))!.Action);
            True(await After(w => Push(w, "Quit capture")) is null);
            App.Config.AutoAddToShelf = false;
            Equal(CaptureAction.Shelf, (await After(w => Push(w, "Add to shelf")))!.Action);
            (App.Config.AutoAddToShelf, App.Config.PictureTranslation) = (true, PictureTranslationView.InPlace);
        });
        await TestAsync("ui bars: the save menu offers the folders used before", async () =>
        {
            App.Config.RecentFolders = [@"C:\Somewhere\Pictures", @"D:\Work"];
            var r = await After(async w => { await Push(w, "Save in another folder"); Save(w, "bar-save-menu"); await Push(w, @"D:\Work"); });
            Equal(CaptureAction.QuickSave, r!.Action); Equal(@"D:\Work", r.Folder);
            Equal(CaptureAction.SaveAs, (await After(async w => { await Push(w, "Save in another folder"); await Push(w, "Save as"); }))!.Action);
            Equal(null, (await After(async w => { await Push(w, "Save in another folder"); await Press(w, PhysicalKey.Escape); True(!Has(w, "Save as…")); await Push(w, "Save ("); }))!.Folder);
            App.Config.RecentFolders = [];
        });
        await TestAsync("ui bars: the grip moves the tools, and a new region puts them back", async () =>
        {
            var (w, _) = await OpenCapture();
            await Drag(w, s_from, s_to);
            Rect Bar() => Named(w, "Copy to clipboard").Parent!.GetBoundingClientRect();
            var before = Bar();
            var grip = new Point(before.X + 11, before.Center.Y);
            await Drag(w, grip, new Point(grip.X + 120, grip.Y - 250));
            var moved = Bar();
            T.Near(before.X + 120, moved.X, 2.0); T.Near(before.Y - 250, moved.Y, 2.0);
            await Push(w, "Rectangle"); Save(w, "bar-moved");
            await Drag(w, new Point(moved.X + 11, moved.Center.Y), new Point(2000, 2000));
            await Frames(80);
            var corner = Bar();
            True(corner.Right <= 1280 && corner.Bottom <= 720, $"the bar left the screen: {corner}");
            Save(w, "bar-corner");
            await Press(w, PhysicalKey.Escape); await Press(w, PhysicalKey.Escape);
            await Drag(w, s_from, s_to);
            T.Near(before.X, Bar().X, 2.0); T.Near(before.Y, Bar().Y, 2.0);
            CaptureSession.CancelCurrent();
        });
        await TestAsync("ui bars: rounded corners, background, watermark and window beside the region", async () =>
        {
            var r = await After(async w =>
            {
                await Push(w, "Fit to the window below"); await Push(w, "Gradient background"); Save(w, "bar-backdrop"); await Push(w, "Watermark"); Save(w, "bar-watermark"); await Push(w, "Rounded corners"); Save(w, "bar-corners");
                await Push(w, "Copy to clipboard");
            });
            Equal(new PixelRect(100, 80, 700, 480), r!.Region); True(r.Options.Backdrop != BackdropStyle.None && r.Options.Watermark.Style != WatermarkStyle.None);
        });
        await TestAsync("ui bars: the buttons above an empty capture choose the purpose", async () =>
        {
            App.Config.PictureTranslation = PictureTranslationView.SideBySide;
            foreach (var (button, action) in new[] { ("Record", CaptureAction.Record), ("Scrolling", CaptureAction.LongShot), ("Text", CaptureAction.Ocr), ("Translate", CaptureAction.Translate) })
            {
                var (w, result) = await OpenCapture();
                await Push(w, button); Save(w, "mode-" + action.ToString().ToLowerInvariant());
                await Drag(w, s_from, s_to);
                Equal(action, result()!.Action); Equal(s_region, result()!.Region);
            }
            App.Config.PictureTranslation = PictureTranslationView.InPlace;
            Equal(CaptureAction.Copy, (await After(async w => { await Push(w, "Text"); await Push(w, "Capture"); await Drag(w, s_from, s_to); await Press(w, PhysicalKey.Enter); }, select: false))!.Action);
            Equal(new PixelRect(0, 0, 1280, 720), (await After(async w => { await Push(w, "Whole screen"); await Press(w, PhysicalKey.Enter); }, select: false))!.Region);
            Equal(CaptureAction.Record, (await After(async w => { await Push(w, "Record"); await Push(w, "Whole screen"); }, select: false))!.Action);
            True(await After(w => Push(w, "Quit capture"), select: false) is null);
        });
        await TestAsync("ui bars: the buttons on the home page start each function", async () =>
        {
            var run = new List<GlobalAction>();
            AppController.Started = run.Add;
            try
            {
                foreach (var (name, action) in new[]
                {
                    ("Capture a region", GlobalAction.Capture), ("Record the screen", GlobalAction.Record), ("Capture the whole screen", GlobalAction.FullScreen), ("Scrolling screenshot", GlobalAction.LongShot),
                    ("Capture in 3 seconds", GlobalAction.DelayedCapture), ("Last region again", GlobalAction.RepeatCapture), ("Recognize text", GlobalAction.Ocr), ("Translate a region", GlobalAction.Translate),
                    ("Formula to LaTeX", GlobalAction.Latex), ("Pin the clipboard", GlobalAction.Pin), ("Shelf", GlobalAction.ToggleShelf),
                })
                {
                    SettingsView.Show(SettingsPage.Home);
                    await Frames(150);
                    run.Clear();
                    await Push(Newest, name);
                    await WaitFor(() => run.Count > 0, name, 3);
                    Equal(action, run.Single());
                }
                SettingsView.Show(SettingsPage.Home); await Frames(150);
                var home = Newest;
                foreach (var name in new[] { "Translate text", "Screenshot history", "Join pictures" })
                {
                    var before = s_platform.Windows.ToList();
                    await Push(home, name);
                    await WaitFor(() => s_platform.Windows.Except(before).Any(), "the window of " + name, 3);
                }
            }
            finally { AppController.Started = null; }
            CloseAll();
        });
    }
}
