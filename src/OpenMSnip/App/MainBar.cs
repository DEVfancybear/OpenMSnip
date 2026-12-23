using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Pins;
using OpenMSnip.Recording;
using OpenMSnip.Services;

namespace OpenMSnip;

/// <summary>
/// What opens with the program: a toolbar with a named button for every function, in the look of the bar below a capture.
/// It stays above other windows, is never part of a picture, and makes room while something is recorded or counted down.
/// </summary>
sealed class MainBar : Component
{
    public const string Title = "OpenMSnip Toolbar";
    const string PlaceName = "toolbar";
    const float Shadow = 10, Height = 58, Gap = 2, Edge = 6, Grip = 16, Line = 9, Cross = 30;

    static MainBar? s_current;

    /// <param name="Name">The whole name, for the tip and for screen readers. The caption below the icon is shorter.</param>
    sealed record Command(string Icon, string Caption, string Name, Action Run, GlobalAction? Shortcut = null, bool Primary = false, bool Menu = false)
    {
        public float Width { get; } = MathF.Max(48, MathF.Ceiling(TextRendering.Layout(Caption, 11, Color.White, bold: true).Width) + 16);
        public Ref<Element> Button { get; } = new();
        public string Tip => Shortcut is { } s && App.Config.HotKeysEnabled && App.Config.HotKey(s) is { } key ? $"{Name} ({key.Display})" : Name;
    }

    /// <summary>In groups, with a line between them.</summary>
    readonly Command[][] _groups;
    readonly Command[] _all;
    readonly Ref<Element> _root = new();
    readonly Window _window;
    (POINT Pointer, PixelRect Bar)? _grab;
    PixelRect _bounds;
    /// <summary>The place on the desktop in pixels. Windows changes the size when the bar moves to a display with another scale.</summary>
    PixelRect Bounds => _window.PhysicalBounds() is { Width: > 0 } real ? real : _bounds;
    int _chosen = -1;
    bool _away;

    /// <param name="hidden">Only its button in the taskbar is there at first.</param>
    MainBar(bool hidden = false)
    {
        _groups =
        [
            [
                Does("camera", L.T("Capture"), L.T("Capture a region"), GlobalAction.Capture, primary: true),
                Does("fullscreen", L.T("Whole screen"), L.T("Capture the whole screen"), GlobalAction.FullScreen),
                Does("longshot", L.T("Scrolling"), L.T("Scrolling screenshot"), GlobalAction.LongShot),
                new("timer", L.T("Delay"), GlobalAction.DelayedCapture.Title(), ShowDelays, GlobalAction.DelayedCapture, Menu: true),
                Does("video", L.T("Record"), L.T("Record the screen"), GlobalAction.Record),
            ],
            [
                Does("ocr", L.T("Read text"), L.T("Recognize text"), GlobalAction.Ocr),
                Does("translate", L.T("Translate"), L.T("Translate a region"), GlobalAction.Translate),
            ],
            [
                Does("pin", L.T("Pin"), L.T("Pin the clipboard"), GlobalAction.Pin),
                Does("shelf", L.T("Shelf"), L.T("Shelf"), GlobalAction.ToggleShelf),
                new("history", L.T("History"), L.T("Screenshot history"), Shelf.HistoryView.Show, GlobalAction.History),
            ],
            [
                new("more", L.T("More"), L.T("More"), ShowMore, Menu: true),
                new("settings", L.T("Settings"), L.T("Settings"), AppController.ShowSettings),
            ],
        ];
        _all = [.. _groups.SelectMany(g => g)];
        var (bounds, scale) = Start(Measure());
        _bounds = bounds;
        _window = new Window(new WindowOptions
        {
            Title = Title, Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = true, ShowActivated = false, Resizable = false,
            CornerPreference = WindowCornerPreference.None, Icon = AppIcon.Bitmap(32), Size = new Size(bounds.Width / scale, bounds.Height / scale), Position = new Point(bounds.X / scale, bounds.Y / scale),
            State = hidden ? WindowState.Minimized : WindowState.Normal,
        }) { Content = this };
        _window.Closed += _ => { Tip.Hide(); Watch(false); if (s_current == this) s_current = null; };
        _window.Show();
        if (hidden) _window.StateChanged += PlaceOnce; else _window.SetPhysicalBounds(bounds);
        AppIcon.Give(_window);
        _window.ExcludeFromCapture();
        Watch(true);
    }

