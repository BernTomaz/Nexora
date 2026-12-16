using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Nexora.Domain.Accounts;
using Nexora.Infrastructure.Persistence;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed partial class AccountLibraryTests
{
    [Fact]
    public async Task LoginUpgradesLegacyPasswordHash()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory();
        using var client = factory.CreateClient();
        const string password = "Senha-local-2026";
        var user = new UserAccount { Email = "legacy@example.com", NormalizedEmail = "LEGACY@EXAMPLE.COM" };
        var legacy = new PasswordHasher<UserAccount>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2
        }));
        var oldHash = legacy.HashPassword(user, password);
        user.PasswordHash = oldHash;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NexoraDbContext>();
            db.Users.Add(user);
            await db.SaveChangesAsync(token);
        }
        var csrf = await GetCsrf(client, token);
        using var login = await Post(client, "/api/auth/login", new { email = user.Email, password }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        using var verify = factory.Services.CreateScope();
        var saved = await verify.ServiceProvider.GetRequiredService<NexoraDbContext>().Users.SingleAsync(token);
        Assert.NotEqual(oldHash, saved.PasswordHash);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<UserAccount>().VerifyHashedPassword(saved, saved.PasswordHash, password));
    }

    [Fact]
    public async Task AccountRateLimitRejectsEleventhAttempt()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory();
        using var client = factory.CreateClient();
        var csrf = await GetCsrf(client, token);
        for (var i = 0; i < 11; i++)
        {
            using var response = await Post(client, "/api/auth/login", new { email = "missing@example.com", password = "invalid" }, csrf, token);
            Assert.Equal(i < 10 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

    [Fact]
    public async Task RejectsInvalidLibraryNamesAndUploadForms()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory();
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        foreach (var name in new[] { null, " ", new string('a', 121) })
        {
            using var invalid = await Post(client, "/api/libraries", new { name }, csrf, token);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath + "/documents";
        using var wrongType = await Post(client, path, new { file = "text" }, csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);

        async Task AssertInvalidForm(HttpContent content)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
            request.Headers.Add("X-CSRF-TOKEN", csrf);
            using var result = await client.SendAsync(request, token);
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        }

        using var noFiles = new MultipartFormDataContent();
        noFiles.Add(new StringContent("data"), "metadata");
        await AssertInvalidForm(noFiles);
        using var wrongField = new MultipartFormDataContent();
        wrongField.Add(new ByteArrayContent([65]), "other", "a.txt");
        await AssertInvalidForm(wrongField);
        using var manyFiles = new MultipartFormDataContent();
        manyFiles.Add(new ByteArrayContent([65]), "file", "a.txt");
        manyFiles.Add(new ByteArrayContent([66]), "file", "b.txt");
        await AssertInvalidForm(manyFiles);
        using var malformed = new StringContent("invalid multipart");
        malformed.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("multipart/form-data; boundary=bad");
        await AssertInvalidForm(malformed);
        using var missingBoundary = new StringContent("invalid multipart");
        missingBoundary.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("multipart/form-data");
        await AssertInvalidForm(missingBoundary);
        foreach (var (name, bytes) in new (string, byte[])[]
        {
            ("empty.txt", []), ("blank.txt", [32]), ("data.csv", [65]), (new string('a', 252) + ".txt", [65])
        })
        {
            using var rejected = await Upload(client, path, name, bytes, csrf, token);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        using var huge = await Upload(client, path, "huge.txt", new byte[1024 * 1024 + 16 * 1024 + 1], csrf, token);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, huge.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<NexoraDbContext>().Documents.ToListAsync(token));
    }

    [Theory]
    [InlineData("invalid", 502)]
    [InlineData("http", 502)]
    [InlineData("offline", 503)]
    [InlineData("timeout", 504)]
    public async Task IndexingFailuresAreReportedAndNeverPersisted(string failure, int status)
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        using var uploaded = await Upload(client, path + "/documents", "a.txt", [65], csrf, token);
        var document = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        factory.Failure = (_, _) => failure switch
        {
            "invalid" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { embeddings = Array.Empty<float[]>() }) }),
            "http" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)),
            "offline" => Task.FromException<HttpResponseMessage>(new HttpRequestException()),
            _ => Task.FromException<HttpResponseMessage>(new OperationCanceledException())
        };
        using var result = await Post(client, path + $"/documents/{document.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal((HttpStatusCode)status, result.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<NexoraDbContext>().DocumentIndexes.ToListAsync(token));
    }

    [Fact]
    public async Task SearchRejectsInvalidQuestionsAndModelCitations()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        using var missing = await Post(client, path + $"/documents/{Guid.NewGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        foreach (var question in new[] { null, " ", new string('a', 1001) })
        {
            using var invalid = await Post(client, path + "/ask", new { text = question }, csrf, token);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using var uploaded = await Upload(client, path + "/documents", "a.txt",
            Encoding.UTF8.GetBytes("Evidence. No projeto fictício Cedro, a verba aprovada é de 720 reais."), csrf, token);
        var doc = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        using var indexed = await Post(client, path + $"/documents/{doc.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        foreach (var modelAnswer in new[] { "not JSON", "null", """{"answer":" ","sources":[1]}""", """{"answer":"unsupported","sources":[]}""", """{"answer":"unsupported","sources":[0]}""", """{"answer":"unsupported","sources":[2]}""" })
        {
            factory.ChatAnswer = modelAnswer;
            using var asked = await Post(client, path + "/ask", new { text = "What is the evidence?" }, csrf, token);
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
            var answer = await asked.Content.ReadFromJsonAsync<JsonElement>(token);
            Assert.Empty(answer.GetProperty("sources").EnumerateArray());
            Assert.NotEqual("unsupported", answer.GetProperty("answer").GetString());
        }
        factory.ChatAnswer = """{"answer":"Evidence","sources":[1,1]}""";
        using var deduplicated = await Post(client, path + "/ask", new { text = "What is the evidence?" }, csrf, token);
        var final = await deduplicated.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Single(final.GetProperty("sources").EnumerateArray());

        factory.ChatAnswer = """{"answer":"Não há informações sobre o telefone nos trechos fornecidos.","sources":[1]}""";
        using var refused = await Post(client, path + "/ask", new { text = "Qual é o telefone do projeto Cedro?" }, csrf, token);
        var refusedAnswer = await refused.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Empty(refusedAnswer.GetProperty("sources").EnumerateArray());

        factory.ChatAnswer = """{"answer":"SOL-162","sources":[1]}""";
        using var budget = await Post(client, path + "/ask", new { text = "Qual é a verba aprovada para o projeto Cedro?" }, csrf, token);
        var budgetAnswer = await budget.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("720 reais", budgetAnswer.GetProperty("answer").GetString());
        Assert.Single(budgetAnswer.GetProperty("sources").EnumerateArray());
    }
    [Fact]
    public async Task LongDocumentsPreserveUnicodeAndLimitSources()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        var text = new string('a', 698) + "\U0001F600" + new string('b', 99) + "\U0001F600" + new string('c', 12000);
        using var uploaded = await Upload(client, path + "/documents", "long.txt", Encoding.UTF8.GetBytes(text), csrf, token);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var document = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        using var indexed = await Post(client, path + $"/documents/{document.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        Assert.Equal(2, factory.EmbeddingRequests);
        using (var scope = factory.Services.CreateScope())
        {
            var index = await scope.ServiceProvider.GetRequiredService<NexoraDbContext>().DocumentIndexes.SingleAsync(token);
            using var chunks = JsonDocument.Parse(index.ChunksJson);
            Assert.True(chunks.RootElement.GetArrayLength() > 16);
            foreach (var chunk in chunks.RootElement.EnumerateArray())
            {
                var value = chunk.GetProperty("text").GetString()!;
                Assert.DoesNotContain("\uFFFD", value);
                Assert.True(value.Length <= 800);
                Assert.False(char.IsLowSurrogate(value[0]));
                Assert.False(char.IsHighSurrogate(value[^1]));
            }
        }
        factory.ChatAnswer = """{"answer":"Evidence","sources":[1,2,3,4]}""";
        using var asked = await Post(client, path + "/ask", new { text = "What is the evidence?" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        var answer = await asked.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal(4, answer.GetProperty("sources").GetArrayLength());
    }

    [Fact]
    public async Task AmbiguousOfficialEntriesAreNotPresentedAsFacts()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        foreach (var number in new[] { 155, 156 })
        {
            var text = $"Renovacao: Portaria MEC n. {number}, de 21/06/2023";
            using var uploaded = await Upload(client, path + "/documents", $"{number}.txt", Encoding.UTF8.GetBytes(text), csrf, token);
            var doc = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
            using var indexed = await Post(client, path + $"/documents/{doc.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
            Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        }
        using var asked = await Post(client, path + "/ask", new { text = "Qual o n\u00famero da portaria que renovou o reconhecimento?" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        var answer = await asked.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Empty(answer.GetProperty("sources").EnumerateArray());
        Assert.Equal(0, factory.ChatRequests);
    }

    [Fact]
    public async Task SearchHandlesIncompatibleVectorDimensionsAndAcronymMatches()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        using var uploaded = await Upload(client, path + "/documents", "a.txt", Encoding.UTF8.GetBytes("FDE evidence"), csrf, token);
        var doc = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        using var indexed = await Post(client, path + $"/documents/{doc.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NexoraDbContext>();
            var index = await db.DocumentIndexes.SingleAsync(token);
            db.Entry(index).Property(item => item.ChunksJson).CurrentValue = """[{"text":"FDE evidence","vector":[1,0,0],"page":null}]""";
            await db.SaveChangesAsync(token);
        }
        using var noMatch = await Post(client, path + "/ask", new { text = "Other evidence?" }, csrf, token);
        var noEvidence = await noMatch.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Empty(noEvidence.GetProperty("sources").EnumerateArray());
        Assert.Equal(0, factory.ChatRequests);
        factory.ChatAnswer = """{"answer":"FDE evidence","sources":[1]}""";
        using var exact = await Post(client, path + "/ask", new { text = "What is FDE?" }, csrf, token);
        var result = await exact.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("FDE evidence", result.GetProperty("answer").GetString());
        Assert.Single(result.GetProperty("sources").EnumerateArray());
    }
    [Fact]
    public async Task LinkExtractionFallsBackWhenEntriesCannotBeVerified()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        var text = "FDE -- http://%\nOTHER -- https://example.com/other\nTHIRD -- https://example.com/third";
        using var uploaded = await Upload(client, path + "/documents", "links.txt", Encoding.UTF8.GetBytes(text), csrf, token);
        var doc = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        using var indexed = await Post(client, path + $"/documents/{doc.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        factory.ChatAnswer = """{"answer":null,"sources":[]}""";
        foreach (var question in new[] { "Qual o link para FDE?", "Liste os tr\u00eas recursos com seus links" })
        {
            using var asked = await Post(client, path + "/ask", new { text = question }, csrf, token);
            Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
            var answer = await asked.Content.ReadFromJsonAsync<JsonElement>(token);
            Assert.Empty(answer.GetProperty("sources").EnumerateArray());
        }
        Assert.Equal(2, factory.ChatRequests);
    }
}
