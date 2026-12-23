using AngularChat.Api.Models;
using System.Security.Claims;

namespace AngularChat.Api.Services;

public interface IAuthService
{
    Task<VerificationCodeRequestedResponse> RequestRegistrationCodeAsync(
        RegisterRequest request,
        CancellationToken cancellationToken);
    Task<AuthResponse> VerifyRegistrationCodeAsync(
        VerifyRegistrationCodeRequest request,
        CancellationToken cancellationToken);
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<AuthUserDto?> GetMeAsync(ClaimsPrincipal principal, CancellationToken cancellationToken);
    Task LogoutAsync(ClaimsPrincipal principal, CancellationToken cancellationToken);
    Task HeartbeatAsync(ClaimsPrincipal principal, CancellationToken cancellationToken);
}
