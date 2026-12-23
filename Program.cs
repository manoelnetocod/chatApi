using AngularChat.Api.Middleware;
using AngularChat.Api.Services;
using AngularChat.Api.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ChatDatabase")
    ?? throw new InvalidOperationException(
        "The ChatDatabase connection string is not configured.");

var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("The Jwt:Key configuration is not configured.");
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "ChatApi";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "ChatApiClients";

var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>()
    ?? [];

if (allowedOrigins.Length == 0)
{
    allowedOrigins =
    [
        "http://localhost:4200",
        "http://homechatapp.runasp.net",
        "https://homechatapp.runasp.net"
    ];
}

builder.Services.Configure<OpenAiSettings>(
    builder.Configuration.GetSection(OpenAiSettings.SectionName));
var openAiSettings = builder.Configuration
    .GetSection(OpenAiSettings.SectionName)
    .Get<OpenAiSettings>() ?? new OpenAiSettings();
builder.Services.Configure<SmtpSettings>(
    builder.Configuration.GetSection(SmtpSettings.SectionName));

builder.Services.AddSingleton<IChatStore>(
    new PostgreSqlChatStore(connectionString, openAiSettings));
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<IAuthService, AuthService>();
builder.Services.AddHttpClient("OpenAI");
builder.Services.AddSingleton<IOpenAiChatService, OpenAiChatService>();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ChatApiExceptionHandler>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.Zero
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularPolicy", policy =>
    {
        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("AngularPolicy");
app.UseAuthentication();
app.UseAuthorization();

var chatStore = app.Services.GetRequiredService<IChatStore>();
await chatStore.InitializeAsync(app.Lifetime.ApplicationStopping);

app.MapControllers();

app.Run();