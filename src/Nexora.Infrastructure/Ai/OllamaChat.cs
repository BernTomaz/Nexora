using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Nexora.Application.Ai;

namespace Nexora.Infrastructure.Ai;

public sealed class OllamaChat(HttpClient client, string model) : ILocalChat
{
    public async Task<string> ReplyAsync(string prompt, CancellationToken cancellationToken, bool json = false)
    {
        var request = new ChatRequest(model, false, [new("user", prompt)], new(256), json ? "json" : null);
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
    private sealed record ChatOptions([property: JsonPropertyName("num_predict")] int NumPredict);
    private sealed record ChatRequest(string Model, bool Stream, ChatMessage[] Messages, ChatOptions Options,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Format);
}
