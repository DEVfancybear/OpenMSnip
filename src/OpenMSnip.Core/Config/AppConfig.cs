using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AwAUI;

namespace OpenMSnip.Core;

public enum AutoSnapMode { Off, WindowOnly, WindowAndControls }
public enum RecordingFormat { Gif, Mp4 }
public enum OcrPresentation { Auto, SilentCopy, DualPane }
public enum AppearanceMode { System, Light, Dark }
/// <summary>
/// When the card with a preview comes. SaveOnly means everything that leaves a file, and pictures that the user could not see
/// before, such as the whole screen. The names are in the settings files of version 0.1.0.
/// </summary>
public enum QuickAccessMode { Off, SaveOnly, SaveAndCapture }
public enum ShelfTrigger { TopEdgeHover, ManualOnly, AlwaysShown }
public enum SearchEngine { Bing, Google, Baidu }
public enum FullScreenOutput { Copy, Save, CopyAndSave }
/// <summary>What a left click on the icon next to the clock does.</summary>
public enum TrayClick { Capture, Menu, Window, Shelf }
public enum TranslateWindowPlacement { FollowCursor, ScreenCenter, RememberLast }
/// <summary>Where the translation of a region appears: over the original while the capture stays open, or next to it in a window.</summary>
public enum PictureTranslationView { InPlace, SideBySide }

/// <summary>Position of a window in physical pixels and its size in logical ones.</summary>
public sealed record WindowPlace(int X, int Y, float Width, float Height);

/// <summary>What happens with a finished recording.</summary>
public enum RecordingTarget { Edit, Copy, Save, SaveAs }

public sealed record RecordingOptions
{
    public int Fps { get; init; } = 30;
    public int GifFps { get; init; } = 12;
    /// <summary>Longest side in pixels, 0 for the original size. Large GIF files open slowly everywhere.</summary>
    public int GifSize { get; init; } = 960;
    public int VideoSize { get; init; } = 1920;
    /// <summary>A size of videos: four pixels for each one of the screen, so that each keeps its own color (H.264 stores one for four).</summary>
    public const int Doubled = -2;
    /// <summary>The shortcut and the end of a GIF finish the recording this way.</summary>
    public RecordingTarget Finish { get; init; } = RecordingTarget.Edit;
    public bool SystemAudio { get; init; }
    public bool Microphone { get; init; }
    public bool ShowCursor { get; init; } = true;
    public bool Countdown { get; init; } = true;

    /// <summary>Values from an edited or older file that the encoders accept.</summary>
    public RecordingOptions Limited() => this with
    {
        Fps = Math.Clamp(Fps, 1, 120), GifFps = Math.Clamp(GifFps, 1, 50), GifSize = Longest(GifSize), VideoSize = VideoSize == Doubled ? Doubled : Longest(VideoSize), Finish = Enum.IsDefined(Finish) ? Finish : RecordingTarget.Edit,
    };

    static int Longest(int size) => size <= 0 ? 0 : Math.Clamp(size, 160, 7680);
}

/// <summary>Size of a window without its frame, in logical pixels.</summary>
public readonly record struct WindowSize(float Width, float Height)
{
    [JsonIgnore] public WindowSize Clamped => new(Clamp(Width), Clamp(Height));
    static float Clamp(float v) => float.IsFinite(v) ? Math.Clamp(v, 200, 8000) : 200;
}

