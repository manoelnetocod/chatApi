namespace AngularChat.Api.Services;

public interface IOpenAiChatService
{
    Task RespondAsync(
        string userId,
        CancellationToken cancellationToken);
}
