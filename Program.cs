using AngularChat.Api.Services;

var builder = WebApplication.CreateBuilder(args);

const string productionConnectionString =
    "Host=db87500.public.databaseasp.net;Port=5432;Database=db87500;Username=db87500;Password=Zx9#=8AhdX!3;Ssl Mode=Prefer";

builder.Services.AddSingleton<IChatStore>(
    new PostgreSqlChatStore(productionConnectionString));
builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularDevPolicy", policy =>
    {
        policy
            .WithOrigins("http://homechatapp.runasp.net","http://localhost:4200")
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

app.MapControllers();

app.Run();