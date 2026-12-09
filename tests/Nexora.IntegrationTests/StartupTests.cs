using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed class StartupTests
{
    [Theory]
    [InlineData("Ollama:BaseUrl", "ftp://localhost", "HTTP or HTTPS")]
    [InlineData("Ollama:Model", " ", "Configure the Ollama models")]
    [InlineData("Ollama:EmbeddingModel", " ", "Configure the Ollama models")]
    [InlineData("Ollama:TimeoutSeconds", "0", "Configure the Ollama models")]
    [InlineData("Ollama:TimeoutSeconds", "601", "Configure the Ollama models")]
    public void RejectsInvalidConfiguration(string key, string value, string message)
    {
        using var factory = new StartupFactory().WithWebHostBuilder(builder => builder.UseSetting(key, value));
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains(message, error.ToString());
    }

    [Fact]
    public void RejectsOverlongEmbeddingModel()
    {
        using var factory = new StartupFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Ollama:EmbeddingModel", new string('a', 129)));
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Configure the Ollama models", error.ToString());
    }

    [Theory]
    [InlineData("Development", CookieSecurePolicy.SameAsRequest)]
    [InlineData("Production", CookieSecurePolicy.Always)]
    public void CookiesEnforceEnvironmentSecurity(string environment, CookieSecurePolicy expected)
    {
        using var factory = new StartupFactory().WithWebHostBuilder(builder => builder.UseEnvironment(environment));
        var cookie = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var csrf = factory.Services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value;
        Assert.Equal(expected, cookie.Cookie.SecurePolicy);
        Assert.Equal(expected, csrf.Cookie.SecurePolicy);
        Assert.True(cookie.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Strict, cookie.Cookie.SameSite);
        Assert.Equal("X-CSRF-TOKEN", csrf.HeaderName);
        Assert.True(csrf.SuppressReadingTokenFromFormBody);
    }

    [Fact]
    public void RejectsMissingConnectionString()
    {
        using var factory = new StartupFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Nexora", " "));
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Configure ConnectionStrings__Nexora", error.ToString());
    }

    [Fact]
    public async Task ProductionDisablesSelfRegistration()
    {
        using var factory = new StartupFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var token = TestContext.Current.CancellationToken;
        var session = await System.Net.Http.Json.HttpClientJsonExtensions.GetFromJsonAsync<System.Text.Json.JsonElement>(
            client, "/api/auth/session", token);
        Assert.False(session.GetProperty("canRegister").GetBoolean());
        using var response = await client.PostAsync("/api/auth/register", null, token);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }
    private sealed class StartupFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
            builder.UseSetting("ConnectionStrings:Nexora", "Server=127.0.0.1,1;Database=Nexora;Integrated Security=True");
            builder.UseSetting("Ollama:BaseUrl", "http://localhost:11434");
            builder.UseSetting("Ollama:Model", "test");
            builder.UseSetting("Ollama:EmbeddingModel", "test");
            builder.UseSetting("Ollama:TimeoutSeconds", "60");
        }
    }
}
