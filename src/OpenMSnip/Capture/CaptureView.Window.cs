using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Capture;

/// <summary>Fits the region to a window, or takes that window on its own: transparent corners, a shadow and nothing of what covers it.</summary>
public sealed partial class CaptureView
{
    bool _takingWindow;

    /// <summary>The window below the middle of the region, or below the pointer while there is none.</summary>
    WindowInfo? WindowHere
    {
        get
        {
            var at = _display.ToPhysical(_selection is { } s ? new Rect(s.Center.X, s.Center.Y, 1, 1) : new Rect(_mouse.X, _mouse.Y, 1, 1));
            return WindowFinder.At(_session.Windows, at.X, at.Y);
        }
    }

    static string NameOf(WindowInfo window) => string.IsNullOrWhiteSpace(window.Title) ? L.T("Window") : window.Title.Length > 60 ? window.Title[..60] + "…" : window.Title;

    void FitToWindow()
    {
        if (WindowHere is not { } window) { NoWindow(); return; }
        SetSelection(_display.ToLocal(WindowFinder.Intersect(window.Bounds, _display.Bounds)));
        Toast.Show(L.T("Fitted to: {0}", NameOf(window)), ToastKind.Info);
    }

    static void NoWindow() => Toast.Show(L.T("No separate window here. Move the mouse over a window"), ToastKind.Info);

    void TakeWindow(CaptureAction action) => Ui.Run("window", async () =>
    {
        if (_takingWindow) return;
        if (WindowHere is not { } window) { NoWindow(); return; }
        _ink.CommitText();
        _takingWindow = true;
        try
        {
            // A program that hangs never answers, so the frozen screen takes over after a moment.
            var asked = Task.Run(() => CaptureSession.WindowSource(window));
            var taken = await Task.WhenAny(asked, Task.Delay(2500)) == asked ? await asked : null;
            if (_closing.IsCancellationRequested) return;
            if ((taken ?? Visible(window)) is not { } found) { Toast.Show(L.T("This window does not let itself be captured on its own"), ToastKind.Error); return; }
            var place = _display.ToLocal(window.Bounds);
            Annotation[] marks = [.. _ink.Items.Select(a => a.Translate(-place.X, -place.Y))];
            var picture = await Task.Run(() => WindowCard.Compose(found.Picture, _display.Scale, found.Corner, marks, Options));
            if (!_closing.IsCancellationRequested) _session.Complete(new CaptureResult(action, _display, _shot, place, [], Options) { Window = picture });
        }
        finally { _takingWindow = false; }
    });

    /// <summary>The window as it was on the screen, when nothing covered it.</summary>
    (Bitmap Picture, float Corner)? Visible(WindowInfo window)
    {
        var part = WindowFinder.Intersect(window.Bounds, _display.Bounds);
        bool covered = part != window.Bounds || _session.Windows.TakeWhile(w => w != window).Any(w => WindowFinder.Intersect(w.Bounds, window.Bounds) is { Width: > 0, Height: > 0 });
        return covered ? null : (_shot.Crop(new PixelRect(part.X - _display.Bounds.X, part.Y - _display.Bounds.Y, part.Width, part.Height)), 0);
    }

    Node BuildWindowPanel()
    {
        var row = new NodeList { new Text(WindowHere is { } window ? NameOf(window) : L.T("No window below the region")) { Class = "size-label window-name" }, AnnotationToolbar.Separator() };
        row.Add(Chip(L.T("Fit the region to it"), false, () => { FitToWindow(); Refresh(); }));
        row.Add(Chip(L.T("Copy it alone, with a shadow"), false, () => TakeWindow(CaptureAction.Copy)));
        row.Add(Chip(L.T("Pin it"), false, () => TakeWindow(CaptureAction.Pin)));
        row.Add(Chip(L.T("Save it"), false, () => TakeWindow(CaptureAction.QuickSave)));
        return new Div { Class = "tb row2", Children = row };
    }
}
