using System.Globalization;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Capture;

/// <summary>The second row of the bars: settings of the region and the folders to save in.</summary>
public sealed partial class CaptureView
{
    void TogglePanel(Panel panel)
    {
        _saveMenu = false;
        _panel = _panel == panel ? Panel.None : panel;
        _percent = null;
        if (_panel == Panel.Backdrop && _backdrop == BackdropStyle.None) _backdrop = BackdropStyle.OceanAurora;
        if (_panel == Panel.Watermark) TurnOnWatermark();
        Refresh();
    }

    void ClosePanel() { (_panel, _percent) = (Panel.None, null); FocusCanvas(); Refresh(); }

    static Node Chip(string label, bool on, Action click) => new Div { Class = on ? "chip on" : "chip", Role = Role.Button, AriaLabel = label, Children = [new Text(label)], OnPointerDown = e => e.StopPropagation(), OnClick = _ => click() };

    static Node Range(string label, double min, double max, double value, Func<double, string> format, Action<double> changed) => new Div
    {
        Class = "slider-row", Children =
        [
            new Text(label) { Class = "size-label" },
            new Div { Style = "width:120px", Children = [new AwAUI.Controls.Slider { AriaLabel = label, Minimum = min, Maximum = max, SmallChange = (max - min) / 50, Value = value, ValueChanged = changed }] },
            new Text(format(value)) { Class = "size-value", Style = "min-width:38px" },
        ],
        OnWheel = e => { e.StopPropagation(); changed(Math.Clamp(value + (e.DeltaY < 0 ? 1 : -1) * (max - min) / 50, min, max)); },
    };

