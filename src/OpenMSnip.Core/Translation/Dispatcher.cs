using System.Diagnostics;

namespace OpenMSnip.Core;

/// <param name="Note">Why another service than the expected one answered, or null.</param>
/// <param name="Backup">The backup service answered.</param>
public sealed record TextAnswer(string Text, TranslatorProfile Service, double Seconds, string? Note = null, bool Backup = false);

/// <summary>Chooses the service for a request, and the backup service when the first one fails.</summary>
/// <param name="secret">Returns a stored key by its id.</param>
public sealed class Dispatcher(AppConfig config, Translator translator, Func<string, string> secret)
{
    public const int MaxCompared = 6;

    /// <summary>The service together with its extra headers, which are not part of the settings.</summary>
    TranslatorProfile Complete(TranslatorProfile p) => p.HasHeaders ? p with { Headers = secret(TranslatorProfile.HeadersSecret(p.Id)) } : p;

    /// <summary>What still has to be entered for this service, or null when it can answer.</summary>
    public string? Missing(TranslatorProfile p) => Complete(p).Missing(secret(p.Id));

    static bool Fits(TranslatorProfile p, TextTask task) => p.IsLlm || !task.NeedsModel();

    /// <summary>The first service that can answer, for functions that need a language model but have no setting of their own.</summary>
    public TranslatorProfile? FirstReady(TextTask task) => config.Translators.FirstOrDefault(p => p.Enabled && Fits(p, task) && Missing(p) is null);

    /// <summary>The main service. When it cannot answer, another one that is switched on takes its place, and the note says so.</summary>
    public (TranslatorProfile Service, string? Note) Default(TextTask task = TextTask.Translate)
    {
        var main = config.Translators.FirstOrDefault(p => p.Id == config.MainTranslator) ?? config.DefaultTranslator;
        string? reason = main is null || !Fits(main, task) ? null : main.Enabled ? Missing(main) : L.T("it is switched off");
        if (main is not null && Fits(main, task) && reason is null) return (main, null);
        if (FirstReady(task) is { } other) return (other, reason is null ? null : L.T("{0} was skipped ({1})", main!.DisplayName, reason));
        if (task.NeedsModel()) throw new ServiceException(L.T("This needs a language model. Add one in the settings"));
        throw new ServiceException(reason is null ? L.T("No translation service is enabled. Add one in the settings") : L.T("{0} cannot be used: {1}", main!.DisplayName, reason));
    }

    /// <summary>The services of the translation window in their order. More than one are compared. The note is that of <see cref="Default"/>.</summary>
    public (IReadOnlyList<TranslatorProfile> Services, string? Note) Chosen(TextTask task)
    {
        List<TranslatorProfile> chosen = [.. config.WindowTranslators.Select(id => config.Translators.FirstOrDefault(p => p.Id == id)).OfType<TranslatorProfile>().Where(p => p.Enabled && Fits(p, task)).Distinct().Take(MaxCompared)];
        if (chosen.Count > 0) return (chosen, null);
        var (service, note) = Default(task);
        return ([service], note);
    }

    /// <summary>Sends one request. A failed service is replaced by the backup service when <paramref name="backup"/> is set and the user has chosen one.</summary>
    public async Task<TextAnswer> AskAsync(TextTask task, TranslatorProfile service, string text, string source, string target, PolishTone tone = PolishTone.Natural, bool backup = false, Action<string>? partial = null, CancellationToken cancel = default)
    {
        var (answer, used, seconds) = await WithBackup(service, task, backup, p => translator.RunAsync(task, Complete(p), secret(p.Id), text, source, target, tone, partial, cancel), cancel);
        return new TextAnswer(answer, used, seconds, Backup: used != service);
    }

