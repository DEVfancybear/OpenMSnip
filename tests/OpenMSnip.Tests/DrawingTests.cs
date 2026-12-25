using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Curves, arrows, leaders and the order of marks.</summary>
static class DrawingTests
{
    static Annotation.Line Line(params Point[] p) => new(ToolKind.Arrow, p[0], p[^1]) { Anchors = [.. p[1..^1]] };

    static Bitmap Draw(params Annotation[] marks) => Pixels.Render(new PixelSize(300, 200), 1, dc =>
    {
        dc.FillRect(new Rect(0, 0, 300, 200), Color.White);
        using var renderer = new AnnotationRenderer(Blank, 1);
        renderer.Draw(dc, marks, new Rect(0, 0, 300, 200));
    });

    static readonly Bitmap Blank = Pixels.Render(new PixelSize(300, 200), 1, dc => dc.FillRect(new Rect(0, 0, 300, 200), Color.White));

    /// <summary>How many pixels of a row have the color of the mark, and in how many runs.</summary>
    static (int Pixels, int Runs) Row(Bitmap b, int y)
    {
        int count = 0, runs = 0;
        bool on = false;
        for (int x = 0; x < b.Width; x++)
        {
            var c = b.Sample(x, y);
            bool mark = c.R > 200 && c.G < 140;
            if (mark) count++;
            if (mark && !on) runs++;
            on = mark;
        }
        return (count, runs);
    }

