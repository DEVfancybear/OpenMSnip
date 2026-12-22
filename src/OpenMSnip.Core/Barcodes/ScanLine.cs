using System.Buffers;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>The lengths of the light and dark parts along a line through a picture.</summary>
sealed class ScanLine : IDisposable
{
    const int Block = 16;

    float[] _values = ArrayPool<float>.Shared.Rent(4096), _runs = ArrayPool<float>.Shared.Rent(4096), _places = ArrayPool<float>.Shared.Rent(4096);
    (float Low, float High)[] _ranges = ArrayPool<(float, float)>.Shared.Rent(256);
    int _count;
    bool _backwards;
    float _length;

    public Point Start { get; private set; }
    /// <summary>One step of the line, a pixel long.</summary>
    public Point Step { get; private set; }

    /// <summary>Light, dark, light and so on. The first and the last one are light, and endless when the picture ends there.</summary>
    public ReadOnlySpan<float> Runs => _runs.AsSpan(0, _count);

    public void Dispose()
    {
        ArrayPool<float>.Shared.Return(_values);
        ArrayPool<float>.Shared.Return(_runs);
        ArrayPool<float>.Shared.Return(_places);
        ArrayPool<(float, float)>.Shared.Return(_ranges);
    }

    /// <summary>The place in the picture where a part begins.</summary>
    public Point At(int run)
    {
        float along = run <= 0 ? 0 : run >= _count ? _length : _places[_backwards ? _count - 1 - run : run - 1];
        return new Point(Start.X + Step.X * along, Start.Y + Step.Y * along);
    }

    /// <summary>Turns the line around, for codes that stand on their head.</summary>
    public void Reverse()
    {
        _runs.AsSpan(0, _count).Reverse();
        _backwards = !_backwards;
    }

    public void Trace(GrayPicture picture, Point start, Point step, int length)
    {
        (Start, Step, _backwards, _length, _count) = (start, step, false, length, 0);
        Grow(length);
        var values = _values.AsSpan(0, length);
        if (step is { X: 1, Y: 0 } && start.X >= 0 && start.Y >= 0 && start.X + length <= picture.Width && start.Y < picture.Height) Across(picture, (int)start.Y, (int)start.X, values);
        else
        {
            // The mean of three lines side by side removes noise and keeps the edges.
            float nx = -step.Y, ny = step.X, x = start.X + step.X / 2, y = start.Y + step.Y / 2;
            for (int i = 0; i < values.Length; i++, x += step.X, y += step.Y) values[i] = (2 * picture.At(x, y) + picture.At(x + nx, y + ny) + picture.At(x - nx, y - ny)) / 4;
        }
        Split(values);
    }

    void Grow(int length)
    {
        if (_values.Length < length) { ArrayPool<float>.Shared.Return(_values); _values = ArrayPool<float>.Shared.Rent(length); }
        if (_runs.Length < length + 3) { ArrayPool<float>.Shared.Return(_runs); _runs = ArrayPool<float>.Shared.Rent(length + 3); }
        if (_places.Length < length + 3) { ArrayPool<float>.Shared.Return(_places); _places = ArrayPool<float>.Shared.Rent(length + 3); }
        if (_ranges.Length < length / Block + 1) { ArrayPool<(float, float)>.Shared.Return(_ranges); _ranges = ArrayPool<(float, float)>.Shared.Rent(length / Block + 1); }
    }

    static void Across(GrayPicture picture, int y, int x, Span<float> values)
    {
        ReadOnlySpan<byte> above = picture.Row(Math.Max(0, y - 1))[x..], row = picture.Row(y)[x..], below = picture.Row(Math.Min(picture.Height - 1, y + 1))[x..];
        for (int i = 0; i < values.Length; i++) values[i] = (2 * row[i] + above[i] + below[i]) * 0.25f;
    }

    /// <summary>Finds the edges where the brightness passes the middle between the darkest and the lightest place nearby.</summary>
    void Split(ReadOnlySpan<float> values)
    {
        int blocks = (values.Length + Block - 1) / Block, edges = 0;
        for (int b = 0; b < blocks; b++)
        {
            float low = 255, high = 0;
            foreach (float v in values[(b * Block)..Math.Min(values.Length, (b + 1) * Block)]) (low, high) = (MathF.Min(low, v), MathF.Max(high, v));
            _ranges[b] = (low, high);
        }
        bool dark = false;
        for (int b = 0; b < blocks; b++)
        {
            float low = 255, high = 0;
            foreach (var (l, h) in _ranges.AsSpan(Math.Max(0, b - 2), Math.Min(blocks, b + 3) - Math.Max(0, b - 2))) (low, high) = (MathF.Min(low, l), MathF.Max(high, h));
            if (high - low < 36) continue;
            float middle = (low + high) / 2, margin = (high - low) * 0.08f;
            for (int i = b * Block; i < Math.Min(values.Length, (b + 1) * Block); i++)
            {
                if (dark ? values[i] < middle + margin : values[i] > middle - margin) continue;
                // Go back to where the brightness passed the middle. Between two pixels the edge is a part of the way.
                int j = i;
                while (j > 0 && (dark ? values[j - 1] > middle : values[j - 1] < middle)) j--;
                float at = j == 0 ? 0 : j - 0.5f + (values[j - 1] - middle) / (values[j - 1] - values[j]);
                _places[edges] = edges > 0 ? MathF.Max(at, _places[edges - 1]) : at;
                edges++;
                dark = !dark;
            }
        }
        // The line ends with a light part.
        if (dark) _places[edges++] = values.Length;
        const float endless = 1e6f;
        _runs[0] = edges > 0 && _places[0] > 0 ? _places[0] + endless : endless;
        for (int i = 1; i < edges; i++) _runs[i] = _places[i] - _places[i - 1];
        _runs[edges] = endless;
        _count = edges + 1;
    }
}
