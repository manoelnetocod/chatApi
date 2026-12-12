using System.Collections.Concurrent;
using AngularChat.Api.Models;

namespace AngularChat.Api.Services;

public sealed class InMemoryChatStore
{
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<string, UserDto> _users = new();
    private readonly List<ChatMessageDto> _messages = [];

    public InMemoryChatStore()
    {
        var initialUsers = new[]
        {
            new UserDto("u1", "Você (Admin)", "#2563eb", true),
            new UserDto("u2", "Carlos Silva", "#16a34a", true),
            new UserDto("u3", "Mariana Costa", "#9333ea", true)
        };

        foreach (var user in initialUsers)
        {
            _users[user.Id] = user;
        }

        var now = DateTimeOffset.UtcNow;
        _messages.AddRange([
            new ChatMessageDto(
                "m1",
                "u2",
                "Carlos Silva",
                "#16a34a",
                "Olá pessoal! Agora estamos conectados via API .NET 11 em memória.",
                now.AddMinutes(-5)
            ),
            new ChatMessageDto(
                "m2",
                "u3",
                "Mariana Costa",
                "#9333ea",
                "Perfeito! Tudo rodando no servidor.",
                now.AddMinutes(-2)
            )
        ]);
    }

    public IReadOnlyList<UserDto> GetUsers() =>
        _users.Values.OrderBy(u => u.Id).ToList();

    public UserDto? GetUserById(string userId) =>
        _users.TryGetValue(userId, out var user) ? user : null;

    public IReadOnlyList<ChatMessageDto> GetMessages()
    {
        lock (_lock)
        {
            return _messages.ToList();
        }
    }

    public ChatMessageDto? AddMessage(SendMessageRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
            return null;

        if (!_users.TryGetValue(request.SenderId, out var sender))
            return null;

        var message = new ChatMessageDto(
            Id: Guid.NewGuid().ToString(),
            SenderId: sender.Id,
            SenderName: sender.Name,
            SenderColor: sender.AvatarColor,
            Text: request.Text.Trim(),
            Timestamp: DateTimeOffset.UtcNow
        );

        lock (_lock)
        {
            _messages.Add(message);
        }

        return message;
    }

    public UserDto? SetUserOnlineStatus(string userId, bool isOnline)
    {
        if (!_users.TryGetValue(userId, out var current))
            return null;

        var updated = current with { IsOnline = isOnline };
        _users[userId] = updated;
        return updated;
    }
}