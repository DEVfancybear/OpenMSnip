using System.Text.Json;

namespace OpenMSnip.Core;


/// <summary>
/// An ordered list, newest first, in one folder with an index file. Used for the shelf and the history.
/// Only pictures that the store itself wrote are ever deleted; files of the user are references.
/// </summary>
public sealed class ItemStore
{
    readonly string _folder;
    readonly List<StoredItem> _items;
    readonly Lock _lock = new();

    /// <summary>Above this number the oldest items are dropped, first those that nobody added by hand.</summary>
    public int Limit { get; set; }
    /// <summary>So many pictures can be added by hand. 0 means no limit of their own.</summary>
    public int KeptPictures { get; init; }
    /// <summary>The same picture is not added a second time, but moved to the front.</summary>
    public bool Unique { get; init; }
    public event Action? Changed;

    public ItemStore(string folder, int limit)
    {
        (_folder, Limit) = (System.IO.Path.GetFullPath(folder), limit);
        _items = Load();
    }

    string IndexPath => System.IO.Path.Combine(_folder, "index.json");
    public IReadOnlyList<StoredItem> Items { get { lock (_lock) return [.. _items]; } }
    /// <summary>Another picture can only be added by hand after one was removed.</summary>
    public bool IsFull { get { lock (_lock) return KeptPictures > 0 && _items.Count(i => i is StoredPicture { Kept: true }) >= KeptPictures; } }

    List<StoredItem> Load()
    {
        try
        {
            if (File.Exists(IndexPath) && JsonSerializer.Deserialize(File.ReadAllText(IndexPath), CoreJson.Default.ListStoredEntry) is { } entries)
                return [with(capacity: entries.Count), .. entries.Select(e => e?.ToItem()).OfType<StoredItem>().Where(Exists)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Warn("store", "Reading the list failed", e); }
        return [];
    }

    static bool Exists(StoredItem item) => item switch
    {
        StoredPicture p => File.Exists(p.File),
        StoredFile f => File.Exists(f.File) || Directory.Exists(f.File),
        StoredText => true,
    };

    /// <summary>Drops files that were moved or deleted in the meantime. Asking a slow drive may take a while.</summary>
    public void Refresh()
    {
        var gone = Items.Where(i => !Exists(i)).Select(i => i.Id).ToList();
        if (gone.Count > 0) Remove(gone);
    }

    /// <summary>Null when the picture could not be written or there is no room for it.</summary>
    public StoredItem? AddPicture(byte[] png, bool keep = false)
    {
        if (Limit <= 0) return null;
        if (Unique && Find(png) is { } known && (known.Kept || !keep || !IsFull))
        {
            lock (_lock) _items.RemoveAll(i => i.Id == known.Id);
            return Add(known with { Added = DateTime.Now, Kept = known.Kept || keep });
        }
        if (keep && IsFull) return null;
        var id = NewId();
        var path = System.IO.Path.Combine(_folder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{id}.png");
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllBytes(path, png);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("store", "Writing a picture failed", e); return null; }
        return Add(new StoredPicture(id, path, DateTime.Now, keep));
    }

    /// <summary>Equal pictures give equal files, so most are told apart by their length.</summary>
    StoredPicture? Find(byte[] png)
    {
        foreach (var p in Items.OfType<StoredPicture>())
        {
            try { if (new FileInfo(p.File) is { Exists: true } file && file.Length == png.Length && File.ReadAllBytes(p.File).AsSpan().SequenceEqual(png)) return p; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("store", "Reading a picture failed", e); }
        }
        return null;
    }

    public StoredItem AddFile(string path, bool keep = true)
    {
        lock (_lock) _items.RemoveAll(i => i is StoredFile f && f.File.Equals(path, StringComparison.OrdinalIgnoreCase));
        return Add(new StoredFile(NewId(), path, DateTime.Now, keep));
    }

    public StoredItem AddText(string text)
    {
        lock (_lock) _items.RemoveAll(i => i is StoredText t && t.Content == text);
        return Add(new StoredText(NewId(), text, DateTime.Now, Kept: true));
    }

    static string NewId() => Guid.NewGuid().ToString("N")[..12];

    StoredItem Add(StoredItem item)
    {
        lock (_lock)
        {
            _items.Insert(0, item);
            Trim();
            Save();
        }
        Changed?.Invoke();
        return item;
    }

    void Trim()
    {
        while (_items.Count > Math.Max(0, Limit))
        {
            int oldest = _items.FindLastIndex(i => !i.Kept);
            if (oldest < 0) oldest = _items.Count - 1;
            Delete(_items[oldest]);
            _items.RemoveAt(oldest);
        }
    }

    public void Remove(IEnumerable<string> ids)
    {
        lock (_lock)
        {
            foreach (var id in ids.ToList())
                if (_items.Find(i => i.Id == id) is { } item) { _items.Remove(item); Delete(item); }
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>The path comes from a file on disk, so it is checked before anything is deleted.</summary>
    void Delete(StoredItem item)
    {
        if (item is not StoredPicture picture) return;
        var path = System.IO.Path.GetFullPath(picture.File);
        if (!string.Equals(System.IO.Path.GetDirectoryName(path), _folder, StringComparison.OrdinalIgnoreCase) || System.IO.Path.GetExtension(path) != ".png") return;
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("store", "Deleting a picture failed", e); }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(IndexPath + ".tmp", JsonSerializer.Serialize([with(capacity: _items.Count), .. _items.Select(StoredEntry.From)], CoreJson.Default.ListStoredEntry));
            File.Move(IndexPath + ".tmp", IndexPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("store", "Saving the list failed", e); }
    }
}
