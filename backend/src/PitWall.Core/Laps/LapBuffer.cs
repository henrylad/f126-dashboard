using System.Collections;
using System.Runtime.CompilerServices;

namespace PitWall.Core.Laps;

/// <summary>
/// Spare chunks for <see cref="LapBuffer{T}"/>. A lap that isn't kept hands its chunks
/// back here and the next lap fills them again, so recording every car at the game's
/// full rate settles into allocating next to nothing. Not thread-safe.
/// </summary>
internal sealed class ChunkPool<T> where T : struct
{
    /// <summary>
    /// Items per chunk: as many as fit in 80 KB, which keeps chunks off the large object
    /// heap (85 KB and up), where memory is only reclaimed by full collections.
    /// </summary>
    public static readonly int ChunkSize = Math.Max(16, 80_000 / Unsafe.SizeOf<T>());

    private readonly Stack<T[]> _free = new();

    /// <summary>Chunks waiting to be reused.</summary>
    public int Free => _free.Count;

    public T[] Rent() => _free.TryPop(out var chunk) ? chunk : new T[ChunkSize];

    public void Return(T[] chunk) => _free.Push(chunk);

    /// <summary>Lets the spare chunks go, e.g. when a session has ended.</summary>
    public void Clear() => _free.Clear();
}

/// <summary>
/// A list that grows in fixed-size chunks from a <see cref="ChunkPool{T}"/>. Unlike a
/// <see cref="List{T}"/> it never copies what it holds to grow, never holds more than
/// one chunk it doesn't need, and gives its chunks back when it shrinks. Once a buffer
/// has been handed out to be read (an archived lap's frames) it must not change again.
/// </summary>
internal sealed class LapBuffer<T>(ChunkPool<T> pool) : IReadOnlyList<T> where T : struct
{
    private readonly List<T[]> _chunks = [];

    public int Count { get; private set; }

    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            var size = ChunkPool<T>.ChunkSize;
            return _chunks[index / size][index % size];
        }
    }

    public void Add(in T item)
    {
        var size = ChunkPool<T>.ChunkSize;
        // Holds exactly the chunks it needs, so a full last chunk means renting one more.
        if (Count == _chunks.Count * size) _chunks.Add(pool.Rent());
        _chunks[Count / size][Count % size] = item;
        Count++;
    }

    /// <summary>Keeps the first <paramref name="count"/> items, handing chunks no longer needed back to the pool.</summary>
    public void Truncate(int count)
    {
        if (count >= Count) return;
        Count = Math.Max(0, count);
        var size = ChunkPool<T>.ChunkSize;
        var needed = (Count + size - 1) / size;
        for (var c = _chunks.Count - 1; c >= needed; c--)
        {
            pool.Return(_chunks[c]);
            _chunks.RemoveAt(c);
        }
    }

    public void Clear() => Truncate(0);

    /// <summary>Index of the last item that matches, or -1.</summary>
    public int FindLastIndex(Predicate<T> match)
    {
        for (var i = Count - 1; i >= 0; i--)
            if (match(this[i])) return i;
        return -1;
    }

    /// <summary>A copy of the items from <paramref name="from"/> on.</summary>
    public List<T> CopyFrom(int from)
    {
        var result = new List<T>(Math.Max(0, Count - from));
        for (var i = Math.Max(0, from); i < Count; i++) result.Add(this[i]);
        return result;
    }

    public IEnumerator<T> GetEnumerator()
    {
        for (var i = 0; i < Count; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
