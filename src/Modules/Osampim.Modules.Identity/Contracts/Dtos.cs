namespace Osampim.Modules.Identity.Contracts;

public sealed record LoginRequest(string Username, string Password, string? DeviceKey, string? DeviceInfo);
public sealed record PinLoginRequest(string Username, string Pin, string DeviceKey, string? DeviceInfo);
public sealed record RefreshRequest(string RefreshToken);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record UserProfile(
    Guid Id, string Username, string FullName, string? Email, string? Phone, bool MustChangePassword, string Language,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions, Guid CompanyId,
    Guid? BranchId, string? BranchName, Guid? OutletId, string? OutletName, Guid? TerminalId, string? TerminalCode);

public sealed record AuthResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, UserProfile User);

public sealed record TerminalUserDto(Guid Id, string Username, string FullName);

public sealed record UserDto(Guid Id, string Username, string FullName, string? Email, string? Phone, bool IsActive, bool HasPin,
    Guid? BranchId, IReadOnlyList<Guid> AllowedOutletIds, IReadOnlyList<string> Roles, DateTimeOffset? LastLoginAt, DateTimeOffset CreatedAt);

public sealed record CreateUserRequest(string Username, string FullName, string Password, string? Pin, string? Email, string? Phone,
    Guid? BranchId, List<Guid>? AllowedOutletIds, List<string> Roles, bool MustChangePassword = true);

public sealed record UpdateUserRequest(string FullName, string? Email, string? Phone, bool IsActive, Guid? BranchId,
    List<Guid>? AllowedOutletIds, List<string> Roles);

public sealed record SetPasswordRequest(string NewPassword, bool MustChangePassword = true);
public sealed record SetPinRequest(string? Pin);

public sealed record RoleDto(Guid Id, string Name, string? Description, bool IsSystem, IReadOnlyList<string> Permissions, int UserCount);
public sealed record SaveRoleRequest(string Name, string? Description, List<string> Permissions);
