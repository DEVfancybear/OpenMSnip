namespace OpenMSnip.Core;

/// <summary>Something on the shelf or in the history. It is a picture, a file or a text, and nothing else.</summary>
/// <param name="Kept">Added by hand. Pictures that come by themselves never push it out.</param>
public closed record StoredItem(string Id, DateTime Added, bool Kept)
{
    public abstract string Name { get; }
    /// <summary>Empty for text.</summary>
    public virtual string Path => "";
    /// <summary>Empty for pictures and files.</summary>
    public virtual string Text => "";
}

/// <summary>A picture that the store wrote itself and deletes again.</summary>
public sealed record StoredPicture(string Id, string File, DateTime Added, bool Kept = false) : StoredItem(Id, Added, Kept)
{
    public override string Name => System.IO.Path.GetFileName(File);
    public override string Path => File;
}

/// <summary>A file or a folder of the user, which is only pointed at.</summary>
public sealed record StoredFile(string Id, string File, DateTime Added, bool Kept = false) : StoredItem(Id, Added, Kept)
{
    public override string Name => System.IO.Path.GetFileName(File);
    public override string Path => File;
}

public sealed record StoredText(string Id, string Content, DateTime Added, bool Kept = false) : StoredItem(Id, Added, Kept)
{
    public override string Name => Content;
    public override string Text => Content;
}

public enum ItemKind { Picture, File, Text }

/// <summary>One entry of index.json. Version 0.1.0 wrote the same names, without the last one, so its lists stay readable.</summary>
public sealed record StoredEntry(string? Id, ItemKind Kind, string? Path, string? Text, DateTime Added, bool Kept = false)
{
    public static StoredEntry From(StoredItem item) => item switch
    {
        StoredPicture p => new(p.Id, ItemKind.Picture, p.File, "", p.Added, p.Kept),
        StoredFile f => new(f.Id, ItemKind.File, f.File, "", f.Added, f.Kept),
        StoredText t => new(t.Id, ItemKind.Text, "", t.Content, t.Added, t.Kept),
    };

    /// <summary>Null for an entry that somebody damaged.</summary>
    public StoredItem? ToItem() => this switch
    {
        { Id: not null, Kind: ItemKind.Picture, Path.Length: > 0 } => new StoredPicture(Id, Path, Added, Kept),
        { Id: not null, Kind: ItemKind.File, Path.Length: > 0 } => new StoredFile(Id, Path, Added, Kept),
        { Id: not null, Kind: ItemKind.Text, Text: not null } => new StoredText(Id, Text, Added, Kept),
        _ => null,
    };
}
