using AngularChat.Api.Models;
using AngularChat.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace AngularChat.Api.Controllers;

[ApiController]
[Route("api/chat")]
public sealed class ChatController(IChatStore store) : ControllerBase
{
    [HttpGet("users")]
    [ProducesResponseType<IReadOnlyList<UserDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetUsers(
        CancellationToken cancellationToken)
    {
        var users = await store.GetUsersAsync(cancellationToken);
        return Ok(users);
    }

    [HttpGet("messages")]
    [ProducesResponseType<IReadOnlyList<ChatMessageDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ChatErrorResponse>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetMessages(
        [FromQuery] string? senderId,
        [FromQuery] string? recipientId,
        CancellationToken cancellationToken)
    {
        var messages = await store.GetMessagesAsync(senderId, recipientId, cancellationToken);
        return Ok(messages);
    }

    [HttpPost("messages")]
    [ProducesResponseType<ChatMessageDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ChatErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ChatErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ChatErrorResponse>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ChatMessageDto>> SendMessage(
        [FromBody] SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        var created = await store.AddMessageAsync(request, cancellationToken);
        if (created is null)
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                new ChatErrorResponse("Could not send message", "INTERNAL_ERROR"));

        return Created($"/api/chat/messages/{created.Id}", created);
    }

    [HttpPatch("users/{id}/status")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> SetUserOnlineStatus(
        string id,
        [FromQuery] bool isOnline,
        CancellationToken cancellationToken)
    {
        var updated = await store.SetUserOnlineStatusAsync(id, isOnline, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }
}
