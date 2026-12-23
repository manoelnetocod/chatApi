using AngularChat.Api.Models;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Net.Mail;

namespace AngularChat.Api.Services;

public sealed class AuthService(
    IChatStore store,
    IEmailSender emailSender,
    IConfiguration configuration) : IAuthService
{
    private const int PasswordIterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public async Task<VerificationCodeRequestedResponse> RequestRegistrationCodeAsync(
        RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
            throw new ChatApiException(400, "Name is required", "NAME_REQUIRED");
        if (string.IsNullOrWhiteSpace(email))
            throw new ChatApiException(400, "Email is required", "EMAIL_REQUIRED");
        if (!email.Contains('@') || email.Length > 254)
            throw new ChatApiException(400, "Email is invalid", "EMAIL_INVALID");
        if (password.Length < 6)
            throw new ChatApiException(400, "Password must have at least 6 characters", "PASSWORD_INVALID");

        var existing = await store.FindByEmailAsync(email, cancellationToken);
        if (existing is not null)
            throw new ChatApiException(409, "Email is already registered", "EMAIL_CONFLICT");

        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
        var expirationMinutes = configuration.GetValue(
            "Smtp:CodeExpirationMinutes",
            10);
        if (expirationMinutes <= 0)
            throw new InvalidOperationException("Smtp:CodeExpirationMinutes must be greater than zero.");
        var expiresAt = await store.CreateRegistrationCodeAsync(
            email,
            name,
            HashPassword(password),
            code,
            DateTimeOffset.UtcNow.AddMinutes(expirationMinutes),
            cancellationToken);

        try
        {
            await emailSender.SendAsync(
                email,
                "Codigo de verificacao",
                $"Seu codigo de verificacao e {code}. Ele expira em {expirationMinutes} minutos.",
                cancellationToken);
        }
        catch (SmtpException)
        {
            await store.InvalidateRegistrationCodesAsync(email, cancellationToken);
            throw new ChatApiException(
                502,
                "Could not send verification email",
                "EMAIL_SEND_FAILED");
        }
        catch (FormatException)
        {
            await store.InvalidateRegistrationCodesAsync(email, cancellationToken);
            throw new ChatApiException(400, "Email is invalid", "EMAIL_INVALID");
        }
        catch (InvalidOperationException)
        {
            await store.InvalidateRegistrationCodesAsync(email, cancellationToken);
            throw new ChatApiException(
                502,
                "Could not send verification email",
                "EMAIL_SEND_FAILED");
        }

        return new VerificationCodeRequestedResponse(
            email,
            expiresAt,
            "Verification code sent");
    }

    public async Task<AuthResponse> VerifyRegistrationCodeAsync(
        VerifyRegistrationCodeRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var code = request.Code?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email))
            throw new ChatApiException(400, "Email is required", "EMAIL_REQUIRED");
        if (code.Length != 6 || !code.All(char.IsDigit))
            throw new ChatApiException(400, "Code is invalid", "CODE_INVALID");

        var user = await store.ConsumeRegistrationCodeAsync(email, code, cancellationToken);
        if (user is null)
            throw new ChatApiException(
                400,
                "Verification code is invalid, used or expired",
                "CODE_INVALID");
        await store.SetUserOnlineStatusAsync(user.Id, true, cancellationToken);
        user = user with { IsOnline = true };
        return CreateAuthResponse(user);
    }

    public async Task<AuthResponse> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var password = request.Password ?? string.Empty;
        var account = await store.FindByEmailAsync(email, cancellationToken);

        if (account is null || !VerifyPassword(password, account.Value.PasswordHash))
            throw new ChatApiException(
                401,
                "Email or password is invalid",
                "INVALID_CREDENTIALS");

        await store.SetUserOnlineStatusAsync(account.Value.User.Id, true, cancellationToken);
        var user = account.Value.User with { IsOnline = true };
        return CreateAuthResponse(user);
    }

    public async Task<AuthUserDto?> GetMeAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return string.IsNullOrWhiteSpace(userId)
            ? null
            : await store.FindByIdAsync(userId, cancellationToken);
    }

    public async Task LogoutAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
            await store.SetUserOnlineStatusAsync(userId, false, cancellationToken);
    }

    public async Task HeartbeatAsync(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
            await store.TouchUserAsync(userId, cancellationToken);
    }

    private AuthResponse CreateAuthResponse(AuthUserDto user)
    {
        var expiresAt = DateTimeOffset.UtcNow.AddHours(2);
        var issuer = configuration["Jwt:Issuer"] ?? "ChatApi";
        var audience = configuration["Jwt:Audience"] ?? "ChatApiClients";
        var key = configuration["Jwt:Key"]
            ?? throw new InvalidOperationException("The Jwt:Key configuration is not configured.");

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.Name),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Sub, user.Id),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return new AuthResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAt,
            user);
    }

    private static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            PasswordIterations,
            HashAlgorithmName.SHA256,
            HashSize);

        return $"PBKDF2-SHA256:{PasswordIterations}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    private static bool VerifyPassword(string password, string storedHash)
    {
        var parts = storedHash.Split(':', 4);
        if (parts.Length != 4
            || parts[0] != "PBKDF2-SHA256"
            || !int.TryParse(parts[1], out var iterations))
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expectedHash = Convert.FromBase64String(parts[3]);
            var actualHash = Rfc2898DeriveBytes.Pbkdf2(
                password,
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                expectedHash.Length);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
