namespace Jellyfin.Plugin.AudioResume;

internal readonly record struct PlaybackId(string Session, string? PlaySession, Guid Item);

internal readonly record struct TrackingOptions(bool AutoResume, bool SaveOnStop, TimeSpan SaveInterval);

internal sealed class PlaybackTracker(PositionStore store, TimeProvider clock)
{
    private static readonly long MinimumPosition = TimeSpan.FromSeconds(1).Ticks;
    private static readonly long CompletionWindow = TimeSpan.FromSeconds(5).Ticks;
    private static readonly long SeekTolerance = TimeSpan.FromSeconds(2).Ticks;
    private static readonly TimeSpan SeekWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SeekSettlingTime = TimeSpan.FromSeconds(8);
    private readonly object gate = new();
    private readonly Dictionary<string, Playback> sessions = [];
    private readonly Dictionary<string, Playback> writers = [];

    public void Start(PlaybackId id, Guid user, long duration, long? initialPosition, TrackingOptions options)
    {
        lock (gate)
        {
            if (sessions.TryGetValue(id.Session, out var running) && running.Id == id)
            {
                return;
            }

            RemoveSession(id.Session);
            var key = $"{user:N}/{id.Item:N}";
            var saved = store.Get(key);
            var target = options.AutoResume && initialPosition.GetValueOrDefault() <= SeekTolerance
                && saved >= MinimumPosition && !IsComplete(saved, duration)
                && saved > initialPosition.GetValueOrDefault()
                ? saved
                : 0;

            var playback = new Playback(id, key, duration, options, clock.GetTimestamp(), target);
            sessions[id.Session] = playback;
            writers[key] = playback;
        }
    }

    public Task Progress(PlaybackId id, long? position, Func<long, Task>? sendSeek)
    {
        lock (gate)
        {
            if (position is not >= 0 || Find(id) is not { } playback || !IsWriter(playback) || playback.Completed)
            {
                return Task.CompletedTask;
            }

            if (IsComplete(position.Value, playback.Duration))
            {
                Complete(playback);
                return Task.CompletedTask;
            }

            var now = clock.GetTimestamp();
            if (playback.Target > 0)
            {
                if (position.Value >= playback.Target
                    || (playback.SeekSent && position.Value >= playback.Target - SeekTolerance && position.Value > SeekTolerance))
                {
                    playback.SeekSettledAt = playback.SeekSent ? now : null;
                    playback.SettledPosition = position.Value;
                    playback.Target = 0;
                }
                else if (!playback.SeekSent && sendSeek is not null
                    && clock.GetElapsedTime(playback.StartedAt, now) <= SeekWindow
                    && position.Value < SeekWindow.Ticks)
                {
                    playback.SeekSent = true;
                    return sendSeek(playback.Target);
                }
            }

            if (CanSave(playback, position.Value, now)
                && clock.GetElapsedTime(playback.LastSavedAt, now) >= playback.Options.SaveInterval)
            {
                Save(playback, position.Value);
                playback.LastSavedAt = now;
            }

            return Task.CompletedTask;
        }
    }

    public void Stop(PlaybackId id, long? position, bool playedToCompletion, bool enabled = true)
    {
        lock (gate)
        {
            if (Find(id) is not { } playback)
            {
                return;
            }

            try
            {
                if (!enabled || !IsWriter(playback) || playback.Completed || position is not >= 0)
                {
                    return;
                }

                if (playedToCompletion || IsComplete(position.Value, playback.Duration))
                {
                    Complete(playback);
                }
                else if (playback.Options.SaveOnStop && CanSave(playback, position.Value, clock.GetTimestamp()))
                {
                    Save(playback, position.Value);
                }
            }
            finally
            {
                RemoveSession(id.Session);
            }
        }
    }

    public void EndSession(string sessionId)
    {
        lock (gate)
        {
            RemoveSession(sessionId);
        }
    }

    private Playback? Find(PlaybackId id)
    {
        if (!sessions.TryGetValue(id.Session, out var playback) || playback.Id.Item != id.Item)
        {
            return null;
        }

        // Some clients omit the playback ID in individual reports.
        return string.IsNullOrEmpty(id.PlaySession) || string.IsNullOrEmpty(playback.Id.PlaySession)
            || id.PlaySession == playback.Id.PlaySession ? playback : null;
    }

    private bool IsWriter(Playback playback) => writers.GetValueOrDefault(playback.Key) == playback;

    private void RemoveSession(string sessionId)
    {
        if (sessions.Remove(sessionId, out var playback) && IsWriter(playback))
        {
            writers.Remove(playback.Key);
        }
    }

    private bool CanSave(Playback playback, long position, long now)
    {
        if (playback.Target > 0)
        {
            return position >= playback.Target;
        }

        return playback.SeekSettledAt is not { } settled
            || clock.GetElapsedTime(settled, now) >= SeekSettlingTime
            || position >= playback.SettledPosition - SeekTolerance;
    }

    private void Save(Playback playback, long position) =>
        store.Set(playback.Key, position >= MinimumPosition ? position : 0);

    private void Complete(Playback playback)
    {
        store.Set(playback.Key, 0);
        playback.Completed = true;
    }

    private static bool IsComplete(long position, long duration) =>
        position >= duration - Math.Min(CompletionWindow, duration / 10);

    private sealed class Playback(
        PlaybackId id, string key, long duration, TrackingOptions options, long startedAt, long target)
    {
        public PlaybackId Id { get; } = id;
        public string Key { get; } = key;
        public long Duration { get; } = duration;
        public TrackingOptions Options { get; } = options;
        public long StartedAt { get; } = startedAt;
        public long LastSavedAt { get; set; } = startedAt;
        public long Target { get; set; } = target;
        public bool SeekSent { get; set; }
        public long? SeekSettledAt { get; set; }
        public long SettledPosition { get; set; }
        public bool Completed { get; set; }
    }
}
