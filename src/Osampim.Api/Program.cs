using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Osampim.Api.Endpoints;
using Osampim.Api.Hubs;
using Osampim.Infrastructure;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Accounting;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.Procurement;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Modules.Hr;
using Osampim.Modules.Hr.Persistence;
using Osampim.Modules.Vendors;
using Osampim.Modules.Vendors.Persistence;
using Osampim.Modules.Automation;
using Osampim.Modules.Automation.Persistence;
using Osampim.Modules.Devices;
using Osampim.Modules.Devices.Persistence;
using Osampim.Modules.Intelligence;
using Osampim.Modules.Intelligence.Persistence;
using Osampim.Modules.Memberships;
using Osampim.Modules.Memberships.Persistence;
using Osampim.Modules.Platform;
using Osampim.Modules.Platform.Persistence;
using Osampim.Modules.Cloud;
using Osampim.Modules.Cloud.Persistence;
using Osampim.Modules.Payments;
using Osampim.Modules.Payments.Persistence;
using Osampim.Modules.Portal;
using Osampim.Modules.Portal.Persistence;
using Osampim.Modules.Crm;
using Osampim.Modules.Crm.Persistence;
using Osampim.Modules.Events;
using Osampim.Modules.Events.Persistence;
using Osampim.Modules.Maintenance;
using Osampim.Modules.Maintenance.Persistence;
using Osampim.Modules.Catalogue;
using Osampim.Modules.Catalogue.Persistence;
using Osampim.Modules.Identity;
using Osampim.Modules.Inventory;
using Osampim.Modules.FrontDesk;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Modules.Identity.Persistence;
using Osampim.Modules.Organisation;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Modules.Sales;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Modules;
using Serilog;

// Sprint 4.5: "decrypt-backup <in.osenc> <out.dump>" turns an off-site backup back into a pg_restore file, without starting the server.
if (args.Length >= 1 && args[0] == "decrypt-backup")
{
    if (args.Length < 3) { Console.Error.WriteLine("usage: decrypt-backup <backup.dump.osenc> <output.dump>"); return 2; }
    var passphrase = Environment.GetEnvironmentVariable("Backups__EncryptionPassphrase");
    if (string.IsNullOrEmpty(passphrase)) { Console.Write("Backup passphrase: "); passphrase = Console.ReadLine() ?? ""; }
    return await Osampim.Infrastructure.Backups.BackupCrypto.DecryptFileAsync(args[1], args[2], passphrase);
}

// Sprint 5.1: "issue-licence <vendor-private.pem> <licence.json> [out.txt]" signs a licence for a customer (vendor only; the private key never ships).
if (args.Length >= 1 && args[0] == "issue-licence")
{
    if (args.Length < 3) { Console.Error.WriteLine("usage: issue-licence <vendor-private.pem> <licence.json> [licence.txt]"); return 2; }
    var lic = System.Text.Json.JsonSerializer.Deserialize<Osampim.Modules.Platform.Services.Licence>(await File.ReadAllTextAsync(args[2]), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
    if (lic is null) { Console.Error.WriteLine("The licence file is empty."); return 2; }
    var text = Osampim.Modules.Platform.Services.LicenceMath.Sign(lic, await File.ReadAllTextAsync(args[1]));
    var check = Osampim.Modules.Platform.Services.LicenceMath.Parse(text);
    if (check.Error is not null) { Console.Error.WriteLine("The key does not match the vendor key built into this version: " + check.Error); return 1; }
    if (args.Length >= 4) await File.WriteAllTextAsync(args[3], text); else Console.WriteLine(text);
    return 0;
}

// A Windows service starts in C:\Windows\System32: work from the program's folder so logs\ and other relative paths land beside it.
if (Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService()) Directory.SetCurrentDirectory(AppContext.BaseDirectory);

var builder = WebApplication.CreateBuilder(args);

// ---- Host: runs as a console app, a Windows Service, or in Docker ----
builder.Host.UseWindowsService(o => o.ServiceName = "Osampim POS Server");
builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration).Enrich.FromLogContext());

