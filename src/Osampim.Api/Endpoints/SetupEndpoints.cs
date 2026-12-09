using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Onboarding;
using Osampim.Modules.Identity.Domain;
using Osampim.Modules.Identity.Persistence;
using Osampim.Modules.Organisation.Persistence;

namespace Osampim.Api.Endpoints;

/// <summary>
/// Sprint 5.4 — the first-run wizard. A new server has no accounts and no default password: the first person to open it (on the server
/// PC, or with the set-up code from elsewhere) names the business and makes the owner account. After that these endpoints do nothing.
/// </summary>
public static class SetupEndpoints
{
    private static readonly SemaphoreSlim Once = new(1, 1);

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/setup").WithTags("Setup").AllowAnonymous();

        g.MapGet("/", async (IdentityDbContext db, HttpContext http, SetupGate gate, CancellationToken ct) =>
        {
            var needed = !await db.Users.IgnoreQueryFilters().AnyAsync(ct);
            return Results.Ok(new { needed, local = needed && gate.Allows(TrustedRemote(http), null) });
        });

        g.MapPost("/", async (SetupRequest req, IdentityDbContext idb, OrganisationDbContext odb, HttpContext http, SetupGate gate, IHostEnvironment env, ILoggerFactory logs, CancellationToken ct) =>
        {
            // A web page open on the server PC could otherwise post here from the browser and claim the server.
            if (!SetupRules.SameSite(http.Request.Headers.Origin, http.Request.Headers["Sec-Fetch-Site"], http.Request.Host.Value))
                return Results.Problem("Finish set-up from the Osampim page itself.", statusCode: 403);
            if (!gate.Allows(TrustedRemote(http), req.SetupCode))
                return Results.Problem(string.IsNullOrWhiteSpace(req.SetupCode)
                    ? "Enter the set-up code. It is in the file setup-code.txt in the server's folder, and in the server log."
                    : "That set-up code is not right. Check setup-code.txt in the server's folder.", statusCode: 403);
            // A server that is already set up says so first, whatever was typed into the form.
            if (await idb.Users.IgnoreQueryFilters().AnyAsync(ct)) return Results.Problem("This server is already set up. Sign in instead.", statusCode: 409);
            if (SetupRules.Check(req) is { } problem) return Results.Problem(problem, statusCode: 400);

            await Once.WaitAsync(ct);
            try
            {
                if (await idb.Users.IgnoreQueryFilters().AnyAsync(ct)) return Results.Problem("This server is already set up. Sign in instead.", statusCode: 409);

                var company = await odb.Companies.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
                if (company is not null) company.Name = req.BusinessName.Trim();
                var branch = await odb.Branches.OrderByDescending(b => b.IsDefault).FirstOrDefaultAsync(ct);
                if (branch is not null && !string.IsNullOrWhiteSpace(req.PropertyName)) branch.Name = req.PropertyName.Trim();
                await odb.SaveChangesAsync(ct);

                var role = await idb.Roles.IgnoreQueryFilters().FirstAsync(r => r.Name == "Super Administrator", ct);
                var owner = new User { Username = req.Username.Trim().ToLowerInvariant(), FullName = req.FullName.Trim(), MustChangePassword = false };
                var hasher = new PasswordHasher<User>();
                owner.PasswordHash = hasher.HashPassword(owner, req.Password);
                if (!string.IsNullOrWhiteSpace(req.Pin)) owner.PinHash = hasher.HashPassword(owner, req.Pin.Trim());
                owner.Roles.Add(new UserRole { User = owner, Role = role });
                idb.Users.Add(owner);
                await idb.SaveChangesAsync(ct);

                try { File.Delete(CodeFile(env)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                logs.CreateLogger("Setup").LogInformation("Server set up for {Business}; owner account {User} created from {Address}.", req.BusinessName.Trim(), owner.Username, http.Connection.RemoteIpAddress);
                return Results.Created("/api/setup", new { username = owner.Username });
            }
            finally { Once.Release(); }
        }).RequireRateLimiting("auth");
    }

    /// <summary>The caller's address, or null when a proxy on this PC relayed it (the real caller may be anywhere).</summary>
    private static System.Net.IPAddress? TrustedRemote(HttpContext http) =>
        http.Request.Headers.ContainsKey("X-Forwarded-For") || http.Request.Headers.ContainsKey("Forwarded") || http.Request.Headers.ContainsKey("X-Original-For")
            ? null : http.Connection.RemoteIpAddress;

    public static string CodeFile(IHostEnvironment env) => Path.Combine(env.ContentRootPath, "setup-code.txt");

    /// <summary>On start-up with no accounts yet: says how to finish set-up and leaves the code where the person at the server can read it.</summary>
    public static async Task AnnounceAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        if (await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.IgnoreQueryFilters().AnyAsync()) return;
        var gate = app.Services.GetRequiredService<SetupGate>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Setup");
        try { await File.WriteAllTextAsync(CodeFile(app.Environment), $"Osampim set-up code: {gate.Code}\r\nOpen the server in a browser and enter this code to create the owner account. This file is removed when set-up is done.\r\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("Could not write {File}: {Error}", CodeFile(app.Environment), e.Message); }
        log.LogWarning("No accounts yet. Open this server in a browser to set it up. On the server PC no code is needed; from another device use set-up code {Code}.", gate.Code);
    }
}
