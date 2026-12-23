using AwAUI;

namespace OpenMSnip.Core;

/// <summary>Finds a place for the small label of each code: near the code, away from the tool bars and from the other labels.</summary>
public static class CodeLabels
{
    public const float Height = 26;
    const float Gap = 6, Edge = 10;

    /// <summary>The same text found twice at one place is one code. Reading order is top to bottom, then left to right.</summary>
    public static List<QrCode> Distinct(IEnumerable<QrCode> codes, int limit = 8)
    {
        var kept = new List<QrCode>();
        foreach (var code in codes)
            if (!kept.Any(k => k.Text == code.Text && k.Bounds.Intersect(code.Bounds) is { IsEmpty: false } both
                && both.Width * both.Height > 0.25f * MathF.Min(k.Bounds.Width * k.Bounds.Height, code.Bounds.Width * code.Bounds.Height))) kept.Add(code);
        return [.. kept.OrderBy(c => MathF.Round(c.Bounds.Center.Y / 24)).ThenBy(c => c.Bounds.X).Take(limit)];
    }

    public static List<Rect> Place(IReadOnlyList<(Rect Code, float Width)> labels, Rect screen, IReadOnlyList<Rect> obstacles)
    {
        var placed = new List<Rect>();
        foreach (var (code, width) in labels)
        {
            float Clamp(float x) => Math.Clamp(x, screen.X + Edge, MathF.Max(screen.X + Edge, screen.Right - width - Edge));
            float left = Clamp(code.Center.X - width / 2), above = code.Y - Gap - Height;
            Rect At(float x, float y) => new(Clamp(x), y, width, Height);
            Rect? Hit(Rect r) => obstacles.Select(o => (Rect?)o.Inflate(3)).Concat(placed.Select(o => (Rect?)o.Inflate(2))).FirstOrDefault(o => !o!.Value.Intersect(r).IsEmpty);
            bool Fits(Rect r) => r.Y >= screen.Y + 4 && r.Bottom <= screen.Bottom - 4 && Hit(r) is null;

            var tries = new List<Rect> { At(left, above) };
            if (Hit(tries[0]) is { } first) { tries.Add(At(first.Right + 1, above)); tries.Add(At(left, first.Y - Height - 4)); }
            tries.Insert(Math.Min(2, tries.Count), At(left, code.Bottom + Gap));
            tries.Add(At(left, code.Y + Gap));
            for (float y = code.Bottom + Gap + Height + 4; y < code.Bottom + Height * 9; y += Height + 4) tries.Add(At(left, y));
            placed.Add(tries.Cast<Rect?>().FirstOrDefault(r => Fits(r!.Value)) ?? At(left, Math.Clamp(code.Y + Gap, screen.Y + 4, screen.Bottom - Height - 4)));
        }
        return placed;
    }
}
