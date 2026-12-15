using System.Net.Http.Headers;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AngularChat.Api.Models;
using Microsoft.Extensions.Options;

namespace AngularChat.Api.Services;

public sealed class OpenAiChatService(
    IHttpClientFactory httpClientFactory,
    IChatStore chatStore,
    IOptions<OpenAiSettings> options,
    ILogger<OpenAiChatService> logger) : IOpenAiChatService
{
    private const string FallbackMessage =
        "O assistente esta temporariamente indisponivel. Tente novamente em alguns instantes.";

    private readonly OpenAiSettings _settings = options.Value;

    public async Task RespondAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        if (!_settings.Enabled)
            return;

        var history = await chatStore.GetRecentConversationAsync(
            userId,
            _settings.AssistantUserId,
            _settings.MaxHistoryMessages,
            cancellationToken);

        var messages = new List<OpenAiMessage>
        {
            new("system", _settings.SystemPrompt)
        };

        foreach (var message in history)
        {
            var role = string.Equals(
                message.SenderId,
                _settings.AssistantUserId,
                StringComparison.Ordinal)
                ? "assistant"
                : "user";
            messages.Add(new OpenAiMessage(role, message.Text));
        }

        if (string.IsNullOrWhiteSpace(_settings.ApiKey)
            || _settings.ApiKey.Contains("COLOQUE_SUA_CHAVE", StringComparison.OrdinalIgnoreCase))
        {
            await PersistFallbackAsync(userId, cancellationToken);
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.TimeoutSeconds)));

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                _settings.BaseUrl);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
            request.Content = new StringContent(
                JsonSerializer.Serialize(new OpenAiChatRequest(
                    _settings.Model,
                    messages,
                    _settings.MaxTokens,
                    _settings.Temperature)),
                Encoding.UTF8,
                "application/json");

            var client = httpClientFactory.CreateClient("OpenAI");
            using var response = await client.SendAsync(request, timeout.Token);
            var content = await response.Content.ReadAsStringAsync(timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                if (IsQuotaExceeded(content))
                {
                    logger.LogWarning(
                        "AI provider request was rejected because the account has no remaining quota");
                }
                else
                {
                    logger.LogWarning(
                        "OpenAI request failed with status code {StatusCode}",
                        (int)response.StatusCode);
                }

                await PersistFallbackAsync(userId, CancellationToken.None);
                return;
            }

            var result = JsonSerializer.Deserialize<OpenAiChatResponse>(content);
            var answer = result?.Choices.FirstOrDefault()?.Message?.Content?.Trim();
            if (string.IsNullOrWhiteSpace(answer))
            {
                logger.LogWarning("OpenAI returned an empty response");
                await PersistFallbackAsync(userId, CancellationToken.None);
                return;
            }

            await chatStore.AddMessageAsync(
                _settings.AssistantUserId,
                new SendMessageRequest
                {
                    RecipientId = userId,
                    Text = answer
                },
                CancellationToken.None);
        }
        catch (Exception exception) when (
            exception is HttpRequestException
            or TaskCanceledException
            or OperationCanceledException
            or JsonException)
        {
            logger.LogWarning(
                exception,
                "OpenAI request failed; persisting fallback response");
            await PersistFallbackAsync(userId, CancellationToken.None);
        }
    }

    private async Task PersistFallbackAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        await chatStore.AddMessageAsync(
            _settings.AssistantUserId,
            new SendMessageRequest
            {
                RecipientId = userId,
                Text = FallbackMessage
            },
            cancellationToken);
    }

    private static bool IsQuotaExceeded(string responseContent)
    {
        try
        {
            using var document = JsonDocument.Parse(responseContent);
            if (!document.RootElement.TryGetProperty("error", out var error))
                return false;

            return error.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                && string.Equals(
                    code.GetString(),
                    "credit_balance_exhausted",
                    StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed record OpenAiChatRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("messages")] IReadOnlyList<OpenAiMessage> Messages,
    [property: JsonPropertyName("max_tokens")] int MaxTokens,
    [property: JsonPropertyName("temperature")] double Temperature);

public sealed record OpenAiMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

public sealed class OpenAiChatResponse
{
    [JsonPropertyName("choices")]
    public List<OpenAiChoice> Choices { get; init; } = [];
}

public sealed class OpenAiChoice
{
    [JsonPropertyName("message")]
    public OpenAiMessage? Message { get; init; }
}
