using Avalonia.Platform;
using FontGallery.Platform;
using SkiaSharp;

namespace FontGallery.Services;

/// <summary>
/// Reference-counted wrapper around an <see cref="SKTypeface"/> so the UI thread can evict
/// or replace a typeface while the compositor/render thread is still drawing with it.
/// </summary>
internal sealed class RefCountedTypeface
{
    private int _refCount = 1;

    public RefCountedTypeface(SKTypeface? typeface) => Typeface = typeface;

    public SKTypeface? Typeface { get; }

    public bool IsDisposed => Volatile.Read(ref _refCount) == 0;

    public SkiaTypefaceLease? TryAcquireLease()
    {
        while (true)
        {
            var current = Volatile.Read(ref _refCount);
            if (current <= 0)
            {
                return null;
            }
            if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
            {
                return new SkiaTypefaceLease(this);
            }
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refCount) == 0)
        {
            Typeface?.Dispose();
        }
    }
}

/// <summary>
/// Scoped lease on a reference-counted <see cref="SKTypeface"/>. Disposing the lease
/// releases the caller's reference and disposes the underlying native typeface once the
/// last reference is released.
/// </summary>
public sealed class SkiaTypefaceLease : IDisposable
{
    private RefCountedTypeface? _owner;

    internal SkiaTypefaceLease(RefCountedTypeface? owner) => _owner = owner;

    public SKTypeface? Typeface => Volatile.Read(ref _owner)?.Typeface;

    public void Dispose()
    {
        var owner = Interlocked.Exchange(ref _owner, null);
        owner?.Release();
    }
}

/// <summary>
/// Thread-safe LRU cache of SKTypeface instances keyed by (file path, face index).
/// Replaces the legacy GDI+ FontRenderCache: sizes are applied at draw time via SKFont,
/// so only typefaces are cached. Failed loads are cached as null to avoid retry storms.
/// Use <see cref="Acquire"/> when handing a typeface to an asynchronous render operation
/// so LRU eviction cannot dispose a typeface while the render thread is still using it.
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

    private static readonly Lazy<SKTypeface> DefaultTypefaceLazy = new(ResolveDefaultTypeface);

    /// <summary>System default typeface used for symbol-font names and fallbacks.</summary>
    public static SKTypeface DefaultTypeface => DefaultTypefaceLazy.Value;

    private static SKTypeface ResolveDefaultTypeface()
    {
        var sysDefault = SKTypeface.Default;
        if (sysDefault is not null && sysDefault.GlyphCount > 0)
        {
            return sysDefault;
        }

        // On Linux, Avalonia ships SkiaSharp.NativeAssets.Linux.NoDependencies (no fontconfig),
        // so SKTypeface.Default is an empty stub with 0 glyphs. Fall back to the bundled Inter font.
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-Regular.ttf"));
            using var data = SKData.Create(stream);
            var inter = SKTypeface.FromData(data);
            if (inter is not null && inter.GlyphCount > 0)
            {
                return inter;
            }
            inter?.Dispose();
        }
        catch (Exception)
        {
            // AssetLoader may not be initialized in headless unit tests.
        }

        // Headless fallback: pick the first usable installed system font file.
        var checkedCount = 0;
        foreach (var path in FontFileEnumerator.CreateForCurrentPlatform().EnumerateFontFiles())
        {
            if (++checkedCount > 50)
            {
                break;
            }
            var tf = SKTypeface.FromFile(path, 0);
            if (tf is not null && tf.GlyphCount > 0)
            {
                return tf;
            }
            tf?.Dispose();
        }

        return SKTypeface.Default;
    }

    public SKTypeface? GetOrCreate(string path, int faceIndex = 0)
    {
        lock (_sync)
        {
            return GetOrCreateRefLocked(path, faceIndex).Typeface;
        }
    }

    /// <summary>
    /// Returns a reference-counted lease for the requested typeface. The underlying
    /// <see cref="SKTypeface"/> remains valid until the returned lease is disposed,
    /// even if the entry is evicted from the LRU cache or the cache is disposed.
    /// </summary>
    public SkiaTypefaceLease Acquire(string path, int faceIndex = 0)
    {
        lock (_sync)
        {
            var entryRef = GetOrCreateRefLocked(path, faceIndex);
            return entryRef.TryAcquireLease() ?? new SkiaTypefaceLease(null);
        }
    }

    /// <summary>
    /// Non-throwing variant of <see cref="Acquire"/> for render paths that may run during
    /// window teardown after the cache has been disposed.
    /// </summary>
    public SkiaTypefaceLease? TryAcquire(string path, int faceIndex = 0)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return null;
            }
            var entryRef = GetOrCreateRefLocked(path, faceIndex);
            return entryRef.TryAcquireLease();
        }
    }

    private RefCountedTypeface GetOrCreateRefLocked(string path, int faceIndex)
    {
        ThrowIfDisposed();
        var key = (path, faceIndex);
        if (_entries.TryGetValue(key, out var node))
        {
            MoveToFront(node);
            return node.Value.EntryRef;
        }

        var typeface = SKTypeface.FromFile(path, faceIndex);
        var entryRef = new RefCountedTypeface(typeface);
        var newNode = new LinkedListNode<CacheEntry>(new CacheEntry(key, entryRef));
        _lruOrder.AddFirst(newNode);
        _entries[key] = newNode;
        EvictIfNeeded();
        return entryRef;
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
            entry.EntryRef.Release();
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
            tail.Value.EntryRef.Release();
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(SkiaTypefaceCache));
        }
    }

    private sealed record CacheEntry((string Path, int Face) Key, RefCountedTypeface EntryRef);
}