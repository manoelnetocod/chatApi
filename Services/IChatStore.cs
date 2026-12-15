using AngularChat.Api.Models;

namespace AngularChat.Api.Services;

public interface IChatStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<UserDto>> GetUsersAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<ChatMessageDto>> GetMessagesForUserAsync(
        string userId,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<ChatMessageDto>> GetConversationAsync(
        string userId,
        string recipientId,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<ChatMessageDto>> GetRecentConversationAsync(
        string userId,
        string recipientId,
        int limit,
        CancellationToken cancellationToken);
    Task<ChatMessageDto?> AddMessageAsync(
        string senderId,
        SendMessageRequest request,
        CancellationToken cancellationToken);
    Task<bool> RecipientExistsAsync(string recipientId, CancellationToken cancellationToken);
    Task<UserDto?> SetUserOnlineStatusAsync(
        string userId,
        bool isOnline,
        CancellationToken cancellationToken);
    Task<UserDto?> TouchUserAsync(string userId, CancellationToken cancellationToken);
    Task<(AuthUserDto User, string PasswordHash)?> FindByEmailAsync(
        string email,
        CancellationToken cancellationToken);
    Task<AuthUserDto?> FindByIdAsync(string userId, CancellationToken cancellationToken);
    Task<AuthUserDto> RegisterUserAsync(
        string name,
        string email,
        string passwordHash,
        CancellationToken cancellationToken);
}
