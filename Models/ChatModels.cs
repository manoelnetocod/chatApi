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

public sealed record SendMessageRequest(
    string SenderId,
    string Text
);