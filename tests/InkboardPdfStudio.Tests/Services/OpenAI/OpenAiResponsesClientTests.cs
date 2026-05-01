using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using InkboardPdfStudio.Services.OpenAI;

namespace InkboardPdfStudio.Tests.Services.OpenAI;

public static class OpenAiResponsesClientTests
{
    public static void Run()
    {
        CreateTextResponseAsync_ShouldSendResponsesRequestWithConfiguredModel();
        CreateTextResponseAsync_ShouldParseNestedOutputTextFallback();
    }

    private static void CreateTextResponseAsync_ShouldSendResponsesRequestWithConfiguredModel()
    {
        var handler = new RecordingHandler(
            """
            {
              "output_text": "hello from gpt-5.5"
            }
            """);

        using var client = new OpenAiResponsesClient(handler, apiKey: "test-key", baseUri: new Uri("https://example.com/v1/"));

        var result = client.CreateTextResponseAsync("Say hello", "gpt-5.5").GetAwaiter().GetResult();

        TestAssert.Equal("hello from gpt-5.5", result, "Expected the top-level output_text payload to be returned.");
        TestAssert.Equal(HttpMethod.Post, handler.CapturedMethod, "Expected a POST request.");
        TestAssert.True(handler.CapturedUri is not null, "Expected the request URI to be captured.");
        TestAssert.Equal("/v1/responses", handler.CapturedUri!.AbsolutePath, "Expected the Responses API endpoint.");
        TestAssert.Equal("Bearer test-key", handler.CapturedAuthorization, "Expected the API key to be sent as a bearer token.");

        using var requestJson = JsonDocument.Parse(handler.CapturedBody);
        var root = requestJson.RootElement;
        TestAssert.Equal("gpt-5.5", root.GetProperty("model").GetString(), "Expected the configured model to be included in the request body.");
        TestAssert.Equal("Say hello", root.GetProperty("input").GetString(), "Expected the input text to be included in the request body.");
    }

    private static void CreateTextResponseAsync_ShouldParseNestedOutputTextFallback()
    {
        var handler = new RecordingHandler(
            """
            {
              "output": [
                {
                  "content": [
                    { "type": "output_text", "text": "nested " },
                    { "type": "output_text", "text": "payload" }
                  ]
                }
              ]
            }
            """);

        using var client = new OpenAiResponsesClient(handler, apiKey: "test-key", baseUri: new Uri("https://example.com/v1/"));

        var result = client.CreateTextResponseAsync("Say hello").GetAwaiter().GetResult();

        TestAssert.Equal("nested payload", result, "Expected nested output text to be concatenated.");
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly string _responseJson;

        public RecordingHandler(string responseJson)
        {
            _responseJson = responseJson;
        }

        public HttpMethod? CapturedMethod { get; private set; }

        public Uri? CapturedUri { get; private set; }

        public string CapturedAuthorization { get; private set; } = string.Empty;

        public string CapturedBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedMethod = request.Method;
            CapturedUri = request.RequestUri;
            CapturedAuthorization = request.Headers.Authorization?.ToString() ?? string.Empty;

            if (request.Content is not null)
            {
                CapturedBody = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_responseJson, Encoding.UTF8, "application/json"),
            };
        }
    }
}
