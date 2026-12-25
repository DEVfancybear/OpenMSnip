using AwAUI;
using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Translation;

namespace OpenMSnip.Settings;

/// <summary>The page about text that is selected in other programs, and about what they get when they paste.</summary>
public sealed partial class SettingsView
{
    IEnumerable<Node> Selection()
    {
        var on = C.SelectionBarActions;
        // The buttons that are on come first, in their order on the bar.
        string[] own = [.. on.Where(id => SelectionActions.All.Contains(id) && !SelectionActions.IsContext(id)), .. SelectionActions.All.Where(id => !SelectionActions.IsContext(id) && !on.Contains(id))];
        int shown = own.Count(on.Contains);
        return
        [
            Card(
                Switch(L.T("Show a bar next to selected text"), L.T("Appears after text is selected with the mouse in any program. Press Ctrl twice to use it with the keyboard."), C.SelectionBarEnabled, v => C.SelectionBarEnabled = v),
                Switch(L.T("Also in programs that do not report their selection"), L.T("They are asked for a copy, and the clipboard is put back at once. Never done in terminals, password managers and remote desktops."), C.SelectionBarCopies, v => C.SelectionBarCopies = v, C.SelectionBarEnabled),
                Choice(L.T("Position of the bar"), L.T("It takes the other side where there is no room."), [(BarPosition.Above, L.T("Above the text")), (BarPosition.Below, L.T("Below the text"))], C.SelectionBarPosition, v => C.SelectionBarPosition = v),
                Switch(L.T("Only an icon at first"), L.T("Point at the icon or press Ctrl twice to open the bar."), C.SelectionBarCompact, v => C.SelectionBarCompact = v, C.SelectionBarEnabled)),
            Group(L.T("Buttons on the bar")),
            Card([.. own.Select((id, i) => BarRow(id, i, shown))]),
            Group(L.T("Extra buttons when the text names something")),
            Card([.. SelectionActions.All.Where(SelectionActions.IsContext).Select(id => Switch(SelectionActions.Describe(id).Name, id == "OpenPath" ? L.T("Programs and scripts are only shown in their folder.") : null, on.Contains(id), v => Turn(id, v), C.SelectionBarEnabled))]),
            Group(L.T("Clipboard")),
            Card(Switch(L.T("Adapt copied pictures to the program"), L.T("Chats and documents get the picture, Explorer a file and terminals the path of a file."), C.SmartPaste, v => C.SmartPaste = v)),
        ];
    }

    Div BarRow(string id, int index, int shown)
    {
        var (icon, name) = SelectionActions.Describe(id);
        bool on = index < shown;
        var note = id switch { "Search" => L.T("Sends at most 300 characters to the search engine."), "Polish" or "Explain" => L.T("Needs a language model on the Translation page."), _ => null };
        // An empty bar would only have its menu left.
        var row = Row(name, note,
            on ? Ui.IconButton("chevron-up", L.T("Move {0} forward", name), _ => Move(id, -1), enabled: index > 0) : null, on ? Ui.IconButton("chevron-down", L.T("Move {0} back", name), _ => Move(id, 1), enabled: index < shown - 1) : null,
            new ToggleSwitch { IsChecked = on, IsEnabled = C.SelectionBarEnabled && !(on && shown == 1), IsCheckedChanged = v => Set(() => Turn(id, v)) });
        row.Key = id;
        row.Children = [Icons.Get(icon), .. row.Children!];
        return row;
    }

    static void Turn(string id, bool on)
    {
        C.SelectionBarActions.Remove(id);
        if (on) C.SelectionBarActions.Add(id);
    }

    void Move(string id, int by) => Set(() =>
    {
        // The buttons for links and files have no place in the order.
        var own = C.SelectionBarActions.Where(a => !SelectionActions.IsContext(a)).ToList();
        int from = own.IndexOf(id), to = from + by;
        if (from < 0 || to < 0 || to >= own.Count) return;
        (own[from], own[to]) = (own[to], own[from]);
        C.SelectionBarActions = [.. C.SelectionBarActions.Where(SelectionActions.IsContext), .. own];
    });
}
