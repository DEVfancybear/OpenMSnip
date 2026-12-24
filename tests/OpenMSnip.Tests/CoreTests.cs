using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class CoreTests
{
    public static void Run()
    {
        GeometryTests();
        AnnotationTests();
        RendererTests();
        ConfigTests();
        FeatureTests();
    }

    static partial void FeatureTests();

    /// <summary>A white page with a red square and a blue bar.</summary>
    public static Bitmap Sample(int w = 200, int h = 120) => Pixels.Render(new PixelSize(w, h), 1, dc =>
    {
        dc.FillRect(new Rect(20, 20, 40, 40), Color.FromRgb(220, 30, 30));
        dc.FillRect(new Rect(100, 50, 60, 20), Color.FromRgb(20, 60, 200));
    }, Color.White);

    static void GeometryTests()
    {
        Test("geometry: normalized", () => Equal(new Rect(10, 5, 20, 15), Geometry.Normalized(new Point(30, 20), new Point(10, 5))));
        Test("geometry: square keeps direction", () => Equal(new Point(-10, 30), Geometry.SquareEnd(new Point(20, 0), new Point(-10, 7))));
        Test("geometry: angle snaps to 45 degrees", () => { var p = Geometry.AngleSnappedEnd(new Point(0, 0), new Point(10, 9)); Near(p.X, p.Y); });
        Test("geometry: clamp keeps the size inside", () => Equal(new Rect(80, 0, 20, 20), Geometry.Clamp(new Rect(95, -5, 20, 20), new Rect(0, 0, 100, 100))));
        Test("geometry: aspect fit", () => Equal(new Rect(0, 25, 100, 50), Geometry.AspectFit(new Size(200, 100), new Rect(0, 0, 100, 100))));
        Test("geometry: resize from the left", () => Equal(new Rect(20, 0, 80, 50), Geometry.Resize(ResizeHandle.Left, new Rect(0, 0, 100, 50), new Point(20, 0))));
        Test("geometry: corner handle wins over edges", () => Equal(ResizeHandle.TopLeft, Geometry.HitHandleOrEdge(new Point(1, 1), new Rect(0, 0, 100, 50))));
        Test("geometry: distance to segment", () => Near(5, Geometry.DistanceToSegment(new Point(5, 5), new Point(0, 0), new Point(10, 0))));
    }

    static Annotation Box(ToolKind tool, Rect r) => new Annotation.Shape(tool, r);

    static void AnnotationTests()
    {
        Test("annotation: outline is hit, the empty inside is not", () =>
        {
            var a = Box(ToolKind.Rect, new Rect(10, 10, 100, 80));
            True(a.HitTest(new Point(10, 40)));
            True(!a.HitTest(new Point(60, 50)));
        });
        Test("annotation: trivial marks", () =>
        {
            True(Box(ToolKind.Rect, new Rect(0, 0, 2, 50)).IsTrivial);
            True(!new Annotation.Step(1, new Point(5, 5)).IsTrivial);
            True(new Annotation.Label("  ", default).IsTrivial);
        });
        Test("document: undo and redo", () =>
        {
            var d = new AnnotationDocument();
            d.Add(Box(ToolKind.Rect, new Rect(0, 0, 10, 10)));
            d.Add(Box(ToolKind.Ellipse, new Rect(0, 0, 10, 10)));
            True(d.Undo()); Equal(1, d.Items.Count);
            True(d.Redo()); Equal(2, d.Items.Count);
            True(d.Undo()); d.Add(Box(ToolKind.Blur, new Rect(0, 0, 10, 10)));
            True(!d.CanRedo);
        });
        Test("document: a cancelled drag leaves no history", () =>
        {
            var d = new AnnotationDocument();
            d.Add(Box(ToolKind.Rect, new Rect(0, 0, 10, 10)));
            d.Begin(); d.Replace(0, d.Items[0].Translate(50, 0)); d.Rollback();
            Equal(0f, d.Items[0].Box.X);
            True(d.Undo()); True(!d.CanUndo);
        });
        Test("document: erasing the middle splits a stroke", () =>
        {
            var d = new AnnotationDocument();
            d.Add(new Annotation.Freehand(ToolKind.Pen, [.. Enumerable.Range(0, 41).Select(i => new Point(i * 5, 0))]));
            d.Begin(); True(d.Erase(new Point(100, -5), new Point(100, 5), 8)); d.Commit();
            Equal(2, d.Items.Count);
        });
        Test("document: step numbers continue", () =>
        {
            var d = new AnnotationDocument();
            d.Add(new Annotation.Step(d.NextStepNumber(), default));
            d.Add(new Annotation.Step(d.NextStepNumber(), default));
            Equal(3, d.NextStepNumber());
        });
    }

    static void RendererTests()
    {
        Test("export: a plain crop keeps every pixel", () =>
        {
            using var s = Sample();
            var r = AnnotationRenderer.Export(s, 1, new Rect(20, 20, 40, 40), [], new ExportOptions());
            Equal(new PixelSize(40, 40), new PixelSize(r.Width, r.Height));
            Equal(new Rgb(220, 30, 30), r.Sample(0, 0)); Equal(new Rgb(220, 30, 30), r.Sample(39, 39));
        });
        Test("export: marks are drawn and pixels outside them stay", () =>
        {
            using var s = Sample();
            var r = AnnotationRenderer.Export(s, 1, new Rect(0, 0, 200, 120), [Box(ToolKind.Rect, new Rect(80, 10, 50, 30)) with { Style = new() { LineWidth = 4, Color = Color.FromRgb(0, 255, 0) } }], new ExportOptions());
            Equal(new Rgb(0, 255, 0), r.Sample(105, 10));
            Equal(new Rgb(255, 255, 255), r.Sample(105, 25));
            Equal(new Rgb(220, 30, 30), r.Sample(40, 40));
        });
        Test("export: the scale of the display is kept", () =>
        {
            using var s = Sample(400, 240);
            var r = AnnotationRenderer.Export(s, 2, new Rect(10, 10, 50, 40), [Box(ToolKind.Rect, new Rect(20, 20, 10, 10))], new ExportOptions());
            Equal(new PixelSize(100, 80), new PixelSize(r.Width, r.Height));
        });
        Test("export: rounded corners are transparent", () =>
        {
            using var s = Sample();
            var r = AnnotationRenderer.Export(s, 1, new Rect(0, 0, 100, 100), [], new ExportOptions { CornerRadius = 30 });
            Equal((byte)0, r.GetRow(0)[3]); Equal((byte)255, r.GetRow(50)[50 * 4 + 3]);
        });
        Test("export: backdrop adds padding and honors the ratio", () =>
        {
            using var s = Sample();
            var r = AnnotationRenderer.Export(s, 1, new Rect(0, 0, 200, 120), [], new ExportOptions { Backdrop = BackdropStyle.OceanAurora, Aspect = BackdropAspect.Ratio1x1 });
            Equal(r.Width, r.Height); Equal(200 + 64, r.Width);
            Equal(new Rgb(255, 255, 255), r.Sample(r.Width / 2, r.Height / 2 - 40));
        });
        Test("export: mosaic hides detail inside its box only", () =>
        {
            using var s = Pixels.Render(new PixelSize(64, 64), 1, dc => { for (int i = 0; i < 64; i += 2) dc.FillRect(new Rect(i, 0, 1, 64), Color.Black); }, Color.White);
            var r = AnnotationRenderer.Export(s, 1, new Rect(0, 0, 64, 64), [Box(ToolKind.Mosaic, new Rect(0, 0, 32, 64)) with { Style = new() { BlockSize = 8 } }], new ExportOptions());
            Near(128, r.Sample(3, 3).R, 4); Equal(r.Sample(3, 3), r.Sample(4, 5));
            Equal((byte)0, r.Sample(40, 5).R); Equal((byte)255, r.Sample(41, 5).R);
        });
        Test("export: blur removes text-sized contrast", () =>
        {
            using var s = Pixels.Render(new PixelSize(80, 80), 1, dc => { for (int i = 0; i < 80; i += 4) dc.FillRect(new Rect(i, 0, 2, 80), Color.Black); }, Color.White);
            var b = s.Blurred(new PixelRect(0, 0, 80, 80), 14);
            int step = 0;
            for (int x = b.Width / 4; x < b.Width * 3 / 4; x++) step = Math.Max(step, Math.Abs(b.Sample(x, b.Height / 2).R - b.Sample(x - 1, b.Height / 2).R));
            True(step < 6, $"contrast left: {step}");
        });
        Test("pixels: a smaller picture stays sharp and keeps its colors and its transparent parts", () =>
        {
            foreach (var format in (PixelFormat[])[PixelFormat.Bgra8888, PixelFormat.Rgba8888])
                foreach (float scale in (float[])[1.25f, 1.5f, 1.75f, 2, 3])
                {
                    // From left to right: nothing, half covered orange, black, white. Colors are stored multiplied with the opacity.
                    const int w = 481, h = 61;
                    const uint half = 0x80804000;
                    uint[] parts = [0, half, 0xFF000000, 0xFFFFFFFF];
                    using var picture = new Bitmap(new PixelSize(w, h), format);
                    for (int y = 0; y < h; y++) { var row = MemoryMarshal.Cast<byte, uint>(picture.GetRow(y)); for (int x = 0; x < w; x++) row[x] = parts[x * 4 / w]; }
                    var size = new PixelSize((int)MathF.Round(w / scale), (int)MathF.Round(h / scale));
                    using var small = picture.Reduce(size.Width, size.Height);
                    Equal((size, format), (small.Size, small.Format));
                    var first = MemoryMarshal.Cast<byte, uint>(small.GetRow(0))[..size.Width].ToArray();
                    int between = 0;
                    foreach (uint p in first)
                    {
                        if (!parts.Contains(p)) between++;
                        True(Math.Max(p >> 16 & 255, Math.Max(p >> 8 & 255, p & 255)) <= p >> 24, $"{p:X8} is brighter than its opacity allows at {scale}");
                    }
                    True(between <= 12, $"{between} mixed pixels at three edges at {scale}");
                    for (int part = 0; part < 4; part++) Equal(parts[part], first[(part * 2 + 1) * size.Width / 8], $"part {part} at {scale}");
                    for (int y = 1; y < size.Height; y++) True(MemoryMarshal.Cast<byte, uint>(small.GetRow(y))[..size.Width].SequenceEqual(first), $"row {y} at {scale}");
                }
        });
        Test("pixels: rotate and flip", () =>
        {
            using var s = Sample();
            Equal(new Rgb(220, 30, 30), s.RotateClockwise().Sample(120 - 1 - 25, 25));
            Equal(new Rgb(220, 30, 30), s.FlipHorizontal().Sample(200 - 1 - 25, 25));
            var back = s.RotateClockwise().RotateCounterClockwise();
            for (int y = 0; y < s.Height; y++) True(s.GetRow(y).SequenceEqual(back.GetRow(y)));
        });
        Test("caliper: measures a filled bar", () =>
        {
            using var s = Sample();
            var c = Caliper.Measure(s, 130, 60);
            Equal(60, c.WidthPx); Equal(20, c.HeightPx);
        });
        Test("color: formats", () =>
        {
            var c = new Rgb(59, 130, 246);
            Equal("#3B82F6", c.Format(ColorCopyFormat.Hex)); Equal("rgb(59, 130, 246)", c.Format(ColorCopyFormat.Rgb)); Equal("hsl(217, 91%, 60%)", c.Format(ColorCopyFormat.Hsl));
            True(ColorFormats.TryParse("#3b82f6", out var p)); Equal(c, p);
            True(!ColorFormats.TryParse("#12345", out _));
        });
    }

    static void ConfigTests()
    {
        Test("config: survives a round trip", () =>
        {
            var c = new AppConfig { HistoryLimit = 7, ExportFormat = ExportFormat.Jpeg, Watermark = new() { Text = "x", Opacity = 0.5f } };
            c.SetHotKey(GlobalAction.Ocr, new KeyCombo(PhysicalKey.KeyO, KeyModifiers.Control | KeyModifiers.Shift));
            c.SetHotKey(GlobalAction.Record, null);
            c.CanvasKeyOverrides[CanvasAction.Copy] = 'v';
            var r = AppConfig.Parse(c.ToJson());
            Equal(7, r.HistoryLimit); Equal(ExportFormat.Jpeg, r.ExportFormat); Equal(c.Watermark, r.Watermark);
            Equal("Ctrl+Shift+O", r.HotKey(GlobalAction.Ocr)!.Value.Display); Equal(null, r.HotKey(GlobalAction.Record)); Equal('v', r.CanvasKeyOverrides[CanvasAction.Copy]);
        });
        Test("config: one bad value resets that value only", () =>
        {
            var r = AppConfig.Parse("""{"historyLimit":"many","toastSeconds":4,"exportFormat":"Webp","unknown":1}""");
            Equal(15, r.HistoryLimit); Equal(4.0, r.ToastSeconds); Equal(ExportFormat.Png, r.ExportFormat);
        });
        Test("config: a click on the icon shows the toolbar, also for those who never chose anything in an earlier version", () =>
        {
            Equal(TrayClick.Window, new AppConfig().TrayClick); Equal(TrayClick.Window, AppConfig.Parse("{}").TrayClick);
            Equal(TrayClick.Window, AppConfig.Parse("""{"trayClick":"Capture","delaySeconds":5}""").TrayClick); Equal(TrayClick.Shelf, AppConfig.Parse("""{"trayClick":"Shelf"}""").TrayClick);
            // From now on it is a choice.
            var chosen = AppConfig.Parse(new AppConfig { TrayClick = TrayClick.Capture }.ToJson()); Equal(TrayClick.Capture, chosen.TrayClick);
            Equal(TrayClick.Capture, ((ImportResult.Read)ConfigTransfer.Import(ConfigTransfer.Export(chosen), new AppConfig())).Config.TrayClick);
            Equal(new AppConfig().Revision, AppConfig.Parse("""{"revision":-7}""").Revision);
        });
        Test("config: a name that is there twice does not stop the program", () => Equal((5.0, 60), (AppConfig.Parse("""{"toastSeconds":4,"toastSeconds":5}""").ToastSeconds, AppConfig.Parse("""{"recording":{"fps":10,"fps":60}}""").Recording.Fps)));
        Test("config: settings that are missing inside a group keep their defaults", () =>
        {
            var r = AppConfig.Parse("""{"recording":{"fps":10},"watermark":{"text":"x"},"translators":[{"id":"a","kind":"DeepL"}],"collage":{"gap":3},"saveDirectory":null,"language":null}""");
            Equal(new RecordingOptions { Fps = 10 }, r.Recording); Equal(new WatermarkConfig { Text = "x" }, r.Watermark); Equal(new CollageOptions { Gap = 3 }, r.Collage);
            Equal(new TranslatorProfile { Id = "a", Kind = TranslatorKind.DeepL }, r.Translators.Single()); True(r.SaveDirectory is null); Equal(new AppConfig().Language, r.Language);
        });
        Test("config: the file of version 0.1.0 is read in full", () =>
        {
            // Written by that version, which also stored values that are only derived from others.
            var c = AppConfig.Parse("""
                {
                  "language": "Vietnamese", "hotKeyPreset": "CtrlAlt", "hotKeysEnabled": true,
                  "hotKeys": { "Ocr": "Ctrl\u002BShift\u002BKeyO", "Record": null, "FullScreen": "PrintScreen" },
                  "canvasKeyOverrides": { "Copy": "v", "Text": "c" },
                  "colorIndex": 2, "lineWidth": 4.5, "textCapsule": true, "saveDirectory": "D:\\\u1EA2nh", "colorFormat": "Hsl",
                  "showShortcutTips": false, "showMagnifier": false, "autoSnap": "WindowOnly", "recordingFormat": "Mp4", "recordInteractionHud": false,
                  "recording": { "fps": 60, "gifFps": 20, "systemAudio": true, "microphone": true, "showCursor": false, "countdown": false },
                  "ocrPresentation": "DualPane", "selectionBarEnabled": false, "selectionBarActions": [ "Translate", "Copy" ], "searchEngine": "Google", "translatePlacement": "ScreenCenter",
                  "exportFormat": "Jpeg", "exportAt1x": true, "appearance": "System", "filenameTemplate": "{yyyy}-{MM}-{dd} {w}x{h}", "backdropAspect": "Ratio4x3",
                  "watermark": { "style": "Tiled", "text": "\u00A9 me", "opacity": 0.5, "sizeScale": 1.25, "includeDate": true },
                  "cornerRadiusRatio": 0.25, "shelfTrigger": "ManualOnly", "autoAddToShelf": false, "quickAccess": "SaveOnly", "toastSeconds": 3.5, "historyLimit": 40, "ocrLanguage": "vi", "ocrMergeParagraphs": false,
                  "translators": [
                    { "id": "google", "kind": "Google", "name": "", "enabled": false, "endpoint": "", "model": "", "account": "", "prompt": "", "bodyTemplate": "{\u0022text\u0022:\u0022{{text}}\u0022,\u0022from\u0022:\u0022{{from}}\u0022,\u0022to\u0022:\u0022{{to}}\u0022}", "responsePath": "data", "isLlm": false, "displayName": "Google Translate" },
                    { "id": "3f2a9c01d4e5", "kind": "OpenAiChat", "name": "Mine", "enabled": true, "endpoint": "https://api.openai.com/v1", "model": "gpt-4o-mini", "account": "", "prompt": "short", "bodyTemplate": "{}", "responsePath": "data", "isLlm": true, "displayName": "Mine" }
                  ],
                  "translateFrom": "en", "translateTo": "vi", "translateSecond": "ja", "mainTranslator": "3f2a9c01d4e5",
                  "latex": { "engine": "Mathpix", "profileId": "3f2a9c01d4e5", "mathpixAppId": "app" },
                  "collage": { "layout": "Grid", "fit": "Center", "background": "Gradient", "gradient": "WarmSunset", "aspect": "Ratio1x1", "badge": "Numbers", "gap": 8, "padding": 12, "corner": 4, "columns": 3, "watermark": { "style": "None", "text": "", "opacity": 0.78, "sizeScale": 1, "includeDate": false } },
                  "defaultTranslator": { "id": "3f2a9c01d4e5", "kind": "OpenAiChat", "name": "Mine", "enabled": true, "endpoint": "https://api.openai.com/v1", "model": "gpt-4o-mini", "account": "", "prompt": "short", "bodyTemplate": "{}", "responsePath": "data", "isLlm": true, "displayName": "Mine" }
                }
                """);
            Equal((AppLanguage.Vietnamese, HotKeyPreset.CtrlAlt, true, 2, 4.5f, true, @"D:\Ảnh", ColorCopyFormat.Hsl), (c.Language, c.HotKeyPreset, c.HotKeysEnabled, c.ColorIndex, c.LineWidth, c.TextCapsule, c.SaveDirectory, c.ColorFormat));
            Equal(("Ctrl+Shift+O", null, "PrintScreen", "Ctrl+Alt+A"), (c.HotKey(GlobalAction.Ocr)?.Display, c.HotKey(GlobalAction.Record)?.Display, c.HotKey(GlobalAction.FullScreen)?.Display, c.HotKey(GlobalAction.Capture)?.Display));
            Equal(('v', 'c'), (CanvasKeys.Key(c.CanvasKeyOverrides, CanvasAction.Copy), CanvasKeys.Key(c.CanvasKeyOverrides, CanvasAction.Text)));
            Equal((false, false, AutoSnapMode.WindowOnly, RecordingFormat.Mp4, false), (c.ShowShortcutTips, c.ShowMagnifier, c.AutoSnap, c.RecordingFormat, c.RecordInteractionHud));
            Equal(new RecordingOptions { Fps = 60, GifFps = 20, SystemAudio = true, Microphone = true, ShowCursor = false, Countdown = false }, c.Recording);
            Equal((OcrPresentation.DualPane, false, "Translate Copy", SearchEngine.Google, TranslateWindowPlacement.ScreenCenter), (c.OcrPresentation, c.SelectionBarEnabled, string.Join(" ", c.SelectionBarActions), c.SearchEngine, c.TranslatePlacement));
            Equal((ExportFormat.Jpeg, true, AppearanceMode.System, "{yyyy}-{MM}-{dd} {w}x{h}", BackdropAspect.Ratio4x3, 0.25f), (c.ExportFormat, c.ExportAt1x, c.Appearance, c.FilenameTemplate, c.BackdropAspect, c.CornerRadiusRatio));
            Equal(new WatermarkConfig { Style = WatermarkStyle.Tiled, Text = "© me", Opacity = 0.5f, SizeScale = 1.25f, IncludeDate = true }, c.Watermark);
            Equal((ShelfTrigger.ManualOnly, false, QuickAccessMode.SaveOnly, 3.5, 40, "vi", false), (c.ShelfTrigger, c.AutoAddToShelf, c.QuickAccess, c.ToastSeconds, c.HistoryLimit, c.OcrLanguage, c.OcrMergeParagraphs));
            Equal(("en", "vi", "ja", "Mine", 2), (c.TranslateFrom, c.TranslateTo, c.TranslateSecond, c.DefaultTranslator!.DisplayName, c.Translators.Count)); Equal("short", c.DefaultTranslator.Prompt);
            Equal(new LatexOptions { Engine = LatexEngine.Mathpix, ProfileId = "3f2a9c01d4e5", MathpixAppId = "app" }, c.Latex);
            Equal(new CollageOptions { Layout = CollageLayout.Grid, Fit = CollageFit.Center, Background = new CollageBackground.Gradient(CollageGradient.Sunset), Aspect = BackdropAspect.Ratio1x1, Badge = CollageBadge.Numbers, Gap = 8, Padding = 12, Corner = 4, Columns = 3 }, c.Collage);
            // What that version did not know has the usual value, and nothing is lost when it is written again.
            Equal((true, FullScreenOutput.Copy, 3), (c.ShowModeBar, c.FullScreenOutput, c.DelaySeconds)); Equal(c.ToJson(), AppConfig.Parse(c.ToJson()).ToJson()); True(!c.ToJson().Contains("defaultTranslator"));
        });
        Test("config: broken file gives defaults", () => Equal(15, AppConfig.Parse("{oops").HistoryLimit));
        Test("shortcuts: every preset is free of duplicates", () =>
        {
            foreach (var preset in Enum.GetValues<HotKeyPreset>())
            {
                var all = Enum.GetValues<GlobalAction>().Select(a => HotKeyPresets.Default(preset, a)).Where(k => k is not null).ToList();
                Equal(all.Count, all.Distinct().Count(), preset.ToString()); True(all.All(k => k!.Value.IsValidGlobal), preset.ToString());
            }
        });
        Test("shortcuts: text form", () => { True(KeyCombo.TryParse("Ctrl+Alt+KeyA", out var k)); Equal("Ctrl+Alt+KeyA", k.ToString()); True(!KeyCombo.TryParse("Ctrl+Nope", out _)); });
        Test("canvas keys: defaults are unique", () => Equal(CanvasKeys.All.Length, CanvasKeys.All.Select(CanvasKeys.DefaultKey).Distinct().Count()));
        Test("canvas keys: a taken key swaps", () =>
        {
            var custom = new Dictionary<CanvasAction, char>();
            Equal(CanvasAction.QuickSave, CanvasKeys.Bind(custom, CanvasAction.Copy, 's'));
            Equal('s', CanvasKeys.Key(custom, CanvasAction.Copy)); Equal('c', CanvasKeys.Key(custom, CanvasAction.QuickSave));
        });
        Test("filename: tokens and unsafe characters", () =>
        {
            var at = new DateTime(2026, 3, 4, 5, 6, 7);
            Equal("OpenMSnip-20260304-050607.png", FilenameTemplate.Render("", at, 10, 20, "png"));
            Equal("a-b 10x20.jpg", FilenameTemplate.Render("a/b {w}x{h}", at, 10, 20, "jpg"));
            Equal("OpenMSnip-20260304-050607.png", FilenameTemplate.Render("CON", at, 1, 1, "png"));
            True(!FilenameTemplate.Render(@"..\..\x", at, 1, 1, "png").Contains(".."));
        });
        Test("log: tests stay away from the files of the user", () =>
        {
            foreach (var folder in (string[])[Log.Directory, AppConfig.Directory, UpdateInstaller.Folder, FrameSpool.Folder]) True(folder.StartsWith(TestHome.Folder + Path.DirectorySeparatorChar), folder);
            var mark = Guid.NewGuid().ToString("N");
            Log.Info("test", mark);
            True(File.ReadAllText(Path.Combine(TestHome.Folder, "logs", "openmsnip.log")).Contains(mark));
        });
        Test("log: secrets are masked", () => { var s = Log.Mask("key sk-abcdef123456 for a.b@example.com"); True(!s.Contains("abcdef")); True(!s.Contains("example")); });
    }
}
