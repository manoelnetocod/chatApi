namespace AngularChat.Api.Services;

public sealed class ChatApiException(
    int statusCode,
    string error,
    string code) : Exception(error)
{
    public int StatusCode { get; } = statusCode;
    public string Error { get; } = error;
    public string Code { get; } = code;
}
