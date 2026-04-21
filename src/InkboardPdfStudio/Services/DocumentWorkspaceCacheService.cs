using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Ink;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services;

public sealed class DocumentWorkspaceCacheService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = false
    };

    private static readonly string CacheDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InkboardPdfStudio",
        "DocumentCache");

    public void Save(string documentPath, IReadOnlyDictionary<int, CanvasWorkspaceState> pageStates, bool syncedToSource)
    {
        Directory.CreateDirectory(CacheDirectory);

        var payload = new DocumentWorkspaceCacheData
        {
            DocumentPath = documentPath,
            UpdatedAt = DateTimeOffset.Now,
            IsSyncedToSource = syncedToSource,
            PdfPageStates = pageStates.ToDictionary(
                pair => pair.Key,
                pair => new CanvasStateData
                {
                    InkPayload = SerializeStrokeCollection(pair.Value.Ink),
                    RedoPayload = SerializeStrokeCollection(pair.Value.Redo),
                    SurfaceWidth = pair.Value.SurfaceWidth,
                    SurfaceHeight = pair.Value.SurfaceHeight
                })
        };

        var cachePath = GetCachePath(documentPath);
        File.WriteAllText(cachePath, JsonSerializer.Serialize(payload, SerializerOptions));
    }

    public DocumentWorkspaceCacheData? Load(string documentPath)
    {
        var cachePath = GetCachePath(documentPath);
        if (!File.Exists(cachePath))
        {
            return null;
        }

        var json = File.ReadAllText(cachePath);
        return JsonSerializer.Deserialize<DocumentWorkspaceCacheData>(json, SerializerOptions);
    }

    public string GetCachePath(string documentPath)
    {
        using var sha256 = SHA256.Create();
        var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(documentPath.ToLowerInvariant()));
        var hash = Convert.ToHexString(hashBytes);
        return Path.Combine(CacheDirectory, $"{hash}.inkdoccache.json");
    }

    private static string SerializeStrokeCollection(StrokeCollection strokes)
    {
        if (strokes.Count == 0)
        {
            return string.Empty;
        }

        using var memoryStream = new MemoryStream();
        strokes.Save(memoryStream);
        return Convert.ToBase64String(memoryStream.ToArray());
    }

    private static StrokeCollection DeserializeStrokeCollection(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return [];
        }

        using var memoryStream = new MemoryStream(Convert.FromBase64String(payload));
        return new StrokeCollection(memoryStream);
    }
}
