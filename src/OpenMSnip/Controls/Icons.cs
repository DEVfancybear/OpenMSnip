using System.Collections.Concurrent;
using System.Collections.Frozen;
using AwAUI.Svg;
using AwAUI.UI;

namespace OpenMSnip.Controls;

/// <summary>Icon outlines on a 24-unit grid, drawn with the current text color. Based on Lucide (ISC license, see THIRD-PARTY-NOTICES.md).</summary>
public static class Icons
{
    static readonly ConcurrentDictionary<string, SvgDocument> s_cache = [];

    public static Svg Get(string name, float size = 16) => new(s_cache.GetOrAdd(name, Load)) { Width = size, Height = size };

    static SvgDocument Load(string name) => SvgDocument.Parse(
        $"""<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">{Shapes[name]}</svg>""");

    public static IEnumerable<string> Names => Shapes.Keys;

    static string P(string d) => $"<path d=\"{d}\"/>";

    static readonly FrozenDictionary<string, string> Shapes = new Dictionary<string, string>
    {
        ["undo"] = P("M9 14 4 9l5-5") + P("M4 9h10.5a5.5 5.5 0 0 1 0 11H11"),
        ["redo"] = P("m15 14 5-5-5-5") + P("M20 9H9.5a5.5 5.5 0 0 0 0 11H13"),
        ["rect"] = """<rect x="3" y="3" width="18" height="18" rx="2"/>""",
        ["ellipse"] = """<circle cx="12" cy="12" r="10"/>""",
        ["spotlight"] = """<circle cx="12" cy="12" r="4"/>""" + P("M3 7V5a2 2 0 0 1 2-2h2M17 3h2a2 2 0 0 1 2 2v2M21 17v2a2 2 0 0 1-2 2h-2M7 21H5a2 2 0 0 1-2-2v-2"),
        ["pen"] = P("M21.2 6.8a1 1 0 0 0-4-4L3.8 16.2a2 2 0 0 0-.5.8l-1.3 4.4a.5.5 0 0 0 .6.6l4.4-1.3a2 2 0 0 0 .8-.5z") + P("m15 5 4 4"),
        ["highlighter"] = P("m9 11-6 6v3h9l3-3") + P("m22 12-4.6 4.6a2 2 0 0 1-2.8 0l-5.2-5.2a2 2 0 0 1 0-2.8L14 4"),
        ["line"] = P("M5 19 19 5"),
        ["arrow"] = P("M7 7h10v10") + P("M7 17 17 7"),
        ["arrow-classic"] = P("M4 12h9") + """<path fill="currentColor" d="M13 7.500 21 12l-8 4.500z"/>""",
        ["arrow-tapered"] = """<path fill="currentColor" stroke-width="1" d="M2.500 12 14 10.300 12.500 6.500 21.500 12l-9 5.500 1.500-3.800z"/>""",
        ["arrow-open"] = P("M3 12h18") + P("m14 5.500 7 6.500-7 6.500"),
        ["arrow-double"] = P("M9 12h6") + """<path fill="currentColor" d="M15 8.500 21.500 12 15 15.500zM9 8.500 2.500 12 9 15.500z"/>""",
        ["dashed"] = P("M3 12h3M10.500 12h3M18 12h3"),
        ["straighten"] = P("M4 20 20 4") + P("M4 13c0-5 4-9 9-9") + """<circle cx="4" cy="20" r="1.500"/><circle cx="20" cy="4" r="1.500"/>""",
        ["leader"] = """<rect x="9" y="3" width="13" height="9" rx="2"/><circle cx="4" cy="19" r="2"/>""" + P("m5.500 17.500 5-5.500"),
        ["shape-outline"] = """<rect x="3" y="5" width="18" height="14" rx="2"/>""",
        ["shape-dashed"] = """<rect x="3" y="5" width="18" height="14" rx="2" stroke-dasharray="3.200 4"/>""",
        ["shape-filled"] = """<rect x="3" y="5" width="18" height="14" rx="2" fill="currentColor" fill-opacity="0.35"/>""",
        ["layer-up"] = P("M12 10V2.500") + P("m8.500 6 3.500-3.500L15.500 6") + P("m3 14 9 4 9-4") + P("m3 18.500 9 4 9-4"),
        ["layer-down"] = P("m3 5.500 9-4 9 4") + P("m3 10 9-4 9 4") + P("M12 14v7.500") + P("m8.500 18 3.500 3.500 3.500-3.500"),
        ["text"] = P("M12 4v16") + P("M4 7V5a1 1 0 0 1 1-1h14a1 1 0 0 1 1 1v2") + P("M9 20h6"),
        ["step"] = """<circle cx="12" cy="12" r="10"/>""" + P("M10 9l2-1.5V17"),
        ["mosaic"] = """<rect x="3" y="3" width="18" height="18" rx="2"/><path fill="currentColor" stroke="none" d="M4 4h5.300v5.300H4zM14.700 4H20v5.300h-5.300zM9.300 9.300h5.400v5.400H9.300zM4 14.700h5.300V20H4zM14.700 14.700H20V20h-5.300z"/>""",
        ["eyedropper"] = P("m2 22 1-1h3l9-9") + P("M3 21v-3l9-9") + P("m15 6 3.400-3.400a2.100 2.100 0 1 1 3 3L18 9l.4.4a2.100 2.100 0 1 1-3 3l-3.800-3.800a2.100 2.100 0 1 1 3-3l.4.4z"),
        ["capsule"] = """<rect x="2" y="5" width="20" height="14" rx="5"/>""" + P("M9 9.500h6M12 9.500v5.500"),
        ["sign"] = P("M3 17c3-1 5.500-5 6-9 .3-2.500-2.500-3-3 0-.5 3.500 1 8 3.500 8 2 0 2-4 3.800-4 1.500 0 .7 3.500 2.200 3.500 1.200 0 1.500-1.500 2.500-1.500s1.200 1 3 1") + P("M3 21h18"),
        ["window"] = """<rect x="2" y="4" width="20" height="16" rx="2"/>""" + P("M2 9h20M6 6.500h.01M9 6.500h.01"),
        ["blur"] = P("M12 22a7 7 0 0 0 7-7c0-2-1-3.9-3-5.5s-3.500-4-4-6.500c-.5 2.500-2 4.900-4 6.500C6 11.100 5 13 5 15a7 7 0 0 0 7 7z"),
        ["eraser"] = P("m7 21-4.300-4.300c-1-1-1-2.500 0-3.400l9.600-9.600c1-1 2.500-1 3.400 0l5.600 5.600c1 1 1 2.500 0 3.400L13 21") + P("M22 21H7") + P("m5 11 9 9"),
        ["longshot"] = """<rect x="5" y="2" width="14" height="20" rx="2"/>""" + P("M12 7v10") + P("m9 14 3 3 3-3"),
        ["video"] = P("m16 13 5.200 3.500a.5.5 0 0 0 .8-.4V7.900a.5.5 0 0 0-.8-.4L16 10.500") + """<rect x="2" y="6" width="14" height="12" rx="2"/>""",
        ["ocr"] = P("M3 7V5a2 2 0 0 1 2-2h2M17 3h2a2 2 0 0 1 2 2v2M21 17v2a2 2 0 0 1-2 2h-2M7 21H5a2 2 0 0 1-2-2v-2") + P("M7 8h8M7 12h10M7 16h6"),
        ["formula"] = P("M18 7V5a1 1 0 0 0-1-1H6.500a.5.5 0 0 0-.4.8l4.500 6a2 2 0 0 1 0 2.400l-4.500 6a.5.5 0 0 0 .4.8H17a1 1 0 0 0 1-1v-2"),
        ["eye"] = P("M2.100 12.300a1 1 0 0 1 0-.7 10.700 10.700 0 0 1 19.800 0 1 1 0 0 1 0 .7 10.700 10.700 0 0 1-19.800 0") + """<circle cx="12" cy="12" r="3"/>""",
        ["paste"] = """<rect x="8" y="2" width="8" height="4" rx="1"/>""" + P("M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"),
        ["join"] = P("M4 6h16") + P("M4 12h11a4 4 0 0 1 0 8h-3") + P("m14 17-3 3 3 3"),
        ["split"] = P("M12 4v16") + P("m7 8-4 4 4 4") + P("m17 8 4 4-4 4"),
        ["translate"] = P("m5 8 6 6") + P("m4 14 6-6 2-3") + P("M2 5h12") + P("M7 2h1") + P("m22 22-5-10-5 10") + P("M14 18h6"),
        ["pin"] = P("M12 17v5") + P("M9 10.760a2 2 0 0 1-1.110 1.790l-1.780.9A2 2 0 0 0 5 15.240V16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-.760a2 2 0 0 0-1.110-1.790l-1.780-.9A2 2 0 0 1 15 10.760V7a1 1 0 0 1 1-1 2 2 0 0 0 0-4H8a2 2 0 0 0 0 4 1 1 0 0 1 1 1z"),
        ["shelf"] = P("m19 21-7-4-7 4V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v16z"),
        ["save"] = P("M12 15V3") + P("M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4") + P("m7 10 5 5 5-5"),
        ["close"] = P("M18 6 6 18") + P("m6 6 12 12"),
        ["check"] = P("M20 6 9 17l-5-5"),
        ["copy"] = """<rect x="8" y="8" width="14" height="14" rx="2"/>""" + P("M4 16a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2"),
        ["settings"] = """<circle cx="12" cy="12" r="3"/>""" + P("M12 2v3M12 19v3M2 12h3M19 12h3M4.930 4.930l2.120 2.120M16.950 16.950l2.120 2.120M4.930 19.070l2.120-2.120M16.950 7.050l2.120-2.120"),
        ["trash"] = P("M3 6h18") + P("M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6") + P("M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2") + P("M10 11v6M14 11v6"),
        ["file"] = P("M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7z") + P("M14 2v5h6"),
        ["folder"] = P("M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.900a2 2 0 0 1-1.690-.9L9.600 3.900A2 2 0 0 0 7.930 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2z"),
        ["image"] = """<rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="9" cy="9" r="2"/>""" + P("m21 15-3.100-3.100a2 2 0 0 0-2.800 0L6 21"),
        ["chevron-down"] = P("m6 9 6 6 6-6"),
        ["chevron-up"] = P("m6 15 6-6 6 6"),
        ["chevron-left"] = P("m15 18-6-6 6-6"),
        ["chevron-right"] = P("m9 18 6-6-6-6"),
        ["external"] = P("M15 3h6v6") + P("M10 14 21 3") + P("M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"),
        ["search"] = """<circle cx="11" cy="11" r="8"/>""" + P("m21 21-4.300-4.300"),
        ["cursor"] = P("M4 4l7.1 17 2.5-7.4L21 11.1z"),
        ["mic"] = P("M12 19v3") + P("M19 10v2a7 7 0 0 1-14 0v-2") + """<rect x="9" y="2" width="6" height="13" rx="3"/>""",
        ["speaker"] = P("M11 4.700a.7.7 0 0 0-1.200-.5L6.400 7.600A1.400 1.400 0 0 1 5.400 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.400a1.400 1.400 0 0 1 1 .4l3.400 3.400a.7.7 0 0 0 1.200-.5z") + P("M16 9a5 5 0 0 1 0 6") + P("M19.400 18.400a9 9 0 0 0 0-12.700"),
        ["play"] = P("M6 4.500v15a1 1 0 0 0 1.500.9l12-7.500a1 1 0 0 0 0-1.700l-12-7.500A1 1 0 0 0 6 4.500z"),
        ["pause"] = """<rect x="14" y="4" width="4" height="16" rx="1"/><rect x="6" y="4" width="4" height="16" rx="1"/>""",
        ["stop"] = """<rect x="5" y="5" width="14" height="14" rx="2"/>""",
        ["record"] = """<circle cx="12" cy="12" r="6" fill="currentColor"/><circle cx="12" cy="12" r="10"/>""",
        ["layers"] = P("M12.800 2.200a2 2 0 0 0-1.600 0L2.600 6.100a1 1 0 0 0 0 1.800l8.600 3.900a2 2 0 0 0 1.600 0l8.600-3.900a1 1 0 0 0 0-1.800z") + P("M2 12a1 1 0 0 0 .6.900l8.600 3.900a2 2 0 0 0 1.600 0l8.600-3.900A1 1 0 0 0 22 12") + P("M2 17a1 1 0 0 0 .6.900l8.600 3.900a2 2 0 0 0 1.600 0l8.600-3.900A1 1 0 0 0 22 17"),
        ["collage"] = """<rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/>""",
        ["rotate"] = P("M21 12a9 9 0 1 1-9-9c2.520 0 4.930 1 6.740 2.740L21 8") + P("M21 3v5h-5"),
        ["flip"] = P("M8 3H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h3") + P("M16 3h3a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-3") + P("M12 20v2M12 14v2M12 8v2M12 2v2"),
        ["rotate-left"] = P("M3 12a9 9 0 1 0 9-9 9.750 9.750 0 0 0-6.740 2.740L3 8") + P("M3 3v5h5"),
        ["radius"] = P("M21 21V11a8 8 0 0 0-8-8H3"),
        ["backdrop"] = P("M12 3a9 9 0 1 0 9 9c0-.5-.4-1-1-1h-3a3 3 0 0 1-2.500-4.700l.6-1c.3-.6 0-1.400-.7-1.600A9 9 0 0 0 12 3z") + """<circle cx="8" cy="10" r="1"/><circle cx="8" cy="15" r="1"/>""",
        ["watermark"] = P("M6 3v12a6 6 0 0 0 12 0V3") + P("M4 21h16"),
        ["history"] = P("M3 12a9 9 0 1 0 9-9 9.750 9.750 0 0 0-6.740 2.740L3 8") + P("M3 3v5h5") + P("M12 7v5l4 2"),
        ["keyboard"] = """<rect x="2" y="4" width="20" height="16" rx="2"/>""" + P("M6 8h.01M10 8h.01M14 8h.01M18 8h.01M8 12h.01M12 12h.01M16 12h.01M7 16h10"),
        ["contrast"] = """<circle cx="12" cy="12" r="10"/><path fill="currentColor" stroke="none" d="M12 2a10 10 0 0 1 0 20z"/>""",
        ["info"] = """<circle cx="12" cy="12" r="10"/>""" + P("M12 16v-4M12 8h.01"),
        ["more"] = """<circle cx="5" cy="12" r="1"/><circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/>""",
        ["clipboard"] = """<rect x="8" y="2" width="8" height="4" rx="1"/>""" + P("M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"),
        ["minus"] = P("M5 12h14"),
        ["plus"] = P("M5 12h14M12 5v14"),
        ["swap"] = P("m16 3 4 4-4 4") + P("M20 7H4") + P("m8 21-4-4 4-4") + P("M4 17h16"),
        ["wifi"] = P("M12 20h.01M2 8.820a15 15 0 0 1 20 0M5 12.859a10 10 0 0 1 14 0M8.500 16.429a5 5 0 0 1 7 0"),
        ["mail"] = """<rect x="2" y="4" width="20" height="16" rx="2"/>""" + P("m22 7-8.970 5.700a1.940 1.940 0 0 1-2.060 0L2 7"),
        ["phone"] = P("M22 16.920v3a2 2 0 0 1-2.180 2 19.790 19.790 0 0 1-8.630-3.070 19.500 19.500 0 0 1-6-6 19.790 19.790 0 0 1-3.070-8.670A2 2 0 0 1 4.110 2h3a2 2 0 0 1 2 1.720 12.840 12.840 0 0 0 .7 2.810 2 2 0 0 1-.45 2.110L8.090 9.910a16 16 0 0 0 6 6l1.270-1.270a2 2 0 0 1 2.110-.45 12.840 12.840 0 0 0 2.810.7A2 2 0 0 1 22 16.920z"),
        ["qr"] = """<rect x="3" y="3" width="6" height="6" rx="1"/><rect x="15" y="3" width="6" height="6" rx="1"/><rect x="3" y="15" width="6" height="6" rx="1"/>""" + P("M13 3v4M13 11h8M3 12h6M13 15v6M17 15v2M21 15v6h-4"),
        ["home"] = P("M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8") + P("M3 10a2 2 0 0 1 .700-1.500l7-6a2 2 0 0 1 2.600 0l7 6A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"),
        ["fullscreen"] = P("M8 3H5a2 2 0 0 0-2 2v3M21 8V5a2 2 0 0 0-2-2h-3M3 16v3a2 2 0 0 0 2 2h3M16 21h3a2 2 0 0 0 2-2v-3"),
        ["timer"] = P("M10 2h4M12 14l3-3") + """<circle cx="12" cy="14" r="8"/>""",
        ["camera"] = P("M14.500 4h-5L7 7H4a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V9a2 2 0 0 0-2-2h-3z") + """<circle cx="12" cy="13" r="3"/>""",
        ["shield"] = P("M20 13c0 5-3.500 7.500-7.700 8.900a1 1 0 0 1-.7 0C7.500 20.500 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.500-1.200 6.200-2.700a1.200 1.200 0 0 1 1.500 0C14.500 3.800 17 5 19 5a1 1 0 0 1 1 1z") + P("m9 12 2 2 4-4"),
        ["scissors"] = """<circle cx="6" cy="6" r="3"/><circle cx="6" cy="18" r="3"/>""" + P("M20 4 8.120 15.880M14.470 14.480 20 20M8.120 8.120 12 12"),
        ["crop"] = P("M6 2v14a2 2 0 0 0 2 2h14") + P("M18 22V8a2 2 0 0 0-2-2H2"),
        ["scroll-down"] = P("m7 6 5 5 5-5") + P("m7 13 5 5 5-5"),
        ["scroll-up"] = P("m17 11-5-5-5 5") + P("m17 18-5-5-5 5"),
        ["scroll-right"] = P("m6 17 5-5-5-5") + P("m13 17 5-5-5-5"),
        ["scroll-left"] = P("m11 17-5-5 5-5") + P("m18 17-5-5 5-5"),
        ["retry"] = P("M3 12a9 9 0 0 1 15-6.700L21 8") + P("M21 3v5h-5") + P("M21 12a9 9 0 0 1-15 6.700L3 16") + P("M3 21v-5h5"),
        ["more"] = """<circle cx="5" cy="12" r="1"/><circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/>""",
        ["sparkle"] = P("M12 3l1.900 5.100a3 3 0 0 0 1.800 1.800L21 12l-5.300 2.100a3 3 0 0 0-1.800 1.800L12 21l-1.900-5.100a3 3 0 0 0-1.800-1.800L3 12l5.300-2.100a3 3 0 0 0 1.800-1.800z"),
        ["bulb"] = P("M9 18h6") + P("M10 21.500h4") + P("M15 14c.2-1 .7-1.700 1.500-2.500A5 5 0 0 0 18 8 6 6 0 0 0 6 8c0 1.300.5 2.600 1.500 3.500.8.8 1.300 1.500 1.500 2.500"),
        ["code"] = P("m8 7-5 5 5 5") + P("m16 7 5 5-5 5"),
        ["grip"] = """<circle cx="9" cy="6" r="1"/><circle cx="15" cy="6" r="1"/><circle cx="9" cy="12" r="1"/><circle cx="15" cy="12" r="1"/><circle cx="9" cy="18" r="1"/><circle cx="15" cy="18" r="1"/>""",
        ["ruler"] = """<rect x="2" y="7" width="20" height="10" rx="1.500"/>""" + P("M6 7v4M10 7v5M14 7v4M18 7v5"),
    }.ToFrozenDictionary();
}
