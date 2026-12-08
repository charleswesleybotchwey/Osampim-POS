using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Events.Domain;
using Osampim.Modules.Events.Dtos;
using Osampim.Modules.Events.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Events.Endpoints;

public static class EventsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/events").WithTags("Events");
        string V = Permissions.EventsView, M = Permissions.EventsManage, Q = Permissions.EventsQuote, S = Permissions.EventsSettle;

        g.MapGet("/settings", async (EventsContext c, CancellationToken ct) => Results.Ok(new EventSettingsDto(await c.DepositPercentAsync(ct), await c.IntSettingAsync("events.quote_valid_days", 14, ct),
            await c.PricesIncludeTaxAsync(ct), await c.IntSettingAsync("events.balance_due_days", 7, ct), (await c.TaxesAsync(ct)).Select(t => new TaxInfo(t.Code, t.Name, t.Rate)).ToList()))).RequireAuthorization(V);
        g.MapGet("/dashboard", async (EventService s, CancellationToken ct) => Results.Ok(await s.DashboardAsync(ct))).RequireAuthorization(V);
        g.MapGet("/calendar", async (DateOnly from, DateOnly to, EventService s, CancellationToken ct) => Results.Ok(await s.CalendarAsync(from, to, ct))).RequireAuthorization(V);
        g.MapGet("/availability", async (DateTimeOffset start, DateTimeOffset end, Guid? eventId, EventService s, CancellationToken ct) => Results.Ok(await s.AvailabilityAsync(start, end, eventId, ct))).RequireAuthorization(V);
        g.MapGet("/accounts", async (EventsContext c, CancellationToken ct) => Results.Ok(await c.MoneyAccountsAsync(ct))).RequireAuthorization(V);

        g.MapGet("/venues", async (SetupService s, CancellationToken ct) => Results.Ok(await s.VenuesAsync(ct))).RequireAuthorization(V);
        g.MapPost("/venues", async (SaveVenueRequest r, SetupService s, CancellationToken ct) => (await s.SaveVenueAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/venues/{id:guid}", async (Guid id, SaveVenueRequest r, SetupService s, CancellationToken ct) => (await s.SaveVenueAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/packages", async (SetupService s, CancellationToken ct) => Results.Ok(await s.PackagesAsync(ct))).RequireAuthorization(V);
        g.MapPost("/packages", async (SavePackageRequest r, SetupService s, CancellationToken ct) => (await s.SavePackageAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/packages/{id:guid}", async (Guid id, SavePackageRequest r, SetupService s, CancellationToken ct) => (await s.SavePackageAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);

        g.MapGet("/", async (EventStatus? status, DateOnly? from, DateOnly? to, string? search, EventService s, CancellationToken ct) => Results.Ok(await s.ListAsync(status, from, to, search, ct))).RequireAuthorization(V);
        g.MapGet("/{id:guid}", async (Guid id, EventService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPut("/{id:guid}", async (Guid id, SaveEventRequest r, EventService s, CancellationToken ct) => (await s.SaveAsync(r with { Id = id }, ct)).ToHttp()).RequireAuthorization(Q);
        g.MapPost("/{id:guid}/quote", async (Guid id, EventService s, CancellationToken ct) => (await s.QuoteAsync(id, ct)).ToHttp()).RequireAuthorization(Q);
        g.MapPost("/{id:guid}/confirm", async (Guid id, ConfirmRequest r, EventService s, CancellationToken ct) => (await s.ConfirmAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/{id:guid}/payments", async (Guid id, PaymentRequest r, EventService s, CancellationToken ct) => (await s.PayAsync(id, r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/{id:guid}/expenses", async (Guid id, ExpenseRequest r, EventService s, CancellationToken ct) => (await s.ExpenseAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/{id:guid}/invoice", async (Guid id, InvoiceRequest r, EventService s, CancellationToken ct) => (await s.InvoiceAsync(id, r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/{id:guid}/cancel", async (Guid id, CancelRequest r, EventService s, CancellationToken ct) => (await s.CancelAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
    }
}
