using System.Text.Json;

namespace GhostPad.Core;

public sealed class JsonConfigurationStore(string path) : IConfigurationStore
{
    public ControllerConfiguration[] Load()
    {
        if (!File.Exists(path)) return [];
        return JsonSerializer.Deserialize<ControllerConfiguration[]>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Controller configuration must be an array.");
    }

    public void Save(ControllerConfiguration[] controllers)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, controllers);
            stream.Flush(true);
        }
        File.Move(temporary, path, true);
    }
}
