using PitWall.Server.Recording;

namespace PitWall.Server.Tests;

public class RecordingFileTests
{
    [Fact]
    public async Task Reads_back_what_was_written_and_ignores_a_truncated_tail()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pitwall-{Guid.NewGuid():N}.f1rec");
        try
        {
            using (var file = File.Create(path))
            {
                RecordingFile.WriteEntry(file, 0, [1, 2, 3]);
                RecordingFile.WriteEntry(file, 33.5, [4, 5]);
                file.Write([9, 9, 9, 9]); // a crash mid-entry
            }

            var packets = await RecordingFile.ReadAllAsync(path, TestContext.Current.CancellationToken);

            Assert.Equal(2, packets.Count);
            Assert.Equal([1, 2, 3], packets[0].Data);
            Assert.Equal(33.5, packets[1].AtMs);
            Assert.Equal([4, 5], packets[1].Data);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A clock that only moves when told to.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 1, 19, 0, 0, TimeSpan.Zero).AddTicks(_ticks);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"pitwall-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task Automatic_recordings_read_back_and_start_a_new_file_after_a_pause()
    {
        var dir = TempDir();
        try
        {
            var time = new ManualTime();
            using (var recorder = new RollingRecorder(dir, 1 << 30, time))
            {
                recorder.Write([1, 2, 3]);
                time.Advance(TimeSpan.FromMilliseconds(16));
                recorder.Write([4, 5]);
                time.Advance(RollingRecorder.NewFileAfter + TimeSpan.FromSeconds(1));
                recorder.Write([6]);
            }

            var files = Directory.GetFiles(dir).Order().ToList();
            Assert.Equal(["2026-12-01_19-00-00.f1rec.gz", "2026-12-01_19-02-01.f1rec.gz"], files.Select(Path.GetFileName));
            var first = await RecordingFile.ReadAllAsync(files[0], TestContext.Current.CancellationToken);
            Assert.Equal([[1, 2, 3], [4, 5]], first.Select(p => p.Data));
            Assert.Equal(16, first[1].AtMs, 3);
            var second = await RecordingFile.ReadAllAsync(files[1], TestContext.Current.CancellationToken);
            Assert.Equal([6], Assert.Single(second).Data);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void The_oldest_automatic_recordings_go_once_they_exceed_the_limit()
    {
        var dir = TempDir();
        try
        {
            var time = new ManualTime();
            var noise = new byte[4000];
            new Random(1).NextBytes(noise); // doesn't compress
            using (var recorder = new RollingRecorder(dir, 6000, time))
            {
                for (var session = 0; session < 3; session++)
                {
                    recorder.Write(noise);
                    time.Advance(RollingRecorder.NewFileAfter + TimeSpan.FromSeconds(1));
                }
            }

            // Each file holds about 4 KB, so only the newest one fits next to the one being written.
            Assert.Equal(["2026-12-01_19-02-01.f1rec.gz", "2026-12-01_19-04-02.f1rec.gz"],
                Directory.GetFiles(dir).Order().Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task A_compressed_recording_cut_off_mid_way_keeps_what_came_before()
    {
        var dir = TempDir();
        try
        {
            var time = new ManualTime();
            using (var recorder = new RollingRecorder(dir, 1 << 30, time))
            {
                for (var i = 0; i < 2000; i++)
                {
                    recorder.Write([(byte)i, 1, 2, 3, 4, 5, 6, 7]);
                    time.Advance(TimeSpan.FromMilliseconds(16));
                }
            }
            var path = Directory.GetFiles(dir).Single();
            var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(path, bytes[..(bytes.Length * 2 / 3)], TestContext.Current.CancellationToken);

            var packets = await RecordingFile.ReadAllAsync(path, TestContext.Current.CancellationToken);

            Assert.InRange(packets.Count, 1, 1999);
            Assert.Equal(Enumerable.Range(0, packets.Count).Select(i => (byte)i), packets.Select(p => p.Data[0]));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
