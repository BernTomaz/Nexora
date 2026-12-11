using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Domain.Libraries;
using Nexora.Infrastructure.Persistence;

namespace Nexora.Api;

internal static class LibraryEndpoints
{
    internal static void MapLibraryEndpoints(this WebApplication app)
    {
        var libraries = app.MapGroup("/api/libraries").RequireAuthorization();
        libraries.MapGet("/", ListAsync);
        libraries.MapGet("/{id:guid}", FindAsync).WithName("GetLibrary");
        libraries.MapPut("/{id:guid}", RenameAsync).WithMetadata(new RequestSizeLimitAttribute(4 * 1024))
            .AddEndpointFilter(AccountEndpoints.ValidateAntiforgery);
        libraries.MapDelete("/{id:guid}", DeleteAsync).AddEndpointFilter(AccountEndpoints.ValidateAntiforgery);
        DocumentEndpoints.Map(libraries);
        LibrarySearchEndpoints.Map(libraries);
        ConversationEndpoints.Map(libraries);
        libraries.MapPost("/", CreateAsync)
            .WithMetadata(new RequestSizeLimitAttribute(4 * 1024))
            .AddEndpointFilter(AccountEndpoints.ValidateAntiforgery);
    }

    private static async Task<IResult> ListAsync(ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        var ownerId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var libraries = await db.Libraries.AsNoTracking().Where(library => library.OwnerId == ownerId)
            .OrderByDescending(library => library.CreatedAt).ThenBy(library => library.Id)
            .Select(library => new LibraryResponse(library.Id, library.Name, library.CreatedAt))
            .ToListAsync(token);
        return Results.Ok(libraries);
    }

    private static async Task<IResult> FindAsync(Guid id, ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        var ownerId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var library = await db.Libraries.AsNoTracking().Where(library => library.Id == id && library.OwnerId == ownerId)
            .Select(library => new LibraryResponse(library.Id, library.Name, library.CreatedAt))
            .SingleOrDefaultAsync(token);
        return library is null ? Results.NotFound() : Results.Ok(library);
    }

    private static async Task<IResult> CreateAsync(
        CreateLibrary request, ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
        {
            return Results.Problem(statusCode: 400, title: "Informe um nome de até 120 caracteres.");
        }

        var library = new KnowledgeBase { Name = name, OwnerId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!) };
        db.Libraries.Add(library);
        await db.SaveChangesAsync(token);
        return Results.CreatedAtRoute("GetLibrary", new { id = library.Id },
            new LibraryResponse(library.Id, library.Name, library.CreatedAt));
    }

    private static async Task<IResult> RenameAsync(Guid id, CreateLibrary request, ClaimsPrincipal user,
        NexoraDbContext db, CancellationToken token)
    {
        var ownerId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var library = await db.Libraries.SingleOrDefaultAsync(l => l.Id == id && l.OwnerId == ownerId, token);
        if (library is null) return Results.NotFound();
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120) return Results.BadRequest();
        library.Name = name;
        await db.SaveChangesAsync(token);
        return Results.Ok(new LibraryResponse(library.Id, library.Name, library.CreatedAt));
    }

    private static async Task<IResult> DeleteAsync(Guid id, ClaimsPrincipal user, NexoraDbContext db, CancellationToken token)
    {
        var ownerId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var library = await db.Libraries.SingleOrDefaultAsync(l => l.Id == id && l.OwnerId == ownerId, token);
        if (library is null) return Results.NotFound();
        // SQL Server cascades these relationships; explicit tracking also preserves the behavior in the in-memory test provider.
        var documents = db.Documents.Where(d => d.LibraryId == id);
        var conversations = db.Conversations.Where(c => c.LibraryId == id);
        var messages = db.Messages.Where(m => conversations.Any(c => c.Id == m.ConversationId));
        db.AgentExecutions.RemoveRange(await db.AgentExecutions.Where(e => messages.Any(m => m.Id == e.MessageId)).ToListAsync(token));
        db.Messages.RemoveRange(await messages.ToListAsync(token));
        db.Conversations.RemoveRange(await conversations.ToListAsync(token));
        db.DocumentIndexes.RemoveRange(await db.DocumentIndexes.Where(i => documents.Any(d => d.Id == i.DocumentId)).ToListAsync(token));
        db.Documents.RemoveRange(await documents.ToListAsync(token));
        db.Libraries.Remove(library);
        await db.SaveChangesAsync(token);
        return Results.NoContent();
    }

    private sealed record CreateLibrary(string? Name);
    private sealed record LibraryResponse(Guid Id, string Name, DateTimeOffset CreatedAt);
}
