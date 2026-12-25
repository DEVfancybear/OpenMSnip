using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Looks of lines and shapes, curves, leaders and the order of marks on the capture screen.</summary>
public static partial class UiTests
{
    static async Task<List<Annotation>> Marked(Func<HeadlessWindow, Task> act, bool copy = true)
    {
        var (arrow, shape, dashed, size) = (App.Config.ArrowStyle, App.Config.ShapeStyle, App.Config.DashedLines, App.Config.LineWidth);
        try { return [.. (await After(async w => { await act(w); if (copy) await Push(w, "Copy"); }))!.Items]; }
        finally { (App.Config.ArrowStyle, App.Config.ShapeStyle, App.Config.DashedLines, App.Config.LineWidth) = (arrow, shape, dashed, size); }
    }

    /// <summary>Thousands of random actions, always the same ones. Nothing may fail, leave the numbers of the screen, or be lost for undo.</summary>
    static void DrawAtRandom(int seed)
    {
        var random = new Random(seed);
        var limit = new Rect(40, 30, 400, 260);
        var ink = new AnnotationInteractor(new AnnotationStyle(), () => { }, () => { }) { Limit = limit };
        using var shot = Pixels.Render(new PixelSize(480, 320), 1, dc => dc.FillRect(new Rect(0, 0, 480, 320), Color.White));
        using var renderer = new AnnotationRenderer(shot, 1);
        Point Somewhere() => new(random.Next(0, 480), random.Next(0, 320));
        Point OnMark() => ink.Selected is { } i && random.Next(3) > 0 && ink.Items[i].Handles() is { Count: > 0 } h ? h[random.Next(h.Count)].Point : ink.Items.Count > 0 && random.Next(2) == 0 ? ink.Items[random.Next(ink.Items.Count)].Bounds.Center : Somewhere();
        var tools = Enum.GetValues<ToolKind>();
        var log = new Queue<string>();
        for (int step = 0; step < 2500; step++)
        {
            int what = random.Next(20);
            var m = random.Next(4) switch { 0 => Shift, 1 => Ctrl, _ => KeyModifiers.None };
            log.Enqueue($"{step}:{what}:{m}:{ink.Tool}"); if (log.Count > 12) log.Dequeue();
            try
            {
                switch (what)
                {
                    case 0: ink.ToggleTool(tools[random.Next(tools.Length)]); break;
                    case 1: ink.SetStyle(s => s with { Arrow = (ArrowStyle)random.Next(4), Shape = (ShapeStyle)random.Next(3), Dashed = random.Next(2) == 0, TextCapsule = random.Next(2) == 0 }); break;
                    case 2: ink.AdjustSize(random.Next(-4, 9)); break;
                    case 3: ink.Undo(); break;
                    case 4: ink.Redo(); break;
                    case 5: ink.StepBack(); break;
                    case 6: ink.Reorder(random.Next(2) == 0, random.Next(2) == 0); break;
                    case 7: ink.ToggleLeader(); break;
                    case 8: ink.Straighten(); break;
                    case 9: ink.DuplicateSelected(); break;
                    case 10: if (random.Next(3) == 0) ink.RemoveSelected(); break;
                    case 11: ink.MoveAll(random.Next(-5, 6), random.Next(-5, 6)); break;
                    case 12: ink.CommitText(); break;
                    default:
                        var p = OnMark();
                        ink.PointerDown(p, m, random.Next(5) == 0 ? 2 : 1);
                        for (int i = random.Next(6); i > 0; i--) ink.PointerMove(p = random.Next(3) == 0 ? Somewhere() : new Point(p.X + random.Next(-15, 16), p.Y + random.Next(-15, 16)), m);
                        if (random.Next(12) == 0) ink.StepBack();
                        ink.PointerUp();
                        if (ink.Editing is not null && random.Next(2) == 0) ink.TypeForTest(random.Next(4) switch { 0 => "", 1 => "two\nlines", 2 => "Chú thích", _ => "abc" });
                        break;
                }
                True(ink.Selected is not { } chosen || chosen < ink.Items.Count, "the chosen mark exists");
                foreach (var a in ink.Items) { var b = a.Bounds; True(float.IsFinite(b.X + b.Y + b.Width + b.Height) && b.Width < 5000 && b.Height < 5000, $"{a}"); }
                if (step % 25 == 0) Pixels.Render(new PixelSize(480, 320), 1, dc => ink.Paint(dc, renderer, limit)).Dispose();
            }
            catch (Exception e) { throw new InvalidOperationException($"seed {seed}, {string.Join(" ", log)}: {e.Message}", e); }
        }
        ink.CommitText();
        var all = ink.Items.ToList();
        int back = 0; while (ink.Undo()) back++;
        while (back-- > 0) True(ink.Redo());
        True(all.SequenceEqual(ink.Items), $"seed {seed}: undo and redo lead back to the same marks");
    }

