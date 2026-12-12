using AngularChat.Api.Models;
using AngularChat.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<InMemoryChatStore>();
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

var chatGroup = app.MapGroup("/api/chat");

chatGroup.MapGet("/users", (InMemoryChatStore store) =>
    Results.Ok(store.GetUsers()));

chatGroup.MapGet("/messages", (InMemoryChatStore store) =>
    Results.Ok(store.GetMessages()));

chatGroup.MapPost("/messages", (SendMessageRequest request, InMemoryChatStore store) =>
{
    if (string.IsNullOrWhiteSpace(request.Text))
        return Results.BadRequest(new { error = "A mensagem não pode estar vazia." });

    var created = store.AddMessage(request);
    if (created is null)
        return Results.NotFound(new { error = "Usuário remetente não encontrado." });

    return Results.Created($"/api/chat/messages/{created.Id}", created);
});

chatGroup.MapPatch("/users/{id}/status", (string id, bool isOnline, InMemoryChatStore store) =>
{
    var updated = store.SetUserOnlineStatus(id, isOnline);
    return updated is null ? Results.NotFound() : Results.Ok(updated);
});

app.Run();