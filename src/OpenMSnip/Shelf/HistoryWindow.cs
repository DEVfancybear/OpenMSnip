using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>Recent screenshots, newest first.</summary>
public sealed class HistoryView : Component
{
    static Window? s_window;
    string? _hover;

    public static void Show()
    {
        if (s_window is { IsClosed: false } open) { open.ForceForeground(); return; }
        s_window = ToolWindow.Show(L.T("Screenshot history"), new HistoryView(), new Size(820, 560), min: new Size(480, 320));
    }

    protected override void OnMount() => Library.History.Changed += Changed;
    protected override void OnUnmount() => Library.History.Changed -= Changed;
    void Changed() => Ui.Post(Invalidate);

    protected override string GlobalStyleSheet => """
        .hs { width: 100%; height: 100%; display: flex; flex-direction: column; gap: 10px; padding: 12px; }
        .hs-grid { flex: 1; min-height: 0; overflow-y: auto; display: flex; flex-direction: row; flex-wrap: wrap; align-content: flex-start; gap: 10px; }
        .hs-card { position: relative; width: 188px; height: 150px; border-radius: 9px; border: 1px solid var(--aw-border); background-color: #80808014; padding: 6px; display: flex; flex-direction: column; gap: 4px; cursor: pointer; }
        .hs-card:hover { border-color: #3b82f6; }
        .hs-thumb { flex: 1; min-height: 0; width: 100%; }
        .hs-tools { position: absolute; left: 6px; right: 6px; bottom: 6px; display: flex; flex-direction: row; justify-content: space-between; border-radius: 7px; background-color: var(--aw-bg); }
        .hs-empty { flex: 1; display: flex; align-items: center; justify-content: center; }
        """;

    protected override Node Build()
    {
        var items = Library.History.Items;
        return new Div
        {
            Class = "hs", Children =
            [
                Ui.Row(
                    new Text(App.Config.HistoryLimit == 0 ? L.T("The history is turned off in the settings") : L.T("{0} of at most {1} pictures. Double-click to copy.", items.Count, App.Config.HistoryLimit)) { Class = "muted grow" },
                    Ui.IconButton("trash", L.T("Delete all"), _ => Clear(), enabled: items.Count > 0, css: "danger", label: L.T("Delete all"))),
                items.Count == 0 ? new Div { Class = "hs-empty muted", Children = [new Text(L.T("New screenshots appear here"))] } : new Div { Class = "hs-grid", Children = [.. items.Select(Card)] },
            ],
        };
    }

    Node Card(StoredItem item)
    {
        var children = new NodeList { Thumb.Node(Library.Thumbnail(item, Invalidate), "hs-thumb", cover: false), new Text(item.Added.ToString("g")) { Class = "muted" } };
        if (_hover == item.Id)
            children.Add(new Div { Class = "hs-tools", Children =
            [
                Ui.IconButton("copy", L.T("Copy"), _ => Library.Copy(item)), Ui.IconButton("pin", L.T("Pin to desktop"), _ => Library.Pin(item, Displays.UnderCursor().Scale)),
                Ui.IconButton("ocr", L.T("Recognize text"), _ => With(item, i => { App.Controller.RecognizeText(i, false); return Task.CompletedTask; })), Ui.IconButton("save", L.T("Save as…"), _ => With(item, ImageActions.SaveAsAsync)),
                Ui.IconButton("shelf", L.T("Add to shelf"), _ => With(item, async i => { await Library.AddPictureAsync(Library.Shelf, i); Toast.Show(L.T("Added to the shelf")); })),
                Ui.IconButton("trash", L.T("Delete"), _ => Library.History.Remove([item.Id]), css: "danger"),
            ] });
        return new Div
        {
            Key = item.Id, Class = "hs-card", Children = children, AriaLabel = item.Name,
            OnPointerEnter = _ => { _hover = item.Id; Invalidate(); }, OnPointerLeave = _ => { if (_hover == item.Id) { _hover = null; Invalidate(); } },
            OnDoubleClick = _ => Library.Copy(item),
        };
    }

    static void With(StoredItem item, Func<Bitmap, Task> action) => Ui.Run("history", async () => { if (await ImageActions.LoadAsync(item.Path) is { } image) await action(image); });

    static void Clear() => Ui.Run("history", async () =>
    {
        if (await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Delete the whole history?"), L.T("The pictures are deleted from this computer. Saved files stay."), L.T("Delete"), L.T("Cancel"), destructive: true))
            Library.History.Remove(Library.History.Items.Select(i => i.Id));
    });
}
