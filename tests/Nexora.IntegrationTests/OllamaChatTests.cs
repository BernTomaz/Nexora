using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed class OllamaChatTests
{
    [Fact]
    public async Task SendsPromptToOllamaAndReturnsAnswer()
    {
        using var factory = CreateFactory(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/chat", request.RequestUri!.AbsolutePath);
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Assert.False(payload.GetProperty("stream").GetBoolean());
            Assert.Equal("user", payload.GetProperty("messages")[0].GetProperty("role").GetString());
            Assert.Equal("Olá", payload.GetProperty("messages")[0].GetProperty("content").GetString());
            Assert.Equal(256, payload.GetProperty("options").GetProperty("num_predict").GetInt32());
            Assert.Equal("modelo-teste", payload.GetProperty("model").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { done = true, message = new { content = "Oi!" } })
            };
        });
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt = " Olá " }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Oi!", body.GetProperty("answer").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task RejectsBlankPrompts(string? prompt)
    {
        using var factory = CreateFactory((_, _) => throw new InvalidOperationException("Unexpected Ollama request"));
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RejectsLongPrompts()
    {
        using var factory = CreateFactory((_, _) => throw new InvalidOperationException("Unexpected Ollama request"));
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt = new string('a', 2001) }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ReturnsServiceUnavailableWhenConnectionFails()
    {
        using var factory = CreateFactory((_, _) => throw new HttpRequestException());
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt = "Olá" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task ReturnsGatewayTimeoutWhenOllamaStalls()
    {
        using var factory = CreateFactory(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("Expected cancellation");
        });
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt = "Olá" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("invalid-json")]
    [InlineData("""{"done":true,"message":null}""")]
    [InlineData("""{"done":true,"message":{"content":" "}}""")]
    [InlineData("""{"done":false,"message":{"content":"partial"}}""")]
    public async Task ReturnsBadGatewayForInvalidReply(string body)
    {
        using var factory = CreateFactory((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt = "Olá" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task ChatEndpointIsAbsentInProduction()
    {
        using var factory = CreateFactory((_, _) => throw new InvalidOperationException("Unexpected Ollama request"), "Production");
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt = "Olá" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadRequest, HttpStatusCode.BadGateway)]
    public async Task MapsProviderHttpStatus(HttpStatusCode providerStatus, HttpStatusCode expected)
    {
        using var factory = CreateFactory((_, _) => Task.FromResult(new HttpResponseMessage(providerStatus)));
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/dev/chat", new { prompt = "Hello" }, TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
    }
    private static WebApplicationFactory<Program> CreateFactory(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, string environment = "Development")
    {
        return new ChatApiFactory(send, environment);
    }

    private sealed class ChatApiFactory(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        string environment) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:Nexora", "Server=127.0.0.1,1;Database=Nexora;Integrated Security=True");
            builder.UseSetting("Ollama:Model", "modelo-teste");
            builder.UseSetting("Ollama:TimeoutSeconds", "1");
            builder.ConfigureServices(services => services.AddHttpClient("Ollama")
                .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(send)));
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
