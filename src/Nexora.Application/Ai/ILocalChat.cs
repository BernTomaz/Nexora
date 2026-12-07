namespace Nexora.Application.Ai;

public interface ILocalChat
{
    Task<string> ReplyAsync(string prompt, CancellationToken cancellationToken, bool json = false);
}
