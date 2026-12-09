using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Nexora.Infrastructure.Ai;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed class OllamaEmbeddingsTests
{
    [Fact]
    public async Task SendsBatchAndPreservesVectorOrder()
    {
        var token = TestContext.Current.CancellationToken;
        using var client = CreateClient(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/embed", request.RequestUri!.AbsolutePath);
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("embedding-test", payload.GetProperty("model").GetString());
            Assert.False(payload.GetProperty("truncate").GetBoolean());
            Assert.Equal(new[] { "first", "second" }, payload.GetProperty("input").EnumerateArray().Select(x => x.GetString()));
            return Response("""{"embeddings":[[1,2],[3,4]]}""");
        });
        var vectors = await new OllamaEmbeddings(client, "embedding-test").EmbedAsync(["first", "second"], token);
        Assert.Equal(new float[] { 1, 2 }, vectors[0]);
        Assert.Equal(new float[] { 3, 4 }, vectors[1]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"embeddings":[]}""")]
    [InlineData("""{"embeddings":[[1]]}""")]
    [InlineData("""{"embeddings":[[1],null]}""")]
    [InlineData("""{"embeddings":[[1],[1,2]]}""")]
    [InlineData("""{"embeddings":[[1],[0]]}""")]
    [InlineData("""{"embeddings":[[],[]]}""")]
    [InlineData("""{"embeddings":[[1],[1e39]]}""")]
    public async Task RejectsInvalidVectors(string body)
    {
        using var client = CreateClient((_, _) => Task.FromResult(Response(body)));
        await Assert.ThrowsAsync<InvalidDataException>(() => new OllamaEmbeddings(client, "test")
            .EmbedAsync(["first", "second"], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PropagatesHttpFailure()
    {
        using var client = CreateClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new OllamaEmbeddings(client, "test")
            .EmbedAsync(["first"], TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
    }

    private static HttpResponseMessage Response(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new Stub(send)) { BaseAddress = new Uri("http://localhost:11434") };

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