/// <summary>User preferences in %APPDATA%\OpenMSnip\config.json. API keys are stored separately, encrypted.</summary>
public sealed class AppConfig
{
    public AppLanguage Language { get; set; } = AppLanguage.System;
    public HotKeyPreset HotKeyPreset { get; set; } = HotKeyPreset.AltLetters;
    public bool HotKeysEnabled { get; set; } = true;
    /// <summary>Overrides per action; null turns the action's shortcut off.</summary>
    public Dictionary<GlobalAction, KeyCombo?> HotKeys { get; set; } = [];
    public Dictionary<CanvasAction, char> CanvasKeyOverrides { get; set; } = [];
    public int ColorIndex { get; set; }
    public float LineWidth { get; set; } = 3;
    /// <summary>The last size of text marks, and the last strength of mosaic and blur.</summary>
    public float FontSize { get; set; } = 18;
    public float BlockSize { get; set; } = 10;
    public bool TextCapsule { get; set; }
    /// <summary>The last look of arrows, of rectangles and ellipses, and of lines.</summary>
    public ArrowStyle ArrowStyle { get; set; }
    public ShapeStyle ShapeStyle { get; set; }
    public bool DashedLines { get; set; }
    public string? SaveDirectory { get; set; }
    /// <summary>Folders chosen in the save dialog, newest first.</summary>
    public List<string> RecentFolders { get; set; } = [];
    public ColorCopyFormat ColorFormat { get; set; } = ColorCopyFormat.Hex;
    public bool ShowShortcutTips { get; set; } = true;
    public bool ShowModeBar { get; set; } = true;
    public bool ShowMagnifier { get; set; } = true;
    public AutoSnapMode AutoSnap { get; set; } = AutoSnapMode.WindowAndControls;
    public RecordingFormat RecordingFormat { get; set; } = RecordingFormat.Gif;
    public bool RecordInteractionHud { get; set; } = true;
    public RecordingOptions Recording { get; set; } = new();
    public OcrPresentation OcrPresentation { get; set; } = OcrPresentation.Auto;
    public bool SelectionBarEnabled { get; set; } = true;
    /// <summary>Asks programs that do not report their selection for a copy. The clipboard is put back.</summary>
    public bool SelectionBarCopies { get; set; } = true;
    public BarPosition SelectionBarPosition { get; set; }
    /// <summary>Shows only an icon at first, which opens into the bar.</summary>
    public bool SelectionBarCompact { get; set; }
    /// <summary>In the order of the buttons. The bar has a menu with the other ones.</summary>
    public List<string> SelectionBarActions { get; set; } = ["OpenLink", "OpenPath", "Translate", "Speak", "Search", "Copy", "Pin", "Shelf"];
    /// <summary>Offers a copied picture as a file in Explorer and as a path in terminals.</summary>
    public bool SmartPaste { get; set; } = true;
    public SearchEngine SearchEngine { get; set; } = SearchEngine.Bing;
    public TranslateWindowPlacement TranslatePlacement { get; set; } = TranslateWindowPlacement.FollowCursor;
    public ExportFormat ExportFormat { get; set; } = ExportFormat.Png;
    public bool ExportAt1x { get; set; }
    public AppearanceMode Appearance { get; set; } = AppearanceMode.Dark;
    /// <summary>The toolbars of the capture screen are white by default.</summary>
    public bool DarkTools { get; set; }
    public string FilenameTemplate { get; set; } = OpenMSnip.Core.FilenameTemplate.Default;
    public BackdropAspect BackdropAspect { get; set; } = BackdropAspect.Auto;
    public WatermarkConfig Watermark { get; set; } = new();
    public float CornerRadiusRatio { get; set; }
    public ShelfTrigger ShelfTrigger { get; set; } = ShelfTrigger.TopEdgeHover;
    public bool AutoAddToShelf { get; set; } = true;
    /// <summary>Strength of the light around pins in percent. 0 leaves only the picture.</summary>
    public int PinGlow { get; set; } = 45;
    public QuickAccessMode QuickAccess { get; set; } = QuickAccessMode.SaveOnly;
    public double ToastSeconds { get; set; } = 2;
    public int HistoryLimit { get; set; } = 15;
    /// <summary>Language tag for text recognition; empty means the languages of the Windows profile.</summary>
    public string OcrLanguage { get; set; } = "";
    public bool OcrMergeParagraphs { get; set; } = true;
    public OcrEngineOptions OcrEngine { get; set; } = new();
    public OcrAutoRules OcrAuto { get; set; } = new();
    /// <summary>Bar codes besides QR are looked for as well.</summary>
    public bool OcrBarcodes { get; set; } = true;
    /// <summary>Letter size in the windows for recognized text and formulas.</summary>
    public float TextWindowFontSize { get; set; } = DefaultTextWindowFontSize;
    public const float DefaultTextWindowFontSize = 13.5f;
    public List<TranslatorProfile> Translators { get; set; } = [new() { Id = "google", Kind = TranslatorKind.Google }];
    public string TranslateFrom { get; set; } = Languages.Auto;
    /// <summary>Target language, and the one used when the text is already in the target language.</summary>
    public string TranslateTo { get; set; } = Languages.SystemLanguage;
    public string TranslateSecond { get; set; } = Languages.SystemLanguage == "en" ? "vi" : "en";
    /// <summary>Service used for pictures, for replacing text and in a new translation window. Empty means the first enabled one.</summary>
    public string MainTranslator { get; set; } = "";
    /// <summary>Is asked when another service fails. Empty means none, so no text goes to a service that the user did not choose.</summary>
    public string BackupTranslator { get; set; } = "";
    /// <summary>Services in the translation window, in their order. Two or more are compared, an empty list means the main one.</summary>
    public List<string> WindowTranslators { get; set; } = [];
    /// <summary>Starts after a pause in typing. Off, because every start sends the text to a service.</summary>
    public bool TranslateWhileTyping { get; set; }
    public PictureTranslationView PictureTranslation { get; set; } = PictureTranslationView.InPlace;
    /// <summary>Target for replacing text: empty like everywhere else, <see cref="ReplaceTargets.Reverse"/>, or a language.</summary>
    public string ReplaceTarget { get; set; } = "";
    public bool MergeLinesOfSelection { get; set; }
    public bool ShowDictionary { get; set; } = true;
    public PolishTone PolishTone { get; set; } = PolishTone.Natural;
    public float TranslateTextSize { get; set; } = 13.5f;
    /// <summary>The translation window stays open when another program gets the focus.</summary>
    public bool KeepTranslateWindow { get; set; }
    public Dictionary<string, WindowPlace> WindowPlaces { get; set; } = [];
    public LatexOptions Latex { get; set; } = new();
    public CollageOptions Collage { get; set; } = new();
    public FullScreenOutput FullScreenOutput { get; set; } = FullScreenOutput.Copy;
    public TrayClick TrayClick { get; set; } = TrayClick.Window;
    const int CurrentRevision = 1;
    /// <summary>Tells settings of earlier versions apart, whose defaults were stored like a choice. Those files have no revision.</summary>
    public int Revision { get; set; } = CurrentRevision;
    /// <summary>Seconds before a delayed capture that is started by its shortcut, and what the menu offers besides.</summary>
    public int DelaySeconds { get; set; } = 3;
    [JsonIgnore] public static IReadOnlyList<int> Delays => [3, 5, 10];
    /// <summary>Asks GitHub for a newer release when a window or the menu is opened.</summary>
    public bool LookForUpdates { get; set; } = true;
    /// <summary>Also looks every few hours, and installs a newer release while nobody uses the computer.</summary>
    public bool InstallUpdates { get; set; } = true;
    /// <summary>The program file that the entry in the Start menu was written for, or empty before the first start.</summary>
    public string StartMenuFor { get; set; } = "";
    /// <summary>The same for the icon on the desktop.</summary>
    public string DesktopFor { get; set; } = "";
    /// <summary>The release that was installed without a question. When the program is still older afterwards, it is not tried again.</summary>
    public string UpdateTried { get; set; } = "";
    /// <summary>The button for the tips stands out until they were opened once.</summary>
    public bool TipsSeen { get; set; }
    /// <summary>The message about where the program stays was shown.</summary>
    public bool ToolbarHintSeen { get; set; }
    /// <summary>Sizes of windows that were changed by hand, by the name of the window.</summary>
    public Dictionary<string, WindowSize> WindowSizes { get; set; } = [];

