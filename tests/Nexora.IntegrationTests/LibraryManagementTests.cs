using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Infrastructure.Persistence;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed partial class AccountLibraryTests
{
    [Fact]
    public async Task ManageLibraryDocumentsAndConversationsWithOwnershipAndCascade()
    {
        using var factory = new AccountApiFactory(true);
        using var client = factory.CreateClient();
        using var other = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await RegisterAndLogin(client, "alice@example.com", token);
        await RegisterAndLogin(other, "bob@example.com", token);
        var csrf = await GetCsrf(client, token);
        var otherCsrf = await GetCsrf(other, token);
        using var created = await Post(client, "/api/libraries", new { name = "Original" }, csrf, token);
        var path = created.Headers.Location!.AbsolutePath;
        using var renamed = await Mutate(client, HttpMethod.Put, path, new { name = " Updated " }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal("Updated", (await renamed.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("name").GetString());
        using var invalid = await Mutate(client, HttpMethod.Put, path, new { name = " " }, csrf, token);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var deniedRename = await Mutate(other, HttpMethod.Put, path, new { name = "Stolen" }, otherCsrf, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedRename.StatusCode);
        using var deniedDelete = await Mutate(other, HttpMethod.Delete, path, null, otherCsrf, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedDelete.StatusCode);

        using var upload = await Upload(client, path + "/documents", "notes.txt", [65, 66], csrf, token);
        var doc = await upload.Content.ReadFromJsonAsync<JsonElement>(token);
        var docPath = path + $"/documents/{doc.GetProperty("id").GetGuid()}";
        var preview = await client.GetFromJsonAsync<JsonElement>(docPath, token);
        Assert.Equal("AB", preview.GetProperty("text").GetString());
        using var deniedPreview = await other.GetAsync(docPath, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedPreview.StatusCode);
        using var deniedDocDelete = await Mutate(other, HttpMethod.Delete, docPath, null, otherCsrf, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedDocDelete.StatusCode);
        using var indexed = await Post(client, docPath + "/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, indexed.StatusCode);

        using var conversation = await Post(client, path + "/conversations", new { title = "Original" }, csrf, token);
        var info = await conversation.Content.ReadFromJsonAsync<JsonElement>(token);
        var conversationPath = path + $"/conversations/{info.GetProperty("id").GetGuid()}";
        using var conversationRename = await Mutate(client, HttpMethod.Put, conversationPath, new { title = " Updated " }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, conversationRename.StatusCode);
        Assert.Equal("Updated", (await conversationRename.Content.ReadFromJsonAsync<JsonElement>(token)).GetProperty("title").GetString());
        using var deniedConversationRename = await Mutate(other, HttpMethod.Put, conversationPath, new { title = "Stolen" }, otherCsrf, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedConversationRename.StatusCode);
        using var deniedConversationDelete = await Mutate(other, HttpMethod.Delete, conversationPath, null, otherCsrf, token);
        Assert.Equal(HttpStatusCode.NotFound, deniedConversationDelete.StatusCode);
        using var asked = await Post(client, conversationPath + "/messages", new { text = "What is this?" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        using var noCsrf = await Mutate(client, HttpMethod.Delete, docPath, null, null, token);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using var deletedDoc = await Mutate(client, HttpMethod.Delete, docPath, null, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, deletedDoc.StatusCode);
        using var goneDoc = await client.GetAsync(docPath, token);
        Assert.Equal(HttpStatusCode.NotFound, goneDoc.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NexoraDbContext>();
        Assert.Empty(await db.DocumentIndexes.ToListAsync(token));
        Assert.Single(await db.Messages.ToListAsync(token));

        using var deletedConversation = await Mutate(client, HttpMethod.Delete, conversationPath, null, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, deletedConversation.StatusCode);
        Assert.Empty(await db.Messages.AsNoTracking().ToListAsync(token));
        Assert.Empty(await db.AgentExecutions.AsNoTracking().ToListAsync(token));
        using var goneConversation = await client.GetAsync(conversationPath + "/messages", token);
        Assert.Equal(HttpStatusCode.NotFound, goneConversation.StatusCode);

        using var remainingDoc = await Upload(client, path + "/documents", "remaining.txt", [65], csrf, token);
        var remaining = await remainingDoc.Content.ReadFromJsonAsync<JsonElement>(token);
        using var remainingIndex = await Post(client, path + $"/documents/{remaining.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, remainingIndex.StatusCode);
        using var remainingConversation = await Post(client, path + "/conversations", new { title = "Remaining" }, csrf, token);
        var remainingInfo = await remainingConversation.Content.ReadFromJsonAsync<JsonElement>(token);
        using var remainingAsk = await Post(client, path + $"/conversations/{remainingInfo.GetProperty("id").GetGuid()}/messages", new { text = "Question" }, csrf, token);
        Assert.Equal(HttpStatusCode.OK, remainingAsk.StatusCode);
        using var deleted = await Mutate(client, HttpMethod.Delete, path, null, csrf, token);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await db.Libraries.AsNoTracking().ToListAsync(token));
        Assert.Empty(await db.Documents.AsNoTracking().ToListAsync(token));
        Assert.Empty(await db.DocumentIndexes.AsNoTracking().ToListAsync(token));
        Assert.Empty(await db.Conversations.AsNoTracking().ToListAsync(token));
        Assert.Empty(await db.Messages.AsNoTracking().ToListAsync(token));
        Assert.Empty(await db.AgentExecutions.AsNoTracking().ToListAsync(token));
        Assert.Equal(2, await db.Users.CountAsync(token));
    }

    private static async Task<HttpResponseMessage> Mutate(HttpClient client, HttpMethod method, string path,
        object? body, string? csrf, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (csrf is not null) request.Headers.Add("X-CSRF-TOKEN", csrf);
        return await client.SendAsync(request, token);
    }
}