    /// <summary>A window has its place only once it is on the screen.</summary>
    void PlaceOnce(Window window)
    {
        if (window.WindowState != WindowState.Normal) return;
        window.StateChanged -= PlaceOnce;
        window.SetPhysicalBounds(_bounds);
    }

    static Command Does(string icon, string caption, string name, GlobalAction action, bool primary = false) => new(icon, caption, name, () => App.Controller.Run(action), action, primary);

    // ---- window ----

    public static bool IsOpen => s_current is not null;
    /// <summary>Only its button in the taskbar is there. It comes back when somebody asks for it, and never by itself.</summary>
    public static bool IsHidden => s_current is { _window.WindowState: WindowState.Minimized };

    /// <summary>The part of the screen below the bar, null while the bar is not there.</summary>
    internal static PixelRect? Taken => s_current is { _away: false, _window.IsClosed: false } bar && !IsHidden ? bar.Bounds : null;

    /// <summary>A large pin would cover the bar, and nobody would find it again.</summary>
    internal static void StayAbove() { if (Taken is not null) s_current!._window.BringToTop(); }

    /// <summary>The state in which an update has found the bar.</summary>
    public static void OpenHidden() => s_current ??= new MainBar(hidden: true);

    /// <summary>Opens the bar, or brings it back to the front.</summary>
    public static void Open(bool activate = true)
    {
        Updater.LookQuietly();
        var bar = s_current ??= new MainBar();
        if (IsBusy) { bar.Follow(); return; }
        if (bar._window.WindowState == WindowState.Minimized) bar._window.WindowState = WindowState.Normal;
        bar._window.BringToTop();
        Toast.MakeRoom();
        if (!activate) return;
        bar._window.ForceForeground();
        Ui.FocusWhenReady(bar._root);
    }

    public static void CloseWindow() => s_current?._window.Close();

    /// <summary>Texts, shortcuts and colors come from the settings.</summary>
    public static void Reload()
    {
        if (s_current is not { } old) return;
        bool hidden = IsHidden;
        old._window.Close();
        s_current = new MainBar(hidden);
        s_current.Follow();
    }

    void Hide()
    {
        Tip.Hide();
        _window.WindowState = WindowState.Minimized;
    }

    /// <summary>The person closed the bar. The first time, a message tells where the program is now.</summary>
    void Leave()
    {
        _window.Close();
        if (App.Config.ToolbarHintSeen) return;
        App.Config.ToolbarHintSeen = true;
        App.SaveConfig();
        Toast.Show(App.Config.TrayClick == TrayClick.Window
            ? L.T("OpenMSnip stays next to the clock, and its shortcuts keep working. Click its icon there to see the toolbar.")
            : L.T("OpenMSnip stays next to the clock, and its shortcuts keep working. Start it again to see the toolbar."), ToastKind.Info, seconds: 7);
    }

    Size Measure() => new(Grip + Edge * 2 + _all.Sum(c => c.Width) + Line * (_groups.Length - 1) + Cross * 2 + Gap * (_all.Length + _groups.Length + 1) + Shadow * 2 + 2, Height + Shadow * 2);

    /// <summary>Where the bar was left, or at the bottom of the display with the pointer.</summary>
    static (PixelRect Bounds, float Scale) Start(Size size)
    {
        var known = ToolWindow.Remembered(PlaceName);
        var d = known is { } k ? Displays.At(k.X, k.Y) : Displays.UnderCursor();
        var area = d.WorkArea;
        int w = Math.Min((int)MathF.Ceiling(size.Width * d.Scale), area.Width), h = (int)MathF.Ceiling(size.Height * d.Scale);
        var (x, y) = known is null ? (area.X + (area.Width - w) / 2, area.Y + area.Height - h - (int)(40 * d.Scale)) : (known.X, known.Y);
        return (new PixelRect(Math.Clamp(x, area.X, Math.Max(area.X, area.X + area.Width - w)), Math.Clamp(y, area.Y, Math.Max(area.Y, area.Y + area.Height - h)), w, h), d.Scale);
    }

    void MoveTo(int x, int y)
    {
        _bounds = new PixelRect(x, y, _bounds.Width, _bounds.Height);
        if (_window.Hwnd() != 0) _window.MovePhysical(x, y); else _window.Place(_bounds, Displays.At(x, y).Scale);
    }

    // ---- making room ----

