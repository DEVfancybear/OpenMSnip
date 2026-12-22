using System.Text.Json;
using System.Text.Json.Nodes;
using AwAUI;

namespace OpenMSnip.Core;

public enum AutoSnapMode { Off, WindowOnly, WindowAndControls }
public enum RecordingFormat { Gif, Mp4 }
public enum OcrPresentation { Auto, SilentCopy, DualPane }
public enum AppearanceMode { System, Light, Dark }
public enum QuickAccessMode { Off, SaveOnly, SaveAndCapture }
public enum ShelfTrigger { TopEdgeHover, ManualOnly }
public enum SearchEngine { Bing, Google, Baidu }
public enum TranslateWindowPlacement { FollowCursor, ScreenCenter, RememberLast }
/// <summary>Where the translation of a region appears: over the original while the capture stays open, or next to it in a window.</summary>
public enum PictureTranslationView { InPlace, SideBySide }

/// <summary>Position of a window in physical pixels and its size in logical ones.</summary>
public sealed record WindowPlace(int X, int Y, float Width, float Height);

public sealed record RecordingOptions
{
    public int Fps { get; init; } = 30;
    public int GifFps { get; init; } = 15;
    public bool SystemAudio { get; init; }
    public bool Microphone { get; init; }
    public bool ShowCursor { get; init; } = true;
    public bool Countdown { get; init; } = true;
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
    public bool TextCapsule { get; set; }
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
    public List<string> SelectionBarActions { get; set; } = ["OpenLink", "OpenPath", "Translate", "Search", "Copy", "Pin", "Shelf"];
    public SearchEngine SearchEngine { get; set; } = SearchEngine.Bing;
    public TranslateWindowPlacement TranslatePlacement { get; set; } = TranslateWindowPlacement.FollowCursor;
    public ExportFormat ExportFormat { get; set; } = ExportFormat.Png;
    public bool ExportAt1x { get; set; }
    public AppearanceMode Appearance { get; set; } = AppearanceMode.Dark;
    /// <summary>The tool bars of the capture screen are white by default.</summary>
    public bool DarkTools { get; set; }
    public string FilenameTemplate { get; set; } = OpenMSnip.Core.FilenameTemplate.Default;
    public BackdropAspect BackdropAspect { get; set; } = BackdropAspect.Auto;
    public WatermarkConfig Watermark { get; set; } = new();
    public float CornerRadiusRatio { get; set; }
    public ShelfTrigger ShelfTrigger { get; set; } = ShelfTrigger.TopEdgeHover;
    public bool AutoAddToShelf { get; set; } = true;
    public QuickAccessMode QuickAccess { get; set; } = QuickAccessMode.SaveAndCapture;
    public double ToastSeconds { get; set; } = 2;
    public int HistoryLimit { get; set; } = 15;
    /// <summary>Language tag for text recognition; empty means the languages of the Windows profile.</summary>
    public string OcrLanguage { get; set; } = "";
    public bool OcrMergeParagraphs { get; set; } = true;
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

    public TranslatorProfile? DefaultTranslator => Translators.FirstOrDefault(t => t.Enabled && t.Id == MainTranslator) ?? Translators.FirstOrDefault(t => t.Enabled);

    public KeyCombo? HotKey(GlobalAction action) => HotKeys.TryGetValue(action, out var combo) ? combo : HotKeyPresets.Default(HotKeyPreset, action);

    public void SetHotKey(GlobalAction action, KeyCombo? combo)
    {
        if (combo == HotKeyPresets.Default(HotKeyPreset, action)) HotKeys.Remove(action); else HotKeys[action] = combo;
    }

    public AnnotationStyle DefaultStyle() => new()
    {
        Color = AnnotationStyle.Presets[Math.Clamp(ColorIndex, 0, AnnotationStyle.Presets.Length - 1)],
        LineWidth = Math.Clamp(LineWidth, 1, 18), TextCapsule = TextCapsule,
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
        try { root = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException e) { Log.Warn("config", "config.json is not valid JSON; using defaults", e); return config; }
        if (root is null) return config;
        foreach (var property in CoreJson.Default.AppConfig.Properties)
        {
            if (property.Set is not { } set || !root.TryGetPropertyValue(property.Name, out var node) || node is null && !property.IsSetNullable) continue;
            try { set(config, node.Deserialize(CoreJson.Default.GetTypeInfo(property.PropertyType)!)); }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { Log.Warn("config", $"Ignoring setting {property.Name}", e); }
        }
        config.HistoryLimit = Math.Clamp(config.HistoryLimit, 0, 200);
        config.ToastSeconds = config.ToastSeconds <= 0 ? 0 : Math.Clamp(config.ToastSeconds, 0.5, 30);
        config.TranslateTextSize = float.IsFinite(config.TranslateTextSize) ? Math.Clamp(config.TranslateTextSize, 11, 22) : 13.5f;
        config.CornerRadiusRatio = float.IsFinite(config.CornerRadiusRatio) ? Math.Clamp(config.CornerRadiusRatio, 0, 1) : 0;
        return config;
    }

    public string ToJson() => JsonSerializer.Serialize(this, CoreJson.Default.AppConfig);

    static readonly Lock s_writeLock = new();

    public bool Save()
    {
        try
        {
            lock (s_writeLock)
            {
                System.IO.Directory.CreateDirectory(Directory);
                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, ToJson());
                File.Move(temp, FilePath, overwrite: true);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("config", "Saving config.json failed", e); return false; }
    }
}
