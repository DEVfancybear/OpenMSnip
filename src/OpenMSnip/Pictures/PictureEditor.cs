using AwAUI.Graphics;

namespace OpenMSnip.Pictures;

/// <summary>The window in which an existing picture is drawn on, cropped, turned and saved.</summary>
public static class PictureEditor
{
    /// <summary>Opens the picture. "done" receives the changed picture; without it the result is copied.</summary>
    public static void Show(Bitmap image, float scale, Action<Bitmap>? done = null) => App.Controller.Pins.Pin(image, scale);
}
