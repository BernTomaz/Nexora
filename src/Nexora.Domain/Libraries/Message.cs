namespace Nexora.Domain.Libraries;

public sealed class Message
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid ConversationId { get; init; }
    public required string Question { get; init; }
    public string? Answer { get; set; }
    public string SourcesJson { get; set; } = "[]";
    public bool? Helpful { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
