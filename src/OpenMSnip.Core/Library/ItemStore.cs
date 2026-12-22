using System.Text.Json;

namespace OpenMSnip.Core;

public enum ItemKind { Picture, File, Text }

/// <summary>A picture owned by the store, a file somewhere on the computer, or a text.</summary>
public sealed record StoredItem(string Id, ItemKind Kind, string Path, string Text, DateTime Added)
{
    public string Name => Kind == ItemKind.Text ? Text : System.IO.Path.GetFileName(Path);
}

/// <summary>
/// An ordered list, newest first, in one folder with an index file. Used for the shelf and the history.
/// Only pictures that the store itself wrote are ever deleted; files of the user are references.
/// </summary>
public sealed class ItemStore
{
    readonly string _folder;
    readonly List<StoredItem> _items;
    readonly Lock _lock = new();

    /// <summary>Oldest items are dropped above this number.</summary>
    public int Limit { get; set; }
    public event Action? Changed;

    public ItemStore(string folder, int limit)
    {
        (_folder, Limit) = (System.IO.Path.GetFullPath(folder), limit);
        _items = Load();
    }

    string IndexPath => System.IO.Path.Combine(_folder, "index.json");
    public IReadOnlyList<StoredItem> Items { get { lock (_lock) return [.. _items]; } }

    List<StoredItem> Load()
    {
        try
        {
            if (File.Exists(IndexPath) && JsonSerializer.Deserialize(File.ReadAllText(IndexPath), CoreJson.Default.ListStoredItem) is { } items)
                return [.. items.Where(i => i is { Id: not null, Path: not null, Text: not null } && (i.Kind == ItemKind.Text || File.Exists(i.Path) || i.Kind == ItemKind.File && Directory.Exists(i.Path)))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Warn("store", "Reading the list failed", e); }
        return [];
    }

    public StoredItem? AddPicture(byte[] png)
    {
        if (Limit <= 0) return null;
        var id = Guid.NewGuid().ToString("N")[..12];
        var path = System.IO.Path.Combine(_folder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{id}.png");
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllBytes(path, png);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("store", "Writing a picture failed", e); return null; }
        return Add(new StoredItem(id, ItemKind.Picture, path, "", DateTime.Now));
    }

    public StoredItem AddFile(string path)
    {
        lock (_lock) _items.RemoveAll(i => i.Kind == ItemKind.File && i.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        return Add(new StoredItem(Guid.NewGuid().ToString("N")[..12], ItemKind.File, path, "", DateTime.Now));
    }

    public StoredItem AddText(string text)
    {
        lock (_lock) _items.RemoveAll(i => i.Kind == ItemKind.Text && i.Text == text);
        return Add(new StoredItem(Guid.NewGuid().ToString("N")[..12], ItemKind.Text, "", text, DateTime.Now));
    }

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
        while (_items.Count > Math.Max(0, Limit)) { Delete(_items[^1]); _items.RemoveAt(_items.Count - 1); }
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
        if (item.Kind != ItemKind.Picture) return;
        var path = System.IO.Path.GetFullPath(item.Path);
        if (!string.Equals(System.IO.Path.GetDirectoryName(path), _folder, StringComparison.OrdinalIgnoreCase) || System.IO.Path.GetExtension(path) != ".png") return;
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("store", "Deleting a picture failed", e); }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(IndexPath + ".tmp", JsonSerializer.Serialize(_items, CoreJson.Default.ListStoredItem));
            File.Move(IndexPath + ".tmp", IndexPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("store", "Saving the list failed", e); }
    }
}