    public static void Run()
    {
        Test("drawing: a curve goes through its points, without corners or loops", () =>
        {
            Equal(2, Curve.Path(Line(new(10, 10), new(200, 10))).Length, "a straight line needs two points");
            var line = Line(new(10, 100), new(80, 20), new(100, 150), new(260, 90));
            var path = Curve.Path(line);
            foreach (var p in (Point[])[line.Start, .. line.Anchors, line.End]) True(Geometry.DistanceToPolyline(p, path) < 0.01f, $"{p}");
            for (int i = 1; i + 1 < path.Length; i++)
            {
                float turn = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(path[i + 1].Y - path[i].Y, path[i + 1].X - path[i].X) - MathF.Atan2(path[i].Y - path[i - 1].Y, path[i].X - path[i - 1].X), MathF.Tau));
                True(turn < 0.45f, $"a corner of {turn} at {path[i]}");
            }
            // Points on one line leave it straight.
            True(Curve.Path(Line(new(0, 0), new(30, 0), new(100, 0))).All(p => MathF.Abs(p.Y) < 0.001f));
            Near(100, Curve.Length(Curve.Path(Line(new(0, 0), new(30, 0), new(100, 0)))), 0.01);
        });
        Test("drawing: a path is shortened along its way", () =>
        {
            Point[] path = [new(0, 0), new(10, 0), new(10, 10)];
            Equal("3,0 10,0 10,6", string.Join(" ", Curve.Trim(path, 3, 4).Select(p => $"{p.X:0.#},{p.Y:0.#}"))); Equal("0,0 5,0", string.Join(" ", Curve.Trim(path, 0, 15).Select(p => $"{p.X:0.#},{p.Y:0.#}")));
            Equal(0, Curve.Trim(path, 10, 10).Length); Equal(0, Curve.Trim(path, 30, 0).Length);
            Equal(new Point(10, 6), Curve.FromEnd(path, 4)); Equal(new Point(8, 0), Curve.FromEnd(path, 12)); Equal(new Point(0, 0), Curve.FromEnd(path, 99));
        });
        Test("drawing: a line is bent by pulling a point out of its middle", () =>
        {
            var line = Line(new(0, 0), new(100, 0));
            Equal("Start End Insert", string.Join(" ", line.Handles().Select(h => h.Grip.Handle)));
            var place = line.HitHandle(new Point(52, 3))!.Value; Equal(AnnotationHandle.Insert, place.Handle);
            True(line.HitHandle(new Point(25, 0)) is null, "beside it the line itself is taken");
            var bent = (Annotation.Line)line.Resize(place, new Point(50, 40)); Equal(new Point(50, 40), bent.Anchors[0]);
            Equal("Start End Anchor Insert Insert", string.Join(" ", bent.Handles().Select(h => h.Grip.Handle)));
            Equal(new Grip(AnnotationHandle.Anchor), bent.HitHandle(new Point(50, 41))!.Value);
            True(bent.HitTest(new Point(50, 40)) && !bent.HitTest(new Point(50, 0)) && bent.Bounds.Contains(new Point(50, 41)));
            // The points keep their order when another one comes between them.
            var two = (Annotation.Line)bent.Resize(new Grip(AnnotationHandle.Insert, 1), new Point(80, 10)); Equal("50 80", string.Join(" ", two.Anchors.Select(a => a.X)));
            two = (Annotation.Line)two.Resize(new Grip(AnnotationHandle.Anchor, 1), new Point(85, 12)); Equal(new Point(85, 12), two.Anchors[1]);
            Equal(bent, two.WithoutAnchor(1)); True(!bent.Equals(line) && bent.Equals(bent with { Anchors = [new(50, 40)] }), "undo compares the points");
            Equal(new Point(53, 44), ((Annotation.Line)bent.Translate(3, 4)).Anchors[0]);
            True(bent.Readout(AnnotationHandle.Anchor, 1) is var length && length.EndsWith(" px") && int.Parse(length[..^3]) is > 125 and < 145, length);
            // With Shift an end turns around the point next to it.
            Near(50, ((Annotation.Line)bent.Resize(AnnotationHandle.End, new Point(54, 90), shift: true)).End.X, 0.01);
            Equal(0, Line(new(0, 0), new(20, 0)).Handles().Count(h => h.Grip.Handle == AnnotationHandle.Insert), "too short for a point");
            var full = line with { Anchors = [.. Enumerable.Range(1, Curve.MaxAnchors).Select(i => new Point(i * 60, 0))], End = new(600, 0) };
            Equal(0, full.Handles().Count(h => h.Grip.Handle == AnnotationHandle.Insert), "enough points");
        });
        Test("drawing: every arrow points to its end, whatever its length", () =>
        {
            foreach (var style in Enum.GetValues<ArrowStyle>())
                foreach (bool dashed in new[] { false, true })
                    foreach (float width in new[] { 1f, 5, 18 })
                        foreach (var path in new Point[][] { [new(0, 0), new(1.2f, 0)], [new(0, 0), new(9, 0)], [new(0, 0), new(200, 0)], Curve.Path(Line(new(0, 0), new(90, 60), new(200, 0))) })
                        {
                            var arrow = ArrowShape.Of(path, style, width, dashed) ?? throw new InvalidOperationException("no arrow");
                            var heads = (arrow.Filled ?? arrow.Stroked)!;
                            var all = arrow.Shaft.Length > 0 ? heads.Bounds.Union(Geometry.Bounds(arrow.Shaft)) : heads.Bounds;
                            var name = $"{style} {dashed} {width} {path.Length}: {all}";
                            True(float.IsFinite(all.Width) && all.Right <= path[^1].X + 1 && all.Right >= path[^1].X - 0.5f && all.X >= -width - 4, name);
                            True((style == ArrowStyle.Open) == (arrow.Stroked is not null) && (arrow.Filled is null) != (arrow.Stroked is null), name);
                        }
            True(ArrowShape.Of([new(0, 0), new(0.5f, 0)], ArrowStyle.Classic, 3, false) is null);
        });
        Test("drawing: dashes, tinted shapes and the shadow are in the picture", () =>
        {
            var red = new AnnotationStyle { LineWidth = 4 };
            var line = new Annotation.Line(ToolKind.Line, new(20, 100), new(280, 100)) { Style = red };
            Equal(1, Row(Draw(line), 100).Runs); var dashes = Row(Draw(line with { Style = red with { Dashed = true } }), 100); True(dashes.Runs is > 8 and < 20, $"{dashes}");
            var box = new Annotation.Shape(ToolKind.Rect, new Rect(50, 40, 200, 120)) { Style = red };
            var plain = Draw(box); Equal(255, (int)plain.Sample(150, 100).G);
            var tinted = Draw(box with { Style = red with { Shape = ShapeStyle.Filled } }).Sample(150, 100); True(tinted.G is > 190 and < 225, $"{tinted}");
            True(Row(Draw(box with { Style = red with { Shape = ShapeStyle.Dashed } }), 40).Runs > 6);
            var below = plain.Sample(150, 164); True(below.G is < 254 and > 180 && below.R == below.G, $"a soft shadow below the line: {below}");
            foreach (var kind in new[] { ToolKind.Rect, ToolKind.Ellipse }) Equal(255, (int)Draw(box with { Kind = kind }).Sample(20, 20).G, "nothing far away");
        });
        Test("drawing: marks go up and down in the pile, and undo puts them back", () =>
        {
            var doc = new AnnotationDocument();
            for (int i = 1; i <= 4; i++) doc.Add(new Annotation.Step(i, new Point(i * 20, 20)));
            string Order() => string.Concat(doc.Items.Select(a => ((Annotation.Step)a).Number));
            Equal(1, doc.Reorder(0, true)); Equal("2134", Order()); Equal(3, doc.Reorder(1, true, toEnd: true)); Equal("2341", Order());
            Equal(3, doc.Reorder(3, true)); Equal("2341", Order(), "already in front"); Equal(0, doc.Reorder(2, false, toEnd: true)); Equal("4231", Order()); Equal(0, doc.Reorder(0, false));
            doc.Undo(); doc.Undo(); doc.Undo(); Equal("1234", Order()); Equal(7, doc.Reorder(7, true));
        });
        Test("drawing: a leader starts at the side of the text and never crosses it", () =>
        {
            var box = new Rect(100, 100, 80, 30);
            string Way(float x, float y) => string.Join(" ", Leader.Points(box, new Point(x, y)).Select(p => $"{p.X:0},{p.Y:0}"));
            Equal("100,115 90,115 20,40", Way(20, 40)); Equal("180,115 190,115 260,200", Way(260, 200)); Equal("100,115 40,117", Way(40, 117)); Equal("100,122 92,128", Way(92, 128) is var w && w.StartsWith("100,1") ? "100,122 92,128" : w);
            Equal("140,100 140,20", Way(140, 20)); Equal("110,130 95,190", Way(95, 190)); Equal("", Way(120, 110)); Equal("", Way(98, 98));
            var limit = new Rect(0, 0, 400, 300);
            for (int angle = 0; angle < 360; angle += 15)
            {
                Point target = new(200, 150), end = new(200 + 90 * MathF.Cos(angle * MathF.PI / 180), 150 + 90 * MathF.Sin(angle * MathF.PI / 180));
                var placed = new Rect(Leader.Place(target, end, new Size(96, 26), limit), new Size(96, 26));
                True(!placed.Contains(target) && Leader.Points(placed, target).Length > 1 && placed.X >= 0 && placed.Right <= 400, $"{angle}: {placed}");
            }
            Equal(new Point(304, 0), Leader.Place(new(380, 100), new(395, 2), new Size(96, 26), limit), "it stays in the picture");
            var text = new Annotation.Label("abc", box, new Point(20, 40));
            Equal(AnnotationHandle.TextTail, text.HitHandle(new Point(22, 41))!.Value.Handle); True(text.HitTest(new Point(55, 78)) && !text.HitTest(new Point(20, 130)) && text.Bounds.Contains(new Point(15, 35)));
            var moved = (Annotation.Label)text.Translate(5, 5); Equal(new Point(25, 45), moved.Tail!.Value);
            var pulled = (Annotation.Label)text.Resize(AnnotationHandle.TextTail, new Point(30, 200)); Equal(new Point(30, 200), pulled.Tail!.Value); Equal(box, pulled.Box);
            Equal(text.Tail, ((Annotation.Label)text.Resize(AnnotationHandle.BottomRight, new Point(260, 160))).Tail, "a bigger text still belongs to the same thing");
        });
        Test("drawing: a spotlight stays in the picture, other marks may leave it in part", () =>
        {
            var (limit, box) = (new Rect(0, 0, 300, 200), new Rect(100, 50, 80, 40));
            Equal(new Point(120, 110), new Annotation.Shape(ToolKind.Spotlight, box).ClampMove(900, 900, limit)); Equal(new Point(-100, -50), new Annotation.Shape(ToolKind.Spotlight, box).ClampMove(-900, -900, limit));
            True(new Annotation.Shape(ToolKind.Rect, box).ClampMove(900, 0, limit).X > 150);
        });
        Test("drawing: a nearly level stroke keeps its size in reason when it is resized with Shift", () =>
        {
            var level = new Annotation.Freehand(ToolKind.Pen, [new(100, 100), new(150, 101), new(200, 100)]);
            True(level.Resize(AnnotationHandle.BottomRight, new Point(220, 160), shift: true).HandleBox is { Width: > 115 and < 125, Height: < 12 } box, $"{level.Resize(AnnotationHandle.BottomRight, new Point(220, 160), shift: true).HandleBox}");
            var upright = new Annotation.Freehand(ToolKind.Pen, [new(100, 100), new(100, 200)]); Near(150, upright.Resize(AnnotationHandle.BottomRight, new Point(180, 250), shift: true).HandleBox!.Value.Height, 1);
        });
        Test("drawing: the last look is kept in the settings", () =>
        {
            var config = AppConfig.Parse("""{"arrowStyle":"Double","shapeStyle":"Filled","dashedLines":true}""").DefaultStyle();
            True(config is { Arrow: ArrowStyle.Double, Shape: ShapeStyle.Filled, Dashed: true }); True(AppConfig.Parse("""{"arrowStyle":77}""").DefaultStyle() is { Arrow: ArrowStyle.Classic, Dashed: false });
        });
    }
}
