using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>A table inside a page: its cells row by row, and the places of the cells where nothing was recognized.</summary>
public sealed record OcrTable(List<string[]> Rows, List<Rect> Empty)
{
    const int MostColumns = 12, MostEmpty = 48;

    readonly record struct Cell(string Text, Rect Bounds);

    /// <summary>The longest run of rows that line up as at least 2 × 2 cells. Other text may stand above and below it.</summary>
    public static OcrTable? Find(OcrPage page)
    {
        var lines = OcrText.Rows(page.Lines);
        List<List<Cell>> rows = [with(capacity: lines.Count)];
        foreach (var row in lines) rows.Add(Cells(row));
        var (from, to) = LongestBand(rows);
        if (to - from < 2) return null;
        // Two columns of long lines are text and not a table.
        if (OcrText.SplitColumns([.. lines[from..to].SelectMany(r => r)]) is not null) return null;
        rows = rows[from..to];
        float height = page.Lines.Average(l => l.Bounds.Height);
        return Columns(rows, height) is { } columns ? Fill(rows, columns, height) : null;
    }

    /// <summary>Joins the words of a row to cells. Word gaps matter here: a recognizer often returns a whole table row as one line.</summary>
    static List<Cell> Cells(List<OcrLine> row)
    {
        List<Cell> cells = [];
        List<string> words = [];
        Rect bounds = default;
        foreach (var line in row) foreach (var word in line.Words)
        {
            if (words.Count > 0 && word.Bounds.X - bounds.Right >= MathF.Max(2, MathF.Min(bounds.Height, word.Bounds.Height) * 1.15f)) Close();
            bounds = words.Count == 0 ? word.Bounds : OcrText.Union(bounds, word.Bounds);
            words.Add(word.Text);
        }
        if (words.Count > 0) Close();
        return cells;
        void Close() { cells.Add(new Cell(OcrText.Join(words), bounds)); words.Clear(); }
    }

    /// <summary>Rows with several cells that follow each other closely. One row with a single cell may stand between them.</summary>
    static (int From, int To) LongestBand(List<List<Cell>> rows)
    {
        (int From, int To) best = default;
        int from = -1, last = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Count < 2) continue;
            bool goesOn = last >= 0 && i - last <= 2 && Close(rows[last], rows[last + 1]) && Close(rows[i - 1], rows[i]);
            if (!goesOn) from = i;
            last = i;
            if (i + 1 - from > best.To - best.From) best = (from, i + 1);
        }
        return best;

        static bool Close(List<Cell> above, List<Cell> below)
        {
            float bottom = 0, top = float.MaxValue, height = 0;
            foreach (var c in above) (bottom, height) = (MathF.Max(bottom, c.Bounds.Bottom), MathF.Max(height, c.Bounds.Height));
            foreach (var c in below) (top, height) = (MathF.Min(top, c.Bounds.Y), MathF.Max(height, c.Bounds.Height));
            return top - bottom <= height * 3;
        }
    }

    /// <summary>The columns from left to right. The rows with the most cells decide, so that a wide title does not join two columns.</summary>
    static List<(float Start, float End)>? Columns(List<List<Cell>> rows, float height)
    {
        List<(float Start, float End, int Cells)> columns = [];
        foreach (var row in rows.OrderByDescending(r => r.Count)) foreach (var cell in row)
        {
            int first = columns.FindIndex(c => cell.Bounds.X < c.End && cell.Bounds.Right > c.Start), last = columns.FindLastIndex(c => cell.Bounds.X < c.End && cell.Bounds.Right > c.Start);
            if (first != last) continue;
            if (first < 0)
            {
                // A short number beside a wide title still belongs to its column.
                int near = Nearest(columns, cell.Bounds);
                if (near < 0 || Distance(columns[near], cell.Bounds) > height * 1.5f || row.Count(c => Nearest(columns, c.Bounds) == near) > 1)
                {
                    int at = columns.FindIndex(c => c.Start > cell.Bounds.X);
                    columns.Insert(at < 0 ? columns.Count : at, (cell.Bounds.X, cell.Bounds.Right, 1));
                    continue;
                }
                first = near;
            }
            var (start, end, cells) = columns[first];
            columns[first] = (MathF.Min(start, cell.Bounds.X), MathF.Max(end, cell.Bounds.Right), cells + 1);
        }
        return columns.Count is >= 2 and <= MostColumns && columns.Count(c => c.Cells >= 2) >= 2 ? [.. columns.Select(c => (c.Start, c.End))] : null;

        static int Nearest(List<(float Start, float End, int Cells)> columns, Rect cell)
        {
            int best = -1;
            for (int i = 0; i < columns.Count; i++) if (best < 0 || Distance(columns[i], cell) < Distance(columns[best], cell)) best = i;
            return best;
        }
        static float Distance((float Start, float End, int) column, Rect cell) => MathF.Max(0, MathF.Max(column.Start - cell.Right, cell.X - column.End));
    }

    static OcrTable Fill(List<List<Cell>> rows, List<(float Start, float End)> columns, float height)
    {
        List<string[]> texts = [with(capacity: rows.Count)];
        List<Rect> empty = [];
        foreach (var row in rows)
        {
            var cells = new string[columns.Count];
            Array.Fill(cells, "");
            float top = float.MaxValue, bottom = 0;
            foreach (var cell in row)
            {
                int column = 0;
                for (int i = 1; i < columns.Count; i++) if (Overlap(columns[i], cell.Bounds) > Overlap(columns[column], cell.Bounds)) column = i;
                cells[column] = cells[column].Length == 0 ? cell.Text : cells[column] + " " + cell.Text;
                (top, bottom) = (MathF.Min(top, cell.Bounds.Y), MathF.Max(bottom, cell.Bounds.Bottom));
            }
            texts.Add(cells);
            for (int i = 0; i < cells.Length && empty.Count < MostEmpty; i++)
            {
                if (cells[i].Length > 0) continue;
                // The place reaches half the way to the neighbours, but not into a wide cell of this row.
                float left = i == 0 ? columns[0].Start - height / 2 : (columns[i - 1].End + columns[i].Start) / 2, right = i == cells.Length - 1 ? columns[i].End + height / 2 : (columns[i].End + columns[i + 1].Start) / 2;
                foreach (var cell in row) if (cell.Bounds.X < (left + right) / 2) left = MathF.Max(left, cell.Bounds.Right + 1); else right = MathF.Min(right, cell.Bounds.X - 1);
                if (right - left >= 4) empty.Add(new Rect(left, top - height * 0.2f, right - left, bottom - top + height * 0.4f));
            }
        }
        return new OcrTable(texts, empty);

        // Without an overlap, the distance decides.
        static float Overlap((float Start, float End) column, Rect cell) => MathF.Min(column.End, cell.Right) - MathF.Max(column.Start, cell.X);
    }

    /// <summary>Whether something is drawn at a place, so that asking the recognizer again is worth it.</summary>
    public static bool HasInk(Bitmap image, PixelRect place)
    {
        int marks = 0;
        var paper = image.Sample(place.X, place.Y).Luma;
        for (int y = place.Y; y < place.Bottom; y++) for (int x = place.X; x < place.Right; x++) if (Math.Abs(image.Sample(x, y).Luma - paper) > 48 && ++marks >= 5) return true;
        return false;
    }
}
