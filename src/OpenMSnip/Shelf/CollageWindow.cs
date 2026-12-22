using AwAUI;
using AwAUI.Controls;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>Joins several pictures into one, with a live preview.</summary>
public sealed class CollageView : Component
{
    readonly List<(Bitmap Image, Bitmap Thumb)> _items = [];
    readonly Ref<Element> _surface = new();
    CollageOptions _options = App.Config.Collage;
    Bitmap? _preview;
    int _selected = -1, _version;

    CollageView(IEnumerable<Bitmap> images) { foreach (var i in images) Add(i); }

    public static Window Show(IReadOnlyList<Bitmap> images) => ToolWindow.Show(L.T("Join pictures"), new CollageView(images), new Size(1000, 660), min: new Size(760, 500));

    void Add(Bitmap image)
    {
        float scale = Math.Min(1, 160f / Math.Max(image.Width, image.Height));
        _items.Add((image, scale == 1 ? image : image.Resize(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)))));
    }

    protected override void OnMount() => Refresh();
    protected override void OnUnmount() { _version++; App.Config.Collage = _options; App.SaveConfig(); }

    /// <summary>Draws a small version in the background; only the newest request is shown.</summary>
    void Refresh() => Ui.Run("collage", async () =>
    {
        int version = ++_version;
        Invalidate();
        await Task.Delay(30);
        if (version != _version) return;
        var (images, options) = (_items.Select(i => i.Image).ToList(), _options);
        var preview = images.Count == 0 ? null : await Task.Run(() => Collage.Render(images, options, 1400));
        if (version != _version) return;
        _preview = preview;
        Invalidate();
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    });

    void Set(CollageOptions options) { _options = options; Refresh(); }

    void Move(int by)
    {
        int to = _selected + by;
        if (_selected < 0 || to < 0 || to >= _items.Count) return;
        (_items[_selected], _items[to]) = (_items[to], _items[_selected]);
        _selected = to;
        Refresh();
    }

    void Finish(Func<Bitmap, Task> action) => Ui.Run("collage", async () =>
    {
        if (_items.Count == 0) return;
        var (images, options) = (_items.Select(i => i.Image).ToList(), _options);
        Toast.Show(L.T("Joining…"), ToastKind.Busy);
        await action(await Task.Run(() => Collage.Render(images, options)));
    });

    void AddFiles() => Ui.Run("collage", async () =>
    {
        var type = new AwAUI.Platform.FilePickerFileType(L.T("Pictures"));
        foreach (var p in (string[])["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp"]) type.Patterns.Add(p);
        var options = new AwAUI.Platform.FilePickerOptions { Title = L.T("Add pictures"), AllowMultiple = true };
        options.FileTypes.Add(type);
        var picked = await Application.Current!.Platform.Files.PickFilesAsync(options);
        if (picked.Status != AwAUI.Platform.PickerStatus.Ok || picked.Value is null) return;
        foreach (var f in picked.Value) if (await ImageActions.LoadAsync(f.Path) is { } image) Add(image);
        Refresh();
    });

    protected override string GlobalStyleSheet => """
        .cg { width: 100%; height: 100%; display: flex; flex-direction: row; }
        .cg-main { flex: 1; min-width: 0; height: 100%; padding: 12px; display: flex; flex-direction: column; gap: 10px; }
        .cg-view { flex: 1; min-height: 0; width: 100%; border-radius: 8px; background-color: #80808024; }
        .cg-list { height: 84px; flex-shrink: 0; display: flex; flex-direction: row; gap: 8px; overflow-x: auto; }
        .cg-item { width: 104px; height: 76px; flex-shrink: 0; padding: 4px; border-radius: 8px; border: 2px solid transparent; background-color: #80808024; cursor: pointer; }
        .cg-item.on { border-color: #3b82f6; }
        .cg-thumb { width: 92px; height: 64px; }
        .cg-side { width: 264px; flex-shrink: 0; height: 100%; overflow-y: auto; padding: 14px; border-left: 1px solid var(--aw-border); display: flex; flex-direction: column; gap: 6px; }
        .cg-name { font-size: 12px; color: var(--aw-text-muted); margin-top: 6px; }
        .cg-box { width: 100%; }
        """;

    static IEnumerable<Node> Choice<T>(string name, (T Value, string Name)[] items, T current, Action<T> set) =>
    [
        new Text(name) { Class = "cg-name" },
        new ComboBox { Class = "cg-box", ItemsSource = items.Select(i => i.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(items, i => Equals(i.Value, current))), SelectedIndexChanged = i => { if (i >= 0 && !Equals(items[i].Value, current)) set(items[i].Value); } },
    ];

    static IEnumerable<Node> Range(string name, int value, int max, Action<int> set) =>
        [new Text($"{name}: {value} px") { Class = "cg-name" }, new Slider { Minimum = 0, Maximum = max, Value = value, ValueChanged = v => { if ((int)v != value) set((int)v); } }];

    protected override Node Build()
    {
        var o = _options;
        var side = new List<Node>();
        side.AddRange(Choice(L.T("Arrangement"), [(CollageLayout.Horizontal, L.T("Side by side")), (CollageLayout.Vertical, L.T("One below the other")), (CollageLayout.Grid, L.T("Grid"))], o.Layout, v => Set(o with { Layout = v })));
        if (o.Layout == CollageLayout.Grid) side.AddRange(Choice(L.T("Columns"), [(0, L.T("Automatic")), (2, "2"), (3, "3"), (4, "4"), (5, "5")], o.Columns, v => Set(o with { Columns = v })));
        side.AddRange(Choice(L.T("Sizes"), [(CollageFit.Uniform, L.T("Same height or width")), (CollageFit.Center, L.T("Original, centered")), (CollageFit.Start, L.T("Original, at the start"))], o.Fit, v => Set(o with { Fit = v })));
        side.AddRange(Choice(L.T("Shape"), [(BackdropAspect.Auto, L.T("Automatic")), (BackdropAspect.Ratio16x9, "16:9"), (BackdropAspect.Ratio4x3, "4:3"), (BackdropAspect.Ratio1x1, "1:1")], o.Aspect, v => Set(o with { Aspect = v })));
        side.AddRange(Choice(L.T("Background"), [(CollageBackground.LightGray, L.T("Light gray")), (CollageBackground.White, L.T("White")), (CollageBackground.Dark, L.T("Dark")), (CollageBackground.Gradient, L.T("Gradient")), (CollageBackground.Transparent, L.T("Transparent"))], o.Background, v => Set(o with { Background = v })));
        if (o.Background == CollageBackground.Gradient)
            side.AddRange(Choice(L.T("Gradient"), [(BackdropStyle.OceanAurora, L.T("Ocean")), (BackdropStyle.WarmSunset, L.T("Sunset")), (BackdropStyle.EmeraldMist, L.T("Emerald")), (BackdropStyle.CleanStudio, L.T("Studio")), (BackdropStyle.NoirCarbon, L.T("Carbon"))], o.Gradient, v => Set(o with { Gradient = v })));
        side.AddRange(Range(L.T("Space between"), o.Gap, 80, v => Set(o with { Gap = v })));
        side.AddRange(Range(L.T("Border"), o.Padding, 120, v => Set(o with { Padding = v })));
        side.AddRange(Range(L.T("Rounded corners"), o.Corner, 60, v => Set(o with { Corner = v })));
        side.AddRange(Choice(L.T("Labels"), [(CollageBadge.None, L.T("None")), (CollageBadge.Numbers, "1, 2, 3"), (CollageBadge.Letters, "A, B, C")], o.Badge, v => Set(o with { Badge = v })));
        return new Div
        {
            Class = "cg", Children =
            [
                new Div { Class = "cg-main", Children =
                [
                    new DrawingSurface(Paint) { Class = "cg-view", Ref = _surface },
                    new Div { Class = "cg-list", Children = [.. _items.Select((item, i) =>
                    {
                        var thumb = Thumb.Node(item.Thumb, "cg-thumb", cover: false);
                        return new Div { Class = i == _selected ? "cg-item on" : "cg-item", AriaLabel = L.T("Picture {0}", i + 1), Children = [thumb], OnClick = _ => { _selected = i == _selected ? -1 : i; Invalidate(); } };
                    })] },
                    Ui.Row(
                        Ui.IconButton("plus", L.T("Add pictures"), _ => AddFiles(), label: L.T("Add")),
                        Ui.IconButton("chevron-left", L.T("Move to the front"), _ => Move(-1), enabled: _selected > 0),
                        Ui.IconButton("chevron-right", L.T("Move to the back"), _ => Move(1), enabled: _selected >= 0 && _selected < _items.Count - 1),
                        Ui.IconButton("trash", L.T("Remove"), _ => { _items.RemoveAt(_selected); _selected = -1; Refresh(); }, enabled: _selected >= 0, css: "danger"),
                        new Div { Class = "grow" },
                        Ui.IconButton("pin", L.T("Pin to desktop"), _ => Finish(i => { Toast.Close(); App.Controller.Pins.Pin(i, Native.Displays.UnderCursor().Scale); return Task.CompletedTask; }), label: L.T("Pin")),
                        Ui.IconButton("save", L.T("Save"), _ => Finish(image => ImageActions.QuickSaveAsync(image)), label: L.T("Save")),
                        Ui.IconButton("copy", L.T("Copy"), _ => Finish(i => ImageActions.CopyImageAsync(i, L.T("Copied {0} × {1}", i.Width, i.Height))), css: "primary", label: L.T("Copy"))),
                ] },
                new Div { Class = "cg-side", Children = [.. side] },
            ],
        };
    }

    void Paint(DrawingSurfacePaintContext c)
    {
        if (_preview is not { } image) return;
        var box = c.ContentBox.Inflate(-10);
        float scale = MathF.Min(1, MathF.Min(box.Width / image.Width, box.Height / image.Height)), w = image.Width * scale, h = image.Height * scale;
        c.DrawingContext.DrawImage(image, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h), ImageSampling.Linear);
    }
}
