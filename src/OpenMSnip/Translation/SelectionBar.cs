using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>
/// A small bar with actions next to text that was just selected with the mouse in any program. It never takes the keyboard by
/// itself and disappears as soon as the user does something else.
/// </summary>
public sealed class SelectionBar : IDisposable
{
    const int CopyPatience = 350, TerminalPatience = 350;
    /// <summary>How long the bar waits for the pointer, and how long after the pointer left.</summary>
    const int Stay = 4500, StayAfterHover = 1800;

    /// <summary>The left button went down here. The version of the clipboard shows later whether a terminal copied by itself.</summary>
    sealed record Press(int X, int Y, long Time, nint Window, PixelRect Bounds, bool OnText, uint Clipboard);

    /// <summary>The bar on the screen.</summary>
    sealed record Shown(Window Window, BarView View, PixelRect Full, PixelRect Icon, float Scale, ActiveProgram Origin, IDisposable Watch)
    {
        /// <summary>Only the icon is there until the pointer or the keyboard comes to it.</summary>
        public volatile bool Compact;
        public PixelRect Bounds => Compact ? Icon : Full;
        public FloatingMenu? Menu { get; set; }
        /// <summary>The bar has the keyboard, so the keys are for it.</summary>
        public bool Focused { get; set; }
        public bool Covers(int x, int y) => Inside(Bounds, x, y, 0) || Menu is { IsOpen: true } menu && Inside(menu.Bounds, x, y, 0);
    }

    readonly IOtherPrograms _programs = OtherPrograms.Current;
    readonly IDisposable _watch;
    volatile Shown? _shown;
    volatile Press? _press;
    (int X, int Y, long Time) _lastUp;
    (nint Window, SelectionReading.Selected Selection)? _last;
    long _lastControl;
    /// <summary>Counts what the user did, so that a slow answer about an older selection is dropped.</summary>
    int _version, _timer;

    public SelectionBar() => _watch = _programs.Watch(mouse: OnMouse);

    static bool Inside(PixelRect r, int x, int y, int margin) => x >= r.X - margin && y >= r.Y - margin && x < r.X + r.Width + margin && y < r.Y + r.Height + margin;

    // ---- the mouse, on the thread of the hook ----

    void OnMouse(MouseInput m)
    {
        if (m.Kind == MouseKind.Move) return;
        bool onBar = _shown?.Covers(m.X, m.Y) == true;
        if (m.Kind != MouseKind.Up && _shown is not null && !onBar) Ui.Post(Hide);
        switch (m.Kind)
        {
            case MouseKind.Down:
                Interlocked.Increment(ref _version);
                nint window = onBar || m.Button != 0 ? 0 : _programs.WindowAt(m.X, m.Y);
                _press = window == 0 ? null : new Press(m.X, m.Y, Environment.TickCount64, window, _programs.BoundsOf(window), _programs.TextPointer, _programs.Clipboard?.Version ?? 0);
                break;
            case MouseKind.Up when m.Button == 0 && _press is { } press:
                _press = null;
                if (IsSelecting(press, m)) Ui.Post(() => Ui.Run("selection", () => Check(press with { OnText = press.OnText || _programs.TextPointer }, m.X, m.Y)));
                break;
        }
    }

    /// <summary>A drag, or the second or third click at one place, that did not move or resize the window.</summary>
    bool IsSelecting(Press press, MouseInput up)
    {
        long now = Environment.TickCount64, held = now - press.Time;
        bool dragged = Math.Abs(up.X - press.X) + Math.Abs(up.Y - press.Y) >= 8 && held is >= 30 and <= 20_000;
        bool again = now - _lastUp.Time < 700 && Math.Abs(up.X - _lastUp.X) + Math.Abs(up.Y - _lastUp.Y) < 8;
        _lastUp = (up.X, up.Y, now);
        return (dragged || again) && _programs.BoundsOf(press.Window) == press.Bounds;
    }

    // ---- reading ----

