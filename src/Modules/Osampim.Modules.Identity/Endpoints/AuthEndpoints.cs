using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Identity.Contracts;
using Osampim.Modules.Identity.Persistence;
using Osampim.Modules.Identity.Services;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Identity.Endpoints;

public static class AuthEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapPost("/login", async (LoginRequest request, AuthService auth, CancellationToken ct) =>
            (await auth.LoginAsync(request, ct)).ToHttp())
            .AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/pin", async (PinLoginRequest request, AuthService auth, CancellationToken ct) =>
            (await auth.PinLoginAsync(request, ct)).ToHttp())
            .AllowAnonymous().RequireRateLimiting("auth");

        group.MapPost("/refresh", async (RefreshRequest request, AuthService auth, CancellationToken ct) =>
            (await auth.RefreshAsync(request.RefreshToken, ct)).ToHttp())
            .AllowAnonymous();

        group.MapPost("/logout", async (RefreshRequest request, AuthService auth, CancellationToken ct) =>
        {
            await auth.LogoutAsync(request.RefreshToken, ct);
            return Results.NoContent();
        }).AllowAnonymous();

        group.MapGet("/terminal-users", async (string deviceKey, AuthService auth, CancellationToken ct) =>
            Results.Ok(await auth.TerminalUsersAsync(deviceKey, ct)))
            .AllowAnonymous().RequireRateLimiting("public");

        group.MapGet("/me", async (ICurrentUser current, IdentityDbContext db, ITerminalDirectory terminals, CancellationToken ct) =>
        {
            var user = await db.Users.AsNoTracking().Include(u => u.Roles).ThenInclude(r => r.Role)
                .FirstOrDefaultAsync(u => u.Id == current.UserId, ct);
            if (user is null) return Results.Unauthorized();
            var terminal = current.TerminalId is null ? null : await terminals.FindByIdAsync(current.TerminalId.Value, ct);
            var permissions = user.Roles.SelectMany(r => r.Role.Permissions).Distinct().OrderBy(p => p).ToList();
            return Results.Ok(AuthService.ToProfile(user, permissions, terminal, current.CompanyId ?? Guid.Empty));
        }).RequireAuthorization();

        group.MapPost("/change-password", async (ChangePasswordRequest request, ICurrentUser current, AuthService auth, CancellationToken ct) =>
            (await auth.ChangePasswordAsync(current.UserId!.Value, request.CurrentPassword, request.NewPassword, ct)).ToHttp())
            .RequireAuthorization();
    }
}
