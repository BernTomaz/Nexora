using System.Text.Json;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Nexora.Application.Ai;

namespace Nexora.Infrastructure.Ai;

public sealed class OllamaChat(HttpClient client, string model) : ILocalChat
{
    public static JsonElement RagResponse { get; } = LoadRagResponse();

    private static JsonElement LoadRagResponse()
    {
        using var stream = typeof(OllamaChat).Assembly.GetManifestResourceStream("Nexora.RagResponse")!;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    public async Task<string> ReplyAsync(string prompt, CancellationToken cancellationToken, bool json = false)
    {
        ChatMessage[] messages = json
            ? [new("system", RagResponse.GetProperty("instructions").GetString()), new("user", prompt)]
            : [new("user", prompt)];
        var request = new ChatRequest(model, false, messages, new(256, json ? 0 : null),
            json ? RagResponse.GetProperty("schema") : null);
        using var response = await client.PostAsJsonAsync("api/chat", request, cancellationToken);

        response.EnsureSuccessStatusCode();
        var reply = await response.Content.ReadFromJsonAsync<ChatResponse>(cancellationToken);
        var answer = reply?.Message?.Content;
        if (reply?.Done != true || string.IsNullOrWhiteSpace(answer))
        {
            throw new InvalidDataException("Ollama returned an incomplete or empty chat response.");
        }

        return answer;
    }

    private sealed record ChatResponse(bool Done, ChatMessage? Message);
    private sealed record ChatMessage(string? Role, string? Content);
    private sealed record ChatOptions([property: JsonPropertyName("num_predict")] int NumPredict,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Temperature);
    private sealed record ChatRequest(string Model, bool Stream, ChatMessage[] Messages, ChatOptions Options,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Format);
}
