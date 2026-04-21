using System.IO;
using System.Text.Json;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services;

public sealed class CommitPackageService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public string WriteMetadata(string metadataPath, CommitPackageMetadata metadata)
    {
        var json = JsonSerializer.Serialize(metadata, SerializerOptions);
        File.WriteAllText(metadataPath, json);
        return metadataPath;
    }
}
