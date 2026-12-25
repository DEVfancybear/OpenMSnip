using System.Globalization;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Controls;

/// <summary>Tool buttons and the style row, shared by the overlay and the pin editor.</summary>
public static class AnnotationToolbar
{
    /// <summary>What only some hosts offer in the style row.</summary>
    public sealed record Extras(Action? PickColor = null, bool Picking = false, Action? HidePrivateData = null, bool Hiding = false);

    /// <summary>Tools in one group share a button. The style row below it offers the others, and the button remembers the last choice.</summary>
    static readonly ToolKind[][] s_groups =
    [
        [ToolKind.Rect, ToolKind.Ellipse, ToolKind.Spotlight], [ToolKind.Pen, ToolKind.Highlighter, ToolKind.Line], [ToolKind.Arrow],
        [ToolKind.Text], [ToolKind.Step], [ToolKind.Mosaic, ToolKind.Blur], [ToolKind.Eraser],
    ];
    static readonly ToolKind[] s_last = [.. s_groups.Select(g => g[0])];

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

    /// <summary>Tools with a row of choices carry an arrow.</summary>
    static bool HasChoices(ToolKind tool) => tool is not (ToolKind.Step or ToolKind.Eraser);

    public static Node Separator() => new Div { Class = "sep" };
    static Node Arrow() => new Div { Class = "chev", Children = [Icons.Get("chevron-down", 10)] };

    public static IEnumerable<Node> Tools(AnnotationInteractor ink, Action<string?> hover, bool showKeys = true)
    {
        for (int g = 0; g < s_groups.Length; g++)
        {
            var group = s_groups[g];
            bool active = ink.Tool is { } t && group.Contains(t);
            if (active) s_last[g] = ink.Tool!.Value;
            var shown = s_last[g];
            var tip = string.Join(" / ", group.Select(Name));
            if (showKeys && Action(group[0]) is { } action) tip += $" ({char.ToUpperInvariant(CanvasKeys.Key(App.Config.CanvasKeyOverrides, action))})";
            var button = Ui.IconButton(Icon(shown), tip, _ => ink.ToggleTool(shown), active, hover: hover, css: HasChoices(shown) ? "more" : "");
            if (shown == ToolKind.Step) button.Children = [new Div { Class = "step-icon", Children = [new Text(Math.Min(99, ink.Doc.NextStepNumber()).ToString(CultureInfo.InvariantCulture))] }];
            else if (HasChoices(shown)) button.Children = [Icons.Get(Icon(shown)), Arrow()];
            yield return button;
        }
        yield return Separator();
        yield return Ui.IconButton("undo", L.T("Undo") + " (Ctrl+Z)", _ => ink.Undo(), enabled: ink.Doc.CanUndo, hover: hover);
        yield return Ui.IconButton("redo", L.T("Redo") + " (Ctrl+Y)", _ => ink.Redo(), enabled: ink.Doc.CanRedo, hover: hover);
    }

    static float[] Sizes(ToolKind tool) => tool switch { ToolKind.Text => [16, 25, 40], ToolKind.Mosaic or ToolKind.Blur => [8, 13, 22], _ => [2, 5, 10] };

