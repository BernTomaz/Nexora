using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexora.Infrastructure.Persistence;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed class AccountLibraryTests
{
    [Fact]
    public async Task LibrariesAreVisibleOnlyToTheirOwner()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        using var anonymous = await bob.GetAsync("/api/libraries", token);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        await RegisterAndLogin(alice, "alice@example.com", token);
        var aliceCsrf = await GetCsrf(alice, token);
        using var missingCsrf = await alice.PostAsJsonAsync("/api/libraries", new { name = "Bloqueada" }, token);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using var created = await Post(alice, "/api/libraries", new { name = " Documentos " }, aliceCsrf, token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var library = await created.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("Documentos", library.GetProperty("name").GetString());
        var location = Assert.IsType<Uri>(created.Headers.Location);

        using var ownLibrary = await alice.GetAsync(location, token);
        Assert.Equal(HttpStatusCode.OK, ownLibrary.StatusCode);
        var ownList = await alice.GetFromJsonAsync<JsonElement[]>("/api/libraries", token);
        Assert.Equal(library.GetProperty("id").GetGuid(), Assert.Single(ownList!).GetProperty("id").GetGuid());

        await RegisterAndLogin(bob, "bob@example.com", token);
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement[]>("/api/libraries", token))!);
        using var otherLibrary = await bob.GetAsync(location, token);
        Assert.Equal(HttpStatusCode.NotFound, otherLibrary.StatusCode);

        using var loggedOut = await Post(alice, "/api/auth/logout", new { }, aliceCsrf, token);
        Assert.Equal(HttpStatusCode.NoContent, loggedOut.StatusCode);
        using var afterLogout = await alice.GetAsync(location, token);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task UploadProcessesUtf8AndKeepsDocumentsPrivate()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        await RegisterAndLogin(alice, "alice@example.com", token);
        var csrf = await GetCsrf(alice, token);
        using var library = await Post(alice, "/api/libraries", new { name = "Acervo" }, csrf, token);
        Assert.Equal(HttpStatusCode.Created, library.StatusCode);
        var path = library.Headers.Location!.AbsolutePath + "/documents";

        using var missingCsrf = await Upload(alice, path, "texto.txt", [65], null, token);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using var invalidEncoding = await Upload(alice, path, "texto.txt", [255], csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidEncoding.StatusCode);
        using var binary = await Upload(alice, path, "texto.txt", [0, 65], csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, binary.StatusCode);
        using var invalidExtension = await Upload(alice, path, "texto.pdf", [65], csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidExtension.StatusCode);
        using var oversized = await Upload(alice, path, "texto.txt", new byte[1024 * 1024 + 1], csrf, token);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);

        const string text = "Brasília é a capital do Brasil.";
        using var uploaded = await Upload(alice, path, "texto.TXT", Encoding.UTF8.GetBytes("\uFEFF" + text), csrf, token);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var created = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("processed", created.GetProperty("status").GetString());
        var listed = Assert.Single((await alice.GetFromJsonAsync<JsonElement[]>(path, token))!);
        Assert.Equal("texto.TXT", listed.GetProperty("fileName").GetString());
        Assert.Equal(created.GetProperty("id").GetGuid(), listed.GetProperty("id").GetGuid());
        Assert.False(listed.TryGetProperty("text", out _));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NexoraDbContext>();
            Assert.Equal(text, (await db.Documents.SingleAsync(token)).Text);
        }

        await RegisterAndLogin(bob, "bob@example.com", token);
        using var readAsBob = await bob.GetAsync(path, token);
        Assert.Equal(HttpStatusCode.NotFound, readAsBob.StatusCode);
        using var writeAsBob = await Upload(bob, path, "texto.txt", [65], await GetCsrf(bob, token), token);
        Assert.Equal(HttpStatusCode.NotFound, writeAsBob.StatusCode);
    }

    private static async Task<HttpResponseMessage> Upload(
        HttpClient client, string path, string name, byte[] bytes, string? csrf, CancellationToken token)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new ByteArrayContent(bytes), "file", name);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = body };
        if (csrf is not null) request.Headers.Add("X-CSRF-TOKEN", csrf);
        return await client.SendAsync(request, token);
    }

    private static async Task RegisterAndLogin(HttpClient client, string email, CancellationToken token)
    {
        var csrf = await GetCsrf(client, token);
        var credentials = new { email, password = "Senha-local-2026" };
        using var registered = await Post(client, "/api/auth/register", credentials, csrf, token);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var failed = await Post(client, "/api/auth/login", new { email, password = "senha incorreta" }, csrf, token);
        Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        using var loggedIn = await Post(client, "/api/auth/login", credentials, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, loggedIn.StatusCode);
    }

    private static async Task<string> GetCsrf(HttpClient client, CancellationToken token)
    {
        var session = await client.GetFromJsonAsync<JsonElement>("/api/auth/session", token);
        return session.GetProperty("csrfToken").GetString()!;
    }

    private static async Task<HttpResponseMessage> Post(
        HttpClient client, string uri, object payload, string csrf, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(payload) };
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        return await client.SendAsync(request, token);
    }

    private sealed class AccountApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Nexora", "Server=127.0.0.1,1;Database=Nexora;Integrated Security=True");
            var databaseName = Guid.NewGuid().ToString();
            builder.ConfigureServices(services =>
            {
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.RemoveAll<IDbContextOptionsConfiguration<NexoraDbContext>>();
                services.AddDbContext<NexoraDbContext>(options => options.UseInMemoryDatabase(databaseName));
            });
        }
    }
}
