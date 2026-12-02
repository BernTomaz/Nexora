using System.Text.Json;
using Nexora.Application.Ai;

namespace Nexora.Api;

internal static class OllamaChatEndpoint
{
    private const int MaxPromptLength = 2000;

    internal static async Task<IResult> ReplyAsync(
        ChatRequest request, ILocalChat chat, CancellationToken cancellationToken)
    {
        var prompt = request.Prompt;
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > MaxPromptLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["prompt"] = [$"Informe um texto de até {MaxPromptLength} caracteres."]
            });
        }

        try
        {
            var answer = await chat.ReplyAsync(prompt.Trim(), cancellationToken);
            return Results.Ok(new { answer });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Results.Problem(statusCode: 504, title: "O Ollama excedeu o tempo limite.");
        }
        catch (HttpRequestException exception)
            when (exception.StatusCode is null or System.Net.HttpStatusCode.ServiceUnavailable)
        {
            return Results.Problem(statusCode: 503, title: "O Ollama está indisponível.");
        }
        catch (Exception exception)
            when (exception is HttpRequestException or JsonException or InvalidDataException or NotSupportedException or IOException)
        {
            return Results.Problem(statusCode: 502, title: "Falha ao obter uma resposta do Ollama.");
        }
    }

    internal sealed record ChatRequest(string? Prompt);
}
