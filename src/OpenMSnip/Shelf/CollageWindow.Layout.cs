using AwAUI;
using AwAUI.Controls;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Pictures;

namespace OpenMSnip.Shelf;

/// <summary>What the window for joining pictures looks like.</summary>
public sealed partial class CollageView
{
    const float CardStep = 112;

    static readonly (string Name, CollageBackground Value)[] s_backgrounds =
    [
        ("Light gray", CollageBackground.LightGray), ("White", CollageBackground.White), ("Cream", new CollageBackground.Solid(new(250, 245, 237))), ("Dark", CollageBackground.Dark),
        ("Aurora", new CollageBackground.Gradient(CollageGradient.Aurora)), ("Transparent", CollageBackground.None),
    ];
    static readonly (string Name, CollageBackground Value)[] s_moreBackgrounds =
    [
        ("Sky", new CollageBackground.Solid(new(236, 244, 255))), ("Slate", new CollageBackground.Solid(new(30, 41, 59))), ("Black", new CollageBackground.Solid(new(0, 0, 0))),
        ("Sunset", new CollageBackground.Gradient(CollageGradient.Sunset)), ("Mint", new CollageBackground.Gradient(CollageGradient.Mint)), ("Dawn", new CollageBackground.Gradient(CollageGradient.Dawn)), ("Obsidian", new CollageBackground.Gradient(CollageGradient.Obsidian)),
    ];

    /// <summary>The sliders of the spacing are shown although they stand at the values of a named one.</summary>
    bool _custom;
    bool _colors, _over;
    string? _hint;
    (int Id, float From, bool Moved)? _drag;

    protected override string GlobalStyleSheet => """
        .cg { width: 100%; height: 100%; display: flex; flex-direction: row; outline: none; }
        .cg-main { flex: 1; min-width: 0; height: 100%; display: flex; flex-direction: column; }
        .cg-head, .cg-foot { height: 44px; flex-shrink: 0; padding: 0 10px; display: flex; flex-direction: row; align-items: center; gap: 3px; }
        .cg-head { border-bottom: 1px solid var(--aw-border); }
        .cg-title { flex: 1; min-width: 0; padding: 0 6px; font-size: 13px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .cg-stage { position: relative; flex: 1; min-height: 0; width: 100%; display: flex; flex-direction: column; background-color: #80808024; }
        .cg-stage.over { background-color: #3b82f63c; }
        .cg-view { flex: 1; min-height: 0; width: 100%; cursor: pointer; }
        .cg-note { position: absolute; left: 0; top: 0; width: 100%; height: 100%; display: flex; align-items: center; justify-content: center; }
        .cg-list { height: 92px; flex-shrink: 0; padding: 8px 10px; display: flex; flex-direction: row; gap: 8px; overflow-x: auto; border-top: 1px solid var(--aw-border); }
        .cg-item { width: 104px; height: 76px; flex-shrink: 0; padding: 4px; border-radius: 8px; border: 2px solid transparent; background-color: #80808024; cursor: pointer; }
        .cg-item:hover { border-color: #8080808c; }
        .cg-item.on { border-color: #3b82f6; }
        .cg-item.moved { cursor: grabbing; background-color: #3b82f63c; }
        .cg-thumb { width: 92px; height: 64px; }
        .cg-side { width: 272px; flex-shrink: 0; height: 100%; overflow-y: auto; padding: 12px 14px; border-left: 1px solid var(--aw-border); display: flex; flex-direction: column; gap: 6px; }
        .cg-name { font-size: 12px; color: var(--aw-text-muted); margin-top: 6px; }
        .cg-box { width: 100%; }
        .cg-row { display: flex; flex-direction: row; align-items: center; flex-wrap: wrap; gap: 6px; }
        .cg-switch { display: flex; flex-direction: row; align-items: center; justify-content: space-between; margin-top: 6px; }
        .cg-color { width: 28px; height: 28px; border-radius: 8px; border: 2px solid #80808059; cursor: pointer; }
        .cg-color:hover { border-color: #808080b0; }
        .cg-color.on { border-color: #3b82f6; }
        .cg-paint { width: 24px; height: 24px; }
        """;

