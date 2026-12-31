using SkiaSharp;

namespace FontGallery.Services;

/// <summary>
/// Thread-safe LRU cache of SKTypeface instances keyed by (file path, face index).
/// Replaces the legacy GDI+ FontRenderCache: sizes are applied at draw time via SKFont,
/// so only typefaces are cached. Failed loads are cached as null to avoid retry storms.
/// </summary>
public sealed class SkiaTypefaceCache : IDisposable
{
    public const int DefaultCapacity = 100;

    private readonly object _sync = new();
    private readonly int _capacity;
    private readonly Dictionary<(string Path, int Face), LinkedListNode<CacheEntry>> _entries = new();
    private readonly LinkedList<CacheEntry> _lruOrder = new();
    private bool _disposed;

    public SkiaTypefaceCache(int capacity = DefaultCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Cache capacity must be at least 1.");
        }
        _capacity = capacity;
    }

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>System default typeface used for symbol-font names and fallbacks.</summary>
    public static SKTypeface DefaultTypeface => SKTypeface.Default;

    public SKTypeface? GetOrCreate(string path, int faceIndex = 0)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var key = (path, faceIndex);
            if (_entries.TryGetValue(key, out var node))
            {
                MoveToFront(node);
                return node.Value.Typeface;
            }

            var typeface = SKTypeface.FromFile(path, faceIndex);
            var newNode = new LinkedListNode<CacheEntry>(new CacheEntry(key, typeface));
            _lruOrder.AddFirst(newNode);
            _entries[key] = newNode;
            EvictIfNeeded();
            return typeface;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            DisposeAll();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            DisposeAll();
        }
    }

    private void DisposeAll()
    {
        foreach (var entry in _lruOrder)
        {
            entry.Typeface?.Dispose();
        }
        _lruOrder.Clear();
        _entries.Clear();
    }

    private void MoveToFront(LinkedListNode<CacheEntry> node)
    {
        if (node != _lruOrder.First)
        {
            _lruOrder.Remove(node);
            _lruOrder.AddFirst(node);
        }
    }

    private void EvictIfNeeded()
    {
        while (_entries.Count > _capacity && _lruOrder.Last is { } tail)
        {
            _lruOrder.RemoveLast();
            _entries.Remove(tail.Value.Key);
            tail.Value.Typeface?.Dispose();
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(SkiaTypefaceCache));
        }
    }

    private sealed record CacheEntry((string Path, int Face) Key, SKTypeface? Typeface);
}