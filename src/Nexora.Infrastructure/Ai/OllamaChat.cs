using System.Net.Http.Json;
using Nexora.Application.Ai;

namespace Nexora.Infrastructure.Ai;

public sealed class OllamaChat(HttpClient client, string model) : ILocalChat
{
    public async Task<string> ReplyAsync(string prompt, CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync("api/chat", new
        {
            model,
            stream = false,
            messages = new[] { new { role = "user", content = prompt } },
            options = new { num_predict = 256 }
        }, cancellationToken);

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
    private sealed record ChatMessage(string? Content);
}