    void Hint(string? hint) { if (_hint != hint) { _hint = hint; Invalidate(); } }

    protected override Node Build() => _editor is { } editor ? editor : new Div
    {
        Class = "cg", Ref = _root, TabIndex = 0, OnKeyDown = KeyDown,
        OnDragOver = e => { e.Effect = DragDropEffects.Copy; if (!_over) { _over = true; Invalidate(); } }, OnDragLeave = _ => { _over = false; Invalidate(); },
        OnDrop = e => { _over = false; e.Effect = DragDropEffects.Copy; Drop(e.Data); Invalidate(); },
        Children = [new Div { Class = "cg-main", Children = [Header(), Stage(), Cards(), Footer()] }, new Div { Class = "cg-side", Children = [.. Side()] }],
    };

    Node Button(string icon, string tip, Action click, bool enabled = true, string? label = null, string css = "", bool on = false) => Ui.IconButton(icon, tip, _ => click(), on, enabled, Hint, css, label);

    /// <summary>What becomes of the joined picture.</summary>
    Div Header()
    {
        bool any = _sources.Count > 0;
        var size = OutputSize;
        return new Div
        {
            Class = "cg-head", Children =
            [
                new Text(string.Join("  ·  ", new[] { any ? $"{size.Width} × {size.Height} px" : null, _hint }.Where(t => t is not null))) { Class = "cg-title" },
                Button("pen", L.T("Draw on the joined picture"), DrawOnResult, any, _drawing is null ? L.T("Edit") : L.T("Drawn on"), on: _drawing is not null),
                Button("pin", L.T("Pin to desktop"), Pin, any, L.T("Pin")), Button("save", L.T("Save") + " (Ctrl+S)", () => Save(false), any), Button("folder", L.T("Save as…") + " (Ctrl+Shift+S)", () => Save(true), any),
                Button("copy", L.T("Copy") + " (Ctrl+C)", Copy, any, L.T("Copy"), "primary"),
            ],
        };
    }

    Div Stage()
    {
        var children = new NodeList { new DrawingSurface(Paint) { Class = "cg-view", Ref = _surface, AriaLabel = L.T("Joined picture"), OnClick = _ => { _root.Current?.Focus(); ViewResult(); } } };
        if (_sources.Count == 0) children.Add(new Div { Class = "cg-note muted", Children = [new Text(L.T("Drop pictures here, paste them or choose files"))] });
        return new Div { Class = ClassValue.Cx("cg-stage", ("over", _over)), Children = children };
    }

    void Paint(DrawingSurfacePaintContext c)
    {
        if (_preview is not { } picture) return;
        var box = c.ContentBox.Inflate(-14);
        float scale = MathF.Min(1, MathF.Min(box.Width / picture.Image.Width, box.Height / picture.Image.Height)), w = picture.Image.Width * scale, h = picture.Image.Height * scale;
        var place = new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        if (_options.Background is CollageBackground.Transparent) PicturePainter.PaintCheckers(c.DrawingContext, place, c.Scale);
        picture.Paint(c.DrawingContext, place, c.ContentBox, c.Scale);
    }

    Div Cards() => new() { Class = "cg-list", ScrollController = _listScroll, Children = [.. _sources.Select(Card)] };

    Div Card(Source source, int index) => new()
    {
        Key = source.Id, Class = ClassValue.Cx("cg-item", ("on", index == _selected), ("moved", _drag is { Moved: true } d && d.Id == source.Id)), AriaLabel = L.T("Picture {0}", index + 1),
        Children = [Thumb.Node(source.Thumb, "cg-thumb", cover: false)],
        OnPointerDown = e => PressCard(e, source.Id), OnPointerMove = e => DragCard(e, source.Id), OnPointerUp = e => DropCard(e), OnPointerCancel = _ => EndDrag(),
        OnDoubleClick = _ => ViewSource(_sources.FindIndex(s => s.Id == source.Id)),
    };