    async Task Check(Press press, int x, int y)
    {
        int version = Interlocked.Increment(ref _version);
        var program = _programs.Active;
        if (CaptureSession.IsActive || program.Process == Environment.ProcessId || ProgramKinds.IsSecret(program.Name)) return;
        // Ctrl and the Windows key belong to other actions of the mouse. Alt selects columns in editors and terminals.
        bool terminal = ProgramKinds.IsTerminal(program.Name, program.WindowClass);
        var held = _programs.Modifiers;
        if (held.Has(KeyModifiers.Control) || held.Has(KeyModifiers.Meta) || held.Has(KeyModifiers.Alt) && !terminal && !ProgramKinds.IsEditor(program.Name)) return;

        SelectionReading reading = new SelectionReading.Unknown();
        // Programs need a moment until they know their new selection.
        foreach (int wait in (int[])[40, 80])
        {
            await Task.Delay(wait);
            reading = await SelectionReader.AskAsync(SelectedText.Longest, copy: false);
            if (version != _version || reading is SelectionReading.Secret) return;
            if (reading is not SelectionReading.Selected selection) continue;
            bool fresh = _last is not { } last || last.Window != program.Window || last.Selection.Text != selection.Text || last.Selection.Control != selection.Control;
            _last = (program.Window, selection);
            if (!IsHere(selection.Bounds, fresh, press.OnText, x, y)) continue;
            await Offer(program, selection, x, y, version);
            return;
        }
        // Editors report a small helper of the real text, and programs inside a terminal can show a selection of their own.
        if (reading is SelectionReading.Selected || reading is SelectionReading.Empty && !terminal && !ProgramKinds.IsEditor(program.Name)) return;

        await Task.Delay(125);
        if (version != _version || _programs.Active.Window != program.Window) return;
        var text = terminal ? await CopiedByTerminal(program, press.Clipboard, version)
            : App.Config.SelectionBarCopies && press.OnText && _programs.Modifiers == KeyModifiers.None && ProgramKinds.MayCopy(program.Name, program.WindowClass) ? await BorrowedClipboard.CopyAsync(CopyPatience) : null;
        if (text is null || version != _version) return;
        // Editors copy the whole line when nothing is selected.
        if (ProgramKinds.IsEditor(program.Name) && text.EndsWith('\n') && text.AsSpan().TrimEnd("\r\n").IndexOf('\n') < 0) return;
        await Offer(program, new SelectionReading.Selected(text), x, y, version);
    }

    /// <summary>
    /// Dragging a scroll bar or a window leaves the old selection as it was. An unchanged selection counts only when the mouse
    /// was released next to it, a new one also when the pointer went past the end of the line. When the program does not say
    /// where the text is, the shape of the pointer tells whether it was on text.
    /// </summary>
    static bool IsHere(PixelRect? place, bool fresh, bool onText, int x, int y)
    {
        if (place is not { } p) return fresh || onText;
        return fresh ? y >= p.Y - 80 && y < p.Y + p.Height + 80 : Inside(p, x, y, 24);
    }

    /// <summary>
    /// Some terminals, and programs inside them, copy what is selected. The text is only read, because they wanted it on the
    /// clipboard. A helper such as clip.exe has ended by then, so Windows does not know the owner any more.
    /// </summary>
    async Task<string?> CopiedByTerminal(ActiveProgram program, uint before, int version)
    {
        if (_programs.Clipboard is not { } raw) return null;
        for (int waited = 0; raw.Version == before; waited += 25)
        {
            if (waited >= TerminalPatience || version != _version) return null;
            await Task.Delay(25);
        }
        string? text = null;
        await Task.Run(() => raw.Use(c => { if (c.Owner == program.Process || c.Owner == 0) text = BorrowedClipboard.TextIn(c); }));
        return text is null ? null : SelectedText.WithoutLineEnds(text);
    }

    async Task Offer(ActiveProgram program, SelectionReading.Selected selection, int x, int y, int version)
    {
        if (!selection.Complete || !SelectedText.IsUseful(selection.Text)) return;
        IReadOnlyList<SelectedThing> things = [];
        // A drive that sleeps or is gone answers late.
        try { things = await Task.Run(() => SelectedText.Find(selection.Text)).WaitAsync(TimeSpan.FromMilliseconds(400)); } catch (TimeoutException) { }
        if (version == _version) Show(program, selection, things, x, y);
    }

    // ---- the bar ----

