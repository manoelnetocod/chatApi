using AngularChat.Api.Models;
using AngularChat.Api.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

const string productionConnectionString =
    "Host=db87500.public.databaseasp.net;Port=5432;Database=db87500;Username=db87500;Password=Zx9#=8AhdX!3;Ssl Mode=Prefer";

builder.Services.AddSingleton<IChatStore>(
    new PostgreSqlChatStore(productionConnectionString));
builder.Services.AddOpenApi();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularDevPolicy", policy =>
    {
        policy
            .WithOrigins("http://homechatapp.runasp.net")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("AngularDevPolicy");

var chatStore = app.Services.GetRequiredService<IChatStore>();
await chatStore.InitializeAsync(app.Lifetime.ApplicationStopping);

var chatGroup = app.MapGroup("/api/chat");

chatGroup.MapGet("/users", async (IChatStore store, CancellationToken cancellationToken) =>
    TypedResults.Ok(await store.GetUsersAsync(cancellationToken)));

chatGroup.MapGet("/messages", async (IChatStore store, CancellationToken cancellationToken) =>
    TypedResults.Ok(await store.GetMessagesAsync(cancellationToken)));

chatGroup.MapPost("/messages", async Task<Results<Created<ChatMessageDto>, BadRequest<string>, NotFound>> (
    HttpRequest httpRequest,
    IChatStore store,
    CancellationToken cancellationToken) =>
{
    using var reader = new StreamReader(httpRequest.Body);
    var body = await reader.ReadToEndAsync(cancellationToken);
    SendMessageRequest? request;
    try
    {
        request = JsonSerializer.Deserialize<SendMessageRequest>(body, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }
    catch (JsonException)
    {
        return TypedResults.BadRequest($"Corpo JSON invalido: {body}");
    }

    if (request is null)
        return TypedResults.BadRequest("Corpo JSON invalido.");

    if (string.IsNullOrWhiteSpace(request.Text))
        return TypedResults.BadRequest("A mensagem nao pode estar vazia.");

    var created = await store.AddMessageAsync(request, cancellationToken);
    if (created is null)
        return TypedResults.NotFound();

    return TypedResults.Created($"/api/chat/messages/{created.Id}", created);
});

chatGroup.MapPatch("/users/{id}/status", async Task<Results<Ok<UserDto>, NotFound>> (
    string id,
    bool isOnline,
    IChatStore store,
    CancellationToken cancellationToken) =>
{
    var updated = await store.SetUserOnlineStatusAsync(id, isOnline, cancellationToken);
    return updated is null
        ? TypedResults.NotFound()
        : TypedResults.Ok(updated);
});

app.Run();