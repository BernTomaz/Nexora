namespace Nexora.Domain.Libraries;

public sealed class LibraryDocument
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid LibraryId { get; init; }
    public required string FileName { get; init; }
    public required int SizeInBytes { get; init; }
    public required string Text { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
