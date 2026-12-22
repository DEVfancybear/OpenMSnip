namespace OpenMSnip.Core;

/// <summary>What was asked. Two equal requests have the same answer.</summary>
public sealed record TextRequest(TextTask Task, string Text, string Source, string Target, PolishTone Tone)
{
    /// <summary>Only polishing depends on the tone, and only translating on the languages.</summary>
    public TextRequest Reduced => new(Task, Text, Task == TextTask.Translate ? Source : "", Task == TextTask.Translate ? Target : "", Task == TextTask.Polish ? Tone : PolishTone.Natural);
}

/// <summary>Answers of one window, so that going back to a service or language costs no new request.</summary>
public sealed class AnswerCache
{
    const int Limit = 24;
    readonly List<(TranslatorProfile Service, TextRequest Request, ServiceAnswer Answer)> _entries = [];

    /// <summary>An answer of the backup service is stored under that service, never as an answer of the one that failed.</summary>
    public void Add(TextRequest request, ServiceAnswer answer)
    {
        request = request.Reduced;
        _entries.RemoveAll(e => e.Service == answer.Service && e.Request == request);
        if (_entries.Count >= Limit) _entries.RemoveAt(0);
        _entries.Add((answer.Service, request, answer with { Backup = false, Note = null }));
    }

    public ServiceAnswer? Find(TextRequest request, TranslatorProfile service)
    {
        request = request.Reduced;
        return _entries.FindLast(e => e.Service == service && e.Request == request).Answer;
    }

    public void Clear() => _entries.Clear();
}

/// <summary>The last translations. They are kept in memory only and are gone when the program closes.</summary>
public static class TranslationHistory
{
    public const int Limit = 30, Shown = 15;

    /// <param name="Request">With the languages as they were chosen, so that they can be restored.</param>
    /// <param name="Target">The language that was really used.</param>
    public sealed record Entry(TextRequest Request, string Target, IReadOnlyList<ServiceAnswer> Answers);

    static readonly List<Entry> s_entries = [];
    public static IReadOnlyList<Entry> Entries => s_entries;

    /// <summary>Answers of several services to one request become one entry.</summary>
    public static void Add(TextRequest request, string target, ServiceAnswer answer)
    {
        int at = s_entries.FindIndex(e => e.Request.Reduced == request.Reduced);
        IReadOnlyList<ServiceAnswer> answers = at < 0 ? [answer] : [.. s_entries[at].Answers.Where(a => a.Service.Id != answer.Service.Id), answer];
        if (at >= 0) s_entries.RemoveAt(at);
        s_entries.Insert(0, new Entry(request, target, answers));
        if (s_entries.Count > Limit) s_entries.RemoveAt(Limit);
    }

    public static void Clear() => s_entries.Clear();
}
