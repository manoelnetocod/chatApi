using AngularChat.Api.Models;

namespace AngularChat.Api.Services;

public interface IChatStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<UserDto>> GetUsersAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<ChatMessageDto>> GetMessagesAsync(
        string? senderId,
        string? recipientId,
        CancellationToken cancellationToken);
    Task<ChatMessageDto?> AddMessageAsync(SendMessageRequest request, CancellationToken cancellationToken);
    Task<UserDto?> SetUserOnlineStatusAsync(string userId, bool isOnline, CancellationToken cancellationToken);
}
