using AwAUI;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Controls;

/// <summary>Tool buttons and the style row, shared by the overlay and the pin editor.</summary>
public static class AnnotationToolbar
{
    /// <summary>Tools in one group share a button. Clicking an active group moves on to its next tool.</summary>
    static readonly ToolKind[][] s_groups =
    [
        [ToolKind.Rect, ToolKind.Ellipse, ToolKind.Spotlight], [ToolKind.Pen, ToolKind.Highlighter, ToolKind.Line], [ToolKind.Arrow],
        [ToolKind.Text], [ToolKind.Step], [ToolKind.Mosaic, ToolKind.Blur], [ToolKind.Eraser],
    ];

    public static string Icon(ToolKind tool) => tool switch
    {
        ToolKind.Rect => "rect", ToolKind.Ellipse => "ellipse", ToolKind.Spotlight => "spotlight", ToolKind.Pen => "pen", ToolKind.Highlighter => "highlighter",
        ToolKind.Line => "line", ToolKind.Arrow => "arrow", ToolKind.Text => "text", ToolKind.Step => "step", ToolKind.Mosaic => "mosaic", ToolKind.Blur => "blur", _ => "eraser",
    };

    public static string Name(ToolKind tool) => L.T(tool switch
    {
        ToolKind.Rect => "Rectangle", ToolKind.Ellipse => "Ellipse", ToolKind.Spotlight => "Spotlight", ToolKind.Pen => "Pen", ToolKind.Highlighter => "Highlighter",
        ToolKind.Line => "Line", ToolKind.Arrow => "Arrow", ToolKind.Text => "Text", ToolKind.Step => "Numbered step", ToolKind.Mosaic => "Mosaic", ToolKind.Blur => "Blur", _ => "Eraser",
    });

    static CanvasAction? Action(ToolKind tool) => tool switch
    {
        ToolKind.Rect => CanvasAction.Rect, ToolKind.Pen => CanvasAction.Pen, ToolKind.Arrow => CanvasAction.Arrow, ToolKind.Text => CanvasAction.Text,
        ToolKind.Step => CanvasAction.Step, ToolKind.Mosaic => CanvasAction.Mosaic, ToolKind.Eraser => CanvasAction.Eraser, _ => null,
    };

    public static IEnumerable<Node> Tools(AnnotationInteractor ink, Action<string?> hover, bool showKeys = true)
    {
        if (ink.Doc.CanUndo || ink.Doc.CanRedo)
        {
            yield return Ui.IconButton("undo", L.T("Undo") + " (Ctrl+Z)", _ => ink.Undo(), enabled: ink.Doc.CanUndo, hover: hover);
            yield return Ui.IconButton("redo", L.T("Redo") + " (Ctrl+Y)", _ => ink.Redo(), enabled: ink.Doc.CanRedo, hover: hover);
            yield return new Div { Class = "sep" };
        }
        foreach (var group in s_groups)
        {
            int active = ink.Tool is { } t ? Array.IndexOf(group, t) : -1;
            var shown = active >= 0 ? group[active] : group[0];
            var tip = string.Join(" / ", group.Select(Name));
            if (showKeys && Action(group[0]) is { } action) tip += $" ({char.ToUpperInvariant(CanvasKeys.Key(App.Config.CanvasKeyOverrides, action))})";
            yield return Ui.IconButton(Icon(shown), tip, _ => ink.ToggleTool(shown), active >= 0, hover: hover);
        }
    }

    /// <summary>Variants of the active group, colors and size. Null when nothing is being drawn or edited.</summary>
    public static Node? StyleRow(AnnotationInteractor ink, Action<string?> hover)
    {
        if (ink.Tool is null && ink.Selected is null) return null;
        var row = new NodeList();
        if (ink.Tool is { } tool && s_groups.First(g => g.Contains(tool)) is { Length: > 1 } group)
        {
            foreach (var t in group) row.Add(Ui.IconButton(Icon(t), Name(t), _ => { if (ink.Tool != t) ink.ToggleTool(t); }, ink.Tool == t, hover: hover));
            row.Add(new Div { Class = "sep" });
        }
        var kind = ink.Tool ?? (ink.Selected is { } i ? ink.Items[i].Tool : ToolKind.Rect);
        var style = ink.Selected is { } s && s < ink.Items.Count ? ink.Items[s].Style : ink.Style;
        if (kind is not (ToolKind.Mosaic or ToolKind.Blur or ToolKind.Eraser or ToolKind.Spotlight))
        {
            foreach (var color in AnnotationStyle.Presets)
                row.Add(new Div
                {
                    Class = "swatch" + (style.Color == color ? " on" : ""), Style = $"background-color:{AnnotationInteractor.Hex(color)}",
                    OnPointerDown = e => e.StopPropagation(), OnClick = _ => ink.SetStyle(x => x with { Color = color }),
                });
            if (!AnnotationStyle.Presets.Contains(style.Color)) row.Add(new Div { Class = "swatch on", Style = $"background-color:{AnnotationInteractor.Hex(style.Color)}" });
            row.Add(new Div { Class = "sep" });
        }
        if (kind == ToolKind.Text) row.Add(Ui.IconButton("rect", L.T("Text background"), _ => ink.SetStyle(x => x with { TextCapsule = !x.TextCapsule }), style.TextCapsule, hover: hover));
        if (kind != ToolKind.Spotlight)
        {
            var (label, value, min, max) = ink.SizeControl;
            row.Add(new Text(label) { Class = "size-label" });
            row.Add(Ui.IconButton("minus", "-  [", _ => ink.AdjustSize(-1), enabled: value > min, hover: hover, css: "small"));
            row.Add(new Text($"{value:0.#}") { Class = "size-value" });
            row.Add(Ui.IconButton("plus", "+  ]", _ => ink.AdjustSize(1), enabled: value < max, hover: hover, css: "small"));
        }
        return new Div { Class = "panel toolbar", Children = row };
    }

    public const string Css = """
        .toolbar { display: flex; flex-direction: row; align-items: center; gap: 2px; padding: 4px 6px; height: 36px; }
        .swatch { width: 18px; height: 18px; margin: 0 2px; border-radius: 9px; border: 2px solid #ffffff40; cursor: pointer; }
        .swatch:hover { border-color: #ffffffa0; }
        .swatch.on { border-color: #ffffff; }
        .size-label { font-size: 12px; color: #a9b1c2; margin: 0 2px; white-space: nowrap; }
        .size-value { font-size: 12px; min-width: 22px; text-align: center; color: #ffffff; }
        .ib.small { min-width: 22px; height: 22px; }
        """;
}
