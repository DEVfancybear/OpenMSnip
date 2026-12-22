namespace OpenMSnip.Core;

/// <summary>What a recognition service answered: a text, or the reason why there is none.</summary>
public closed record ServiceAnswer
{
    /// <summary>Turns the failures that a service can have into an answer. Stopping by the user is none and goes on to the caller.</summary>
    internal static async Task<ServiceAnswer> From(Func<Task<string>> ask, CancellationToken cancel)
    {
        try { return new ServiceText(await ask()); }
        catch (Exception e) when (e is ServiceException or HttpRequestException or OperationCanceledException && !cancel.IsCancellationRequested) { return new ServiceFailure(Translator.Explain(e)); }
    }
}
public sealed record ServiceText(string Text) : ServiceAnswer;
public sealed record ServiceFailure(string Reason) : ServiceAnswer;
