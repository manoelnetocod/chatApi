using AngularChat.Api.Models;
using AngularChat.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace AngularChat.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/chat")]
public sealed class ChatController(
    IChatStore store,
    IOpenAiChatService openAiChatService,
    IOptions<OpenAiSettings> openAiSettings) : ControllerBase
{
    [HttpGet("users")]
    [ProducesResponseType<IReadOnlyList<UserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetUsers(
        CancellationToken cancellationToken)
    {
        var users = await store.GetUsersAsync(cancellationToken);
        return Ok(users);
    }

    [HttpGet("messages")]
    [ProducesResponseType<IReadOnlyList<ChatMessageDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetMessages(
        CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized();
        var messages = await store.GetMessagesForUserAsync(userId, cancellationToken);
        return Ok(messages);
    }

    [HttpGet("messages/{recipientId}")]
    [ProducesResponseType<IReadOnlyList<ChatMessageDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetConversation(
        string recipientId,
        CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized();
        var messages = await store.GetConversationAsync(userId, recipientId, cancellationToken);
        return Ok(messages);
    }

    [HttpPost("messages")]
    [ProducesResponseType<ChatMessageDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ChatMessageDto>> SendMessage(
        [FromBody] SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized();
        var created = await store.AddMessageAsync(userId, request, cancellationToken);
        if (created is null)
            throw new ChatApiException(500, "Could not send message", "INTERNAL_ERROR");
        if (openAiSettings.Value.Enabled
            && string.Equals(
                request.RecipientId,
                openAiSettings.Value.AssistantUserId,
                StringComparison.Ordinal))
        {
            await openAiChatService.RespondAsync(userId, cancellationToken);
        }
        return Created($"/api/chat/messages/{created.RecipientId}", created);
    }
}
