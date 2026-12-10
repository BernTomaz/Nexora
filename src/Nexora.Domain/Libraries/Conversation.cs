namespace Nexora.Domain.Libraries;

public sealed class Conversation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid LibraryId { get; init; }
    public required string Title { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
