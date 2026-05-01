namespace InkboardPdfStudio.Services.OpenAI;

public static class OpenAiSettings
{
    public const string DefaultModelId = "gpt-5.5";
    public const string ModelEnvironmentVariable = "OPENAI_MODEL";

    public static string ResolveModelId(string? configuredModelId = null, Func<string?>? environmentReader = null)
    {
        var candidate = configuredModelId;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = environmentReader?.Invoke() ?? Environment.GetEnvironmentVariable(ModelEnvironmentVariable);
        }

        candidate = candidate?.Trim();
        return string.IsNullOrWhiteSpace(candidate) ? DefaultModelId : candidate;
    }
}
