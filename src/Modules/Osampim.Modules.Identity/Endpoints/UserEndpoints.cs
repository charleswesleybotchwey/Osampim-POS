using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Identity.Contracts;
using Osampim.Modules.Identity.Domain;
using Osampim.Modules.Identity.Persistence;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Identity.Endpoints;

public static class UserEndpoints
{
    private static readonly PasswordHasher<User> Hasher = new();

    public static void Map(IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/users").WithTags("Users");

        users.MapGet("/", async (IdentityDbContext db, string? search, bool? includeInactive, int? page, int? pageSize, CancellationToken ct) =>
        {
            var pr = new PageRequest(page ?? 1, pageSize ?? 50);
            var q = db.Users.AsNoTracking().Include(u => u.Roles).ThenInclude(r => r.Role).AsQueryable();
            if (includeInactive != true) q = q.Where(u => u.IsActive);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = $"%{search.Trim()}%";
                q = q.Where(u => EF.Functions.ILike(u.Username, s) || EF.Functions.ILike(u.FullName, s));
            }
            var total = await q.LongCountAsync(ct);
            var items = await q.OrderBy(u => u.FullName).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
            return Results.Ok(new PagedResult<UserDto>(items.Select(ToDto).ToList(), pr.Page, pr.Take, total));
        }).RequireAuthorization(Permissions.UsersView);

        users.MapGet("/{id:guid}", async (Guid id, IdentityDbContext db, CancellationToken ct) =>
        {
            var u = await db.Users.AsNoTracking().Include(x => x.Roles).ThenInclude(r => r.Role).FirstOrDefaultAsync(x => x.Id == id, ct);
            return u is null ? Results.NotFound() : Results.Ok(ToDto(u));
        }).RequireAuthorization(Permissions.UsersView);

        users.MapPost("/", async (CreateUserRequest req, IdentityDbContext db, Osampim.Shared.Abstractions.ILicenceGuard licence, CancellationToken ct) =>
        {
            if (await licence.CanAddAsync("users", await db.Users.CountAsync(u => u.IsActive, ct), ct) is { } full) return Results.Problem(full, statusCode: 402, title: "Licence limit");
            var username = req.Username.Trim().ToLowerInvariant();
            if (username.Length < 3) return Results.Problem("Username must be at least 3 characters.", statusCode: 400);
            if (req.Password.Length < 8) return Results.Problem("Password must be at least 8 characters.", statusCode: 400);
            if (req.Pin is not null && !IsValidPin(req.Pin)) return Results.Problem("PIN must be 4 to 6 digits.", statusCode: 400);
            if (await db.Users.AnyAsync(u => u.Username == username, ct)) return Results.Problem("Username already exists.", statusCode: 409);

            var roles = await db.Roles.Where(r => req.Roles.Contains(r.Name)).ToListAsync(ct);
            var user = new User
            {
                Username = username, FullName = req.FullName.Trim(), Email = req.Email, Phone = req.Phone,
                BranchId = req.BranchId, AllowedOutletIds = req.AllowedOutletIds ?? new(), MustChangePassword = req.MustChangePassword
            };
            user.PasswordHash = Hasher.HashPassword(user, req.Password);
            if (req.Pin is not null) user.PinHash = Hasher.HashPassword(user, req.Pin);
            user.Roles = roles.Select(r => new UserRole { Role = r, User = user }).ToList();
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/users/{user.Id}", ToDto(user));
        }).RequireAuthorization(Permissions.UsersManage);

