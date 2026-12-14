namespace AngularChat.Api.Models;

/// <summary>Representa um usuario disponivel para conversas diretas.</summary>
public sealed record UserDto(string Id, string Name, string AvatarColor, bool IsOnline);

/// <summary>Representa uma mensagem persistida em uma conversa direta.</summary>
public sealed record ChatMessageDto(
    string Id,
    string SenderId,
    string RecipientId,
    string SenderName,
    string SenderColor,
    string Text,
    DateTimeOffset Timestamp);

/// <summary>Dados necessarios para enviar uma mensagem autenticada.</summary>
public sealed record SendMessageRequest
{
    public string? SenderId { get; init; }
    public required string RecipientId { get; init; }
    public required string Text { get; init; }
}

/// <summary>Representa um erro informado pela API de chat.</summary>
public sealed record ChatErrorResponse(string Error, string Code);

/// <summary>Dados necessarios para registrar um usuario.</summary>
public sealed record RegisterRequest
{
    public required string Name { get; init; }
    public required string Email { get; init; }
    public required string Password { get; init; }
}

/// <summary>Dados necessarios para autenticar um usuario.</summary>
public sealed record LoginRequest
{
    public required string Email { get; init; }
    public required string Password { get; init; }
}

/// <summary>Representa o usuario autenticado retornado pela API.</summary>
public sealed record AuthUserDto(
    string Id,
    string Name,
    string Email,
    string AvatarColor,
    bool IsOnline);

/// <summary>Representa o resultado de cadastro ou login.</summary>
public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    AuthUserDto User);
