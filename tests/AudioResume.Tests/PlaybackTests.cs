using System.Text.Json;
using Jellyfin.Plugin.AudioResume;

namespace AudioResume.Tests;

public sealed class PlaybackTests : IDisposable
{
    private static readonly TrackingOptions Defaults = new(true, true, TimeSpan.FromSeconds(30));
    private static readonly long Duration = Ticks(1200);
    private readonly Guid user = Guid.NewGuid();
    private readonly Guid item = Guid.NewGuid();
    private readonly TestClock clock = new();
    private readonly string directory = Directory.CreateTempSubdirectory("audio-resume-").FullName;
    private string FilePath => Path.Combine(directory, "positions.json");
    private PlaybackId Playback(string session, string playId = "play") => new(session, playId, item);
    private string Key(Guid userId) => $"{userId:N}/{item:N}";
    private long Saved(Guid? userId = null) => new PositionStore(FilePath).Get(Key(userId ?? user));
    private PlaybackTracker Tracker() => new(new PositionStore(FilePath), clock);
    private static long Ticks(int seconds) => TimeSpan.FromSeconds(seconds).Ticks;

    [Fact]
    public async Task CheckpointSurvivesRestartAndResumesOnAnotherDeviceWithOneSeek()
    {
        var first = Tracker();
        first.Start(Playback("phone"), user, Duration, 0, Defaults);
        first.Stop(Playback("phone"), Ticks(150), false);

        var second = Tracker();
        var laptop = Playback("laptop");
        second.Start(laptop, user, Duration, 0, Defaults);
        var seeks = new List<long>();
        Task Seek(long position)
        {
            seeks.Add(position);
            return Task.CompletedTask;
        }

        await second.Progress(laptop, 0, Seek);
        second.Start(laptop, user, Duration, 0, Defaults);
        clock.Advance(30);
        await second.Progress(laptop, Ticks(2), Seek);
        Assert.Equal(Ticks(150), Saved());
        await second.Progress(laptop, Ticks(151), Seek);
        await second.Progress(laptop, 0, Seek);
        Assert.Equal(Ticks(151), Saved());
        second.Stop(laptop, Ticks(160), false);
        Assert.Equal(Ticks(160), Saved());
        Assert.Equal([Ticks(150)], seeks);
    }

    [Fact]
    public async Task UnsupportedOrUnconfirmedSeekKeepsCheckpointWhenClientStopsEarly()
    {
        var tracker = Tracker();
        var id = Playback("device");
        tracker.Start(id, user, Duration, 0, Defaults);
        tracker.Stop(id, Ticks(350), false);

        foreach (var canSeek in new[] { true, false })
        {
            tracker.Start(id, user, Duration, 0, Defaults);
            await tracker.Progress(id, 0, canSeek ? _ => Task.CompletedTask : null);
            clock.Advance(60);
            await tracker.Progress(id, Ticks(45), null);
            tracker.Stop(id, Ticks(46), false);
            Assert.Equal(Ticks(350), Saved());
        }
    }

    [Fact]
    public async Task ExplicitClientStartPositionTakesPrecedence()
    {
        var tracker = Tracker();
        var id = Playback("device");
        tracker.Start(id, user, Duration, 0, Defaults);
        tracker.Stop(id, Ticks(350), false);
        tracker.Start(id, user, Duration, Ticks(100), Defaults);
        await tracker.Progress(id, Ticks(101), UnexpectedSeek);
        tracker.Stop(id, Ticks(105), false);
        Assert.Equal(Ticks(105), Saved());
    }

    [Fact]
    public async Task NewestPlaybackOwnsCheckpointAndIgnoresPreviousStops()
    {
        var tracker = Tracker();
        var phone = Playback("phone", "old");
        var laptop = Playback("laptop", "new");
        tracker.Start(phone, user, Duration, 0, Defaults);
        tracker.Start(laptop, user, Duration, 0, Defaults);
        tracker.Stop(phone, Duration, true);

        var next = Playback("laptop", "next");
        tracker.Start(next, user, Duration, 0, Defaults);
        tracker.Stop(laptop, Duration, true);
        await tracker.Progress(laptop, Duration, null);
        tracker.Stop(next, Ticks(223), false);
        Assert.Equal(Ticks(223), Saved());
    }