    /// <summary>What is joined, and what is done with the chosen picture.</summary>
    Div Footer()
    {
        bool chosen = _selected >= 0;
        return new Div
        {
            Class = "cg-foot", Children =
            [
                Button("plus", L.T("Add pictures"), AddFiles, label: L.T("Add")), Button("clipboard", L.T("Add from the clipboard") + " (Ctrl+V)", Paste), Button("history", L.T("Add a recent screenshot"), RecentMenu, Library.History.Items.Count > 0),
                new Div { Class = "sep" },
                Button("pen", L.T("Edit this picture"), () => EditSource(), chosen), Button("more", L.T("More actions"), ShowSourceMenu, chosen),
                Button("chevron-left", L.T("Move to the front"), () => Move(-1), Movable(-1)), Button("chevron-right", L.T("Move to the back"), () => Move(1), Movable(1)), Button("trash", L.T("Remove"), Remove, chosen, css: "danger"),
                new Div { Class = "grow" },
                new Text(L.T("Pictures: {0}", _sources.Count)) { Class = "muted" }, Button("trash", L.T("Remove all pictures"), Clear, _sources.Count > 0, L.T("Clear all"), "danger"),
            ],
        };
    }

    // ---- moving cards ----

    void PressCard(PointerEvent e, int id)
    {
        _root.Current?.Focus();
        int index = _sources.FindIndex(s => s.Id == id);
        if (e.Button == PointerButtons.Right) { _selected = index; Invalidate(); ShowSourceMenu(); return; }
        if (e.Button != PointerButtons.Left) return;
        (_selected, _drag) = (index, (id, e.Position.X, false));
        (e.CurrentTarget as Element)?.SetPointerCapture(e.PointerId);
        Invalidate();
    }

    /// <summary>The card goes to the place under the pointer. The joined picture follows when it is let go.</summary>
    void DragCard(PointerEvent e, int id)
    {
        if (_drag is not { } drag || drag.Id != id || !drag.Moved && MathF.Abs(e.Position.X - drag.From) < 7 || _listScroll.Element is not { } list) return;
        int from = _sources.FindIndex(s => s.Id == id), to = Math.Clamp((int)((e.Position.X - list.GetBoundingRect().X - 10 + _listScroll.OffsetX) / CardStep), 0, _sources.Count - 1);
        if (from < 0 || from == to && drag.Moved) return;
        var source = _sources[from];
        _sources.RemoveAt(from);
        _sources.Insert(to, source);
        (_selected, _drag) = (to, drag with { Moved = true });
        Invalidate();
    }

    void DropCard(PointerEvent e)
    {
        (e.CurrentTarget as Element)?.ReleasePointerCapture(e.PointerId);
        EndDrag();
    }

    void EndDrag()
    {
        bool moved = _drag is { Moved: true };
        _drag = null;
        if (moved) Rearranged();
    }

    // ---- options ----

    static IEnumerable<Node> Choice<T>(string name, (T Value, string Name)[] items, T current, Action<T> set) =>
    [
        new Text(name) { Class = "cg-name" },
        new ComboBox { Class = "cg-box", AriaLabel = name, ItemsSource = items.Select(i => i.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(items, i => Equals(i.Value, current))), SelectedIndexChanged = i => { if (i >= 0 && !Equals(items[i].Value, current)) set(items[i].Value); } },
    ];

    /// <summary>A double click brings the usual value back.</summary>
    static IEnumerable<Node> Range(string name, string unit, int value, int min, int max, int usual, Action<int> set) =>
    [
        new Text($"{name}: {value} {unit}") { Class = "cg-name" },
        new Div { Class = "cg-box", OnDoubleClick = _ => set(usual), Children = [new Slider { AriaLabel = name, Minimum = min, Maximum = max, SmallChange = 1, Value = value, ValueChanged = v => { if ((int)v != value) set((int)v); } }] },
    ];

