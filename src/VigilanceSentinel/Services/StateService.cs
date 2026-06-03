using System.Text.Json;
using VigilanceSentinel.Models;

namespace VigilanceSentinel.Services;

public sealed class StateService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _stateDirectory;

    public StateService(string baseDirectory)
    {
        _stateDirectory = Path.Combine(baseDirectory, "state");
        Directory.CreateDirectory(_stateDirectory);
    }

    public SiteState Load(string siteName)
    {
        var filePath = GetStatePath(siteName);

        if (!File.Exists(filePath))
        {
            return new SiteState { SiteName = siteName };
        }

        try
        {
            var json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize<SiteState>(json, SerializerOptions)
                ?? new SiteState { SiteName = siteName };
        }
        catch (JsonException)
        {
            return new SiteState { SiteName = siteName };
        }
    }

    public void Save(SiteState state)
    {
        var filePath = GetStatePath(state.SiteName);
        var tempPath = filePath + ".tmp";

        var json = JsonSerializer.Serialize(state, SerializerOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, filePath, overwrite: true);
    }

    private string GetStatePath(string siteName)
    {
        return Path.Combine(_stateDirectory, $"{siteName}.state.json");
    }
}
