namespace AngularChat.Api.Models;

public sealed record UserDto(
    string Id,
    string Name,
    string AvatarColor,
    bool IsOnline
);

public sealed record ChatMessageDto(
    string Id,
    string SenderId,
    string SenderName,
    string SenderColor,
    string Text,
    DateTimeOffset Timestamp
);

/// <summary>Dados necessarios para enviar uma mensagem.</summary>
public sealed record SendMessageRequest
{
    public string SenderId { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
}