    IEnumerable<Node> Side()
    {
        var o = _options;
        List<Node> side =
        [
            .. Choice(L.T("Arrangement"), [(CollageLayout.Horizontal, L.T("Side by side")), (CollageLayout.Vertical, L.T("One below the other")), (CollageLayout.Grid, L.T("Grid"))], o.Layout, v => Set(o with { Layout = v })),
            .. o.Layout == CollageLayout.Grid ? Choice(L.T("Columns"), [(0, L.T("Automatic")), (2, "2"), (3, "3"), (4, "4"), (5, "5")], o.Columns, v => Set(o with { Columns = v })) : [],
            .. Choice(L.T("Sizes"), [(CollageFit.Uniform, o.Layout == CollageLayout.Grid ? L.T("Fill equal cells") : L.T("Same height or width")), (CollageFit.Center, L.T("Original, centered")), (CollageFit.Start, L.T("Original, at the start"))], o.Fit, v => Set(o with { Fit = v })),
            .. Choice(L.T("Shape"), [(BackdropAspect.Auto, L.T("Automatic")), (BackdropAspect.Ratio16x9, "16:9"), (BackdropAspect.Ratio4x3, "4:3"), (BackdropAspect.Ratio1x1, "1:1")], o.Aspect, v => Set(o with { Aspect = v })),
        ];
        CollageSpacing? spacing = !_custom && (o.Spacing == CollageSpacing.Flush || o.Spacing == CollageSpacing.Medium || o.Spacing == CollageSpacing.Show) ? o.Spacing : null;
        side.AddRange(Choice<CollageSpacing?>(L.T("Spacing"), [(CollageSpacing.Flush, L.T("Close together")), (CollageSpacing.Medium, L.T("Medium")), (CollageSpacing.Show, L.T("Wide")), (null, L.T("Own values"))], spacing, v => { _custom = v is null; if (v is { } s) Set(o with { Spacing = s }); else Invalidate(); }));
        if (spacing is null)
        {
            side.AddRange(Range(L.T("Space between"), "px", o.Gap, 0, CollageOptions.MaxGap, CollageSpacing.Medium.Gap, v => Set(o with { Gap = v })));
            side.AddRange(Range(L.T("Border"), "px", o.Padding, 0, CollageOptions.MaxPadding, CollageSpacing.Medium.Padding, v => Set(o with { Padding = v })));
            side.AddRange(Range(L.T("Rounded corners"), "px", o.Corner, 0, CollageOptions.MaxCorner, CollageSpacing.Medium.Corner, v => Set(o with { Corner = v })));
        }
        side.AddRange(Backgrounds());
        side.Add(new Div { Class = "cg-switch", Children = [new Text(L.T("Soft shadow")), new ToggleSwitch { AriaLabel = L.T("Soft shadow"), IsChecked = o.Shadow, IsEnabled = o.Background is not CollageBackground.Transparent, IsCheckedChanged = v => { if (v != o.Shadow) Set(o with { Shadow = v }); } }] });
        side.AddRange(Choice(L.T("Labels"), [(CollageBadge.None, L.T("None")), (CollageBadge.Numbers, "1, 2, 3"), (CollageBadge.Letters, "A, B, C"), (CollageBadge.Compare, L.T("Before and after"))], o.Badge, v => Set(o with { Badge = v })));
        side.AddRange(Choice(L.T("Watermark"), [(WatermarkStyle.None, L.T("None")), (WatermarkStyle.Corner, L.T("In the corner")), (WatermarkStyle.Tiled, L.T("Across the picture"))], o.Watermark.Style, v => Set(o with { Watermark = o.Watermark with { Style = v } })));
        if (o.Watermark.Style != WatermarkStyle.None) side.Add(new TextBox { Class = "cg-box", AriaLabel = L.T("Watermark text"), Text = o.Watermark.Text, Watermark = "OpenMSnip", TextChanged = t => { if (t != _options.Watermark.Text) Set(_options with { Watermark = _options.Watermark with { Text = t } }); } });
        side.AddRange(Range(L.T("Size of the result"), "%", o.Percent, CollageOptions.MinPercent, CollageOptions.MaxPercent, 100, SetPercent));
        side.Add(new Div { Class = "cg-row", Children = [.. ((int[])[50, 100, 200]).Select(p => Ui.IconButton("image", L.T("Size {0} %", p), _ => SetPercent(p), o.Percent == p, hover: Hint, label: $"{p} %"))] });
        side.Add(new Div { Class = "cg-row", Children = [Button("retry", L.T("Bring the usual style back"), ResetStyle, label: L.T("Reset"))] });
        return side;
    }

