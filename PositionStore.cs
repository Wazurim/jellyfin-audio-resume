using System.Text.Json;

namespace Jellyfin.Plugin.AudioResume;

internal sealed class PositionStore
{
    private readonly string path;
    private Dictionary<string, long>? positions;

    public PositionStore(string path)
    {
        this.path = path;
    }

    public long Get(string key) => Load().GetValueOrDefault(key);

    // PlaybackTracker serializes access. The committed file remains readable if writing fails.
    public void Set(string key, long position)
    {
        var current = Load();
        if (current.GetValueOrDefault(key) == position)
        {
            return;
        }

        var updated = new Dictionary<string, long>(current);
        if (position == 0)
        {
            updated.Remove(key);
        }
        else
        {
            updated[key] = position;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = path + ".tmp";
        using (var stream = File.Create(temporaryPath))
        {
            JsonSerializer.Serialize(stream, updated);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, path, overwrite: true);
        positions = updated;
    }

    private Dictionary<string, long> Load()
    {
        if (positions is not null)
        {
            return positions;
        }

        try
        {
            using var stream = File.OpenRead(path);
            positions = JsonSerializer.Deserialize<Dictionary<string, long>>(stream)
                ?? throw new JsonException("The audio resume position file must contain a JSON object.");
        }
        catch (FileNotFoundException)
        {
            positions = [];
        }
        catch (DirectoryNotFoundException)
        {
            positions = [];
        }

        return positions;
    }
}