    void Show(ActiveProgram program, SelectionReading.Selected selection, IReadOnlyList<SelectedThing> things, int x, int y)
    {
        Hide();
        var actions = new SelectionActions(program, selection);
        IReadOnlyList<BarButton> context = [.. things.SelectMany(actions.For)], own = [.. App.Config.SelectionBarActions.Select(actions.Named).OfType<BarButton>()];
        var d = Displays.At(x, y);
        float width = BarView.Width(context, own), height = BarView.Height;
        // A single button is as small as the icon.
        bool compact = App.Config.SelectionBarCompact && context.Count + own.Count > 1;
        var place = BarPlacement.Place(x, y, selection.Bounds, (int)((width - BarView.Shadow * 2) * d.Scale), (int)((height - BarView.Shadow * 2) * d.Scale), d.WorkArea, d.Scale, App.Config.SelectionBarPosition);
        var icon = BarPlacement.Icon(place, (int)(BarView.IconSide * d.Scale));
        var bounds = WithShadow(compact ? icon : place, d.Scale);
        // The name of a button must not cover the text either.
        var view = new BarView(context, own, new HoverTip(place, below: selection.Bounds is { } text ? place.Y > text.Y : place.Y > y))
        {
            Compact = compact, Expand = () => { if (_shown is { } shown) Expand(shown); },
            Hovered = on => { if (on) _timer++; else if (_shown?.Focused == false) HideLater(StayAfterHover); }, Close = Hide, More = at => OpenMenu(actions.More(), at), Choices = at => OpenMenu(actions.Copies(), at),
        };
        var window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Selection", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = compact ? new Size(BarView.IconSide + BarView.Shadow * 2, BarView.IconSide + BarView.Shadow * 2) : new Size(width, height), Position = new Point(bounds.X / d.Scale, bounds.Y / d.Scale),
        }) { Content = view };
        window.Show();
        window.SetPhysicalBounds(bounds);
        _shown = new Shown(window, view, place, icon, d.Scale, program, _programs.Watch(key: OnKey, focus: OnFocus)) { Compact = compact };
        HideLater(Stay);

        void OpenMenu(IReadOnlyList<MenuEntry> entries, float at)
        {
            if (_shown is not { } shown) return;
            bool wasOpen = shown.Menu is { IsOpen: true };
            shown.Menu?.Close();
            if (wasOpen) { shown.Menu = null; return; }
            shown.Menu = new FloatingMenu([.. entries.Select(e => e is MenuEntry.Command c ? c with { Run = () => { Hide(); c.Run(); } } : e)], new PixelRect(place.X + (int)(at * d.Scale), place.Y, 1, place.Height),
                shown.View.Hovered, () => { if (_shown == shown && shown.Focused) Focus(shown); });
            if (shown.Focused) shown.Menu.Focus();
        }
    }

    static PixelRect WithShadow(PixelRect r, float scale)
    {
        int shadow = (int)(BarView.Shadow * scale);
        return new PixelRect(r.X - shadow, r.Y - shadow, r.Width + shadow * 2, r.Height + shadow * 2);
    }

    /// <summary>The icon becomes the whole bar.</summary>
    static void Expand(Shown shown)
    {
        if (!shown.Compact) return;
        shown.Compact = false;
        Pins.Placing.Place(shown.Window, WithShadow(shown.Full, shown.Scale), shown.Scale);
        shown.View.Open();
    }

    void HideLater(int after)
    {
        int timer = ++_timer;
        Ui.After(after, () => { if (timer == _timer) Hide(); });
    }

    void Hide()
    {
        if (_shown is not { } shown) return;
        _shown = null;
        _timer++;
        shown.Watch.Dispose();
        shown.Menu?.Close();
        shown.Window.Close();
        if (shown.Focused) _programs.Activate(shown.Origin.Window);
    }

    // ---- the keyboard ----

    static bool IsControl(int key) => key is 0x11 or 0xA2 or 0xA3;
    static bool IsModifier(int key) => IsControl(key) || key is 0x10 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);
    bool _controlDown;

    /// <summary>Ctrl twice moves the keyboard to the bar. Any other key means that the user goes on working.</summary>
    void OnKey(int key, bool down)
    {
        if (_shown is not { Focused: false } shown) return;
        if (!IsModifier(key)) { if (down) Ui.Post(Hide); return; }
        if (!IsControl(key)) { _lastControl = 0; return; }
        // A key that is held down repeats itself.
        if (!down) { _controlDown = false; return; }
        if (_controlDown) return;
        _controlDown = true;
        long now = Environment.TickCount64;
        if (now - _lastControl < 450) Ui.Post(() => Focus(shown));
        _lastControl = now;
    }

    void Focus(Shown shown)
    {
        if (_shown != shown) return;
        shown.Focused = true;
        _timer++;
        Expand(shown);
        shown.Window.ForceForeground();
        shown.View.Focus();
    }

    void OnFocus(nint window) => Ui.Post(() =>
    {
        if (_shown is not { } shown) return;
        var active = _programs.Active;
        if (active.Window != shown.Origin.Window && active.Process != Environment.ProcessId) { shown.Focused = false; Hide(); }
    });

    public void Dispose() { _watch.Dispose(); Hide(); }
}