    [JsonIgnore] public TranslatorProfile? DefaultTranslator => Translators.FirstOrDefault(t => t.Enabled && t.Id == MainTranslator) ?? Translators.FirstOrDefault(t => t.Enabled);

    public KeyCombo? HotKey(GlobalAction action) => HotKeys.TryGetValue(action, out var combo) ? combo : HotKeyPresets.Default(HotKeyPreset, action);

    public void SetHotKey(GlobalAction action, KeyCombo? combo)
    {
        if (combo == HotKeyPresets.Default(HotKeyPreset, action)) HotKeys.Remove(action); else HotKeys[action] = combo;
    }

    public AnnotationStyle DefaultStyle() => new()
    {
        Color = AnnotationStyle.Presets[Math.Clamp(ColorIndex, 0, AnnotationStyle.Presets.Length - 1)],
        LineWidth = Math.Clamp(LineWidth, 1, 18), FontSize = Math.Clamp(FontSize, 10, 96), BlockSize = Math.Clamp(BlockSize, 4, 40), TextCapsule = TextCapsule,
        Arrow = ArrowStyle, Shape = ShapeStyle, Dashed = DashedLines,
    };

    // ---- persistence ----

    public static string Directory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenMSnip");
    public static string FilePath => Path.Combine(Directory, "config.json");

