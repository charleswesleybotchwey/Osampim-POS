using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Osampim.Modules.Identity.Contracts;
using Osampim.Modules.Identity.Domain;
using Osampim.Modules.Identity.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Identity.Services;

public sealed class AuthService
{
    private readonly IdentityDbContext _db;
    private readonly TokenService _tokens;
    private readonly ITerminalDirectory _terminals;
    private readonly IBranchDirectory _branches;
    private readonly IClock _clock;
    private readonly JwtOptions _options;
    private readonly IHttpContextAccessor _http;
    private readonly PasswordHasher<User> _hasher = new();

    public AuthService(IdentityDbContext db, TokenService tokens, ITerminalDirectory terminals, IBranchDirectory branches, IClock clock,
        IOptions<JwtOptions> options, IHttpContextAccessor http)
    {
        _db = db; _tokens = tokens; _terminals = terminals; _branches = branches; _clock = clock; _options = options.Value; _http = http;
    }

    /// <summary>Tenant for the session: the terminal's company, else the user's home branch's company, else the default branch's company.</summary>
    private async Task<Guid> ResolveCompanyAsync(User user, TerminalInfo? terminal, CancellationToken ct)
    {
        if (terminal is not null) return terminal.CompanyId;
        var branch = user.BranchId is null ? await _branches.GetDefaultAsync(ct) : await _branches.FindAsync(user.BranchId.Value, ct);
        return branch?.CompanyId ?? throw new InvalidOperationException("No company/branch is configured.");
    }

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var user = await LoadUserAsync(request.Username, ct);
        if (user is null)
        {
            _hasher.VerifyHashedPassword(Dummy, DummyHash, request.Password ?? ""); // same time taken whether or not the name exists
            return await FailAsync(request.Username, null, "password", "Invalid username or password.", null, ct);
        }
        // A locked account is not tried at all (that is the point of the lock); the wording does not say whether the name exists.
        if (user.IsLocked(_clock.UtcNow)) return await FailAsync(request.Username, user.Id, "password", TooManyTries, null, ct);

