using System.Globalization;
using AwAUI;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Capture;

/// <summary>The card with the shortcuts for what is possible right now. It keeps out of the way of everything else.</summary>
public sealed partial class CaptureView
{
    const float TipRow = 26;
    Rect _tipsBox;
    Rect NearPointer => new(_mouse.X - 40, _mouse.Y - 40, 80, 80);

    char KeyOf(CanvasAction action) => char.ToUpperInvariant(CanvasKeys.Key(Config.CanvasKeyOverrides, action));

    List<(string Keys, string What)> TipRows()
    {
        string K(params ReadOnlySpan<CanvasAction> actions)
        {
            var keys = new string[actions.Length];
            for (int i = 0; i < keys.Length; i++) keys[i] = KeyOf(actions[i]).ToString();
            return string.Join(" / ", keys);
        }
        if (_session.Immediate is not null)
            return [(L.T("Drag / click"), L.T("Choose the region or the element")), (K(CanvasAction.Eraser, CanvasAction.SnapWindow), L.T("Last region / window below")), (L.T("Wheel / arrows"), L.T("Other element / one pixel")), ("Esc", L.T("Quit capture"))];
        if (_selection is null)
            return
            [
                ($"{KeyOf(CanvasAction.Copy)} / Tab", L.T("Copy the color / its format")), (K(CanvasAction.Caliper, CanvasAction.CopyCoordinates), L.T("Pixel ruler / copy the position")),
                (K(CanvasAction.RelativeCoordinates, CanvasAction.ToggleMagnifier), L.T("Relative position / magnifier")), (K(CanvasAction.Pin, CanvasAction.QuickSave), L.T("Pin / save at once")),
                (K(CanvasAction.Ocr, CanvasAction.Translate), L.T("Recognize text / translate")), (K(CanvasAction.LongShot, CanvasAction.Record), L.T("Scrolling screenshot / record")),
                (K(CanvasAction.Eraser, CanvasAction.SnapWindow), L.T("Last region / window below")), (L.T("Wheel / arrows"), L.T("Other element / one pixel")), (K(CanvasAction.ToggleAutoSnap), L.T("Detect windows: on / off")),
            ];
        return
        [
            ($"Enter / {KeyOf(CanvasAction.Copy)}", L.T("Copy to clipboard")), (K(CanvasAction.Pin, CanvasAction.QuickSave), L.T("Pin / save")),
            (K(CanvasAction.Rect, CanvasAction.Arrow, CanvasAction.Pen, CanvasAction.Text, CanvasAction.Mosaic), L.T("Drawing tools")), (L.T("Wheel / Ctrl+Z"), L.T("Size of the tool / undo")),
            (K(CanvasAction.Ocr, CanvasAction.Translate), L.T("Recognize text / translate")), (K(CanvasAction.LongShot, CanvasAction.Record), L.T("Scrolling screenshot / record")),
            ($"Esc / {KeyOf(CanvasAction.Cancel)}", L.T("One step back / quit")),
        ];
    }

    /// <summary>The first place that is free: a corner of the screen, a dark area beside the region, or a corner inside it.</summary>
    Rect? PlaceTips(Size card, Rect? selection)
    {
        const float edge = 18, inset = 12;
        var taken = new List<Rect>();
        void Take(Rect r) { if (!r.IsEmpty) taken.Add(r.Inflate(8)); }
        foreach (var box in (ReadOnlySpan<Rect>)[_barsBox, _pillsBox, _modesBox]) Take(box);
        if (_hasMouse) taken.Add(NearPointer);
        if (selection is { } s) { Take(SizeLabel(s)); foreach (var code in _codePlaces) Take(code); }
        bool Free(float x, float y, bool outside, out Rect place)
        {
            var r = place = new Rect(x, y, card.Width, card.Height);
            return x >= 0 && y >= 0 && r.Right <= Bounds.Width && r.Bottom <= Bounds.Height && !taken.Any(t => !t.Intersect(r).IsEmpty) && !(outside && selection is { } region && !region.Inflate(8).Intersect(r).IsEmpty);
        }
        float right = Bounds.Width - edge - card.Width, bottom = Bounds.Height - edge - card.Height;
        foreach (var (x, y) in ((float, float)[])[(edge, bottom), (edge, edge), (right, edge), (right, bottom)]) if (Free(x, y, true, out var place)) return place;
        if (selection is not { } area) return null;
        foreach (var (x, y) in ((float, float)[])[(area.X - inset - card.Width, area.Y), (area.Right + 48, area.Y), (area.X, area.Y - 34 - card.Height), (area.X, area.Bottom + inset)]) if (Free(x, y, true, out var place)) return place;
        foreach (var (x, y) in ((float, float)[])[(area.X + inset, area.Bottom - inset - card.Height), (area.Right - inset - card.Width, area.Bottom - inset - card.Height), (area.X + inset, area.Y + inset), (area.Right - inset - card.Width, area.Y + inset)])
            if (Free(x, y, false, out var place) && place.X > area.X && place.Y > area.Y && place.Right < area.Right && place.Bottom < area.Bottom) return place;
        return null;
    }

    Node? BuildTips()
    {
        var rows = TipRows();
        float keys = rows.Max(r => TextRendering.Layout(r.Keys, 12, Color.White, bold: true).Width) + 16, words = rows.Max(r => TextRendering.Layout(r.What, 12, Color.White).Width) + 4;
        var card = new Size(MathF.Max(204, keys + words + 42), 42 + rows.Count * TipRow);
        if (PlaceTips(card, _selection) is not { } place) { _tipsBox = default; return null; }
        _tipsBox = place;
        var inv = CultureInfo.InvariantCulture;
        return new Div
        {
            Class = "panel tips", Style = string.Create(inv, $"left:{place.X}px;top:{place.Y}px;width:{card.Width}px;height:{card.Height}px"),
            Children =
            [
                new Div { Class = "tips-head", Children = [new Text(L.T("Shortcuts")) { Class = "tips-title" }, new Text(L.T("{0} hides them", KeyOf(CanvasAction.ToggleTips))) { Class = "tips-soft" }] },
                .. rows.Select(r => new Div { Key = r.Keys, Class = "tip-row", Children = [new Div { Class = "tip-keys", Style = string.Create(inv, $"width:{keys}px"), Children = [new Text(r.Keys) { Class = "tip-key" }] }, new Text(r.What) { Class = "tip-text" }] }),
            ],
        };
    }
}
