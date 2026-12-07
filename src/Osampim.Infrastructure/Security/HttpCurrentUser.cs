using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Security;

namespace Osampim.Infrastructure.Security;

public sealed class HttpCurrentUser : ICurrentUser
{
    private readonly ClaimsPrincipal? _principal;
    private readonly HashSet<string> _permissions;

    public HttpCurrentUser(IHttpContextAccessor accessor)
    {
        _principal = accessor.HttpContext?.User;
        _permissions = _principal?.FindAll(Osampim.Shared.Security.Permissions.ClaimType).Select(c => c.Value).ToHashSet(StringComparer.Ordinal)
                       ?? new HashSet<string>();
    }

    public bool IsAuthenticated => _principal?.Identity?.IsAuthenticated == true;
    public Guid? UserId => Parse(_principal?.FindFirstValue(ClaimTypes.NameIdentifier));
    public string? Username => _principal?.FindFirstValue(ClaimTypes.Name);
    public Guid? CompanyId => Parse(_principal?.FindFirstValue("tenant"));
    public Guid? BranchId => Parse(_principal?.FindFirstValue("branch"));
    public Guid? OutletId => Parse(_principal?.FindFirstValue("outlet"));
    public Guid? TerminalId => Parse(_principal?.FindFirstValue("terminal"));
    public IReadOnlySet<string> Permissions => _permissions;
    public bool Has(string permission) => _permissions.Contains("*") || _permissions.Contains(permission);

    private static Guid? Parse(string? s) => Guid.TryParse(s, out var g) ? g : null;
}