    /// <summary>Translates the pieces of a picture with the main service, or the backup service when that fails.</summary>
    public async Task<(string[] Texts, TextAnswer Answer)> AskLinesAsync(IReadOnlyList<string> lines, string source, string target, TranslatorProfile? service = null, Action<Translator.PartialLines>? partial = null, CancellationToken cancel = default)
    {
        var (main, note) = service is null ? Default() : (service, null);
        var (texts, used, seconds) = await WithBackup(main, TextTask.Translate, true, p => translator.TranslateLinesAsync(Complete(p), secret(p.Id), lines, source, target, cancel, partial), cancel);
        return (texts, new TextAnswer(string.Join("\n", texts), used, seconds, note, used != main));
    }

    async Task<(T Answer, TranslatorProfile Used, double Seconds)> WithBackup<T>(TranslatorProfile service, TextTask task, bool backup, Func<TranslatorProfile, Task<T>> ask, CancellationToken cancel)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            if (Missing(service) is { } missing) throw new ServiceException(L.T("{0} cannot be used: {1}", service.DisplayName, missing));
            return (await ask(service), service, Stopwatch.GetElapsedTime(start).TotalSeconds);
        }
        catch (Exception e) when (backup && !cancel.IsCancellationRequested && config.Translators.FirstOrDefault(p => p.Id == config.BackupTranslator) is { Enabled: true } other && other != service && Fits(other, task) && Missing(other) is null)
        {
            Translator.LogFailure($"{service.Kind} failed, asking the backup service", e);
            start = Stopwatch.GetTimestamp();
            try { return (await ask(other), other, Stopwatch.GetElapsedTime(start).TotalSeconds); }
            // The first error says what is wrong with the service that the user expects.
            catch (Exception second) when (!cancel.IsCancellationRequested) { Translator.LogFailure("The backup service failed too", second); throw new ServiceException(Translator.Explain(e)); }
        }
    }

    public async Task<(string Sound, string Meaning)?> LookUpAsync(TranslatorProfile model, string word, CancellationToken cancel = default)
    {
        var (system, user) = TextTasks.DictionaryPrompt(word);
        return TextTasks.ReadEntry(await translator.Llm.AskAsync(Complete(model), secret(model.Id), system, user, null, null, cancel, 0.1, think: false));
    }

    public Task<IReadOnlyList<string>> ModelsAsync(TranslatorProfile p, string key, string headers, CancellationToken cancel = default) => translator.Llm.ModelsAsync(p with { Headers = headers }, key, cancel);
}

/// <summary>The target language for replacing text in another program.</summary>
public static class ReplaceTargets
{
    /// <summary>Answers in the language that was last read in the same program.</summary>
    public const string Reverse = "reverse";

    const int MaxPrograms = 16;
    static readonly TimeSpan s_kept = TimeSpan.FromMinutes(30);
    static readonly Dictionary<string, (string Language, DateTime Time)> s_read = [];

    /// <summary>Remembers the language of a text that the user has read as a translation.</summary>
    /// <param name="program">Name of the program that showed the text.</param>
    public static void Remember(string program, string text, DateTime now)
    {
        var language = Languages.Detect(text);
        if (program.Length == 0 || language == Languages.Auto) return;
        s_read[program] = (language, now);
        foreach (var old in s_read.Where(r => now - r.Value.Time > s_kept).Select(r => r.Key).ToList()) s_read.Remove(old);
        while (s_read.Count > MaxPrograms) s_read.Remove(s_read.MinBy(r => r.Value.Time).Key);
    }

    public static void Forget() => s_read.Clear();

    /// <summary>The language into which a text of the user is translated, and whether it is the one that was read before.</summary>
    public static (string Target, bool Reversed) Resolve(AppConfig config, string text, string program, DateTime now)
    {
        if (config.ReplaceTarget == Reverse && s_read.TryGetValue(program, out var read) && now - read.Time <= s_kept && Languages.Detect(text) != read.Language)
        {
            s_read[program] = (read.Language, now);
            return (read.Language, true);
        }
        return config.ReplaceTarget is "" or Reverse
            ? (Languages.ResolveTarget(text, Languages.Auto, config.TranslateTo, config.TranslateSecond), false)
            : (Languages.ResolveTarget(text, Languages.Auto, config.ReplaceTarget, config.TranslateTo), false);
    }
}