    [Fact]
    public async Task UsersHaveSeparateCheckpointsAndSharedModeUsesItsOwnKey()
    {
        var other = Guid.NewGuid();
        var tracker = Tracker();
        var first = Playback("first");
        var second = Playback("second");
        tracker.Start(first, user, Duration, 0, Defaults);
        tracker.Start(second, other, Duration, 0, Defaults);
        tracker.Stop(first, Ticks(35), false);
        tracker.Stop(second, Ticks(70), false);
        tracker.Start(second, Guid.Empty, Duration, 0, Defaults);
        await tracker.Progress(second, 0, UnexpectedSeek);
        tracker.Stop(second, Ticks(110), false);
        Assert.Equal(Ticks(35), Saved());
        Assert.Equal(Ticks(70), Saved(other));
        Assert.Equal(Ticks(110), Saved(Guid.Empty));
    }

    [Fact]
    public async Task ProgressIntervalAndSaveOnStopAreIndependent()
    {
        var tracker = Tracker();
        var id = Playback("device");
        tracker.Start(id, user, Duration, 0, Defaults with { SaveOnStop = false, AutoResume = false });
        clock.Advance(29);
        await tracker.Progress(id, Ticks(25), UnexpectedSeek);
        Assert.Equal(0, Saved());
        clock.Advance(1);
        await tracker.Progress(id, Ticks(30), UnexpectedSeek);
        tracker.Stop(id, Ticks(45), false);
        Assert.Equal(Ticks(30), Saved());
        tracker.Start(id, user, Duration, 0, Defaults with { SaveOnStop = false, AutoResume = false });
        await tracker.Progress(id, 0, UnexpectedSeek);
        tracker.Stop(id, Duration - Ticks(2), false);
        Assert.Equal(0, Saved());
    }

    [Fact]
    public async Task CompletionDiscardsCheckpointAndLateProgressInSamePlayback()
    {
        var tracker = Tracker();
        var id = Playback("device");
        tracker.Start(id, user, Duration, 0, Defaults);
        clock.Advance(30);
        await tracker.Progress(id, Ticks(40), null);
        await tracker.Progress(id, Duration - Ticks(3), null);
        clock.Advance(30);
        await tracker.Progress(id, Ticks(85), null);
        tracker.Stop(id, Ticks(85), false);
        Assert.Equal(0, Saved());
        tracker.Start(id, user, Duration, 0, Defaults);
        await tracker.Progress(id, 0, UnexpectedSeek);
    }

    [Fact]
    public void MissingStopPositionPreservesCheckpoint()
    {
        var tracker = Tracker();
        var id = Playback("device");
        tracker.Start(id, user, Duration, 0, Defaults);
        tracker.Stop(id, Ticks(123), false);
        tracker.Start(id, user, Duration, 0, Defaults);
        tracker.Stop(id, null, true);
        Assert.Equal(Ticks(123), Saved());
    }

    [Fact]
    public void FailedWriteLeavesExistingCheckpointReadableAndCanBeRetried()
    {
        var store = new PositionStore(FilePath);
        store.Set(Key(user), Ticks(25));
        Directory.CreateDirectory(FilePath + ".tmp");
        var error = Record.Exception(() => store.Set(Key(user), Ticks(44)));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Equal(Ticks(25), store.Get(Key(user)));
        Assert.Equal(Ticks(25), Saved());
        Directory.Delete(FilePath + ".tmp");
        store.Set(Key(user), Ticks(44));
        Assert.Equal(Ticks(44), Saved());
    }

    [Fact]
    public void CorruptFileIsPreserved()
    {
        const string corrupted = "{broken";
        File.WriteAllText(FilePath, corrupted);
        Assert.Throws<JsonException>(() => new PositionStore(FilePath).Set(Key(user), Ticks(44)));
        Assert.Equal(corrupted, File.ReadAllText(FilePath));
    }

    private static Task UnexpectedSeek(long position) => throw new InvalidOperationException($"Unexpected seek to {position}");

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private sealed class TestClock : TimeProvider
    {
        private long now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => now;
        public void Advance(int seconds) => now += Ticks(seconds);
    }
}
