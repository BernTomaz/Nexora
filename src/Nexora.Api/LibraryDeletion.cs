using Microsoft.EntityFrameworkCore;
using Nexora.Domain.Libraries;
using Nexora.Infrastructure.Persistence;

namespace Nexora.Api;

internal static class LibraryDeletion
{
    // SQL Server cascades deletions. The in-memory test provider needs tracked dependents.
    internal static async Task LoadDependentsAsync(
        NexoraDbContext db, IQueryable<LibraryDocument> documents, CancellationToken token)
    {
        if (db.Database.IsRelational()) return;
        await db.DocumentIndexes.Where(index => documents.Any(document => document.Id == index.DocumentId)).LoadAsync(token);
        await documents.LoadAsync(token);
    }

    internal static async Task LoadDependentsAsync(
        NexoraDbContext db, IQueryable<Conversation> conversations, CancellationToken token)
    {
        if (db.Database.IsRelational()) return;
        var messages = db.Messages.Where(message => conversations.Any(item => item.Id == message.ConversationId));
        await db.AgentExecutions.Where(execution => messages.Any(message => message.Id == execution.MessageId)).LoadAsync(token);
        await messages.LoadAsync(token);
        await conversations.LoadAsync(token);
    }
}
