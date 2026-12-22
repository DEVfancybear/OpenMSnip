using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

/// <summary>The text on a pin can be selected with the mouse. It is only looked for once the pointer is on the pin, by the engine on this computer.</summary>
sealed partial class PinView
{
    /// <summary>Recognizing a larger picture would keep the processor busy for seconds.</summary>
    const long MaxTextPixels = 40_000_000;

    LiveTextView? _text;
    IReadOnlyList<OcrLine> _lines = [];
    bool _asked, _highlight;

    /// <summary>Links are underlined, so the text layer is only there while somebody uses the pin.</summary>
    bool TextVisible => _text is { } text && !Editing && !Cropping && (_hover || text.HasSelection || _highlight);

    internal bool HasText => _text is not null;

    void ForgetText() => (_text, _lines, _asked) = (null, [], false);

    void LookForTextSoon()
    {
        if (!_asked) Ui.After(50, () => { if (_hover) LookForText(); });
    }

    void LookForText()
    {
        var image = _pin.Content.Image;
        if (_asked || Editing || Cropping || (long)image.Width * image.Height > MaxTextPixels) return;
        _asked = true;
        Ui.Run("pin", async () =>
        {
            OcrOutput output;
            // Nobody asked for the text, so a missing language pack is no reason for a message.
            try { output = await OcrService.RecognizeAsync(image, codes: false); }
            catch (Exception e) when (e is not OutOfMemoryException) { Log.Warn("pin", "Looking for text on a pin failed", e); return; }
            if (_pin.Content.Image != image || output.Page.IsEmpty) return;
            _lines = output.Page.Lines;
            _text = new LiveTextView(image) { Overlay = true };
            _text.SelectionChanged += Invalidate;
            _text.SetResult(output);
            Refresh();
        });
    }

    void AddText(NodeList children)
    {
        if (!TextVisible) return;
        var r = ImageRect;
        children.Add(new Div
        {
            // At the border the pin is resized, not the text selected.
            Key = "text", Class = Cx("pin-text", ("pin-through", _cursor != "default")), Style = string.Create(CultureInfo.InvariantCulture, $"left:{r.X}px;top:{r.Y}px;width:{r.Width}px;height:{r.Height}px"), Children = [_text!],
        });
    }

    void PaintLines(DrawingContext dc, Rect r)
    {
        if (!_highlight) return;
        float s = r.Width / _pin.Content.Image.Width;
        foreach (var line in _lines)
        {
            var box = new RoundRect(new Rect(r.X + line.Bounds.X * s, r.Y + line.Bounds.Y * s, line.Bounds.Width * s, line.Bounds.Height * s).Inflate(2), 3);
            dc.FillRoundRect(box, Theme.Accent.WithAlpha(0.16f));
            dc.StrokeRoundRect(box, Theme.Accent.WithAlpha(0.7f), new Stroke(1));
        }
    }

    /// <summary>The commands for the text below the pointer and for the selection.</summary>
    public void AddMenu(PopupMenu menu)
    {
        var text = new PopupMenu();
        _text?.AddMenu(text, _menuAt);
        menu.Submenu(L.T("Text in the picture"), text.Add(L.T("Show where text is"), () => { _highlight = !_highlight; LookForText(); Refresh(); }, _highlight)).Separator();
    }
}
