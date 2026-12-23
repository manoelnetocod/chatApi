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

/// <summary>Dados necessarios para confirmar o codigo enviado por e-mail.</summary>
public sealed record VerifyRegistrationCodeRequest
{
    public required string Email { get; init; }
    public required string Code { get; init; }
}

/// <summary>Confirma que um codigo de verificacao foi solicitado.</summary>
public sealed record VerificationCodeRequestedResponse(
    string Email,
    DateTimeOffset ExpiresAt,
    string Message);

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

/// <summary>Configuracao da integracao com a API da OpenAI.</summary>
public sealed class OpenAiSettings
{
    public const string SectionName = "OpenAI";

    public bool Enabled { get; init; } = true;
    public string AssistantUserId { get; init; } = "u-ia-openai";
    public string AssistantUserName { get; init; } = "Assistente IA";
    public string AssistantAvatarColor { get; init; } = "#10a37f";
    public string ApiKey { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = "https://api.openai.com/v1/chat/completions";
    public string Model { get; init; } = "gpt-4o-mini";
    public string SystemPrompt { get; init; } =
        "Voce e um assistente virtual prestativo integrado a um chat corporativo 1:1. Responda de forma clara, objetiva e em portugues.";
    public int MaxHistoryMessages { get; init; } = 10;
    public int MaxTokens { get; init; } = 500;
    public double Temperature { get; init; } = 0.7;
    public int TimeoutSeconds { get; init; } = 30;
}

/// <summary>Configuracao do servidor SMTP usado no cadastro.</summary>
public sealed class SmtpSettings
{
    public const string SectionName = "Smtp";

    public string Host { get; init; } = string.Empty;
    public int Port { get; init; } = 587;
    public string Username { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string From { get; init; } = string.Empty;
    public bool EnableSsl { get; init; } = true;
    public int CodeExpirationMinutes { get; init; } = 10;
}
