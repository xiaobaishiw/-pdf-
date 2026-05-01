using InkboardPdfStudio.Services.OpenAI;

namespace InkboardPdfStudio.Tests.Services.OpenAI;

public static class OpenAiSettingsTests
{
    public static void Run()
    {
        OpenAiSettings_ShouldDefaultToGPT55();
        OpenAiSettings_ShouldPreferAnExplicitConfiguredModel();
        OpenAiSettings_ShouldAllowEnvironmentOverrides();
    }

    private static void OpenAiSettings_ShouldDefaultToGPT55()
    {
        TestAssert.Equal(
            "gpt-5.5",
            OpenAiSettings.DefaultModelId,
            "The OpenAI model default should be gpt-5.5.");

        TestAssert.Equal(
            "gpt-5.5",
            OpenAiSettings.ResolveModelId(null, () => null),
            "When no model is configured, the app should fall back to gpt-5.5.");
    }

    private static void OpenAiSettings_ShouldPreferAnExplicitConfiguredModel()
    {
        TestAssert.Equal(
            "gpt-5.5",
            OpenAiSettings.ResolveModelId("gpt-5.5", () => "gpt-4.1"),
            "An explicit configured model should win over environment fallback.");

        TestAssert.Equal(
            "gpt-5.5-mini",
            OpenAiSettings.ResolveModelId("  gpt-5.5-mini  ", () => "gpt-4.1"),
            "The configured model should be trimmed before use.");
    }

    private static void OpenAiSettings_ShouldAllowEnvironmentOverrides()
    {
        TestAssert.Equal(
            "gpt-5.5",
            OpenAiSettings.ResolveModelId(null, () => "gpt-5.5"),
            "A matching environment override should be returned as-is.");

        TestAssert.Equal(
            "gpt-5.5-pro",
            OpenAiSettings.ResolveModelId(null, () => "  gpt-5.5-pro  "),
            "A non-empty environment override should be trimmed and honored.");
    }
}
