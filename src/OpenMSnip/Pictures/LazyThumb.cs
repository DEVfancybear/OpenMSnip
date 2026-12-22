using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Services;
using OpenMSnip.Shelf;

namespace OpenMSnip.Pictures;

/// <summary>
/// The small picture on a card of a long list. It is read when the card comes into view and let go when the card leaves,
/// so a list of any length holds only what is seen. "id" says which picture it is.
/// </summary>
public sealed class LazyThumb(object id, Func<Task<Bitmap?>> load, int side, string css, bool cover) : Component
{
    /// <summary>Whole pictures are read for the small ones, so few at a time.</summary>
    static readonly SemaphoreSlim s_readers = new(2);
    static int s_held;
    readonly object _id = id;
    Bitmap? _image;
    bool _gone;

    /// <summary>How many small pictures are in memory now.</summary>
    internal static int Held => s_held;

    protected override bool PropsEqual(Component other) => other is LazyThumb t && Equals(t._id, _id);
    /// <summary>Only another picture needs another card, which reads its own. A new build of the list keeps this one.</summary>
    protected override bool CanAdoptProps(Component other) => PropsEqual(other);

    protected override void OnMount() => Controls.Ui.Run("thumb", async () =>
    {
        await s_readers.WaitAsync();
        try
        {
            if (_gone || await load() is not { } image) return;
            var small = await Task.Run(() => Reduce(image, side));
            if (_gone) return;
            _image = small;
            s_held++;
            Invalidate();
        }
        finally { s_readers.Release(); }
    });

    protected override void OnUnmount()
    {
        _gone = true;
        if (_image is null) return;
        s_held--;
        PicturePainter.Release(_image);
        _image = null;
    }

    static Bitmap Reduce(Bitmap image, int side)
    {
        float scale = MathF.Min(1, (float)side / Math.Max(image.Width, image.Height));
        return scale == 1 ? image : image.Resize(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
    }

    protected override Node Build() => Thumb.Node(_image, css, cover);
}
