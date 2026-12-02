using PulseChat.Api.Auth;

namespace PulseChat.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/token", (TokenRequest request, TokenService tokenService) =>
        {
            var cleanName = request.UserName?.Trim();
            if (string.IsNullOrWhiteSpace(cleanName) || cleanName.Length > 32)
                return Results.BadRequest(new { error = "Укажите корректное имя пользователя (1-32 символа)." });

            var token = tokenService.CreateToken(cleanName);
            return Results.Ok(new TokenResponse(token, cleanName));
        });

        return app;
    }
}

public sealed record TokenRequest(string? UserName);
public sealed record TokenResponse(string Token, string UserName);