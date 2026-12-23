using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Infrastructure.Persistence;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed partial class AccountLibraryTests
{
    [Fact]
    public async Task ConversationPersistsSourcesContextAuditAndFeedback()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        using var uploaded = await Upload(client, path + "/documents", "a.txt",
            Encoding.UTF8.GetBytes("The course was approved in 2014 and renewed in 2023."), csrf, token);
        var doc = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        using var indexed = await Post(client, path + $"/documents/{doc.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);

        using var created = await Post(client, path + "/conversations", new { title = "  Course  " }, csrf, token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var conversation = await created.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("Course", conversation.GetProperty("title").GetString());
        var listed = await client.GetFromJsonAsync<JsonElement[]>(path + "/conversations", token);
        Assert.Equal(conversation.GetProperty("id").GetGuid(), Assert.Single(listed!).GetProperty("id").GetGuid());
        using var missingCsrf = await client.PostAsJsonAsync(path + "/conversations", new { title = "Denied" }, token);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        var conversationPath = path + $"/conversations/{conversation.GetProperty("id").GetGuid()}/messages";
        const string messagesSuffix = "/messages";
        var detailPath = conversationPath[..^messagesSuffix.Length];
        var detail = await client.GetFromJsonAsync<JsonElement>(detailPath, token);
        Assert.Equal("Course", detail.GetProperty("title").GetString());
        using var first = await Post(client, conversationPath, new { text = "When was the course approved?" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstMessage = await first.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Single(firstMessage.GetProperty("sources").EnumerateArray());

        factory.Failure = async (request, ct) =>
        {
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if (request.RequestUri!.AbsolutePath == "/api/embed")
            {
                var input = payload.GetProperty("input")[0].GetString()!;
                Assert.Contains("When was the course approved?", input);
                Assert.Contains("And renewed?", input);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { embeddings = new[] { new[] { 1, 0 } } }) };
            }
            var prompt = payload.GetProperty("messages")[1].GetProperty("content").GetString()!;
            Assert.Contains("When was the course approved?", prompt);
            Assert.Contains("And renewed?", prompt);
            Assert.Contains("evidence", prompt);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                done = true, message = new { content = """{"answer":"2023","sources":[1]}""" }
            }) };
        };
        using var second = await Post(client, conversationPath, new { text = "And renewed?" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var timing = string.Join(", ", second.Headers.GetValues("Server-Timing"));
        foreach (var stage in new[] { "authorization", "history", "index-check", "embedding", "retrieval", "ollama-chat", "save", "api" })
        {
            Assert.Matches($@"\b{stage};dur=\d+\.\d{{2}}\b", timing);
        }
        var answer = await second.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal("2023", answer.GetProperty("answer").GetString());
        Assert.Equal("completed", answer.GetProperty("execution").GetProperty("status").GetString());
        Assert.True(answer.GetProperty("execution").GetProperty("durationMilliseconds").GetInt64() >= 0);
        var messageId = answer.GetProperty("id").GetGuid();
        using var feedback = await Post(client, conversationPath + $"/{messageId}/feedback", new { helpful = true }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, feedback.StatusCode);

        var history = await client.GetFromJsonAsync<JsonElement[]>(conversationPath, token);
        Assert.Equal(2, history!.Length);
        Assert.Equal("When was the course approved?", history[0].GetProperty("question").GetString());
        Assert.Equal("And renewed?", history[1].GetProperty("question").GetString());
        Assert.True(history[1].GetProperty("helpful").GetBoolean());
        Assert.Single(history[1].GetProperty("sources").EnumerateArray());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NexoraDbContext>();
        Assert.Equal(2, await db.Messages.CountAsync(token));
        Assert.Equal(2, await db.AgentExecutions.CountAsync(token));

        using var bob = factory.CreateClient();
        await RegisterAndLogin(bob, "bob@example.com", token);
        var bobCsrf = await GetCsrf(bob, token);
        using var deniedList = await bob.GetAsync(path + "/conversations", token);
        Assert.Equal(HttpStatusCode.NotFound, deniedList.StatusCode);
        using var deniedDetail = await bob.GetAsync(detailPath, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedDetail.StatusCode);
        using var deniedHistory = await bob.GetAsync(conversationPath, token);
        using var deniedWrite = await Post(bob, conversationPath, new { text = "secret" }, bobCsrf, token);
        using var deniedFeedback = await Post(bob, conversationPath + $"/{messageId}/feedback", new { helpful = false }, bobCsrf, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedHistory.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deniedWrite.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deniedFeedback.StatusCode);
    }

    [Fact]
    public async Task ConversationRecordsFailuresAndRejectsInvalidRequests()
    {
        var token = TestContext.Current.CancellationToken;
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        using var invalid = await Post(client, path + "/conversations", new { title = " " }, csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var created = await Post(client, path + "/conversations", new { title = "Course" }, csrf, token);
        var conversation = await created.Content.ReadFromJsonAsync<JsonElement>(token);
        var conversationPath = path + $"/conversations/{conversation.GetProperty("id").GetGuid()}/messages";
        using var badQuestion = await Post(client, conversationPath, new { text = " " }, csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, badQuestion.StatusCode);
        using var noIndex = await Post(client, conversationPath, new { text = "Question" }, csrf, token);
        Assert.Equal(HttpStatusCode.Conflict, noIndex.StatusCode);
        using var uploaded = await Upload(client, path + "/documents", "a.txt", [65], csrf, token);
        var doc = await uploaded.Content.ReadFromJsonAsync<JsonElement>(token);
        using var indexed = await Post(client, path + $"/documents/{doc.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);
        factory.Failure = (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException());
        using var failed = await Post(client, conversationPath, new { text = "Try again" }, csrf, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        factory.Failure = null;
        factory.ChatAnswer = """{"answer":null,"sources":[]}""";
        using var insufficient = await Post(client, conversationPath, new { text = "No evidence" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, insufficient.StatusCode);
        var history = await client.GetFromJsonAsync<JsonElement[]>(conversationPath, token);
        Assert.Equal(3, history!.Length);
        Assert.Equal("failed", history[0].GetProperty("execution").GetProperty("status").GetString());
        Assert.Equal("failed", history[1].GetProperty("execution").GetProperty("status").GetString());
        Assert.Equal("insufficient_evidence", history[2].GetProperty("execution").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, history[1].GetProperty("answer").ValueKind);
        Assert.Empty(history[2].GetProperty("sources").EnumerateArray());
        using var invalidFeedback = await Post(client, conversationPath + $"/{history[1].GetProperty("id").GetGuid()}/feedback", new { helpful = true }, csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidFeedback.StatusCode);
        using var missingFeedback = await Post(client, conversationPath + $"/{Guid.NewGuid()}/feedback", new { helpful = true }, csrf, token);
        Assert.Equal(HttpStatusCode.NotFound, missingFeedback.StatusCode);
        using var missingValue = await Post(client, conversationPath + $"/{history[2].GetProperty("id").GetGuid()}/feedback", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, missingValue.StatusCode);

        using var otherLibrary = await Post(client, "/api/libraries", new { name = "Other" }, csrf, token);
        var otherPath = otherLibrary.Headers.Location!.AbsolutePath + $"/conversations/{conversation.GetProperty("id").GetGuid()}/messages";
        using var denied = await client.GetAsync(otherPath, token);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }
}
