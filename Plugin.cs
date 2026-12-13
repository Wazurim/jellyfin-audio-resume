using System.Runtime.InteropServices;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Events.Session;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;

[assembly: Guid(Jellyfin.Plugin.AudioResume.Plugin.PluginId)]

namespace Jellyfin.Plugin.AudioResume;

public sealed class Settings : BasePluginConfiguration
{
    public bool Enabled { get; set; } = true;
    public string LibraryName { get; set; } = "Audiobooks";
    public Guid[] LibraryIds { get; set; } = [];
    public int MinimumMinutes { get; set; } = 15;
    public int SaveSeconds { get; set; } = 30;
    public bool SaveOnStop { get; set; } = true;
    public bool AutoResume { get; set; } = true;
    public bool PerUser { get; set; } = true;
}

public sealed class Plugin : BasePlugin<Settings>, IHasWebPages
{
    internal const string PluginId = "d923cf14-2280-4fc1-a703-450b942af309";

    public Plugin(IApplicationPaths paths, IXmlSerializer serializer)
        : base(paths, serializer)
    {
        StatePath = Path.Combine(paths.PluginConfigurationsPath, "AudioResume", "positions.json");
        Instance = this;
    }

    internal static Plugin? Instance { get; private set; }
    internal string StatePath { get; }
    public override string Name => "Audio Resume";
    public override string Description => "Playback checkpoints for long audio tracks.";
    public override Guid Id => new(PluginId);

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "AudioResume",
            EmbeddedResourcePath = typeof(Plugin).Namespace + ".config.html"
        };
    }
}

public sealed class Registration : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost host)
    {
        services.AddSingleton<ResumeService>();
        services.AddSingleton<IEventConsumer<PlaybackStartEventArgs>>(sp => sp.GetRequiredService<ResumeService>());
        services.AddSingleton<IEventConsumer<PlaybackProgressEventArgs>>(sp => sp.GetRequiredService<ResumeService>());
        services.AddSingleton<IEventConsumer<PlaybackStopEventArgs>>(sp => sp.GetRequiredService<ResumeService>());
        services.AddSingleton<IEventConsumer<SessionEndedEventArgs>>(sp => sp.GetRequiredService<ResumeService>());
    }
}
