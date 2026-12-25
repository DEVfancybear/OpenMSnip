using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pictures;

/// <summary>The window in which an existing picture is drawn on, cropped, turned and saved.</summary>
public static class PictureEditor
{
    /// <summary>
    /// Opens the picture. "done" receives the changed picture; without it the result is copied. When the user is done
    /// without a change, that is the same picture; going back calls nothing.
    /// </summary>
    public static void Show(Bitmap image, float scale, Action<Bitmap>? done = null)
    {
        AwAUI.UI.Window? window = null;
        var view = new EditorView(new EditRequest(image, scale, L.T("Edit picture")), edited =>
        {
            window!.Close();
            if (edited is null) return;
            if (done is not null) done(edited.Image);
            else Ui.Run("editor", () => ImageActions.CopyImageAsync(edited.Image, L.T("Copied {0} × {1}", edited.Image.Width, edited.Image.Height)));
        });
        var min = new Size(840, 480);
        window = ToolWindow.Show(L.T("Edit picture"), view, SizeFor(image.Size, new Size(0, 136), new Size(900, 560)), min: min);
        LetterKeys.Serve(window);
        window.ClosingRequested += view.Closing;
    }

    /// <summary>A window in which the picture has its real size, up to most of the display. "chrome" is the space for the bars.</summary>
    internal static Size SizeFor(PixelSize picture, Size chrome, Size least)
    {
        const float most = 0.84f, inset = ZoomStage.Inset * 2;
        var d = Displays.UnderCursor();
        float w = MathF.Min(picture.Width / d.Scale + inset + chrome.Width, d.WorkArea.Width / d.Scale * most), h = MathF.Min(picture.Height / d.Scale + inset + chrome.Height, d.WorkArea.Height / d.Scale * most);
        return new Size(MathF.Max(least.Width, w), MathF.Max(least.Height, h));
    }
}
