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
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetMessages(
        CancellationToken cancellationToken)
    {
        var messages = await store.GetMessagesAsync(cancellationToken);
        return Ok(messages);
    }

    [HttpPost("messages")]
    [ProducesResponseType<ChatMessageDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChatMessageDto>> SendMessage(
        [FromBody] SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
            return BadRequest(new { error = "A mensagem nao pode estar vazia." });

        var created = await store.AddMessageAsync(request, cancellationToken);
        if (created is null)
            return NotFound(new { error = "Usuario remetente nao encontrado." });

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
