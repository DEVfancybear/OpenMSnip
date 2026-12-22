using AwAUI.Controls;
using AwAUI.Platform;
using AwAUI.UI;

namespace OpenMSnip.Controls;

/// <summary>A long list with a search box. It fills the element that contains it, and only the visible rows exist.</summary>
/// <param name="find">Returns the rows for the text in the search box, which is empty at first.</param>
/// <param name="close">Called for Esc.</param>
public sealed class SearchList(Func<string, IReadOnlyList<SearchList.Item>> find, string current, string placeholder, string nothing, Action<string> choose, Action close) : Component
{
    /// <param name="Note">Smaller, at the right.</param>
    public sealed record Item(string Value, string Name, string Note = "");

    sealed record Row(Item Item, bool At);

    const int RowHeight = 30;

    readonly Ref<Element> _input = new();
    readonly ScrollController _scroll = new();
    static readonly Func<object?, object> s_key = r => ((Row)r!).Item.Value;
    Func<object?, Node>? _show;
    IReadOnlyList<Item> _items = [];
    string _query = "";
    int _at;

    protected override void OnMount()
    {
        _items = find("");
        _at = Math.Max(0, _items.Index().FirstOrDefault(i => i.Item.Value == current).Index);
        Ui.FocusWhenReady(_input);
        Invalidate();
        Root!.RequestAfterLayout(() => Ui.Post(Reveal));
    }

    void Search(string query)
    {
        (_query, _items, _at) = (query, find(query), 0);
        Invalidate();
        _scroll.JumpTo(0, 0);
    }

    /// <summary>Asks for the rows again, for a source that has got more of them.</summary>
    public void Refresh() { _items = find(_query); _at = Math.Clamp(_at, 0, Math.Max(0, _items.Count - 1)); Invalidate(); }

    void Reveal()
    {
        double height = _scroll.ViewportSize.Height, top = _at * RowHeight;
        if (height > 0 && (top < _scroll.OffsetY || top + RowHeight > _scroll.OffsetY + height)) _scroll.JumpTo(0, Math.Max(0, top - height / 2));
    }

    void KeyDown(KeyEvent e)
    {
        if (e.IsComposing) return;
        int page = Math.Max(1, (int)(_scroll.ViewportSize.Height / RowHeight) - 1);
        int step = e.PhysicalKey switch { PhysicalKey.ArrowDown => 1, PhysicalKey.ArrowUp => -1, PhysicalKey.PageDown => page, PhysicalKey.PageUp => -page, _ => 0 };
        if (step != 0 && _items.Count > 0) { _at = Math.Clamp(_at + step, 0, _items.Count - 1); Invalidate(); Reveal(); }
        else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter) { if (_at < _items.Count) choose(_items[_at].Value); }
        else if (e.PhysicalKey == PhysicalKey.Escape) close();
        else return;
        e.PreventDefault();
        e.StopPropagation();
    }

    protected override string GlobalStyleSheet => """
        .sl { width: 100%; height: 100%; min-height: 0; display: flex; flex-direction: column; gap: 6px; padding: 8px; }
        .sl-search { width: 100%; height: 30px; flex-shrink: 0; padding: 0 9px; font-size: 13px; color: var(--aw-text); background-color: var(--aw-control); border: 1px solid var(--aw-border); border-radius: 7px; }
        .sl-search:focus { border-color: var(--aw-accent); outline: none; }
        .sl-list { flex: 1; min-height: 0; }
        .sl-rows { height: 100%; }
        .sl-row { width: 100%; height: 30px; padding: 0 9px; border-radius: 6px; display: flex; flex-direction: row; align-items: center; gap: 8px; cursor: pointer; }
        .sl-row:hover, .sl-row.at { background-color: #8080802e; }
        .sl-row.on { color: var(--aw-accent); }
        .sl-name { flex: 1; min-width: 0; font-size: 13px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .sl-note { max-width: 150px; font-size: 11.500px; color: var(--aw-text-muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        """;

    protected override Node Build() => new Div
    {
        Class = "sl", OnKeyDownCapture = KeyDown, Children =
        [
            new Input { Ref = _input, Class = "sl-search", Value = _query, Placeholder = placeholder, AriaLabel = placeholder, OnInput = e => Search(e.Value) },
            _items.Count == 0 ? new Text(nothing) { Class = "muted" } : new Div { Class = "sl-list", Children =
            [
                new ItemsRepeater { Class = "sl-rows", ItemsSource = Rows(), ItemHeight = RowHeight, Overscan = 4, ScrollController = _scroll, ItemKey = s_key, ItemTemplate = _show ??= r => Show((Row)r!) },
            ] },
        ],
    };

    List<Row> Rows()
    {
        List<Row> rows = [with(capacity: _items.Count)];
        foreach (var item in _items) rows.Add(new Row(item, rows.Count == _at));
        return rows;
    }

    Node Show(Row row) => new Div
    {
        Class = ClassValue.Cx("sl-row", ("at", row.At), ("on", row.Item.Value == current)), Role = Role.Option, AriaLabel = row.Item.Name, OnClick = e => { e.StopPropagation(); choose(row.Item.Value); },
        Children = [new Text(row.Item.Name) { Class = "sl-name" }, new Text(row.Item.Note) { Class = "sl-note" }],
    };
}
