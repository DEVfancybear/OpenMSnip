using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Controls;

/// <summary>UI-thread access and small node builders shared by every window.</summary>
public static class Ui
{
    static SynchronizationContext? s_context;

    /// <summary>AwAUI has no synchronization context of its own. This one makes "await" return to the UI thread.</summary>
    sealed class UiContext(AwAUI.Threading.IDispatcher dispatcher) : SynchronizationContext
    {
        // Set again on every call: the framework clears the context of the thread after start-up.
        public override void Post(SendOrPostCallback d, object? state) => dispatcher.Post(() => { SetSynchronizationContext(this); d(state); });
        public override void Send(SendOrPostCallback d, object? state)
        {
            if (dispatcher.CheckAccess()) { d(state); return; }
            using var done = new ManualResetEventSlim();
            dispatcher.Post(() => { try { d(state); } finally { done.Set(); } });
            done.Wait();
        }
        public override SynchronizationContext CreateCopy() => this;
    }

    public static void Initialize(PlatformBackend platform) => s_context = new UiContext(platform.Dispatcher);

    /// <summary>Call on the UI thread before any window exists.</summary>
    public static void Attach()
    {
        SynchronizationContext.SetSynchronizationContext(s_context);
        // Background threads use COM in the multithreaded apartment. Kept alive here, it is there without a CoInitializeEx on each
        // of them, which would stay on a pooled thread after the work is done.
        if (Native.Win32.CoIncrementMTAUsage(out _) < 0) Log.Warn("app", "The multithreaded apartment is not kept");
        Post(static () => { });
        // The default theme paints the root of every window, which would fill the see-through ones. Tool windows have a background of their own.
        Application.Current!.AddStyleSheet(AwAUI.Css.StyleSheet.Parse("root { background-color: transparent; }"));
    }

    public static void Post(Action action) => s_context!.Post(_ => Guard("ui", action), null);
    public static Task<T> Call<T>(Func<T> function)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        s_context!.Post(_ => { try { done.SetResult(function()); } catch (Exception e) { done.SetException(e); } }, null);
        return done.Task;
    }

    public static void After(int milliseconds, Action action) => _ = Task.Delay(milliseconds).ContinueWith(_ => Post(action), TaskScheduler.Default);

    /// <summary>Focuses an element that the next build is about to create.</summary>
    public static async void FocusWhenReady(Ref<Element> target)
    {
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(10);
            if (target.Current is { IsAttached: true } e && e.Focus()) return;
        }
    }

    /// <summary>A failed command is logged and never takes the tray app down.</summary>
    public static void Guard(string area, Action action)
    {
        try { action(); } catch (Exception e) { Log.Error(area, "Unhandled error", e); }
    }

    public static async void Run(string area, Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error(area, "Unhandled error", e); Post(() => Services.Toast.Show(L.T("Something went wrong: {0}", e.Message), Services.ToastKind.Error)); }
        finally { Services.Housekeeping.WorkEnded(); }
    }

    public static Div Row(params ReadOnlySpan<Node?> children) => Box("row", children);
    public static Div Column(params ReadOnlySpan<Node?> children) => Box("col", children);

    public static Div Box(string css, params ReadOnlySpan<Node?> children)
    {
        var list = new NodeList();
        foreach (var c in children) if (c is not null) list.Add(c);
        return new Div { Class = css, Children = list };
    }

    /// <summary>Compact icon button. Reports its tip on hover, so toolbars can show it without a popup window.</summary>
    public static Div IconButton(string icon, string tip, Action<PointerEvent> click, bool active = false, bool enabled = true, Action<string?>? hover = null, string css = "", string? label = null)
    {
        var children = new NodeList { Icons.Get(icon) };
        if (label is not null) children.Add(new Text(label) { Class = "ib-label" });
        return new Div
        {
            Class = ClassValue.Cx(css, ("ib", true), ("on", active), ("off", !enabled)), AriaLabel = tip, Role = Role.Button, Children = children,
            OnClick = e => { e.StopPropagation(); if (enabled) click(e); },
            OnPointerDown = e => e.StopPropagation(),
            OnDoubleClick = e => e.StopPropagation(),
            OnPointerEnter = _ => hover?.Invoke(tip), OnPointerLeave = _ => hover?.Invoke(null),
        };
    }

    public static bool Has(this KeyModifiers m, KeyModifiers flag) => (m & flag) != 0;

    /// <summary>A multi-line text box that fills the size given by <paramref name="style"/>.</summary>
    public static TextArea TextArea(string text, Action<string> changed, string style, string placeholder = "") => new()
    {
        Class = "area", Value = text, Placeholder = placeholder, Style = style, OnInput = e => changed(e.Value),
    };
}