    IEnumerable<Node> Backgrounds()
    {
        var current = _options.Background;
        yield return new Text(L.T("Background")) { Class = "cg-name" };
        yield return new Div { Class = "cg-row", Children = [.. s_backgrounds.Select(Swatch), Button("plus", L.T("More colors"), () => { _colors = !_colors; Invalidate(); }, on: _colors || !Array.Exists(s_backgrounds, b => b.Value == current))] };
        if (!_colors) yield break;
        yield return new Div { Class = "cg-row", Children = [.. s_moreBackgrounds.Select(Swatch)] };
        yield return new ColorView
        {
            Class = "cg-box", IsAlphaEnabled = false, PaletteColors = [], Color = current is CollageBackground.Solid s ? s.Color.ToColor() : Color.White,
            ColorChanged = c => { var next = new CollageBackground.Solid(new((byte)MathF.Round(c.R * 255), (byte)MathF.Round(c.G * 255), (byte)MathF.Round(c.B * 255))); if (next != _options.Background) Set(_options with { Background = next }); },
        };
    }

    Div Swatch((string Name, CollageBackground Value) item) => new()
    {
        Key = item.Name, Class = ClassValue.Cx("cg-color", ("on", item.Value == _options.Background)), Role = Role.Button, AriaLabel = ColorName(item.Name),
        OnClick = _ => Set(_options with { Background = item.Value }), OnPointerEnter = _ => Hint(ColorName(item.Name)), OnPointerLeave = _ => Hint(null),
        Children = [new DrawingSurface(c => PaintSwatch(c, item.Value)) { Class = "cg-paint" }],
    };

    static void PaintSwatch(DrawingSurfacePaintContext c, CollageBackground background)
    {
        var (dc, box) = (c.DrawingContext, c.ContentBox);
        dc.Save();
        dc.ClipRoundRect(new RoundRect(box, 5));
        switch (background)
        {
            case CollageBackground.Solid s: dc.FillRect(box, s.Color.ToColor()); break;
            case CollageBackground.Gradient g: dc.FillRect(box, new LinearGradientBrush(box.TopLeft, new Point(box.Right, box.Bottom), CollageBackground.Stops(g.Colors))); break;
            case CollageBackground.Transparent: PicturePainter.PaintCheckers(dc, box, c.Scale); break;
        }
        dc.Restore();
    }

    static string ColorName(string name) => name switch
    {
        "Light gray" => L.T("Light gray"), "White" => L.T("White"), "Cream" => L.T("Cream"), "Dark" => L.T("Dark"), "Aurora" => L.T("Aurora"), "Transparent" => L.T("Transparent"),
        "Sky" => L.T("Sky blue"), "Slate" => L.T("Slate"), "Black" => L.T("Black"), "Sunset" => L.T("Sunset"), "Mint" => L.T("Mint"), "Dawn" => L.T("Dawn"), _ => L.T("Obsidian"),
    };
}