    static bool IsBusy => RecordingSession.Current is not null || LongShotSession.Current is not null || DelayedCapture.IsRunning || ClipEditor.IsOpen;

    void Watch(bool on)
    {
        if (on) { RecordingSession.Changed += Follow; LongShotSession.Changed += Follow; DelayedCapture.Changed += Follow; ClipEditor.Changed += Follow; }
        else { RecordingSession.Changed -= Follow; LongShotSession.Changed -= Follow; DelayedCapture.Changed -= Follow; ClipEditor.Changed -= Follow; }
    }

    void Follow()
    {
        if (_window.IsClosed) return;
        if (!IsBusy) { if (_away) Ui.After(300, Return); return; }
        if (_away || IsHidden) return;
        _away = true;
        Tip.Hide();
        _window.Hide();
    }

    void Return()
    {
        if (!_away || _window.IsClosed || IsBusy) return;
        // It would appear above the frozen picture.
        if (CaptureSession.IsActive) { Ui.After(300, Return); return; }
        _away = false;
        _window.ShowAgain();
        _window.BringToTop();
        Toast.MakeRoom();
    }

    // ---- commands ----

    void Do(Command command)
    {
        Tip.Hide();
        if (command.Menu) { command.Run(); return; }
        // The tip is a window of its own and has to be gone before the screen is frozen.
        Ui.After(120, command.Run);
    }

    /// <summary>Where the menu of a button belongs: beside the bar, at the button.</summary>
    PixelRect Below(string icon)
    {
        var r = Bounds;
        float s = Displays.At(r.X + r.Width / 2, r.Y + r.Height / 2).Scale;
        var button = Array.Find(_all, c => c.Icon == icon)?.Button.Current?.GetBoundingClientRect() ?? new Rect(Shadow, 0, 1, 1);
        return new PixelRect(r.X + (int)(button.X * s), r.Y + (int)(Shadow * s), (int)(button.Width * s), r.Height - (int)(Shadow * s) * 2);
    }

    static void ShowDelays()
    {
        if (s_current is not { } bar) return;
        var menu = new PopupMenu();
        foreach (int s in AppConfig.Delays.Append(App.Config.DelaySeconds).Distinct().Order()) menu.Add(L.T("After {0} seconds", s), () => App.Controller.StartDelayed(s), icon: "timer");
        menu.Show(bar._window, bar.Below("timer"));
    }

    static void ShowMore()
    {
        if (s_current is not { } bar) return;
        new PopupMenu()
            .Add(L.T("Last region again") + Key(GlobalAction.RepeatCapture), () => Later(() => App.Controller.Run(GlobalAction.RepeatCapture)), icon: "retry")
            .Add(L.T("Save the full screen as a file"), () => Later(() => App.Controller.CaptureFullScreen(FullScreenOutput.Save)), icon: "save")
            .Separator()
            .Add(L.T("Translate text"), () => Translation.TranslateView.Show(""), icon: "translate")
            .Add(L.T("Formula to LaTeX") + Key(GlobalAction.Latex), () => App.Controller.Run(GlobalAction.Latex), icon: "formula")
            .Separator()
            .Add(L.T("Join pictures"), () => Shelf.CollageView.Show([]), icon: "collage")
            .Add(L.T("Open screenshot folder"), AppController.OpenFolder, icon: "folder")
            .Separator()
            .Add(L.T("Quick tips"), Settings.TipsView.Show, icon: "bulb")
            .Add(L.T("Quit OpenMSnip"), App.Controller.Quit, icon: "close")
            .Show(bar._window, bar.Below("more"));

        static string Key(GlobalAction action) => App.Config.HotKeysEnabled && App.Config.HotKey(action) is { } key ? "\t" + key.Display : "";
        // The window of the menu has to be gone from the screen.
        static void Later(Action action) => Ui.After(120, action);
    }

