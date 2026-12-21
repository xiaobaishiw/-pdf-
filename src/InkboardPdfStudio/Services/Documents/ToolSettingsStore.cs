using System.IO;
using System.Text.Json;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Services.Documents;

public sealed class ToolSettingsStore : IToolSettingsStore
{
    private readonly string _filePath;
    private string? _queuedJson;
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    // Tabs share a preferences file. Queue immutable JSON, not a mutable view model.
    // A normal save, a new tab reading preferences and orderly exit must all see
    // the final selection, even after a burst of remote pen gestures.
    private static readonly object WriteGate = new();
    private static Task _lastWrite = Task.CompletedTask;

    internal static void FlushPenWrites()
    {
        lock (WriteGate) _lastWrite.GetAwaiter().GetResult();
    }

    public ToolSettingsStore()
        : this(GetDefaultPath())
    {
    }

    public ToolSettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    internal bool SharesProfileWith(ToolSettingsStore other)
        => string.Equals(_filePath, other._filePath, StringComparison.OrdinalIgnoreCase);

    public ToolSettingsSnapshot? Load()
    {
        try
        {
            FlushPenWrites();
            if (!File.Exists(_filePath))
            {
                return null;
            }

            var json = File.ReadAllText(_filePath);
            var snapshot = JsonSerializer.Deserialize<ToolSettingsSnapshot>(json);
            if (snapshot is null)
            {
                return null;
            }

            snapshot.PenButtonBindings ??= new();

            var hadLegacyShape = snapshot.PenButtonBindingsVersion < PenButtonBindingMigration.CurrentVersion ||
                                 snapshot.PenButtonBindings.Any(entry =>
                                     string.IsNullOrWhiteSpace(entry.ActionId) ||
                                     string.IsNullOrWhiteSpace(entry.ButtonId));
            var invalidCount = snapshot.PenButtonBindings.Count;
            var normalized = PenButtonBindingMigration.NormalizeForRuntime(
                snapshot.PenButtonBindings,
                message => DebugLog.Write(message));
            var hadMigrationFailure = normalized.Count != invalidCount;

            if (hadLegacyShape || hadMigrationFailure)
            {
                if (hadMigrationFailure)
                {
                    TryCreateLegacyBackup(json);
                }

                snapshot.PenButtonBindings = normalized.ToList();
                snapshot.PenButtonBindingsVersion = PenButtonBindingMigration.CurrentVersion;
                Save(snapshot);
            }

            return snapshot;
        }
        catch (Exception exception)
        {
            TryCreateLegacyBackupSilently();
            DebugLog.WriteException("Tool settings load failed", exception);
            return null;
        }
    }

    public void Save(ToolSettingsSnapshot snapshot)
        => Save(snapshot, queueWrite: false);

    internal void Save(ToolSettingsSnapshot snapshot, bool queueWrite)
    {
        try
        {
            snapshot.PenButtonBindings = PenButtonBindingMigration
                .NormalizeForRuntime(snapshot.PenButtonBindings, message => DebugLog.Write(message))
                .ToList();
            snapshot.PenButtonBindingsVersion = PenButtonBindingMigration.CurrentVersion;

            var json = JsonSerializer.Serialize(snapshot, WriteOptions);
            lock (WriteGate)
            {
                if (queueWrite)
                {
                    // A drag can update the same slider many times before a
                    // durable write completes. Skip superseded snapshots.
                    Interlocked.Exchange(ref _queuedJson, json);
                    _lastWrite = _lastWrite.ContinueWith(_ =>
                    {
                        if (ReferenceEquals(Interlocked.CompareExchange(ref _queuedJson, null, json), json))
                            WriteJson(json);
                    },
                        CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                    return;
                }
                _lastWrite.GetAwaiter().GetResult();
                WriteJson(json);
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Tool settings save failed", exception);
        }
    }

    private void WriteJson(string json)
    {
        try { AtomicFileWriter.WriteAllText(_filePath, json); }
        catch (Exception exception) { DebugLog.WriteException("Tool settings write failed", exception); }
    }

    private void TryCreateLegacyBackup(string json)
    {
        try
        {
            var backupPath = _filePath + ".legacy.bak";
            if (!File.Exists(backupPath))
            {
                File.WriteAllText(backupPath, json);
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Tool settings legacy backup failed", exception);
        }
    }

    private void TryCreateLegacyBackupSilently()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                TryCreateLegacyBackup(File.ReadAllText(_filePath));
            }
        }
        catch
        {
            // Best effort only; the original load error is already logged.
        }
    }

    private static string GetDefaultPath()
    {
        var overridePath = Environment.GetEnvironmentVariable("INKBOARD_TOOL_SETTINGS_PATH");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return overridePath;
        }

        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDirectory, "InkboardPdfStudio", "tool-settings.json");
    }
}
