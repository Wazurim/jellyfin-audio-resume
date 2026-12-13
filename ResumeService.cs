using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Events.Session;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AudioResume;

internal sealed class ResumeService(
    ISessionManager sessions,
    ILibraryManager libraries,
    ILogger<ResumeService> logger)
    : IEventConsumer<PlaybackStartEventArgs>, IEventConsumer<PlaybackProgressEventArgs>,
        IEventConsumer<PlaybackStopEventArgs>, IEventConsumer<SessionEndedEventArgs>
{
    private readonly Lazy<PlaybackTracker> tracker = new(() =>
        new PlaybackTracker(new PositionStore(Plugin.Instance!.StatePath), TimeProvider.System));

    public Task OnEvent(PlaybackStartEventArgs args)
    {
        if (args.Session is not { } session)
        {
            return Task.CompletedTask;
        }

        var settings = Plugin.Instance?.Configuration;
        if (settings is not { Enabled: true } || session.UserId == Guid.Empty
            || args.Item is not Audio item || item.RunTimeTicks is not > 0
            || item.RunTimeTicks < TimeSpan.FromMinutes(Math.Clamp(settings.MinimumMinutes, 0, 1440)).Ticks
            || !IsTargetLibrary(item, settings))
        {
            if (tracker.IsValueCreated)
            {
                tracker.Value.EndSession(session.Id);
            }

            return Task.CompletedTask;
        }

        var options = new TrackingOptions(settings.AutoResume, settings.SaveOnStop,
            TimeSpan.FromSeconds(Math.Clamp(settings.SaveSeconds, 5, 600)));
        tracker.Value.Start(GetId(args), settings.PerUser ? session.UserId : Guid.Empty,
            item.RunTimeTicks.Value, args.PlaybackPositionTicks, options);
        return Task.CompletedTask;
    }

    public Task OnEvent(PlaybackProgressEventArgs args)
    {
        if (!tracker.IsValueCreated || Plugin.Instance?.Configuration.Enabled != true
            || args.IsAutomated || args.Item is not Audio || args.Session is not { } session)
        {
            return Task.CompletedTask;
        }

        var seek = session.NowPlayingItem?.Id == args.Item.Id && session.PlayState.CanSeek
            && session.SupportsRemoteControl && !args.IsPaused;
        return tracker.Value.Progress(GetId(args), args.PlaybackPositionTicks,
            seek ? position => SendSeek(session.Id, args.Item.Id, position) : null);
    }

    public Task OnEvent(PlaybackStopEventArgs args)
    {
        if (tracker.IsValueCreated && args.Item is Audio && args.Session is not null)
        {
            tracker.Value.Stop(GetId(args), args.PlaybackPositionTicks, args.PlayedToCompletion,
                Plugin.Instance?.Configuration.Enabled == true);
        }

        return Task.CompletedTask;
    }

    public Task OnEvent(SessionEndedEventArgs args)
    {
        if (tracker.IsValueCreated)
        {
            tracker.Value.EndSession(args.Argument.Id);
        }

        return Task.CompletedTask;
    }

    private static PlaybackId GetId(PlaybackProgressEventArgs args) =>
        new(args.Session.Id, string.IsNullOrEmpty(args.PlaySessionId) ? null : args.PlaySessionId, args.Item.Id);

    private bool IsTargetLibrary(BaseItem item, Settings settings)
    {
        var ids = settings.LibraryIds;
        if (ids is not { Length: > 0 })
        {
            if (string.IsNullOrWhiteSpace(settings.LibraryName))
            {
                return false;
            }

            // Resolve the default and configurations saved before the library picker.
            var matches = libraries.GetVirtualFolders()
                .Where(folder => string.Equals(folder.Name, settings.LibraryName, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (matches.Length != 1 || !Guid.TryParse(matches[0].ItemId, out var id))
            {
                return false;
            }

            ids = [id];
        }

        return libraries.GetCollectionFolders(item).Any(folder => ids.Contains(folder.Id));
    }

    private async Task SendSeek(string session, Guid item, long position)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await sessions.SendPlaystateCommand(session, session, new PlaystateRequest
            {
                Command = PlaystateCommand.Seek,
                SeekPositionTicks = position
            }, timeout.Token).ConfigureAwait(false);
            logger.LogDebug("Requested audio resume for item {ItemId} at {Position}", item, TimeSpan.FromTicks(position));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not send an audio resume seek for item {ItemId}", item);
        }
    }
}
