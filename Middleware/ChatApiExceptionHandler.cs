using AngularChat.Api.Models;
using AngularChat.Api.Services;
using Microsoft.AspNetCore.Diagnostics;

namespace AngularChat.Api.Middleware;

public sealed class ChatApiExceptionHandler(
    ILogger<ChatApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is ChatApiException chatException)
        {
            httpContext.Response.StatusCode = chatException.StatusCode;
            await httpContext.Response.WriteAsJsonAsync(
                new ChatErrorResponse(chatException.Error, chatException.Code),
                cancellationToken);
            return true;
        }

        logger.LogError(exception, "Unhandled chat API exception");
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(
            new ChatErrorResponse("Could not send message", "INTERNAL_ERROR"),
            cancellationToken);
        return true;
    }
}