        users.MapPut("/{id:guid}", async (Guid id, UpdateUserRequest req, IdentityDbContext db, Osampim.Shared.Abstractions.ILicenceGuard licence, CancellationToken ct) =>
        {
            var user = await db.Users.Include(x => x.Roles).ThenInclude(r => r.Role).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (user is null) return Results.NotFound();
            user.FullName = req.FullName.Trim(); user.Email = req.Email; user.Phone = req.Phone;
            if (req.IsActive && !user.IsActive && await licence.CanAddAsync("users", await db.Users.CountAsync(u => u.IsActive, ct), ct) is { } full) return Results.Problem(full, statusCode: 402, title: "Licence limit");
            user.IsActive = req.IsActive; user.BranchId = req.BranchId; user.AllowedOutletIds = req.AllowedOutletIds ?? new();
            var roles = await db.Roles.Where(r => req.Roles.Contains(r.Name)).ToListAsync(ct);
            user.Roles.RemoveAll(ur => roles.All(r => r.Id != ur.RoleId));
            foreach (var r in roles.Where(r => user.Roles.All(ur => ur.RoleId != r.Id)))
                user.Roles.Add(new UserRole { Role = r, RoleId = r.Id, User = user, UserId = user.Id });
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(user));
        }).RequireAuthorization(Permissions.UsersManage);

        users.MapPost("/{id:guid}/password", async (Guid id, SetPasswordRequest req, IdentityDbContext db, CancellationToken ct) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (user is null) return Results.NotFound();
            if (req.NewPassword.Length < 8) return Results.Problem("Password must be at least 8 characters.", statusCode: 400);
            user.PasswordHash = Hasher.HashPassword(user, req.NewPassword);
            user.MustChangePassword = req.MustChangePassword;
            user.LockedUntil = null; user.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.UsersManage);

        users.MapPost("/{id:guid}/pin", async (Guid id, SetPinRequest req, IdentityDbContext db, CancellationToken ct) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (user is null) return Results.NotFound();
            if (req.Pin is not null && !IsValidPin(req.Pin)) return Results.Problem("PIN must be 4 to 6 digits.", statusCode: 400);
            user.PinHash = req.Pin is null ? null : Hasher.HashPassword(user, req.Pin);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.UsersManage);

        users.MapDelete("/{id:guid}", async (Guid id, IdentityDbContext db, CancellationToken ct) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (user is null) return Results.NotFound();
            user.IsActive = false;
            db.Users.Remove(user); // converted to soft delete by the interceptor
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.UsersManage);

        var roles = app.MapGroup("/api/roles").WithTags("Roles");

        roles.MapGet("/", async (IdentityDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Roles.AsNoTracking().OrderBy(r => r.Name)
                .Select(r => new RoleDto(r.Id, r.Name, r.Description, r.IsSystem, r.Permissions, r.Users.Count)).ToListAsync(ct)))
            .RequireAuthorization(Permissions.UsersView);

        roles.MapGet("/permissions", () => Results.Ok(Permissions.All)).RequireAuthorization(Permissions.UsersView);

        roles.MapPost("/", async (SaveRoleRequest req, IdentityDbContext db, CancellationToken ct) =>
        {
            if (await db.Roles.AnyAsync(r => r.Name == req.Name.Trim(), ct)) return Results.Problem("Role already exists.", statusCode: 409);
            var role = new Role { Name = req.Name.Trim(), Description = req.Description, Permissions = Clean(req.Permissions) };
            db.Roles.Add(role);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/roles/{role.Id}", new RoleDto(role.Id, role.Name, role.Description, role.IsSystem, role.Permissions, 0));
        }).RequireAuthorization(Permissions.RolesManage);

        roles.MapPut("/{id:guid}", async (Guid id, SaveRoleRequest req, IdentityDbContext db, CancellationToken ct) =>
        {
            var role = await db.Roles.Include(r => r.Users).FirstOrDefaultAsync(r => r.Id == id, ct);
            if (role is null) return Results.NotFound();
            if (!role.IsSystem) { role.Name = req.Name.Trim(); }
            role.Description = req.Description;
            role.Permissions = Clean(req.Permissions);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new RoleDto(role.Id, role.Name, role.Description, role.IsSystem, role.Permissions, role.Users.Count));
        }).RequireAuthorization(Permissions.RolesManage);

        roles.MapDelete("/{id:guid}", async (Guid id, IdentityDbContext db, CancellationToken ct) =>
        {
            var role = await db.Roles.Include(r => r.Users).FirstOrDefaultAsync(r => r.Id == id, ct);
            if (role is null) return Results.NotFound();
            if (role.IsSystem) return Results.Problem("Built-in roles cannot be deleted.", statusCode: 400);
            if (role.Users.Count > 0) return Results.Problem("Remove the role from all users first.", statusCode: 409);
            db.Roles.Remove(role);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.RolesManage);
    }

    private static bool IsValidPin(string pin) => pin.Length is >= 4 and <= 6 && pin.All(char.IsDigit);

    private static List<string> Clean(IEnumerable<string> permissions) =>
        permissions.Where(p => Permissions.All.Contains(p)).Distinct().OrderBy(p => p).ToList();

    internal static UserDto ToDto(User u) => new(u.Id, u.Username, u.FullName, u.Email, u.Phone, u.IsActive, u.PinHash != null,
        u.BranchId, u.AllowedOutletIds, u.Roles.Select(r => r.Role.Name).OrderBy(n => n).ToList(), u.LastLoginAt, u.CreatedAt);
}
