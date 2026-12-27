using System.IO;
namespace Fala;

// Reports changes in library folders, so a full scan does not have to run every few minutes.
internal sealed class FolderWatch : IDisposable
{
    readonly Dictionary<string, FileSystemWatcher> active = new(StringComparer.OrdinalIgnoreCase);
    int touched;
    public bool Complete { get; private set; } = true;
    public bool Take() => Interlocked.Exchange(ref touched, 0) == 1;
    public void Set(IReadOnlyCollection<string> folders)
    {
        foreach (var gone in active.Keys.Except(folders, StringComparer.OrdinalIgnoreCase).ToArray())
            Drop(gone);
        Complete = true;
        foreach (var folder in folders.Where(x => !active.ContainsKey(x)))
        {
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, InternalBufferSize = 65536, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
                watcher.Changed += Touch;
                watcher.Created += Touch;
                watcher.Deleted += Touch;
                watcher.Renamed += Touch;
                watcher.Error += (_, _) => { Volatile.Write(ref touched, 1); failed.Enqueue(folder); };
                watcher.EnableRaisingEvents = true;
                active[folder] = watcher;
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
            {
                watcher?.Dispose();
                Complete = false;
            }
        }
        // A disconnected drive raises an error; its watcher is created again on the next call.
        while (failed.TryDequeue(out var folder))
        {
            Drop(folder);
            Complete = false;
        }
    }
    readonly System.Collections.Concurrent.ConcurrentQueue<string> failed = new();
    void Touch(object sender, FileSystemEventArgs e) => Volatile.Write(ref touched, 1);
    void Drop(string folder)
    {
        if (active.Remove(folder, out var watcher))
            watcher.Dispose();
    }
    public void Dispose()
    {
        foreach (var folder in active.Keys.ToArray())
            Drop(folder);
    }
}
