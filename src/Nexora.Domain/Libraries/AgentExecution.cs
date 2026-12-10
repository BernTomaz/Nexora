namespace Nexora.Domain.Libraries;

public sealed class AgentExecution
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid MessageId { get; init; }
    public required string ChatModel { get; init; }
    public required string EmbeddingModel { get; init; }
    public required string Tool { get; init; }
    public required string Status { get; init; }
    public required long DurationMilliseconds { get; init; }
}
