using System.Net.Http.Json;

namespace Nexora.Infrastructure.Ai;

public sealed class OllamaEmbeddings(HttpClient client, string model)
{
    public string Model { get; } = model;

    public async Task<float[][]> EmbedAsync(string[] inputs, CancellationToken token)
    {
        using var response = await client.PostAsJsonAsync("api/embed",
            new { model = Model, input = inputs, truncate = false }, token);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(token);
        if (result?.Embeddings is not { Length: > 0 } vectors || vectors.Length != inputs.Length ||
            vectors.Any(vector => vector is null || vector.Length != vectors[0].Length ||
                !vector.All(float.IsFinite) || !vector.Any(value => value != 0)))
        {
            throw new InvalidDataException("Ollama returned invalid embeddings.");
        }

        return vectors;
    }

    private sealed record EmbeddingResponse(float[][] Embeddings);
}