        var verify = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password ?? "");
        if (verify == PasswordVerificationResult.Failed)
        {
            await RegisterFailureAsync(user, ct);
            return await FailAsync(request.Username, user.Id, "password", "Invalid username or password.", null, ct);
        }
        // Only someone who knows the password learns that the account is switched off.
        if (!user.IsActive) return await FailAsync(request.Username, user.Id, "password", "Account is disabled.", null, ct);
        if (verify == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = _hasher.HashPassword(user, request.Password!);

        var terminal = await ResolveTerminalAsync(request.DeviceKey, ct);
        if (request.DeviceKey is not null && terminal is null) return Error.Validation("This device is not registered. Ask a manager to register the terminal.");
        if (terminal is not null && !UserMayUseOutlet(user, terminal)) return Error.Forbidden("You are not allowed to work in this outlet.");

        return await IssueAsync(user, terminal, "password", request.DeviceInfo, ct);
    }

    public async Task<Result<AuthResponse>> PinLoginAsync(PinLoginRequest request, CancellationToken ct)
    {
        var terminal = await ResolveTerminalAsync(request.DeviceKey, ct);
        if (terminal is null) return Error.Validation("PIN login requires a registered terminal.");

        var user = await LoadUserAsync(request.Username, ct);
        if (user is null || user.PinHash is null)
        {
            _hasher.VerifyHashedPassword(Dummy, DummyHash, request.Pin ?? "");
            return await FailAsync(request.Username, user?.Id, "pin", "Invalid PIN.", terminal.TerminalId, ct);
        }
        if (user.IsLocked(_clock.UtcNow)) return await FailAsync(request.Username, user.Id, "pin", TooManyTries, terminal.TerminalId, ct);

        if (_hasher.VerifyHashedPassword(user, user.PinHash, request.Pin ?? "") == PasswordVerificationResult.Failed)
        {
            await RegisterFailureAsync(user, ct);
            return await FailAsync(request.Username, user.Id, "pin", "Invalid PIN.", terminal.TerminalId, ct);
        }
        if (!user.IsActive) return await FailAsync(request.Username, user.Id, "pin", "Account is disabled.", terminal.TerminalId, ct);
        if (!UserMayUseOutlet(user, terminal)) return Error.Forbidden("You are not allowed to work in this outlet.");
        return await IssueAsync(user, terminal, "pin", request.DeviceInfo, ct);
    }

    private const string TooManyTries = "Too many wrong tries. Wait a few minutes and try again.";
    private static readonly User Dummy = new() { Username = "-" };
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(Dummy, Guid.NewGuid().ToString());

    /// <summary>How long after a refresh the old token may still turn up (another tab, a retried request) without being treated as stolen.</summary>
    public static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(60);

    public async Task<Result<AuthResponse>> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var hash = TokenService.Hash(refreshToken);
        var token = await _db.RefreshTokens.Include(t => t.User).ThenInclude(u => u.Roles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        var now = _clock.UtcNow;
        if (token is null) return Error.Unauthorized("Session expired. Please sign in again.");

        // A token that was already swapped for a new one is being used again: someone kept a copy. End every session of that account.
        if (Osampim.Shared.Security.AuthRules.IsReplay(token.RevokedAt, token.ReplacedByTokenHash, now, ReuseGrace))
        {
            var live = await _db.RefreshTokens.Where(t => t.UserId == token.UserId && t.RevokedAt == null).ToListAsync(ct);
            foreach (var t in live) t.RevokedAt = now;
            _db.LoginAudits.Add(new LoginAudit
            {
                At = now, Username = token.User.Username, UserId = token.UserId, Success = false, Method = "refresh",
                Reason = "An old sign-in token was used again; all sessions were ended.", IpAddress = _http.HttpContext?.Connection.RemoteIpAddress?.ToString(), TerminalId = token.TerminalId
            });
            await _db.SaveChangesAsync(ct);
            return Error.Unauthorized("Session expired. Please sign in again.");
        }
        if (!token.IsActive(now) || !token.User.IsActive || token.User.IsLocked(now))
            return Error.Unauthorized("Session expired. Please sign in again.");

        TerminalInfo? terminal = null;
        if (token.TerminalId is { } tid)
        {
            // A till that was switched off or removed cannot keep its sessions alive.
            terminal = await _terminals.FindByIdAsync(tid, ct);
            if (terminal is not { IsActive: true } || !UserMayUseOutlet(token.User, terminal))
            {
                token.RevokedAt = now;
                await _db.SaveChangesAsync(ct);
                return Error.Unauthorized("This device is no longer registered. Please sign in again.");
            }
        }

        // rotate
        token.RevokedAt = now;
        var response = await IssueAsync(token.User, terminal, "refresh", token.DeviceInfo, ct, replacing: token);
        return response;
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        var hash = TokenService.Hash(refreshToken);
        var token = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is not null && token.RevokedAt is null)
        {
            token.RevokedAt = _clock.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<Result> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken ct)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return Result.Failure(Error.NotFound("User"));
        if (_hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
            return Result.Failure(Error.Validation("Current password is incorrect."));
        if (newPassword.Length < 8) return Result.Failure(Error.Validation("Password must be at least 8 characters."));
        user.PasswordHash = _hasher.HashPassword(user, newPassword);
        user.MustChangePassword = false;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<TerminalUserDto>> TerminalUsersAsync(string deviceKey, CancellationToken ct)
    {
        var terminal = await _terminals.FindByDeviceKeyAsync(deviceKey, ct);
        if (terminal is null || !terminal.IsActive) return Array.Empty<TerminalUserDto>();
        var users = await _db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.PinHash != null && (u.BranchId == null || u.BranchId == terminal.BranchId))
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.Username, u.FullName, u.AllowedOutletIds })
            .ToListAsync(ct);
        return users.Where(u => u.AllowedOutletIds.Count == 0 || u.AllowedOutletIds.Contains(terminal.OutletId))
            .Select(u => new TerminalUserDto(u.Id, u.Username, u.FullName)).ToList();
    }

    // ---- helpers ----

    private Task<User?> LoadUserAsync(string username, CancellationToken ct) =>
        _db.Users.Include(u => u.Roles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(u => u.Username == username.Trim().ToLowerInvariant(), ct);

    private async Task<TerminalInfo?> ResolveTerminalAsync(string? deviceKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deviceKey)) return null;
        var t = await _terminals.FindByDeviceKeyAsync(deviceKey, ct);
        return t is { IsActive: true } ? t : null;
    }

    private static bool UserMayUseOutlet(User user, TerminalInfo terminal)
    {
        if (user.BranchId is not null && user.BranchId != terminal.BranchId) return false;
        return user.AllowedOutletIds.Count == 0 || user.AllowedOutletIds.Contains(terminal.OutletId);
    }

    private async Task RegisterFailureAsync(User user, CancellationToken ct)
    {
        user.FailedLoginCount++;
        if (user.FailedLoginCount >= _options.MaxFailedLogins)
        {
            user.LockedUntil = _clock.UtcNow.AddMinutes(_options.LockoutMinutes);
            user.FailedLoginCount = 0;
        }
        await _db.SaveChangesAsync(ct);
    }

    private async Task<Result<AuthResponse>> FailAsync(string username, Guid? userId, string method, string reason, Guid? terminalId, CancellationToken ct)
    {
        _db.LoginAudits.Add(new LoginAudit
        {
            At = _clock.UtcNow, Username = username.Length > 64 ? username[..64] : username, UserId = userId, Success = false, Method = method, Reason = reason,
            IpAddress = _http.HttpContext?.Connection.RemoteIpAddress?.ToString(), TerminalId = terminalId
        });
        await _db.SaveChangesAsync(ct);
        return Error.Unauthorized(reason);
    }

    private async Task<Result<AuthResponse>> IssueAsync(User user, TerminalInfo? terminal, string method, string? deviceInfo, CancellationToken ct, RefreshToken? replacing = null)
    {
        var permissions = user.Roles.SelectMany(r => r.Role.Permissions).Distinct().OrderBy(p => p).ToList();
        var companyId = await ResolveCompanyAsync(user, terminal, ct);
        var (access, expires) = _tokens.CreateAccessToken(user, permissions, terminal, companyId);

        var refresh = TokenService.NewRefreshToken();
        var rt = new RefreshToken
        {
            UserId = user.Id, TokenHash = TokenService.Hash(refresh), ExpiresAt = _tokens.RefreshExpiry(),
            CreatedAt = _clock.UtcNow, TerminalId = terminal?.TerminalId, DeviceInfo = deviceInfo
        };
        if (replacing is not null) replacing.ReplacedByTokenHash = rt.TokenHash;
        _db.RefreshTokens.Add(rt);

        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        user.LastLoginAt = _clock.UtcNow;
        _db.LoginAudits.Add(new LoginAudit
        {
            At = _clock.UtcNow, Username = user.Username, UserId = user.Id, Success = true, Method = method,
            IpAddress = _http.HttpContext?.Connection.RemoteIpAddress?.ToString(), TerminalId = terminal?.TerminalId
        });
        await _db.SaveChangesAsync(ct);
        if (terminal is not null) await _terminals.TouchAsync(terminal.TerminalId, deviceInfo, ct);

        return new AuthResponse(access, expires, refresh, ToProfile(user, permissions, terminal, companyId));
    }

    public static UserProfile ToProfile(User user, IReadOnlyList<string> permissions, TerminalInfo? terminal, Guid companyId) => new(
        user.Id, user.Username, user.FullName, user.Email, user.Phone, user.MustChangePassword, user.PreferredLanguage ?? "en",
        user.Roles.Select(r => r.Role.Name).ToList(), permissions, companyId,
        terminal?.BranchId ?? user.BranchId, terminal?.BranchName, terminal?.OutletId, terminal?.OutletName, terminal?.TerminalId, terminal?.Code);
}
