namespace Nexora.Domain.Accounts;

public sealed class UserAccount
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Email { get; init; }
    public required string NormalizedEmail { get; init; }
    public string PasswordHash { get; set; } = "";
}