// ---- Modules (order matters only for seeding, handled by IModuleSeeder.Order) ----
var modules = new IModule[] { new IdentityModule(), new OrganisationModule(), new CatalogueModule(), new SalesModule(), new InventoryModule(), new FrontDeskModule(), new AccountingModule(), new ProcurementModule(), new HrModule(), new VendorsModule(), new MaintenanceModule(), new EventsModule(), new CrmModule(), new PortalModule(), new PaymentsModule(), new CloudModule(), new PlatformModule(), new MembershipsModule(), new IntelligenceModule(), new DevicesModule(), new AutomationModule() };

builder.Services.AddOsampimInfrastructure(builder.Configuration);
foreach (var module in modules) module.ConfigureServices(builder.Services, builder.Configuration);

// ---- Auth ----
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
    throw new InvalidOperationException("Jwt:Key must be set to at least 32 characters (appsettings.Local.json, user-secrets or environment variable Jwt__Key).");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "osampim",
        ValidateAudience = true, ValidAudience = builder.Configuration["Jwt:Audience"] ?? "osampim",
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
    };
    // SignalR sends the token as a query string on the WebSocket handshake.
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var token = ctx.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs")) ctx.Token = token;
            return Task.CompletedTask;
        }
    };
});

// ---- Web plumbing ----
// Behind a reverse proxy (Caddy on the cloud server) the client's real address and https come in X-Forwarded-* headers.
// Without this, rate limits would treat every user as the proxy and lock them all out together.
if (builder.Configuration.GetValue("Proxy:Enabled", false))
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
        o.KnownNetworks.Clear(); o.KnownProxies.Clear(); // the API port is reachable only from the proxy's private network
    });
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
    if (origins.Length == 0) p.SetIsOriginAllowed(_ => true); // LAN deployments: devices come from many addresses
    else p.WithOrigins(origins);
    p.AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:Auth", 20), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Sprint 4.2: the booking site and QR menus are open to the internet; limits are per address.
    o.AddPolicy("public", ctx => RateLimitPartition.GetFixedWindowLimiter("p:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:Public", 120), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("public-write", ctx => RateLimitPartition.GetFixedWindowLimiter("w:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:PublicWrite", 15), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("public-assets", ctx => RateLimitPartition.GetFixedWindowLimiter("a:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:PublicAssets", 600), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("api", ctx => RateLimitPartition.GetFixedWindowLimiter("api:" + (ctx.Request.Headers.Authorization.ToString() is { Length: > 20 } auth ? auth[^36..] : ctx.Request.Headers["X-Api-Key"].ToString() is { Length: > 0 } k ? k : ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:Api", 300), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("cloud", ctx => RateLimitPartition.GetFixedWindowLimiter("k:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:Cloud", 120), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Sprint 5.3: biometric time clocks on the LAN call every few seconds.
    o.AddPolicy("clocks", ctx => RateLimitPartition.GetFixedWindowLimiter("t:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:Clocks", 240), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Sprint 5.4: devices asking to join (anyone on the network may ask; a manager approves).
    o.AddPolicy("join", ctx => RateLimitPartition.GetFixedWindowLimiter("j:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:Join", 10), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("channel", ctx => RateLimitPartition.GetFixedWindowLimiter("c:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "anon"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimits:Channel", 300), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.Services.AddSignalR();
// Sprint 5.4: devices find the server on the network; the server checks for and installs updates.
builder.Services.AddHttpClient("updates", c => { c.Timeout = TimeSpan.FromMinutes(30); c.DefaultRequestHeaders.UserAgent.ParseAdd("Osampim-Server"); });
builder.Services.AddSingleton<Osampim.Api.Onboarding.TailscaleProbe>();
builder.Services.AddSingleton<Osampim.Api.Onboarding.UpdateService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Osampim.Api.Onboarding.UpdateService>());
builder.Services.AddHostedService<Osampim.Api.Onboarding.DiscoveryResponder>();
builder.Services.AddSingleton<Osampim.Shared.Abstractions.INotifier, SignalRNotifier>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<InfrastructureDbContext>("database");
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "Osampim POS API", Version = "v1" });
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
    o.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = Array.Empty<string>()
    });
});
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
});

var app = builder.Build();

