namespace OpenMSnip.Core;

/// <summary>Paths in the form that a command line takes as one word.</summary>
public static class ShellPath
{
    /// <summary>
    /// Quotes a path when it holds a space or a sign with a meaning of its own. Between double quotes PowerShell and the shells of
    /// Linux still replace what follows a dollar sign, so such a path gets single ones, which only the command prompt does not know.
    /// </summary>
    public static string Quote(string path, bool commandPrompt = false)
    {
        bool plain = true, replaced = false;
        foreach (char c in path)
        {
            plain &= char.IsLetterOrDigit(c) || c is '\\' or '/' or ':' or '.' or '_' or '-';
            replaced |= c is '$' or '`';
        }
        return plain ? path : replaced && !commandPrompt ? $"'{path.Replace("'", "''")}'" : $"\"{path}\"";
    }
}
