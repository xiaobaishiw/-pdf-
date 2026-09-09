using System.IO;
using System.Text.Json;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Services.Documents;

public sealed class ToolSettingsStore : IToolSettingsStore
{
    private readonly string _filePath;

    public ToolSettingsStore()
        : this(GetDefaultPath())
    {
    }

    public ToolSettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    public ToolSettingsSnapshot? Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return null;
            }

            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<ToolSettingsSnapshot>(json);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Tool settings load failed", exception);
            return null;
        }
    }

    public void Save(ToolSettingsSnapshot snapshot)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            AtomicFileWriter.WriteAllText(_filePath, json);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Tool settings save failed", exception);
        }
    }

    private static string GetDefaultPath()
    {
        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDirectory, "InkboardPdfStudio", "tool-settings.json");
    }
}