    public static AppConfig Load()
    {
        try { return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new AppConfig(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("config", "Reading config.json failed", e); return new AppConfig(); }
    }

    /// <summary>Reads each setting on its own, so one bad or unknown value resets that setting only.</summary>
    public static AppConfig Parse(string json)
    {
        var config = new AppConfig();
        JsonObject? root;
        try { root = ReadObject(json); }
        catch (JsonException e) { Log.Warn("config", "config.json is not valid JSON; using defaults", e); return config; }
        if (root is null) return config;
        foreach (var property in CoreJson.Default.AppConfig.Properties)
        {
            if (property.Set is not { } set || !root.TryGetPropertyValue(property.Name, out var node) || node is null && !property.IsSetNullable) continue;
            try
            {
                var value = node.Deserialize(CoreJson.Default.GetTypeInfo(property.PropertyType)!);
                // Numbers are read as choices too, whether there is such a choice or not.
                if (!property.PropertyType.IsEnum || Enum.IsDefined(property.PropertyType, value!)) set(config, value);
            }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { Log.Warn("config", $"Ignoring setting {property.Name}", e); }
        }
        // Until 0.2.1 a click on the icon took a screenshot, unless somebody had chosen something else.
        if (!root.ContainsKey("revision") && config.TrayClick == TrayClick.Capture) config.TrayClick = TrayClick.Window;
        config.Revision = CurrentRevision;
        config.Normalize();
        return config;
    }

    /// <summary>Somebody who edits the file by hand may leave a name in it twice. The last one counts, which is also how the values inside are read.</summary>
    static JsonObject? ReadObject(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
        JsonObject root = [];
        foreach (var property in document.RootElement.EnumerateObject()) root[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        return root;
    }

    /// <summary>Brings everything into the range that the settings page offers. The file can be edited by hand or come from another person.</summary>
    void Normalize()
    {
        // A key without a modifier would swallow that key in every program.
        foreach (var (action, combo) in HotKeys.ToList()) if (combo is { IsValidGlobal: false } || !Enum.IsDefined(action)) HotKeys.Remove(action);
        foreach (var (action, key) in CanvasKeyOverrides.ToList()) if (!CanvasKeys.IsUsable(key) || !Enum.IsDefined(action)) CanvasKeyOverrides.Remove(action);
        foreach (var (name, size) in WindowSizes.ToList()) WindowSizes[name] = size.Clamped;
        foreach (var (name, place) in WindowPlaces.ToList()) WindowPlaces[name] = place with { Width = Clamp(place.Width, 200, 8000, 460), Height = Clamp(place.Height, 150, 8000, 300) };
        ColorIndex = Math.Clamp(ColorIndex, 0, AnnotationStyle.Presets.Length - 1);
        LineWidth = Clamp(LineWidth, 1, 18, 3);
        DelaySeconds = Math.Clamp(DelaySeconds, 1, 60);
        HistoryLimit = Math.Clamp(HistoryLimit, 0, 200);
        PinGlow = Math.Clamp(PinGlow, 0, 100);
        ToastSeconds = ToastSeconds <= 0 ? 0 : Math.Clamp(ToastSeconds, 0.5, 30);
        CornerRadiusRatio = Clamp(CornerRadiusRatio, 0, 1, 0);
        TranslateTextSize = Clamp(TranslateTextSize, 11, 22, 13.5f);
        TextWindowFontSize = Clamp(TextWindowFontSize, 11, 24, DefaultTextWindowFontSize);
        OcrAuto = (OcrAuto ?? new()).Clamped();
        Recording = (Recording ?? new()).Limited();
        Watermark = Checked(Watermark);
        Collage = (Collage ?? new()).Checked();
        Collage = Collage with { Watermark = Checked(Collage.Watermark) };
        if (!Enum.IsDefined(Latex.Engine)) Latex = Latex with { Engine = default };
        if (FilenameTemplate.Length > 300) FilenameTemplate = OpenMSnip.Core.FilenameTemplate.Default;
        var defaults = new AppConfig();
        if (TranslateFrom != Languages.Auto && Languages.Find(TranslateFrom) is null) TranslateFrom = defaults.TranslateFrom;
        if (!IsTarget(TranslateTo)) TranslateTo = defaults.TranslateTo;
        if (!IsTarget(TranslateSecond)) TranslateSecond = defaults.TranslateSecond;
        if (ReplaceTarget is not ("" or ReplaceTargets.Reverse) && !IsTarget(ReplaceTarget)) ReplaceTarget = "";
        WindowTranslators.RemoveAll(t => t is null);
        RecentFolders.RemoveAll(f => string.IsNullOrWhiteSpace(f));
        SelectionBarActions.RemoveAll(a => a is null);
        // The key of a service is stored under its id, so two of them cannot share one.
        HashSet<string> ids = [];
        Translators.RemoveAll(t => t is null || t.Id.Length == 0 || !Enum.IsDefined(t.Kind) || !ids.Add(t.Id));

        static bool IsTarget(string code) => Languages.IsCustom(code) || Languages.Find(code) is not null;
        static float Clamp(float value, float min, float max, float otherwise) => float.IsFinite(value) ? Math.Clamp(value, min, max) : otherwise;
        static WatermarkConfig Checked(WatermarkConfig w) => w with { Style = Enum.IsDefined(w.Style) ? w.Style : default, Opacity = Clamp(w.Opacity, 0.15f, 1, 0.78f), SizeScale = Clamp(w.SizeScale, 0.32f, 5.8f, 1), Text = w.Text.Length > 200 ? w.Text[..200] : w.Text };
    }

    public string ToJson() => JsonSerializer.Serialize(this, CoreJson.Default.AppConfig);

    static readonly Lock s_writeLock = new();

    public bool Save() => Write(ToJson());

    public static bool Write(string json)
    {
        try
        {
            lock (s_writeLock)
            {
                System.IO.Directory.CreateDirectory(Directory);
                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, FilePath, overwrite: true);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("config", "Saving config.json failed", e); return false; }
    }
}
