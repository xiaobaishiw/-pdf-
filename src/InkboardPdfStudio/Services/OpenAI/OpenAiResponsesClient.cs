using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace InkboardPdfStudio.Services.OpenAI;

public sealed class OpenAiResponsesClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _apiKey;

    public OpenAiResponsesClient(HttpMessageHandler? handler = null, string? apiKey = null, Uri? baseUri = null)
    {
        _ownsHttpClient = handler is null;
        _httpClient = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: true);
        _httpClient.BaseAddress = baseUri ?? ResolveBaseUri();
        _apiKey = apiKey ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? string.Empty;
    }

    public async Task<string> CreateTextResponseAsync(string input, string? modelId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new InvalidOperationException("OPENAI_API_KEY is not configured.");
        }

        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Input text is required.", nameof(input));
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "responses")
        {
            Content = JsonContent.Create(new
            {
                model = OpenAiSettings.ResolveModelId(modelId),
                input,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"OpenAI request failed with HTTP {(int)response.StatusCode}: {responseText}");
        }

        return ExtractOutputText(responseText);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private static Uri ResolveBaseUri()
    {
        var configuredBaseUri = Environment.GetEnvironmentVariable("OPENAI_BASE_URL");
        if (Uri.TryCreate(configuredBaseUri, UriKind.Absolute, out var parsedBaseUri))
        {
            return parsedBaseUri;
        }

        return new Uri("https://api.openai.com/v1/");
    }

    private static string ExtractOutputText(string responseJson)
    {
        using var document = JsonDocument.Parse(responseJson);
        var root = document.RootElement;

        if (root.TryGetProperty("output_text", out var outputText) &&
            outputText.ValueKind == JsonValueKind.String)
        {
            return outputText.GetString() ?? string.Empty;
        }

        if (!root.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var textBuilder = new StringBuilder();

        foreach (var outputItem in output.EnumerateArray())
        {
            if (!outputItem.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var contentItem in content.EnumerateArray())
            {
                if (!contentItem.TryGetProperty("type", out var type) || type.GetString() != "output_text")
                {
                    continue;
                }

                if (contentItem.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                {
                    textBuilder.Append(text.GetString());
                }
            }
        }

        return textBuilder.ToString();
    }
}
