namespace InkboardPdfStudio.Services.Input;

public sealed class PenButtonActionSession
{
    private readonly Dictionary<string, string> _activeActions = new(StringComparer.OrdinalIgnoreCase);

    public void Begin(string? deviceId, string? buttonId, PenButtonDispatchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!result.IsExecuted || !PenButtonActionRegistry.IsImplemented(result.ActionId))
        {
            return;
        }

        _activeActions[MakeKey(deviceId, buttonId)] = result.ActionId;
    }

    public string ResolveForRelease(
        string? deviceId,
        string? buttonId,
        Func<string> fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return _activeActions.TryGetValue(MakeKey(deviceId, buttonId), out var actionId)
            ? actionId
            : fallback();
    }

    public void End(string? deviceId, string? buttonId)
        => _activeActions.Remove(MakeKey(deviceId, buttonId));

    internal bool IsActive(string? deviceId, string? buttonId)
        => _activeActions.ContainsKey(MakeKey(deviceId, buttonId));

    public void Clear()
        => _activeActions.Clear();

    private static string MakeKey(string? deviceId, string? buttonId)
        => PenButtonBindingIdentity.MakeKey(
            PenButtonBindingIdentity.GlobalScope,
            deviceId,
            buttonId);
}
