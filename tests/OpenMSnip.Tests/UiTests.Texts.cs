using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of text recognition, formulas and bar codes.</summary>
public static partial class UiTests
{
    static async Task TextsScenarios()
    {
        await LiveTextScenarios();
    }

    /// <summary>A page with known places: words of ten points per character in rows of 40 points.</summary>
    static (Bitmap Image, OcrOutput Output) KnownPage(params string[] rows)
    {
        var lines = new List<OcrLine>();
        foreach (var (i, row) in rows.Index())
        {
            var words = new List<OcrWord>();
            int at = 0;
            foreach (var word in row.Split(' ')) { words.Add(new OcrWord(word, new Rect(20 + at * 10, 20 + i * 40, word.Length * 10, 20))); at += word.Length + 1; }
            lines.Add(new OcrLine(words, words.Select(w => w.Bounds).Aggregate(OcrText.Union)));
        }
        var image = Pixels.Render(new PixelSize(400, 300), 1, dc => { foreach (var w in lines.SelectMany(l => l.Words)) TextRendering.Layout(w.Text, 14, Color.Black).Paint(dc, new Point(w.Bounds.X, w.Bounds.Y)); }, Color.White);
        return (image, new OcrOutput(new OcrPage(lines, 400, 300), []));
    }

    static async Task LiveTextScenarios()
    {
        await TestAsync("ui texts: characters, words and rows of a picture are selected like text", async () =>
        {
            var (image, output) = KnownPage("alpha beta gamma", "visit www.example.com now", "last line");
            output.Codes.Add(new QrCode("https://awaui.dev/", new Rect(300, 200, 60, 60))); output.Codes.Add(new QrCode("secret", new Rect(200, 200, 60, 60)));
            LiveTextView view = null!;
            // The picture lies at 8,8 of the window, so a point of the window is one of the picture plus eight.
            var w = await Opened(() => ToolWindow.Show("live", view = new LiveTextView(image), new Size(416, 316)));
            view.SetResult(output); await Frames();
            var origin = view.HasContentAt(new Point(30, 38)) ? new Point(8, 8) : throw new AssertException("the text is somewhere else");
            Point At(float x, float y) => new(origin.X + 20 + x * 10, origin.Y + 30 + y * 40);
            await Drag(w, At(1, 0), At(8, 0)); Equal("lpha be", view.SelectedText, "single characters");
            await Drag(w, At(8, 0), At(1, 0)); Equal("lpha be", view.SelectedText, "from right to left");
            await Drag(w, At(30, 0), At(6, 0)); Equal("beta gamma", view.SelectedText, "a drag may start beside the text");
            Save(w, "live-selection");
            await Click(w, At(2, 0)); Equal("", view.SelectedText, "a click removes the selection");

            await Drag(w, At(6, 0), At(10, 0)); Pointer(w, RawPointerEventType.Down, At(16, 0), PointerButtons.Left, PointerButtons.Left, Shift); Pointer(w, RawPointerEventType.Up, At(16, 0), PointerButtons.Left, PointerButtons.None, Shift); await Frames();
            Equal("beta gamma", view.SelectedText, "Shift+click extends");
            await Task.Delay(700); await Twice(w, At(8, 0)); Equal("beta", view.SelectedText, "a double click takes the word");
            await Click(w, At(8, 0)); Equal("alpha beta gamma", view.SelectedText, "a triple click takes the line");
            await Stroke(w, PhysicalKey.KeyC, Ctrl); Equal("alpha beta gamma", await Copied());
            await Stroke(w, PhysicalKey.Escape); Equal("", view.SelectedText, "Esc removes the selection"); True(!w.IsClosed);
            await Stroke(w, PhysicalKey.KeyA, Ctrl); Equal("alpha beta gamma\nvisit www.example.com now\nlast line", view.SelectedText);
            // After a double click the drag goes on in whole words.
            await Task.Delay(700); await Click(w, At(8, 0)); Pointer(w, RawPointerEventType.Down, At(8, 0), PointerButtons.Left, PointerButtons.Left); Pointer(w, RawPointerEventType.Move, At(13, 0), PointerButtons.None, PointerButtons.Left); Pointer(w, RawPointerEventType.Up, At(13, 0), PointerButtons.Left); await Frames();
            Equal("beta gamma", view.SelectedText, "whole words");
            CloseAll();
        });

        await TestAsync("ui texts: links and codes in a picture open or are copied, and the menu offers it", async () =>
        {
            var (image, output) = KnownPage("alpha beta gamma", "visit www.example.com now");
            output.Codes.Add(new QrCode("https://awaui.dev/", new Rect(300, 200, 60, 60))); output.Codes.Add(new QrCode("secret", new Rect(200, 200, 60, 60)));
            LiveTextView view = null!;
            var w = await Opened(() => ToolWindow.Show("live", view = new LiveTextView(image), new Size(416, 316)));
            view.SetResult(output); await Frames();
            var launcher = s_platform.HeadlessLauncher; launcher.ClearCalls();
            var link = new Point(8 + 20 + 100, 8 + 70);
            Pointer(w, RawPointerEventType.Move, link); await Frames(100); Save(w, "live-link");
            await Click(w, link); Equal(0, launcher.LaunchCount, "a plain click only sets the place"); await Task.Delay(700);
            Pointer(w, RawPointerEventType.Down, link, PointerButtons.Left, PointerButtons.Left, Ctrl); Pointer(w, RawPointerEventType.Up, link, PointerButtons.Left, PointerButtons.None, Ctrl); await Frames(100);
            Equal("https://www.example.com/", launcher.LaunchUriCalls.Single().AbsoluteUri);
            await Click(w, new Point(338, 238)); await Frames(100); Equal("https://awaui.dev/", launcher.LaunchUriCalls[^1].AbsoluteUri, "a click on a code opens its link");
            await Click(w, new Point(238, 238)); Equal("secret", await Copied(), "a code without a link is copied");
            var menu = new PopupMenu(); view.AddMenu(menu, link); Equal("Open link|Copy link||Select all\tCtrl+A", string.Join("|", menu.Items.Select(i => i.Text)));
            menu.Items.First(i => i.Text == "Copy link").Click!(); Equal("www.example.com", await Copied());
            view.SelectAll(); menu = new PopupMenu(); view.AddMenu(menu, new Point(20, 280)); menu.Items.First().Click!(); Equal("alpha beta gamma\nvisit www.example.com now", await Copied());
            CloseAll();
        });

        await TestAsync("ui texts: over a pin the empty places belong to the pin", async () =>
        {
            var (image, output) = KnownPage("alpha beta gamma");
            var view = new LiveTextView(image) { Overlay = true };
            int presses = 0;
            var w = await Opened(() => ToolWindow.Show("live", new Div { Style = "position:relative;width:400px;height:300px", Children = [view], OnPointerDown = _ => presses++ }, new Size(400, 300)));
            view.SetResult(output); await Frames();
            await Drag(w, new Point(20, 30), new Point(70, 30)); Equal("alpha", view.SelectedText); Equal(0, presses, "text");
            await Click(w, new Point(200, 200)); Equal(("", 1), (view.SelectedText, presses), "an empty place");
            CloseAll();
        });
    }
}