    /// <summary>Variants of the active group, size and colors. Null when nothing is being drawn or edited.</summary>
    public static Node? StyleRow(AnnotationInteractor ink, Action<string?> hover, Extras? extras = null)
    {
        if (ink.StyledTool is not { } kind) return null;
        var row = new NodeList();
        void Separate() { if (row.Count > 0) row.Add(Separator()); }
        if (ink.Tool is { } tool && s_groups.First(g => g.Contains(tool)) is { Length: > 1 } group)
            foreach (var t in group) row.Add(Ui.IconButton(Icon(t), Name(t), _ => { if (ink.Tool != t) ink.ToggleTool(t); }, ink.Tool == t, hover: hover));
        var style = ink.ShownStyle;
        if (kind == ToolKind.Text)
        {
            row.Add(Ui.IconButton("capsule", L.T("Text background") + $" ({char.ToUpperInvariant(CanvasKeys.Key(App.Config.CanvasKeyOverrides, CanvasAction.TextCapsule))})", _ => ink.ToggleTextBackground(), style.TextCapsule, hover: hover));
            if (ink.Editing is not null || ink.Selected is not null)
                row.Add(Ui.IconButton("leader", L.T("Line from the text to what it is about. You can also drag with the text tool"), _ => ink.ToggleLeader(), ink.HasLeader, hover: hover));
        }
        if (kind == ToolKind.Arrow)
        {
            Separate();
            foreach (var arrow in Enum.GetValues<ArrowStyle>()) row.Add(Ui.IconButton(IconOf(arrow), NameOf(arrow), _ => ink.SetStyle(s => s with { Arrow = arrow }), style.Arrow == arrow, hover: hover));
        }
        if (kind is ToolKind.Arrow or ToolKind.Line)
        {
            Separate();
            row.Add(Ui.IconButton("dashed", L.T("Dashed line"), _ => ink.SetStyle(s => s with { Dashed = !s.Dashed }), style.Dashed, hover: hover));
            if (ink.IsCurve) row.Add(Ui.IconButton("straighten", L.T("Make this line straight. A double click removes a single point"), _ => ink.Straighten(), hover: hover));
        }
        if (kind is ToolKind.Rect or ToolKind.Ellipse)
        {
            Separate();
            foreach (var look in Enum.GetValues<ShapeStyle>()) row.Add(Ui.IconButton(IconOf(look), NameOf(look), _ => ink.SetStyle(s => s with { Shape = look }), style.Shape == look, hover: hover));
        }

        if (kind != ToolKind.Spotlight)
        {
            Separate();
            var (label, value, min, max) = ink.SizeControl;
            var sizes = Sizes(kind);
            for (int i = 0; i < sizes.Length; i++)
            {
                float size = sizes[i];
                row.Add(new Div
                {
                    Class = MathF.Abs(value - size) < 0.6f ? "dot on" : "dot", Role = Role.Button, AriaLabel = $"{label}: {size:0}",
                    Children = [new Div { Class = i switch { 0 => "dot-fill small", 1 => "dot-fill", _ => "dot-fill large" } }],
                    OnPointerDown = e => e.StopPropagation(), OnClick = _ => ink.SetSize(size), OnPointerEnter = _ => hover($"{label}: {size:0}"), OnPointerLeave = _ => hover(null),
                });
            }
            row.Add(new Div
            {
                Class = "size", AriaLabel = label, OnPointerEnter = _ => hover(L.T("{0}: drag, turn the wheel or press [ ]", label)), OnPointerLeave = _ => hover(null),
                Children = [new AwAUI.Controls.Slider { Minimum = min, Maximum = max, SmallChange = 1, Value = value, ValueChanged = v => { if (MathF.Abs((float)Math.Round(v) - value) > 0.1f) ink.SetSize((float)Math.Round(v)); } }],
            });
            row.Add(new Text($"{value:0.#}") { Class = "size-value" });
        }
        if (kind is ToolKind.Mosaic or ToolKind.Blur && extras?.HidePrivateData is { } hide)
        {
            Separate();
            row.Add(Ui.IconButton("shield", L.T("Covers e-mail addresses, phone and card numbers, keys and similar text"), _ => hide(), extras.Hiding, hover: hover, css: "wide", label: L.T("Hide private data")));
        }
        else if (kind == ToolKind.Eraser)
        {
            Separate();
            row.Add(Ui.IconButton("trash", L.T("Removes every mark. Undo brings them back"), _ => ink.Clear(), enabled: !ink.Doc.IsEmpty, hover: hover, css: "wide danger", label: L.T("Clear all")));
        }
        else if (kind is not (ToolKind.Mosaic or ToolKind.Blur or ToolKind.Spotlight))
        {
            Separate();
            foreach (var color in AnnotationStyle.Presets) row.Add(Swatch(color, style.Color == color, () => ink.SetStyle(x => x with { Color = color })));
            if (!AnnotationStyle.Presets.Contains(style.Color)) row.Add(Swatch(style.Color, true, () => { }));
            if (extras?.PickColor is { } pick) row.Add(Ui.IconButton("eyedropper", L.T("Take a color from the screen") + $" ({char.ToUpperInvariant(CanvasKeys.Key(App.Config.CanvasKeyOverrides, CanvasAction.Eyedropper))})", _ => pick(), extras.Picking, hover: hover));
        }
        if (ink.Editing is null && ink.Selected is not null)
        {
            Separate();
            if (ink.Items.Count > 1)
            {
                row.Add(Ui.IconButton("layer-down", L.T("Behind the next mark. With Shift: behind all") + " (Ctrl+[)", e => ink.Reorder(false, e.Modifiers.Has(KeyModifiers.Shift)), enabled: ink.Selected > 0, hover: hover));
                row.Add(Ui.IconButton("layer-up", L.T("In front of the next mark. With Shift: in front of all") + " (Ctrl+])", e => ink.Reorder(true, e.Modifiers.Has(KeyModifiers.Shift)), enabled: ink.Selected < ink.Items.Count - 1, hover: hover));
            }
            row.Add(Ui.IconButton("copy", L.T("Duplicate this mark") + " (Ctrl+D)", _ => ink.DuplicateSelected(), hover: hover));
            row.Add(Ui.IconButton("trash", L.T("Remove this mark") + " (Del)", _ => ink.RemoveSelected(), hover: hover, css: "danger"));
        }
        // While a text is typed, the row changes it and leaves the keyboard focus with it.
        return new Div { Class = "tb row2", Children = row, OnPointerDownCapture = e => { if (ink.Editing is not null) e.PreventDefault(); } };
    }

    static string IconOf(ArrowStyle arrow) => arrow switch { ArrowStyle.Tapered => "arrow-tapered", ArrowStyle.Open => "arrow-open", ArrowStyle.Double => "arrow-double", _ => "arrow-classic" };
    static string NameOf(ArrowStyle arrow) => L.T(arrow switch { ArrowStyle.Tapered => "Growing arrow", ArrowStyle.Open => "Open arrow", ArrowStyle.Double => "Arrow with two heads", _ => "Filled arrow" });
    static string IconOf(ShapeStyle look) => look switch { ShapeStyle.Dashed => "shape-dashed", ShapeStyle.Filled => "shape-filled", _ => "shape-outline" };
    static string NameOf(ShapeStyle look) => L.T(look switch { ShapeStyle.Dashed => "Dashed outline", ShapeStyle.Filled => "Tinted inside", _ => "Outline" });

    static Div Swatch(Color color, bool on, Action click) => new()
    {
        Class = on ? "swatch on" : "swatch", Role = Role.Button, AriaLabel = AnnotationInteractor.Hex(color), Children = [new Div { Class = "swatch-fill", Style = $"background-color:{AnnotationInteractor.Hex(color)}" }],
        OnPointerDown = e => e.StopPropagation(), OnClick = _ => click(),
    };


    /// <summary>Class of a root element whose toolbars follow the setting.</summary>
    public static string Tone => App.Config.DarkTools ? "tone dark" : "tone";

    public static readonly string StyleSheet = Services.Theme.StyleSheet("toolbar.css");
}
