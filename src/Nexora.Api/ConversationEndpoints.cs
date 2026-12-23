using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Application.Ai;
using Nexora.Domain.Libraries;
using Nexora.Infrastructure.Ai;
using Nexora.Infrastructure.Persistence;

namespace Nexora.Api;

internal static class ConversationEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static void Map(RouteGroupBuilder libraries)
    {
        var conversations = libraries.MapGroup("/{libraryId:guid}/conversations");
        conversations.MapGet("/", ListAsync);
        conversations.MapGet("/{conversationId:guid}", FindAsync);
        conversations.MapGet("/{conversationId:guid}/messages", HistoryAsync);
        var writes = conversations.MapGroup("")
            .WithMetadata(new RequestSizeLimitAttribute(8 * 1024))
            .AddEndpointFilter(AccountEndpoints.ValidateAntiforgery);
        writes.MapPost("/", CreateAsync);
        writes.MapPut("/{conversationId:guid}", RenameAsync);
        writes.MapDelete("/{conversationId:guid}", DeleteAsync);
        writes.MapPost("/{conversationId:guid}/messages", AskAsync)
            .AddEndpointFilter(LibrarySearchEndpoints.HandleProviderFailure);
        writes.MapPost("/{conversationId:guid}/messages/{messageId:guid}/feedback", FeedbackAsync);
    }

    private static async Task<IResult> ListAsync(Guid libraryId, ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        if (!await LibraryEndpoints.OwnsLibraryAsync(libraryId, user, db, token)) return Results.NotFound();
        return Results.Ok(await db.Conversations.AsNoTracking().Where(c => c.LibraryId == libraryId)
            .OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id).Take(100).ToListAsync(token));
    }

    private static async Task<IResult> FindAsync(Guid libraryId, Guid conversationId, ClaimsPrincipal user,
        NexoraDbContext db, CancellationToken token)
    {
        var conversation = await OwnedConversation(libraryId, conversationId, user, db).AsNoTracking()
            .SingleOrDefaultAsync(token);
        return conversation is null ? Results.NotFound() : Results.Ok(conversation);
    }

    private static async Task<IResult> CreateAsync(Guid libraryId, CreateConversation request, ClaimsPrincipal user,
        NexoraDbContext db, CancellationToken token)
    {
        if (!await LibraryEndpoints.OwnsLibraryAsync(libraryId, user, db, token)) return Results.NotFound();
        var title = request.Title?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 120)
            return Results.Problem(statusCode: 400, title: "Informe um titulo de ate 120 caracteres.");
        var conversation = new Conversation { LibraryId = libraryId, Title = title };
        db.Conversations.Add(conversation);
        await db.SaveChangesAsync(token);
        return Results.Json(conversation, statusCode: 201);
    }

    private static async Task<IResult> RenameAsync(Guid libraryId, Guid conversationId, CreateConversation request,
        ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        var conversation = await OwnedConversation(libraryId, conversationId, user, db).SingleOrDefaultAsync(token);
        if (conversation is null) return Results.NotFound();
        var title = request.Title?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 120) return Results.BadRequest();
        conversation.Title = title;
        await db.SaveChangesAsync(token);
        return Results.Ok(conversation);
    }

    private static async Task<IResult> DeleteAsync(Guid libraryId, Guid conversationId, ClaimsPrincipal user,
        NexoraDbContext db, CancellationToken token)
    {
        var conversation = await OwnedConversation(libraryId, conversationId, user, db).SingleOrDefaultAsync(token);
        if (conversation is null) return Results.NotFound();
        await LibraryDeletion.LoadDependentsAsync(db, db.Conversations.Where(c => c.Id == conversation.Id), token);
        db.Conversations.Remove(conversation);
        await db.SaveChangesAsync(token);
        return Results.NoContent();
    }

    private static async Task<IResult> HistoryAsync(Guid libraryId, Guid conversationId, ClaimsPrincipal user,
        NexoraDbContext db, CancellationToken token)
    {
        if (!await OwnsConversationAsync(libraryId, conversationId, user, db, token)) return Results.NotFound();
        var rows = await (from message in db.Messages.AsNoTracking()
                          join execution in db.AgentExecutions.AsNoTracking() on message.Id equals execution.MessageId
                          where message.ConversationId == conversationId
                          orderby message.CreatedAt descending, message.Id descending
                          select new { message, execution }).Take(100).ToListAsync(token);
        return Results.Ok(rows.AsEnumerable().Reverse().Select(row => ToResponse(row.message, row.execution)));
    }

    private static async Task<IResult> AskAsync(Guid libraryId, Guid conversationId, AskMessage request,
        ClaimsPrincipal user, NexoraDbContext db, OllamaEmbeddings embeddings, ILocalChat chat,
        IConfiguration configuration, HttpContext context, IWebHostEnvironment environment, CancellationToken token)
    {
        using var timing = environment.IsDevelopment() ? new RagTiming(context.Response) : null;
        timing?.Start("authorization");
        if (!await OwnsConversationAsync(libraryId, conversationId, user, db, token)) return Results.NotFound();
        var question = request.Text?.Trim();
        if (string.IsNullOrWhiteSpace(question) || question.Length > 1000)
            return Results.Problem(statusCode: 400, title: "Informe uma pergunta de ate 1.000 caracteres.");

        timing?.Start("history");
        // Only recent successful questions are context; prior generated answers are never evidence.
        var history = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.Answer != null && m.SourcesJson != "[]")
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Select(m => m.Question).Take(3).ToArrayAsync(token);
        Array.Reverse(history);
        var message = new Message { ConversationId = conversationId, Question = question };
        var stopwatch = Stopwatch.StartNew();
        IResult result;
        try
        {
            result = await LibrarySearchEndpoints.AnswerAsync(libraryId, question, history, db, embeddings, chat, token, timing);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            await PersistAsync("failed");
            throw;
        }

        if (result is not IValueHttpResult { Value: LibrarySearchEndpoints.SearchAnswer answer })
        {
            await PersistAsync("failed");
            return result;
        }

        message.Answer = answer.Answer;
        message.SourcesJson = JsonSerializer.Serialize(answer.Sources, JsonOptions);
        var execution = await PersistAsync(answer.Sources.Length == 0 ? "insufficient_evidence" : "completed");
        timing?.Start("response");
        return Results.Ok(ToResponse(message, execution));

        async Task<AgentExecution> PersistAsync(string status)
        {
            var execution = new AgentExecution
            {
                MessageId = message.Id, ChatModel = configuration["Ollama:Model"] ?? "qwen2.5:1.5b",
                EmbeddingModel = embeddings.Model, Tool = "library-search", Status = status,
                DurationMilliseconds = stopwatch.ElapsedMilliseconds
            };
            db.Messages.Add(message);
            db.AgentExecutions.Add(execution);
            timing?.Start("save");
            await db.SaveChangesAsync(token);
            return execution;
        }
    }

    private static async Task<IResult> FeedbackAsync(Guid libraryId, Guid conversationId, Guid messageId,
        Feedback request, ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        if (!await OwnsConversationAsync(libraryId, conversationId, user, db, token)) return Results.NotFound();
        var message = await db.Messages.SingleOrDefaultAsync(m => m.Id == messageId && m.ConversationId == conversationId, token);
        if (message is null) return Results.NotFound();
        if (request.Helpful is null || message.Answer is null) return Results.BadRequest();
        message.Helpful = request.Helpful;
        await db.SaveChangesAsync(token);
        return Results.NoContent();
    }

    private static Task<bool> OwnsConversationAsync(Guid libraryId, Guid conversationId,
        ClaimsPrincipal user, NexoraDbContext db, CancellationToken token) =>
        OwnedConversation(libraryId, conversationId, user, db).AnyAsync(token);

    private static IQueryable<Conversation> OwnedConversation(Guid libraryId, Guid conversationId,
        ClaimsPrincipal user, NexoraDbContext db)
    {
        var libraries = LibraryEndpoints.OwnedLibraries(user, db);
        return db.Conversations.Where(conversation =>
            conversation.Id == conversationId && conversation.LibraryId == libraryId &&
            libraries.Any(library => library.Id == conversation.LibraryId));
    }

    private static object ToResponse(Message message, AgentExecution execution) => new
    {
        message.Id, message.Question, message.Answer, message.Helpful, message.CreatedAt,
        sources = JsonSerializer.Deserialize<LibrarySearchEndpoints.Source[]>(message.SourcesJson, JsonOptions),
        execution = new { execution.ChatModel, execution.EmbeddingModel, execution.Tool, execution.Status, execution.DurationMilliseconds }
    };

    private sealed record CreateConversation(string? Title);
    private sealed record AskMessage(string? Text);
    private sealed record Feedback(bool? Helpful);
}
