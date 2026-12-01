using PitWall.Core.Laps;

namespace PitWall.Core.Tests;

public class LapBufferTests
{
    private static readonly int Size = ChunkPool<int>.ChunkSize;

    [Fact]
    public void Holds_items_in_order_across_chunks()
    {
        var buffer = new LapBuffer<int>(new ChunkPool<int>());
        for (var i = 0; i < Size * 2 + 5; i++) buffer.Add(i);

        Assert.Equal(Size * 2 + 5, buffer.Count);
        Assert.Equal(Enumerable.Range(0, Size * 2 + 5), buffer);
        Assert.Equal(Size + 1, buffer[Size + 1]);
        Assert.Equal(Size * 2 + 4, buffer[^1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer[Size * 2 + 5]);
    }

    [Fact]
    public void Truncating_hands_unneeded_chunks_back_and_they_are_reused()
    {
        var pool = new ChunkPool<int>();
        var buffer = new LapBuffer<int>(pool);
        for (var i = 0; i < Size * 3; i++) buffer.Add(i);

        buffer.Truncate(Size + 1);
        Assert.Equal(Size + 1, buffer.Count);
        Assert.Equal(1, pool.Free);
        Assert.Equal(Size, buffer[^1]);

        // A flashback rewinds and the lap carries on from there.
        buffer.Add(-1);
        Assert.Equal(-1, buffer[Size + 1]);

        buffer.Clear();
        Assert.Empty(buffer);
        Assert.Equal(3, pool.Free);

        var next = new LapBuffer<int>(pool);
        next.Add(7);
        Assert.Equal(2, pool.Free);
        Assert.Equal([7], next);
    }

    [Fact]
    public void Finds_and_copies_from_the_end()
    {
        var buffer = new LapBuffer<int>(new ChunkPool<int>());
        for (var i = 0; i < Size + 10; i++) buffer.Add(i * 2);

        Assert.Equal(Size + 4, buffer.FindLastIndex(v => v <= (Size + 4) * 2 + 1));
        Assert.Equal(-1, buffer.FindLastIndex(v => v < 0));
        Assert.Equal([(Size + 8) * 2, (Size + 9) * 2], buffer.CopyFrom(Size + 8));
        Assert.Empty(buffer.CopyFrom(Size + 10));
    }

    [Fact]
    public void Chunks_stay_off_the_large_object_heap()
    {
        Assert.True(ChunkPool<FrameSample>.ChunkSize * System.Runtime.CompilerServices.Unsafe.SizeOf<FrameSample>() < 85_000);
        Assert.True(ChunkPool<Sample>.ChunkSize * System.Runtime.CompilerServices.Unsafe.SizeOf<Sample>() < 85_000);
    }
}
