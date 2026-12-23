using System.Globalization;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Ocr;
using OpenMSnip.Services;

namespace OpenMSnip.Pictures;

/// <summary>Text in the picture can be selected with the mouse once the user has asked for it. The engine on this computer reads it.</summary>
public sealed partial class ViewerView
{
    LiveTextView? _text;
    /// <summary>Stays on for the next pictures.</summary>
    bool _selecting;

    internal LiveTextView? Text => _text;

    void ToggleText()
    {
        _selecting = !_selecting;
        ReadText();
        Invalidate();
    }

    /// <summary>Forgets the text of the last picture and looks for that of the new one.</summary>
    void ReadText()
    {
        if (_text is not null)
        {
            _text = null;
            _surface.Refresh();
            // The keyboard focus must not go away with the text.
            _root.Current?.Focus();
        }
        if (!_selecting || _image is not { } image) return;
        Ui.Run("viewer", async () =>
        {
            var output = await OcrService.RecognizeAsync(image);
            if (_closed || !_selecting || !ReferenceEquals(image, _image)) return;
            if (output.Page.IsEmpty && output.Codes.Count == 0) { Toast.Show(L.T("No text was found"), ToastKind.Info); return; }
            _text = new LiveTextView(image) { Overlay = true };
            _text.SetResult(output);
            _surface.Refresh();
        });
    }

    /// <summary>Lies exactly over the picture, so that it is zoomed and moved with it.</summary>
    Div? TextLayer()
    {
        if (_text is null) return null;
        var place = _surface.Stage.Place;
        return new Div { Key = "text", Class = "pv-text", Style = string.Create(CultureInfo.InvariantCulture, $"left:{place.X}px;top:{place.Y}px;width:{place.Width}px;height:{place.Height}px"), Children = [_text] };
    }

    /// <summary>With text chosen, the keys for copying, choosing everything and going back are meant for it.</summary>
    bool TextKey(PhysicalKey key, bool ctrl)
    {
        if (_text is not { } text) return false;
        switch (key)
        {
            case PhysicalKey.KeyA when ctrl: text.SelectAll(); return true;
            case PhysicalKey.KeyC when ctrl && text.HasSelection: ImageActions.CopyText(text.SelectedText); return true;
            case PhysicalKey.Escape when text.HasSelection: text.ClearSelection(); return true;
            default: return false;
        }
    }
}
