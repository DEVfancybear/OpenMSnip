using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>A newer version, and what is new in it as plain text.</summary>
public sealed record Offer(ReleaseInfo Release, string Notes)
{
    public string Version => Release.Version.ToString(3);
}

/// <summary>How far the program is with updates. Each step holds what belongs to it, so there is no progress without a download and no package without a release.</summary>
public closed record UpdateState
{
    public sealed record Idle : UpdateState;
    public sealed record Checking : UpdateState;
    public sealed record Current : UpdateState;
    public sealed record NoRelease : UpdateState;
    public sealed record Available(Offer Offer) : UpdateState;
    public sealed record Downloading(Offer Offer, int Percent) : UpdateState;
    public sealed record Ready(Offer Offer, string Package) : UpdateState;
    /// <param name="Offer">Null when the check itself failed.</param>
    public sealed record Failed(string Message, Offer? Offer) : UpdateState;
}