// ---- Database: migrate + seed on start-up (branch servers have no DBA) ----
// "Osampim.Api.exe migrate" only updates the database and exits: the installer runs it before starting the service, so a long
// upgrade cannot outlast Windows' service start-up wait, and any error shows in the installer window instead of a bare "cannot start".
var migrateOnly = args.Length >= 1 && args[0] == "migrate";
if (migrateOnly || app.Configuration.GetValue("Database:AutoMigrate", true))
{
    using var scope = app.Services.CreateScope();
    var sp = scope.ServiceProvider;
    DbContext[] contexts =
    {
        sp.GetRequiredService<InfrastructureDbContext>(), sp.GetRequiredService<IdentityDbContext>(), sp.GetRequiredService<OrganisationDbContext>(),
        sp.GetRequiredService<CatalogueDbContext>(), sp.GetRequiredService<SalesDbContext>(), sp.GetRequiredService<InventoryDbContext>(),
        sp.GetRequiredService<FrontDeskDbContext>(), sp.GetRequiredService<AccountingDbContext>(), sp.GetRequiredService<ProcurementDbContext>(), sp.GetRequiredService<HrDbContext>(), sp.GetRequiredService<VendorsDbContext>(), sp.GetRequiredService<AutomationDbContext>(), sp.GetRequiredService<DevicesDbContext>(), sp.GetRequiredService<IntelligenceDbContext>(), sp.GetRequiredService<MembershipsDbContext>(), sp.GetRequiredService<PlatformDbContext>(), sp.GetRequiredService<CloudDbContext>(), sp.GetRequiredService<PaymentsDbContext>(), sp.GetRequiredService<PortalDbContext>(), sp.GetRequiredService<CrmDbContext>(), sp.GetRequiredService<EventsDbContext>(), sp.GetRequiredService<MaintenanceDbContext>(),
    };
    foreach (var context in contexts)
    {
        // A module shipped without migrations would start with missing tables; stop here with a clear message instead.
        if (!context.Database.GetMigrations().Any())
            throw new InvalidOperationException($"{context.GetType().Name} has no EF migrations in its assembly. Add them (scripts/add-migration.ps1) before starting the server.");
        await context.Database.MigrateAsync();
    }
    foreach (var seeder in sp.GetServices<IModuleSeeder>().OrderBy(s => s.Order))
        await seeder.SeedAsync(sp, CancellationToken.None);
}
if (migrateOnly) { Console.WriteLine("The database is up to date."); return 0; }
await SetupEndpoints.AnnounceAsync(app);

if (app.Configuration.GetValue("Proxy:Enabled", false)) app.UseForwardedHeaders();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment() || app.Configuration.GetValue("Swagger:Enabled", false))
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "Osampim POS API v1"));
}

// Basic browser protections. The staff app may only be framed by itself (its print previews); guest pages may sit inside the hotel's own website.
app.Use((ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["Referrer-Policy"] = "same-origin";
    if (!Osampim.Infrastructure.Onboarding.SetupRules.IsGuestPage(ctx.Request.Path.Value))
    {
        h["X-Frame-Options"] = "SAMEORIGIN";
        h["Content-Security-Policy"] = "frame-ancestors 'self'";
    }
    return next(ctx);
});
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
// Sprint 5.1: modules outside this installation's licence answer 402 (selling, stock and guests' check-out and payments always work).
app.UseMiddleware<Osampim.Modules.Platform.Services.LicenceGate>();
// Terminals replay offline work with an Idempotency-Key; a repeated request gets the stored answer.
app.UseMiddleware<Osampim.Infrastructure.Sync.IdempotencyMiddleware>();

// The web app build is copied to wwwroot so tablets/phones open http://<server>:5000 directly.
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHealthChecks("/health").AllowAnonymous();
SystemEndpoints.Map(app, modules);
SetupEndpoints.Map(app);
RemovalEndpoints.Map(app);
foreach (var module in modules) module.MapEndpoints(app);
app.MapHub<NotificationsHub>("/hubs/notifications");
// Guests' pages (booking site /book, QR menus /m/…) are a separate small page, so a phone scanning a table's code does not load the staff app.
app.MapFallbackToFile("book/{**path}", "guest.html");
app.MapFallbackToFile("m/{**path}", "guest.html");
app.MapFallbackToFile("stay/{**path}", "guest.html");
app.MapFallbackToFile("index.html");

app.Run();
return 0;
