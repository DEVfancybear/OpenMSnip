using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>The buttons of the bar: first what the text names, then the actions in the order of the user.</summary>
/// <param name="tip">Shows the names of the buttons.</param>
sealed class BarView(IReadOnlyList<BarButton> context, IReadOnlyList<BarButton> own, HoverTip tip) : Component
{
    public const float Shadow = 8, Height = 36 + Shadow * 2, IconSide = 26;
    const float ButtonWidth = 28, SlimWidth = 14, Gap = 2, Padding = 6, Divider = 5;

    public Action<bool>? Hovered { get; init; }
    public Action? Close { get; init; }
    /// <summary>Only the icon of the first button is shown, until <see cref="Open"/>.</summary>
    public bool Compact { get; set; }
    public Action? Expand { get; init; }
    /// <summary>The menus open under the button. The number is its left edge in the bar.</summary>
    public Action<float>? More { get; init; }
    public Action<float>? Choices { get; init; }

    /// <summary>One place in the bar. The buttons for the menus follow the button they belong to.</summary>
    sealed record Slot(BarButton Button, float Left, float Width, bool AfterDivider);

    readonly Slot[] _slots = Arrange(context, own, out _);
    readonly Ref<Element> _root = new();
    int _current = -1;

    public static float Width(IReadOnlyList<BarButton> context, IReadOnlyList<BarButton> own) { Arrange(context, own, out float width); return width; }

    static Slot[] Arrange(IReadOnlyList<BarButton> context, IReadOnlyList<BarButton> own, out float width)
    {
        var slots = new List<Slot>();
        float x = Padding;
        foreach (var (button, first) in context.Select(b => (b, false)).Concat(own.Select((b, i) => (b, i == 0 && context.Count > 0))).Append((new BarButton("more", L.T("More"), _ => { }), false)))
        {
            if (first) x += Divider + Gap;
            slots.Add(new(button, x, ButtonWidth, first));
            x += ButtonWidth + Gap;
            if (!button.Choices) continue;
            slots.Add(new(new BarButton("chevron-down", L.T("Other ways to copy"), _ => { }), x - Gap, SlimWidth, false));
            x += SlimWidth;
        }
        width = x - Gap + Padding + Shadow * 2;
        return [.. slots];
    }

    protected override void OnUnmount() => tip.Hide();

    public void Open() { Compact = false; Invalidate(); }

    /// <summary>The first button is ready for Enter.</summary>
    public void Focus() { if (_current < 0) _current = 0; Invalidate(); Ui.FocusWhenReady(_root); }

    void Choose(Slot slot, KeyModifiers modifiers)
    {
        tip.Hide();
        switch (slot.Button.Icon)
        {
            case "more": More?.Invoke(slot.Left); break;
            case "chevron-down": Choices?.Invoke(slot.Left); break;
            default: Close?.Invoke(); Ui.Guard("selection", () => slot.Button.Run(modifiers)); break;
        }
    }

    void KeyDown(KeyEvent e)
    {
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Tab when e.Modifiers.Has(KeyModifiers.Shift): case PhysicalKey.ArrowLeft: Move(-1); break;
            case PhysicalKey.Tab or PhysicalKey.ArrowRight: Move(1); break;
            case PhysicalKey.ArrowDown when _current >= 0 && _slots[Math.Min(_current + 1, _slots.Length - 1)].Button.Icon == "chevron-down": Choose(_slots[_current + 1], KeyModifiers.None); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter or PhysicalKey.Space when _current >= 0: Choose(_slots[_current], e.Modifiers); break;
            case PhysicalKey.Escape: Close?.Invoke(); break;
            default: return;
        }
        e.StopPropagation();
    }

    void Move(int by)
    {
        _current = (_current + by + _slots.Length) % _slots.Length;
        tip.Show(_slots[_current].Button.Name, _slots[_current].Left + _slots[_current].Width / 2);
        Invalidate();
    }

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .selbar { padding: 8px; }
        .selbar .ib { width: 28px; }
        .selbar .icon { width: 26px; height: 26px; padding: 0; justify-content: center; cursor: pointer; }
        .selbar .ib.slim { min-width: 14px; width: 14px; margin-left: -2px; }
        .selbar .ib.key { background-color: var(--tb-on); }
        .selbar .sep { width: 1px; margin: 0 2px; }
        .selbar .card { width: 16px; height: 16px; border-radius: 4px; border: 1px solid var(--tb-edge); }
        """;

    protected override Node Build()
    {
        if (Compact)
            return new Div
            {
                Key = "icon", Class = $"root selbar {AnnotationToolbar.Tone}", OnPointerEnter = _ => { Expand?.Invoke(); Hovered?.Invoke(true); },
                Children = [new Div { Class = "tb icon", Role = Role.Button, AriaLabel = L.T("Show the buttons"), Children = [Icons.Get(_slots[0].Button.Icon, 15)], OnClick = _ => Expand?.Invoke() }],
            };
        var bar = new NodeList();
        foreach (var (slot, i) in _slots.Select((s, i) => (s, i)))
        {
            if (slot.AfterDivider) bar.Add(new Div { Key = "divider", Class = "sep" });
            var button = slot.Button;
            bar.Add(new Div
            {
                Key = $"{i}", Role = Role.Button, AriaLabel = button.Name, Class = ClassValue.Cx("ib", ("slim", slot.Width < ButtonWidth), ("key", i == _current)),
                Children = [button.Color is { } c ? new Div { Class = "card", Style = $"background-color:{c.Format(ColorCopyFormat.Hex)}" } : Icons.Get(button.Icon, slot.Width < ButtonWidth ? 11 : 16)],
                OnClick = e => { e.StopPropagation(); Choose(slot, e.Modifiers); },
                OnPointerEnter = _ => tip.Show(button.Name, slot.Left + slot.Width / 2), OnPointerLeave = _ => tip.Hide(),
            });
        }
        return new Div
        {
            Key = "bar", Ref = _root, TabIndex = 0, Class = $"root selbar {AnnotationToolbar.Tone}", OnKeyDown = KeyDown, OnPointerEnter = _ => Hovered?.Invoke(true), OnPointerLeave = _ => Hovered?.Invoke(false),
            // The right button opens the same menu as the last button.
            OnPointerDown = e => { if (e.Button == PointerButtons.Right) { e.StopPropagation(); More?.Invoke(_slots[^1].Left); } },
            Children = [new Div { Class = "tb", Role = Role.Toolbar, Children = bar }],
        };
    }
}
