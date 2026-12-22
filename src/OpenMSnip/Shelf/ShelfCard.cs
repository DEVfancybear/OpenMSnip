using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>One thing on the shelf. The pointer over it and a finished preview change this card only, not the whole shelf.</summary>
/// <param name="order">The place in the selection, from 1, or 0.</param>
sealed class ShelfCard(ShelfView shelf, StoredItem item, int order) : Component
{
    StoredItem _item = item;
    int _order = order;
    bool _hover;
    Point? _pressed;

    protected override bool PropsEqual(Component other) => other is ShelfCard card && card._order == _order && card._item == _item;
    protected override void AdoptProps(Component other) { var card = (ShelfCard)other; (_item, _order) = (card._item, card._order); }

    static string TimeOf(StoredItem item) => item.Added.Date == DateTime.Today ? $"{item.Added:HH:mm}" : $"{item.Added:dd/MM HH:mm}";

    (string Name, string Kind) Caption() => _item switch
    {
        StoredPicture p => (TimeOf(p), Library.SizeOf(p) is { } s ? $"{s.Width}×{s.Height}" : ""),
        StoredFile f => (Path.GetFileNameWithoutExtension(f.Name), Path.GetExtension(f.Name).TrimStart('.').ToUpperInvariant() is { Length: > 0 } type ? type : L.T("Folder")),
        StoredText t => (TimeOf(t), L.T("{0} characters", t.Content.Length)),
    };

    Node Content()
    {
        if (_item is StoredText { Content: var text }) return new Text(text.Length > 220 ? text[..220] : text) { Class = "sh-text" };
        bool picture = Library.IsPicture(_item);
        if (Library.Thumbnail(_item, Invalidate) is { } thumb) return Thumb.Node(thumb, "sh-thumb", cover: picture);
        return new Div { Class = "sh-empty", Children = [Icons.Get(picture ? "image" : Path.HasExtension(_item.Path) ? "file" : "folder", 28)] };
    }

    protected override Node Build()
    {
        // The size is known as soon as the preview is.
        var content = Content();
        var (name, kind) = Caption();
        return new Div
        {
            Class = Cx("sh-card", ("on", _order > 0)), AriaLabel = _item.Name,
            Children =
            [
                content,
                new Div { Class = "sh-foot", Children = [new Text(name) { Class = "sh-name" }, new Text(kind) { Class = "sh-kind" }] },
                _order > 0 ? new Div { Key = "order", Class = "sh-order", Children = [new Text(_order.ToString())] } : null,
                _hover ? new Div { Key = "tools", Class = "sh-tools", Children = Tools() } : null,
                _hover ? new Div { Key = "remove", Class = "sh-remove", Children = [Button("close", L.T("Remove"), Remove, "danger")] } : null,
            ],
            OnPointerEnter = _ => { _hover = true; Invalidate(); },
            OnPointerLeave = e =>
            {
                _hover = false;
                Invalidate();
                // A quick movement leaves the card before a move is reported inside it.
                BeginDrag(e);
            },
            OnClick = e => { if (e.Modifiers.Has(KeyModifiers.Control)) shelf.Choose(_item); else Library.Copy(_item); },
            OnPointerDown = e => { if (e.Button == PointerButtons.Right) ShowMenu(); else if (e.Button == PointerButtons.Left) _pressed = e.Position; }, OnPointerUp = _ => _pressed = null,
            OnPointerMove = e => { if (_pressed is { } at && MathF.Abs(e.Position.X - at.X) + MathF.Abs(e.Position.Y - at.Y) >= 7) BeginDrag(e); },
        };
    }

    // A button that goes away with its card does not hear that the pointer left it.
    Node Button(string icon, string name, Action action, string css = "") => Ui.IconButton(icon, name, _ => { shelf.Hint(null); action(); }, hover: shelf.Hint, css: css);

    NodeList Tools()
    {
        bool picture = Library.IsPicture(_item);
        NodeList tools = [Button("copy", _item is StoredText ? L.T("Copy text") : L.T("Copy"), Copy)];
        tools.Add(picture || _item is StoredText ? Button("pin", L.T("Pin to desktop"), Pin) : Button("folder", L.T("Show in folder"), Reveal));
        if (!picture) return tools;
        tools.Add(Button("pen", L.T("Edit"), Edit));
        tools.Add(Button("ocr", L.T("Recognize text"), Recognize));
        return tools;
    }

    // ---- commands ----

    void Copy() => Library.Copy(_item);
    void Pin() => Library.Pin(_item, Displays.UnderCursor().Scale);
    void Reveal() => ImageActions.Reveal(_item.Path);
    void Remove() => Library.Shelf.Remove([_item.Id]);

    void Edit()
    {
        float scale = Displays.UnderCursor().Scale;
        Library.With(_item, image => { Pictures.PictureEditor.Show(image, scale, done: edited => Ui.Run("shelf", () => Library.KeepAsync(edited))); shelf.Leave(); });
    }

    void Recognize() => Library.With(_item, image => { App.Controller.RecognizeText(image, false); shelf.Leave(); });

    void ShowMenu()
    {
        if (HostWindow is not { } window) return;
        shelf.IsBusy = true;
        try { Menu().Show(window); } finally { shelf.IsBusy = false; }
    }

    PopupMenu Menu()
    {
        var item = _item;
        var menu = new PopupMenu();
        if (Library.IsPicture(item))
            menu.Add(L.T("Show large"), () => { Library.Preview(Library.Shelf.Items, item); shelf.Leave(); }).Separator()
                .Add(L.T("Copy"), Copy).Add(L.T("Pin to desktop"), Pin).Add(L.T("Edit"), Edit).Add(L.T("Recognize text"), Recognize);
        else if (item is StoredText) menu.Add(L.T("Copy text"), Copy).Add(L.T("Pin as a note"), Pin);
        else menu.Add(L.T("Open"), () => Library.Open(item));
        if (item is not StoredText) menu.Add(L.T("Copy the file"), () => Ui.Run("shelf", () => Library.CopyFileAsync(item))).Add(L.T("Show in folder"), Reveal);
        return menu.Separator().Add(L.T("Remove"), Remove);
    }

    void BeginDrag(PointerEvent e)
    {
        if (_pressed is null) return;
        _pressed = null;
        if (e.CurrentTarget is Element source) Ui.Run("shelf", () => DragOut(source));
    }

    async Task DragOut(Element source)
    {
        if (await Library.TransferAsync(shelf.With(_item)) is not { } data) return;
        shelf.IsBusy = true;
        try { await source.StartDragAsync(data); } finally { shelf.IsBusy = false; }
    }
}
