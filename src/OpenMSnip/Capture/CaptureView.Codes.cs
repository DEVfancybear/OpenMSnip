using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Capture;

/// <summary>Bar codes in the region are framed and get a small label that opens or copies what they contain.</summary>
public sealed partial class CaptureView
{
    /// <summary>A code and its place on the display.</summary>
    sealed record FoundCode(BarcodePayload Payload, Rect Place);

    List<FoundCode> _codes = [];
    readonly HashSet<string> _hiddenCodes = [];
    int _codeScan;
    string? _hotCode;

    static List<QrCode> ReadCodes(Bitmap picture) => QrDecoder.Decode(picture);

    /// <summary>Looks for codes as soon as the region rests. Older results are dropped, because the region has moved on.</summary>
    void ScanCodes()
    {
        int scan = ++_codeScan;
        if (_codes.Count > 0) { _codes = []; Invalidate(); }
        if (_selection is not { Width: >= 24, Height: >= 24 } || _session.Immediate is not null) return;
        Ui.After(180, () => Ui.Run("codes", async () =>
        {
            if (scan != _codeScan || _closing.IsCancellationRequested || _selection is not { } region) return;
            if (_drag != Drag.None) { ScanCodes(); return; }
            var px = AnnotationRenderer.ToPixels(region, _display.Scale);
            using var picture = _shot.Crop(px);
            var found = await Task.Run(() => ReadCodes(picture));
            if (scan != _codeScan || _closing.IsCancellationRequested || found.Count == 0) return;
            float s = _display.Scale;
            _codes = [.. CodeLabels.Distinct(found).Select(c => new FoundCode(BarcodePayload.Parse(c.Text), new Rect((px.X + c.Bounds.X) / s, (px.Y + c.Bounds.Y) / s, c.Bounds.Width / s, c.Bounds.Height / s)))];
            Refresh();
        }));
    }

    IEnumerable<FoundCode> ShownCodes => _codes.Where(c => !_hiddenCodes.Contains(c.Payload.Raw));

    void PaintCodes(DrawingContext dc)
    {
        if (_drag != Drag.None) return;
        foreach (var code in ShownCodes)
        {
            bool hot = code.Payload.Raw == _hotCode;
            var frame = new RoundRect(code.Place.Inflate(2), 5);
            dc.FillRoundRect(frame, s_accent.WithAlpha(hot ? 0.12f : 0.05f));
            dc.StrokeRoundRect(frame, s_accent.WithAlpha(hot ? 0.96f : 0.65f), hot ? new Stroke(2) : new Stroke(1.25f, dashes: [4, 3]));
        }
    }

    static string IconOf(BarcodePayload payload) => payload switch
    {
        BarcodePayload.Link => "external", BarcodePayload.Wifi => "wifi", BarcodePayload.Mail => "mail", BarcodePayload.Phone => "phone", BarcodePayload.Plain => "text",
    };

    static string CopyName(BarcodePayload payload) => payload switch
    {
        BarcodePayload.Wifi { Password: not null } => L.T("Copy password"), BarcodePayload.Link => L.T("Copy the link"),
        BarcodePayload.Wifi or BarcodePayload.Mail or BarcodePayload.Phone or BarcodePayload.Plain => L.T("Copy"),
    };

    /// <summary>What a click on the label does besides copying, and the address for it.</summary>
    static (string Name, string Address)? OpenAction(BarcodePayload payload) => payload switch
    {
        BarcodePayload.Link l => (L.T("Open link"), l.Address.AbsoluteUri), BarcodePayload.Mail m => (L.T("Write an e-mail"), "mailto:" + m.Address), BarcodePayload.Phone p => (L.T("Call"), "tel:" + p.Number.Replace(" ", "")),
        BarcodePayload.Wifi or BarcodePayload.Plain => null,
    };

    static string Describe(BarcodePayload payload) => payload switch
    {
        BarcodePayload.Wifi { Password: { } password } w => $"Wi-Fi: {w.Name} · {password}", BarcodePayload.Wifi w => $"Wi-Fi: {w.Name} ({L.T("no password")})",
        BarcodePayload.Link or BarcodePayload.Mail or BarcodePayload.Phone or BarcodePayload.Plain => payload.Raw.Length > 160 ? payload.Raw[..160] + "…" : payload.Raw,
    };

    static void CopyCode(BarcodePayload payload) =>
        ImageActions.CopyText(payload.Value, payload is BarcodePayload.Wifi { Password: not null } ? L.T("Wi-Fi password copied") : payload is BarcodePayload.Link ? L.T("Link copied") : L.T("Content of the code copied"));

    void OpenCode(BarcodePayload payload)
    {
        if (OpenAction(payload) is not { } open) { CopyCode(payload); return; }
        // The browser opens behind the frozen screen otherwise.
        _session.Cancel();
        ImageActions.OpenLink(open.Address);
    }

    /// <summary>Two different pages of one site show the end of their address, so that they can be told apart.</summary>
    string TitleOf(FoundCode code)
    {
        if (code.Payload is not BarcodePayload.Link { Address: var address } || _codes.Count(c => c.Payload is BarcodePayload.Link l && l.Address.Host == address.Host && l.Raw != code.Payload.Raw) == 0) return code.Payload.Title;
        return address.Segments[^1].Trim('/') is { Length: > 0 } last ? $"{address.Host}/{last}" : address.Host;
    }

    IEnumerable<Node> BuildCodes(Rect selection)
    {
        var codes = ShownCodes.ToList();
        if (codes.Count == 0) yield break;
        var titles = codes.Select(c => { var t = TextRendering.Layout(TitleOf(c), 12, Color.White); return MathF.Min(150, t.Width + 2); }).ToList();
        var places = CodeLabels.Place([.. codes.Select((c, i) => (c.Place, titles[i] + (OpenAction(c.Payload) is null ? 58 : 82)))], Bounds, [SizeLabel(selection), _pillsBox, _barsBox]);
        _codePlaces = places;
        for (int i = 0; i < codes.Count; i++)
        {
            var (payload, place) = (codes[i].Payload, places[i]);
            var open = OpenAction(payload);
            void Hot(bool on) { var next = on ? payload.Raw : null; if (_hotCode != next) { _hotCode = next; Repaint(); } }
            string first = $"{open?.Name ?? CopyName(payload)} · {Describe(payload)}";
            var parts = new NodeList
            {
                new Div
                {
                    Class = "code-main", Role = Role.Button, AriaLabel = first, OnClick = _ => { if (open is null) CopyCode(payload); else OpenCode(payload); }, OnPointerEnter = _ => SetHint(first), OnPointerLeave = _ => SetHint(null),
                    Children = [Icons.Get(IconOf(payload), 13), new Text(TitleOf(codes[i])) { Class = "code-title", Style = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"width:{titles[i]}px") }],
                },
            };
            if (open is not null) parts.Add(Ui.IconButton("copy", $"{CopyName(payload)} · {payload.Value}", _ => CopyCode(payload), hover: SetHint, css: "code-button"));
            parts.Add(Ui.IconButton("close", L.T("Hide this label"), _ => { _hiddenCodes.Add(payload.Raw); SetHint(null); Refresh(); }, hover: SetHint, css: "code-button"));
            yield return new Div
            {
                Key = "code-" + payload.Raw, Class = "code", Style = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"left:{place.X}px;top:{place.Y}px;width:{place.Width}px"),
                OnPointerDown = e => e.StopPropagation(), OnPointerEnter = _ => Hot(true), OnPointerLeave = _ => Hot(false), Children = parts,
            };
        }
    }
}
