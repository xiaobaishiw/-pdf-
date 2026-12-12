using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Services.Input;

public static class PenButtonBindingMigration
{
    public const int CurrentVersion = 2;

    public static bool TryNormalize(
        PenButtonBindingEntry entry,
        out PenButtonBindingEntry normalized,
        out string? failure)
    {
        failure = null;
        normalized = entry;

        var buttonId = !string.IsNullOrWhiteSpace(entry.ButtonId) ? entry.ButtonId : entry.Key;
        if (string.IsNullOrWhiteSpace(buttonId))
        {
            failure = "buttonId/key is empty";
            return false;
        }

        var actionValue = !string.IsNullOrWhiteSpace(entry.ActionId) ? entry.ActionId : entry.Action;
        if (!PenButtonActionRegistry.TryMigrateActionId(actionValue, out var actionId))
        {
            failure = $"action is invalid: {actionValue ?? "<null>"}";
            return false;
        }

        normalized = new PenButtonBindingEntry
        {
            Scope = PenButtonBindingIdentity.NormalizeScope(entry.Scope),
            DeviceId = PenButtonBindingIdentity.NormalizeDeviceId(entry.DeviceId),
            ButtonId = PenButtonBindingIdentity.NormalizeButtonId(buttonId),
            ActionId = actionId,
            Parameters = entry.Parameters ?? new Dictionary<string, string>(),
            Key = PenButtonBindingIdentity.NormalizeButtonId(buttonId),
            Name = entry.Name,
            Action = PenButtonActionRegistry.GetLegacyAction(actionId).ToString(),
        };

        return true;
    }

    public static IReadOnlyList<PenButtonBindingEntry> NormalizeForRuntime(
        IEnumerable<PenButtonBindingEntry>? entries,
        Action<string>? log = null)
    {
        var result = new List<PenButtonBindingEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries ?? Array.Empty<PenButtonBindingEntry>())
        {
            if (!TryNormalize(entry, out var normalized, out var failure))
            {
                log?.Invoke($"Pen button invalid action ignored: key={entry.Key}, action={entry.ActionId ?? entry.Action ?? "<null>"}, migration failed, reason={failure}");
                continue;
            }

            var identity = PenButtonBindingIdentity.MakeKey(
                normalized.Scope,
                normalized.DeviceId,
                normalized.ButtonId);
            if (!seen.Add(identity))
            {
                log?.Invoke($"Pen button duplicate binding ignored: scope={normalized.Scope}, deviceId={normalized.DeviceId}, buttonId={normalized.ButtonId}; conflict binding ignored");
                continue;
            }

            result.Add(normalized);
        }

        return result;
    }
}