    // ---- view ----

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .mb { width: 100%; height: 100%; padding: 10px; }
        .tb.mb-bar { width: 100%; height: 58px; padding: 0 5px; gap: 2px; border-radius: 12px; cursor: move; }
        .mb .grip { width: 16px; height: 100%; }
        .mb .sep { height: 34px; margin: 0 4px; }
        .mb-button { height: 48px; flex-shrink: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 4px; border-radius: 8px; color: var(--tb-ink); cursor: pointer; }
        .mb-button:hover, .mb-button.chosen { background-color: var(--tb-hover); }
        .mb-button:active { background-color: var(--tb-on); }
        .mb-button.primary { color: #ffffff; background-color: #0c6ef3; }
        .mb-button.primary:hover, .mb-button.primary.chosen { background-color: #2f85f7; }
        .mb-caption { font-size: 11px; font-weight: 600; line-height: 1; white-space: nowrap; }
        .mb-icon { height: 20px; display: flex; flex-direction: row; align-items: center; gap: 2px; }
        .tb.mb-bar .mb-window { width: 28px; min-width: 28px; height: 48px; border-radius: 8px; color: var(--tb-soft); }
        """;

    void Hint(string? text)
    {
        if (text is null || _window.IsClosed) { Tip.Hide(); return; }
        var r = Bounds;
        var d = Displays.At(r.X + r.Width / 2, r.Y + r.Height / 2);
        int shadow = (int)(Shadow * d.Scale);
        Tip.Show(text, new PixelRect(r.X + shadow, r.Y + shadow, r.Width - shadow * 2, r.Height - shadow * 2), d);
    }

    Node Button(Command c) => new Div
    {
        Key = c.Icon, Ref = c.Button, Class = ClassValue.Cx("mb-button", ("primary", c.Primary), ("chosen", _chosen >= 0 && _all[_chosen] == c)), Style = $"width: {c.Width:0}px", Role = Role.Button, AriaLabel = c.Name,
        Children = [new Div { Class = "mb-icon", Children = c.Menu ? [Icons.Get(c.Icon, 19), Icons.Get("chevron-down", 9)] : [Icons.Get(c.Icon, 19)] }, new Text(c.Caption) { Class = "mb-caption" }],
        OnClick = e => { e.StopPropagation(); Do(c); }, OnPointerDown = e => e.StopPropagation(), OnPointerEnter = _ => Hint(c.Tip), OnPointerLeave = _ => Hint(null),
    };

    protected override Node Build()
    {
        var row = new NodeList { new Div { Class = "grip", AriaLabel = L.T("Move the toolbar"), Children = [Icons.Get("grip", 14)] } };
        foreach (var (i, group) in _groups.Index())
        {
            if (i > 0) row.Add(AnnotationToolbar.Separator());
            foreach (var c in group) row.Add(Button(c));
        }
        row.Add(Ui.IconButton("minus", L.T("Hide in the taskbar"), _ => Hide(), css: "mb-window", hover: Hint));
        row.Add(Ui.IconButton("close", L.T("Close"), _ => Leave(), css: "danger mb-window", hover: text => Hint(text is null ? null : L.T("Close. OpenMSnip stays next to the clock."))));
        return new Div
        {
            Class = "root mb " + AnnotationToolbar.Tone, Ref = _root, TabIndex = 0, OnKeyDown = KeyDown, Children = [new Div { Class = "tb mb-bar", Role = Role.Toolbar, Children = row }],
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left) return;
                Tip.Hide();
                _root.Current?.SetPointerCapture(e.PointerId);
                _grab = (Win32.CursorPosition, Bounds);
            },
            OnPointerMove = _ => { if (_grab is { } from) { var at = Win32.CursorPosition; MoveTo(from.Bar.X + at.X - from.Pointer.X, from.Bar.Y + at.Y - from.Pointer.Y); } },
            OnPointerUp = e =>
            {
                if (_grab is not { } from) return;
                _grab = null;
                _root.Current?.ReleasePointerCapture(e.PointerId);
                var r = Bounds;
                if (r == from.Bar) return;
                App.Config.WindowPlaces[PlaceName] = new WindowPlace(r.X, r.Y, r.Width, r.Height);
                App.SaveConfig();
            },
            OnPointerCancel = _ => _grab = null,
        };
    }

    void KeyDown(KeyEvent e)
    {
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Tab when e.Modifiers.Has(KeyModifiers.Shift): case PhysicalKey.ArrowLeft: _chosen = _chosen <= 0 ? _all.Length - 1 : _chosen - 1; break;
            case PhysicalKey.Tab or PhysicalKey.ArrowRight: _chosen = (_chosen + 1) % _all.Length; break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter or PhysicalKey.Space when _chosen >= 0: Do(_all[_chosen]); break;
            case PhysicalKey.Escape: Leave(); break;
            default: return;
        }
        e.StopPropagation();
        Invalidate();
    }
}
