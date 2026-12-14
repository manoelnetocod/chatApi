namespace AngularChat.Api.Models;

/// <summary>Represents a user available for direct conversations.</summary>
public sealed record UserDto(
    string Id,
    string Name,
    string AvatarColor,
    bool IsOnline
);

/// <summary>Represents a persisted direct message between two users.</summary>
public sealed record ChatMessageDto(
    string Id,
    string SenderId,
    string RecipientId,
    string SenderName,
    string SenderColor,
    string Text,
    DateTimeOffset Timestamp
);

/// <summary>Dados necessarios para enviar uma mensagem.</summary>
public sealed record SendMessageRequest
{
    public string SenderId { get; init; } = string.Empty;
    public string RecipientId { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
}

/// <summary>Representa um erro informado pela API de chat.</summary>
public sealed record ChatErrorResponse(
    string Error,
    string Code
);