    /// <summary>Enter and Esc leave a text field; Esc closes its panel too. Other keys belong to the field and must not choose a tool.</summary>
    void FieldKey(KeyEvent e, Action<int>? step = null)
    {
        e.StopPropagation();
        if (e.IsComposing) return;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape: e.PreventDefault(); ClosePanel(); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter: e.PreventDefault(); _percent = null; FocusCanvas(); Refresh(); break;
            case PhysicalKey.ArrowUp when step is not null: e.PreventDefault(); step(1); break;
            case PhysicalKey.ArrowDown when step is not null: e.PreventDefault(); step(-1); break;
        }
    }

    // ---- corners ----

    /// <summary>What stands in the field while it is typed, so that a half-typed number is not replaced.</summary>
    string? _percent;

    int CornerPercent => (int)MathF.Round(_radiusRatio * 100);

    void SetCorners(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        _radiusRatio = Config.CornerRadiusRatio = percent / 100f;
        App.SaveConfig();
        Refresh();
    }

    /// <summary>The wheel snaps to square corners and to a full circle at the ends.</summary>
    void StepCorners(int by)
    {
        _percent = null;
        int next = CornerPercent + by;
        SetCorners(by > 0 && next > 98 ? 100 : by < 0 && next < 2 ? 0 : next);
    }

    Node BuildCorners()
    {
        var row = new NodeList
        {
            Range(L.T("Corner radius"), 0, 100, CornerPercent, _ => $"{CornerRadius:0} pt", v => { _percent = null; SetCorners((int)Math.Round(v)); }),
            new Input
            {
                Value = _percent ?? CornerPercent.ToString(CultureInfo.InvariantCulture), Class = "field percent", AriaLabel = L.T("Corner radius in percent"),
                OnInput = e => { _percent = e.Value; if (int.TryParse(e.Value.Trim().TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out int typed)) SetCorners(typed); else Refresh(); },
                OnBlur = _ => { if (_percent is not null) { _percent = null; Invalidate(); } }, OnKeyDown = e => FieldKey(e, StepCorners), OnWheel = e => { e.StopPropagation(); StepCorners(e.DeltaY < 0 ? 2 : -2); },
            },
            new Text("%") { Class = "size-label" },
            Chip(L.T("Reset"), false, () => { _percent = null; SetCorners(0); }),
        };
        return new Div { Class = "tb row2", Children = row };
    }

    // ---- watermark ----

    void SetWatermark(Func<WatermarkConfig, WatermarkConfig> change)
    {
        Config.Watermark = change(Config.Watermark);
        App.SaveConfig();
        TurnOnWatermark();
        Refresh();
    }

    /// <summary>The style that was used last comes back.</summary>
    void TurnOnWatermark() { if (_watermark == WatermarkStyle.None) _watermark = Config.Watermark.Style == WatermarkStyle.None ? WatermarkStyle.Corner : Config.Watermark.Style; }

    void ChooseWatermark(WatermarkStyle style)
    {
        _watermark = style;
        if (style != WatermarkStyle.None) { Config.Watermark = Config.Watermark with { Style = style }; App.SaveConfig(); }
        Refresh();
    }

    void ScaleWatermark(int by) => SetWatermark(w => w with { SizeScale = WatermarkSize.ToScale(WatermarkSize.ToLevel(w.SizeScale) + by) });
    void FadeWatermark(float by) => SetWatermark(w => w with { Opacity = Math.Clamp(w.Opacity + by, 0.15f, 1) });

    Node BuildWatermark()
    {
        var row = new NodeList();
        foreach (var (style, name) in new[] { (WatermarkStyle.None, L.T("None")), (WatermarkStyle.Corner, L.T("Corner")), (WatermarkStyle.Tiled, L.T("Tiled")) })
            row.Add(Chip(name, _watermark == style, () => ChooseWatermark(style)));
        row.Add(new Input
        {
            Value = Config.Watermark.Text, Placeholder = L.T("Watermark text"), AriaLabel = L.T("Watermark text"), Class = "field",
            OnInput = e => SetWatermark(w => w with { Text = e.Value }), OnKeyDown = e => FieldKey(e),
        });
        row.Add(Chip(L.T("Date"), Config.Watermark.IncludeDate, () => SetWatermark(w => w with { IncludeDate = !w.IncludeDate })));
        row.Add(Range(L.T("Opacity"), 0.15, 1, Config.Watermark.Opacity, v => $"{v * 100:0}%", v => SetWatermark(w => w with { Opacity = (float)v })));
        row.Add(Range(L.T("Size"), 1, 100, WatermarkSize.ToLevel(Config.Watermark.SizeScale), v => $"{v:0}", v => SetWatermark(w => w with { SizeScale = WatermarkSize.ToScale((int)Math.Round(v)) })));
        return new Div { Class = "tb row2", Children = row };
    }

    // ---- gradient ----

    Node BuildBackdrop()
    {
        var row = new NodeList { Chip(L.T("None"), _backdrop == BackdropStyle.None, () => { _backdrop = BackdropStyle.None; Refresh(); }) };
        foreach (var style in Enum.GetValues<BackdropStyle>().Skip(1))
            row.Add(new Div
            {
                Class = "grad" + (_backdrop == style ? " on" : ""), Style = $"background-image:linear-gradient(135deg,{string.Join(",", style.Stops().Select(AnnotationInteractor.Hex))})",
                OnClick = _ => { _backdrop = style; Refresh(); },
            });
        row.Add(new Div { Class = "sep" });
        foreach (var (aspect, name) in new[] { (BackdropAspect.Auto, L.T("Auto")), (BackdropAspect.Ratio16x9, "16:9"), (BackdropAspect.Ratio4x3, "4:3"), (BackdropAspect.Ratio1x1, "1:1") })
            row.Add(Chip(name, Config.BackdropAspect == aspect, () => { Config.BackdropAspect = aspect; App.SaveConfig(); Refresh(); }));
        return new Div { Class = "tb row2", Children = row };
    }

    Node BuildPanel() => _panel switch { Panel.Radius => BuildCorners(), Panel.Backdrop => BuildBackdrop(), Panel.Watermark => BuildWatermark(), _ => BuildWindowPanel() };

    // ---- folders ----

    /// <summary>The usual folders of Windows with their names, then the ones that were used last.</summary>
    static IEnumerable<(string Icon, string Name, string Folder)> SaveFolders()
    {
        (string Icon, string Name, string? Folder)[] usual =
        [
            ("window", L.T("Desktop"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)), ("save", L.T("Downloads"), KnownFolders.Downloads),
            ("image", L.T("Pictures"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)), ("folder", L.T("Documents"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
        ];
        HashSet<string> seen = [with(StringComparer.OrdinalIgnoreCase), ImageActions.SaveFolder];
        foreach (var (icon, name, folder) in usual) if (folder is { Length: > 0 } && Directory.Exists(folder) && seen.Add(folder)) yield return (icon, name, folder);
        foreach (var folder in Config.RecentFolders.Take(3)) if (seen.Add(folder)) yield return ("history", folder, folder);
    }

    Node BuildSaveMenu()
    {
        Node MenuItem(string icon, string text, string? key, Action click) => new Div
        {
            Class = "menu-item", Role = Role.Button, AriaLabel = text, OnClick = _ => click(),
            Children = [Icons.Get(icon, 15), new Text(text) { Class = "menu-text" }, key is null ? new Div() : new Text(key) { Class = "menu-key" }],
        };
        var items = new NodeList { MenuItem("folder", ImageActions.SaveFolder, "Ctrl+S", () => Finish(CaptureAction.QuickSave)), new Div { Class = "menu-line" } };
        foreach (var (icon, name, folder) in SaveFolders()) items.Add(MenuItem(icon, name, null, () => Finish(new CaptureCommand.SaveIn(folder))));
        items.Add(new Div { Class = "menu-line" });
        items.Add(MenuItem("save", L.T("Save as…"), "Ctrl+Shift+S", () => Finish(CaptureAction.SaveAs)));
        return new Div { Class = "menu", Children = items };
    }
}
