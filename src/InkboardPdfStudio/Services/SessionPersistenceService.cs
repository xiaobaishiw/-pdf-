using System.IO;
using System.Text.Json;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services;

public sealed class SessionPersistenceService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private static readonly string RecoveryDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InkboardPdfStudio");

    private static readonly string RecoveryFilePath = Path.Combine(RecoveryDirectory, "recovery-session.inkboard.json");

    public void Save(string path, EditorSessionData session)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = Serialize(session);
        File.WriteAllText(path, json);
    }

    public EditorSessionData Load(string path)
    {
        var json = File.ReadAllText(path);
        return Deserialize(json);
    }

    public void SaveRecovery(EditorSessionData session)
    {
        SaveRecovery(new WorkspaceRecoveryData
        {
            ActiveDocumentPath = session.DocumentPath,
            ShellMode = session.ShellMode,
            OpenDocuments = [session]
        });
    }

    public void SaveRecovery(WorkspaceRecoveryData recovery)
    {
        Directory.CreateDirectory(RecoveryDirectory);
        var json = JsonSerializer.Serialize(recovery, SerializerOptions);
        File.WriteAllText(RecoveryFilePath, json);
    }

    public bool HasRecovery() => File.Exists(RecoveryFilePath);

    public WorkspaceRecoveryData? LoadRecovery()
    {
        if (!HasRecovery())
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(RecoveryFilePath);
            return DeserializeRecovery(json);
        }
        catch
        {
            return null;
        }
    }

    public void DeleteRecovery()
    {
        if (File.Exists(RecoveryFilePath))
        {
            File.Delete(RecoveryFilePath);
        }
    }

    public string Serialize(EditorSessionData session) => JsonSerializer.Serialize(session, SerializerOptions);

    public EditorSessionData Deserialize(string json)
    {
        return JsonSerializer.Deserialize<EditorSessionData>(json, SerializerOptions)
            ?? new EditorSessionData();
    }

    private WorkspaceRecoveryData DeserializeRecovery(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("OpenDocuments", out _))
        {
            return JsonSerializer.Deserialize<WorkspaceRecoveryData>(json, SerializerOptions)
                ?? new WorkspaceRecoveryData();
        }

        var legacySession = Deserialize(json);
        return new WorkspaceRecoveryData
        {
            ActiveDocumentPath = legacySession.DocumentPath,
            ShellMode = legacySession.ShellMode,
            OpenDocuments = [legacySession]
        };
    }

    public string GetRecoveryPath() => RecoveryFilePath;
}
