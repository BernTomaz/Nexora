using System.Net;
using System.Net.Http.Json;
using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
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

public sealed partial class AccountLibraryTests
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

    [Fact]
    public async Task IndexesExistingDocumentAndAnswersOnlyFromOwnedLibrary()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(useOllamaStub: true);
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        await RegisterAndLogin(alice, "alice@example.com", token);
        var csrf = await GetCsrf(alice, token);
        using var library = await Post(alice, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        const string text = "A capital do Brasil é Brasília.\nFDE -- https://example.com/fde\nTO issues -- https://example.com/issues\nMatt Pocock -- https://example.com/matt?tab=repositories&q=";
        using var uploaded = await Upload(alice, path + "/documents", "brasil.txt", Encoding.UTF8.GetBytes(text), csrf, token);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var document = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        var indexPath = path + $"/documents/{document.GetProperty("id").GetGuid()}/index";
        var question = new { text = "Qual é a capital do Brasil?" };

        using var before = await Post(alice, path + "/ask", question, csrf, token);
        Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);
        using var indexed = await Post(alice, indexPath, new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        using var repeated = await Post(alice, indexPath, new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        var listed = Assert.Single((await alice.GetFromJsonAsync<JsonElement[]>(path + "/documents", token))!);
        Assert.True(listed.GetProperty("indexed").GetBoolean());

        using var asked = await Post(alice, path + "/ask", question, csrf, token);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        var answer = await asked.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("Brasília.", answer.GetProperty("answer").GetString());
        var source = Assert.Single(answer.GetProperty("sources").EnumerateArray());
        Assert.Equal("brasil.txt", source.GetProperty("fileName").GetString());
        Assert.Equal(text, source.GetProperty("excerpt").GetString());

        using var acronym = await Post(alice, path + "/ask",
            new { text = "Qual é o link indicado no documento para saber mais sobre FDE?" }, csrf, token);
        var acronymAnswer = await acronym.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("https://example.com/fde", acronymAnswer.GetProperty("answer").GetString());
        Assert.Single(acronymAnswer.GetProperty("sources").EnumerateArray());

        using var listedLinks = await Post(alice, path + "/ask", new
        {
            text = "Quais são os três recursos listados no documento e qual link está associado a cada um?"
        }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, listedLinks.StatusCode);
        var links = await listedLinks.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("FDE — https://example.com/fde\nTO issues — https://example.com/issues\nMatt Pocock — https://example.com/matt?tab=repositories&q=",
            links.GetProperty("answer").GetString());
        Assert.Equal(text, Assert.Single(links.GetProperty("sources").EnumerateArray()).GetProperty("excerpt").GetString());

        using var unrelated = await Post(alice, path + "/ask", new { text = "Qual é a temperatura de Marte?" }, csrf, token);
        var noEvidence = await unrelated.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Empty(noEvidence.GetProperty("sources").EnumerateArray());
        Assert.Equal(1, factory.ChatRequests);
        Assert.Equal(3, factory.EmbeddingRequests);

        await RegisterAndLogin(bob, "bob@example.com", token);
        var bobCsrf = await GetCsrf(bob, token);
        using var foreignAsk = await Post(bob, path + "/ask", question, bobCsrf, token);
        using var foreignIndex = await Post(bob, indexPath, new { }, bobCsrf, token);
        Assert.Equal(HttpStatusCode.NotFound, foreignAsk.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignIndex.StatusCode);
    }

    [Fact]
    public async Task PdfSearchCitesTheOriginalPage()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(useOllamaStub: true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        var empty = new PdfDocumentBuilder();
        empty.AddPage(PageSize.A4);
        using var rejected = await Upload(client, path + "/documents", "sem-texto.pdf", empty.Build(), csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("OCR", await rejected.Content.ReadAsStringAsync(token));

        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        pdf.AddPage(PageSize.A4);
        var page = pdf.AddPage(PageSize.A4);
        page.AddText("Capital do Brasil: Brasilia.", 12, new PdfPoint(25, 700), font);
        page.AddText("Reconhecimento: Portaria MEC n. 291, de 16/05/2014", 12, new PdfPoint(25, 675), font);
        page.AddText("Renovacao: Portaria MEC n. 155, de 21/06/2023", 12, new PdfPoint(25, 650), font);
        using var uploaded = await Upload(client, path + "/documents", "brasil.pdf", pdf.Build(), csrf, token);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var document = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        var indexPath = path + $"/documents/{document.GetProperty("id").GetGuid()}/index";
        using var indexed = await Post(client, indexPath, new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        using var asked = await Post(client, path + "/ask", new { text = "Qual é a capital do Brasil?" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        var answer = await asked.Content.ReadFromJsonAsync<JsonElement>(token);
        var source = Assert.Single(answer.GetProperty("sources").EnumerateArray());
        Assert.Equal("brasil.pdf", source.GetProperty("fileName").GetString());
        Assert.Equal(2, source.GetProperty("page").GetInt32());
        Assert.Contains("Capital do Brasil: Brasilia.", source.GetProperty("excerpt").GetString());

        foreach (var (question, expected, label) in new[]
        {
            ("Qual é o número da portaria do MEC que renovou o reconhecimento do curso?", "Portaria MEC nº 155, de 21/06/2023.", "Renovacao:"),
            ("Qual é o número da portaria do MEC de reconhecimento do curso?", "Portaria MEC nº 291, de 16/05/2014.", "Reconhecimento:")
        })
        {
            using var response = await Post(client, path + "/ask", new { text = question }, csrf, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(token);
            Assert.Equal(expected, result.GetProperty("answer").GetString());
            var evidence = Assert.Single(result.GetProperty("sources").EnumerateArray());
            Assert.Equal(2, evidence.GetProperty("page").GetInt32());
            Assert.StartsWith(label, evidence.GetProperty("excerpt").GetString());
        }
        Assert.Equal(1, factory.ChatRequests);
        Assert.Equal(2, factory.EmbeddingRequests);
    }

    [Theory]
    [InlineData(null, "Senha-local-2026")]
    [InlineData("invalid", "Senha-local-2026")]
    [InlineData("user@example.com", "short")]
    [InlineData("user@example.com", "            ")]
    [InlineData("user@example.com", null)]
    public async Task InvalidCredentialsAreRejected(string? email, string? password)
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory();
        using var client = factory.CreateClient();
        var csrf = await GetCsrf(client, token);
        using var register = await Post(client, "/api/auth/register", new { email, password }, csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, register.StatusCode);
        using var login = await Post(client, "/api/auth/login", new { email, password }, csrf, token);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<NexoraDbContext>().Users.ToListAsync(token));
    }

    [Fact]
    public async Task DuplicateEmailIsRejectedRegardlessOfCaseAndWhitespace()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory();
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var duplicate = await Post(client, "/api/auth/register",
            new { email = " ALICE@example.com ", password = "Senha-local-2026" }, csrf, token);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<NexoraDbContext>().Users.ToListAsync(token));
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

    private sealed class AccountApiFactory(bool useOllamaStub = false) : WebApplicationFactory<Program>
    {
        public Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor? SaveInterceptor { get; set; }
        public string? ChatAnswer { get; set; }
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? Failure { get; set; }
        public int ChatRequests { get; private set; }
        public int EmbeddingRequests { get; private set; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Nexora", "Server=127.0.0.1,1;Database=Nexora;Integrated Security=True");
            var databaseName = Guid.NewGuid().ToString();
            builder.ConfigureServices(services =>
            {
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.RemoveAll<IDbContextOptionsConfiguration<NexoraDbContext>>();
                services.AddDbContext<NexoraDbContext>(options =>
                {
                    options.UseInMemoryDatabase(databaseName);
                    if (SaveInterceptor is not null) options.AddInterceptors(SaveInterceptor);
                });
                if (useOllamaStub)
                {
                    services.AddHttpClient("Ollama").ConfigurePrimaryHttpMessageHandler(() => new OllamaStub(this));
                }
            });
        }

        private sealed class OllamaStub(AccountApiFactory factory) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                if (factory.Failure is not null) return await factory.Failure(request, token);
                var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                JsonContent content;
                if (request.RequestUri!.AbsolutePath == "/api/embed")
                {
                    factory.EmbeddingRequests++;
                    var vectors = payload.GetProperty("input").EnumerateArray().Select(input =>
                        input.GetString() is "Qual é a temperatura de Marte?"
                            ? new[] { 0, 1 } : [1, 0]).ToArray();
                    content = JsonContent.Create(new { embeddings = vectors });
                }
                else
                {
                    factory.ChatRequests++;
                    Assert.Equal("/api/chat", request.RequestUri.AbsolutePath);
                    Assert.Equal("object", payload.GetProperty("format").GetProperty("type").GetString());
                    Assert.Equal("system", payload.GetProperty("messages")[0].GetProperty("role").GetString());
                    Assert.Equal("user", payload.GetProperty("messages")[1].GetProperty("role").GetString());
                    var prompt = payload.GetProperty("messages")[1].GetProperty("content").GetString()!;
                    Assert.Contains("evidence", prompt);
                    const string answer = """{"answer":"Brasília.","sources":[1]}""";
                    content = JsonContent.Create(new { done = true, message = new { content = factory.ChatAnswer ?? answer } });
                }

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }
        }
    }
}