    static async Task DrawingLooks()
    {
        foreach (int part in Enumerable.Range(0, 4))
            await TestAsync($"ui drawing: random actions never fail, part {part + 1}", () => { for (int seed = part * 2; seed < part * 2 + 2; seed++) DrawAtRandom(seed); return Task.CompletedTask; });

        await TestAsync("ui drawing: arrows, lines and shapes have several looks", async () =>
        {
            var marks = await Marked(async w =>
            {
                await Push(w, "Arrow (");
                foreach (var (i, name) in new[] { "Filled arrow", "Growing arrow", "Open arrow", "Arrow with two heads" }.Index())
                {
                    if (i > 0) await Stroke(w, PhysicalKey.Escape);
                    await Push(w, name);
                    await Drag(w, new Point(215, 175 + i * 22), new Point(300, 165 + i * 22));
                }
                await Push(w, "Dashed line"); Save(w, "looks-arrow");
                await Stroke(w, PhysicalKey.KeyR);
                foreach (var (i, name) in new[] { "Outline", "Dashed outline", "Tinted inside" }.Index()) { if (i > 0) await Stroke(w, PhysicalKey.Escape); await Push(w, name); await Drag(w, new Point(330 + i * 55, 170), new Point(372 + i * 55, 200)); }
                Save(w, "looks");
            });
            Equal("Classic Tapered Open Double", string.Join(" ", marks.Take(4).Select(m => m.Style.Arrow))); Equal("False False False True", string.Join(" ", marks.Take(4).Select(m => m.Style.Dashed)), "the button changes the chosen arrow");
            Equal("Outline Dashed Filled", string.Join(" ", marks.Skip(4).Select(m => m.Style.Shape)));
        });

        await TestAsync("ui drawing: a line is bent by its middle, and a double click takes the point away", async () =>
        {
            var marks = await Marked(async w =>
            {
                await Push(w, "Arrow ("); await Drag(w, new Point(230, 300), new Point(450, 300)); Save(w, "curve-straight");
                await Drag(w, new Point(340, 300), new Point(340, 220)); await Drag(w, new Point(230, 300), new Point(240, 320)); Save(w, "curve-bent");
            });
            var line = (Annotation.Line)marks[0]; Equal(new Point(340, 220), line.Anchors[0]); Equal(new Point(240, 320), line.Start); Equal(1, marks.Count);
            marks = await Marked(async w =>
            {
                await Push(w, "Arrow ("); await Drag(w, new Point(230, 300), new Point(450, 300)); await Click(w, new Point(340, 300)); Equal(0, Tree(w).Count(e => e.AriaLabel?.StartsWith("Make this line straight") == true), "a click bends nothing");
                await Drag(w, new Point(340, 300), new Point(340, 220)); True(Has(w, "Make this line straight")); await DoubleClick(w, new Point(340, 220));
            });
            True(((Annotation.Line)marks[0]).Anchors.IsEmpty);
            marks = await Marked(async w => { await Push(w, "Arrow ("); await Drag(w, new Point(230, 300), new Point(450, 300)); await Drag(w, new Point(340, 300), new Point(340, 220)); await Push(w, "Make this line straight"); });
            True(((Annotation.Line)marks[0]).Anchors.IsEmpty);
        });

        await TestAsync("ui drawing: a drag with the text tool leads a line from the text to the thing", async () =>
        {
            var marks = await Marked(async w =>
            {
                await Push(w, "Text (");

                Pointer(w, RawPointerEventType.Move, new Point(250, 300)); Pointer(w, RawPointerEventType.Down, new Point(250, 300), PointerButtons.Left, PointerButtons.Left);
                Pointer(w, RawPointerEventType.Move, new Point(330, 230), PointerButtons.None, PointerButtons.Left); await Frames(); Save(w, "leader-draft");
                Pointer(w, RawPointerEventType.Up, new Point(330, 230), PointerButtons.Left); await Frames(100);
                w.TypeText("Look here"); await Frames(); Save(w, "leader-typing"); await Stroke(w, PhysicalKey.Enter); Save(w, "leader");
                // Sooner it would be the second click of a double click, which takes the line away.
                await Frames(700);
                await Drag(w, new Point(250, 300), new Point(230, 330)); Save(w, "leader-moved");
            });
            var text = (Annotation.Label)marks[0]; Equal("Look here", text.Text); Equal(new Point(230, 330), text.Tail!.Value); Equal(330f, text.Box.X); T.Near(230, text.Box.Center.Y, 1);
            // To the left, the text ends where the drag did, however long it gets.
            text = (Annotation.Label)(await Marked(async w => { await Push(w, "Text ("); await Drag(w, new Point(450, 200), new Point(400, 300)); await Frames(100); w.TypeText("a longer text"); await Frames(); await Stroke(w, PhysicalKey.Enter); }))[0];
            T.Near(400, text.Box.Right, 1); Equal(new Point(450, 200), text.Tail!.Value);
            text = (Annotation.Label)(await Marked(async w => { await Push(w, "Text ("); await Drag(w, new Point(250, 300), new Point(330, 230)); await Frames(100); w.TypeText("abc"); await Frames(); await Stroke(w, PhysicalKey.Enter); await DoubleClick(w, new Point(250, 300)); }))[0];
            True(text.Tail is null, "a double click on its end removes the line");
            bool had = false;
            text = (Annotation.Label)(await Marked(async w =>
            {
                await Push(w, "Text ("); await Click(w, new Point(300, 200)); await Frames(100); w.TypeText("abc"); await Frames(); await Push(w, "Line from the text"); w.TypeText("d"); await Frames(); await Stroke(w, PhysicalKey.Enter);
                had = true; await Push(w, "Line from the text"); await Push(w, "Line from the text"); Save(w, "leader-button");
            }))[0];
            True(had && text is { Text: "abcd", Tail: not null });
        });

        await TestAsync("ui drawing: marks are put in front of others with buttons and keys", async () =>
        {
            string Order(List<Annotation> marks) => string.Concat(marks.Select(m => m switch { Annotation.Shape { Kind: ToolKind.Rect } => "r", Annotation.Shape => "e", Annotation.Line => "a", _ => "?" }));
            async Task Three(HeadlessWindow w)
            {
                await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(220, 170), new Point(300, 230)); True(!Has(w, "In front of the next mark"), "one mark has no order");
                await Stroke(w, PhysicalKey.KeyR, Shift); await Drag(w, new Point(320, 170), new Point(400, 230)); await Push(w, "Arrow ("); await Drag(w, new Point(220, 300), new Point(300, 300));
            }
            Equal("rea", Order(await Marked(Three)));
            Equal("rae", Order(await Marked(async w => { await Three(w); await Push(w, "Behind the next mark"); Save(w, "layers"); })));
            Equal("are", Order(await Marked(async w => { await Three(w); await Stroke(w, PhysicalKey.BracketLeft, Ctrl | Shift); })));
            Equal("rea", Order(await Marked(async w => { await Three(w); await Stroke(w, PhysicalKey.BracketLeft, Ctrl); await Stroke(w, PhysicalKey.BracketRight, Ctrl); })));
            Equal("rea", Order(await Marked(async w => { await Three(w); await Stroke(w, PhysicalKey.BracketLeft, Ctrl | Shift); await Stroke(w, PhysicalKey.KeyZ, Ctrl); })), "undo");
        });
    }
}
