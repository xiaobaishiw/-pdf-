using System.Text.Json;
using System.IO;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public sealed class DocumentSessionStore : IDocumentSessionStore
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public DocumentSessionStore()
        : this(GetDefaultPath())
    {
    }

    public DocumentSessionStore(string filePath)
    {
        _filePath = filePath;
    }

    public DocumentTabSessionSnapshot? Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return null;
            }

            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<DocumentTabSessionSnapshot>(json, JsonOptions);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Document session load failed", exception);
            return null;
        }
    }

    public void Save(DocumentTabSessionSnapshot snapshot)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            AtomicFileWriter.WriteAllText(_filePath, json);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Document session save failed", exception);
        }
    }

    private static string GetDefaultPath()
    {
        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDirectory, "InkboardPdfStudio", "document-session.json");
    }
}
