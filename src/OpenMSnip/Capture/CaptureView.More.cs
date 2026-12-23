using AwAUI;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Capture;

/// <summary>What is possible before a region exists, as a menu in the upper bar, so that nobody has to know the keys.</summary>
public sealed partial class CaptureView
{
    bool _moreMenu;
    /// <summary>What the next click does instead of choosing a region, and what the bar says about it.</summary>
    (Action Do, string Hint)? _nextClick;

    /// <summary>The next click may be on any display.</summary>
    void OnNextClick(Action<CaptureView>? act, string hint = "") => _session.ForEach(v => { v._nextClick = act is null ? null : (() => act(v), hint); v.Refresh(); });

    static Node MenuItem(string icon, string text, string? key, Action click, bool on = false) => new Div
    {
        Class = on ? "menu-item on" : "menu-item", Role = Role.Button, AriaLabel = text, OnClick = _ => click(),
        Children = [Icons.Get(icon, 15), new Text(text) { Class = "menu-text" }, on ? Icons.Get("check", 13) : new Div(), key is null ? new Div() : new Text(key) { Class = "menu-key" }],
    };

    Node BuildMoreMenu()
    {
        Node Item(string icon, string text, CanvasAction action, Action? click = null, bool on = false) =>
            MenuItem(icon, text, KeyOf(action).ToString(), () => { _moreMenu = false; if (click is null) Run(action, false, false); else click(); Refresh(); }, on);
        var items = new NodeList();
        if (CaptureSession.LastRegionOn(_display) is not null) items.Add(Item("history", L.T("Last region"), CanvasAction.Eraser));
        items.Add(Item("ruler", L.T("Pixel ruler"), CanvasAction.Caliper, on: _caliper));
        items.Add(Item("eyedropper", L.T("Copy a color"), CanvasAction.Copy, () => OnNextClick(v => v.CopyColor(), L.T("Click a place to copy its color"))));
        items.Add(Item("cursor", L.T("Copy a position"), CanvasAction.CopyCoordinates, () => OnNextClick(v => v.CopyCoordinates(), L.T("Click a place to copy its position"))));
        items.Add(new Div { Class = "menu-line" });
        items.Add(Item("search", L.T("Magnifier"), CanvasAction.ToggleMagnifier, on: _magnifier));
        items.Add(Item("crop", L.T("Positions relative to the element"), CanvasAction.RelativeCoordinates, on: _relative));
        items.Add(Item("window", L.T("Detect windows and elements"), CanvasAction.ToggleAutoSnap, on: _autoSnap));
        items.Add(Item("keyboard", L.T("Show shortcuts"), CanvasAction.ToggleTips, on: _tips));
        return new Div { Class = "menu", Children = items, OnPointerDown = e => e.StopPropagation() };
    }
}
