namespace Nexora.Domain.Libraries;

public sealed class DocumentIndex
{
    public required Guid DocumentId { get; init; }
    public required string Model { get; init; }
    public required string ChunksJson { get; init; }
}
