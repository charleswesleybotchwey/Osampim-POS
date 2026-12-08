using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Maintenance.Domain;
using Osampim.Modules.Maintenance.Dtos;
using Osampim.Modules.Maintenance.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Maintenance.Endpoints;

public static class MaintenanceEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/maintenance").WithTags("Maintenance");
        string V = Permissions.MaintenanceView, C = Permissions.MaintenanceTicketCreate, M = Permissions.MaintenanceManage, AV = Permissions.AssetsView, AM = Permissions.AssetsManage, R = Permissions.MeterReadings;

        g.MapGet("/settings", async (MaintenanceContext c, CancellationToken ct) =>
        {
            var hours = MaintenanceMath.ResponseHours(await c.SettingAsync("maintenance.response_hours", "", ct));
            return Results.Ok(new SettingsDto(await c.CategoriesAsync(ct), hours.ToDictionary(k => k.Key.ToString(), k => k.Value),
                int.TryParse(await c.SettingAsync("maintenance.schedule_lead_days", "3", ct), out var d) ? d : 3));
        }).RequireAuthorization(C);
        g.MapGet("/rooms", async (MaintenanceContext c, CancellationToken ct) =>
            Results.Ok((await c.Rooms.RoomsAsync(c.CompanyId, await c.BranchAsync(ct), ct)).Select(r => new RoomDto(r.Id, r.Number, r.Floor, r.RoomType, r.IsOccupied)))).RequireAuthorization(C);
        g.MapGet("/technicians", async (MaintenanceContext c, CancellationToken ct) => Results.Ok(await c.TechniciansAsync(ct))).RequireAuthorization(V);
        g.MapGet("/accounts", async (MaintenanceContext c, CancellationToken ct) => Results.Ok(await c.MoneyAccountsAsync(ct))).RequireAuthorization(M);
        g.MapGet("/dashboard", async (TicketService t, PlanningService p, CancellationToken ct) => { await p.GenerateAsync(ct); return Results.Ok(await t.DashboardAsync(ct)); }).RequireAuthorization(V);

        // Tickets (anyone with ticket.create reports and follows their own; maintenance.view sees all)
        g.MapGet("/tickets", async (TicketStatus? status, bool? includeDone, Guid? assetId, Guid? assignedTo, string? category, bool? mine, bool? overdue, string? search,
            TicketService s, MaintenanceContext c, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(new TicketFilter(status, includeDone ?? false, assetId, assignedTo, category, (mine ?? false) || !c.Has(Permissions.MaintenanceView), overdue ?? false, search), ct)))
            .RequireAuthorization(C);
        g.MapGet("/tickets/{id:guid}", async (Guid id, TicketService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(C);
        g.MapGet("/tickets/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId, TicketService s, CancellationToken ct) =>
            await s.PhotoAsync(id, photoId, ct) is { } f ? Results.File(f.Bytes, f.ContentType, f.Name) : Results.NotFound()).RequireAuthorization(C);
        g.MapPost("/tickets", async (CreateTicketRequest r, TicketService s, CancellationToken ct) => (await s.CreateAsync(r, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/tickets/{id:guid}/photos", async (Guid id, List<PhotoUpload> r, TicketService s, CancellationToken ct) => (await s.AddPhotosAsync(id, r, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/tickets/{id:guid}/notes", async (Guid id, NoteRequest r, TicketService s, CancellationToken ct) => (await s.NoteAsync(id, r, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/tickets/{id:guid}/close", async (Guid id, CloseRequest r, TicketService s, CancellationToken ct) => (await s.CloseAsync(id, r.Reopen, r.Note, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPut("/tickets/{id:guid}", async (Guid id, UpdateTicketRequest r, TicketService s, CancellationToken ct) => (await s.UpdateAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/tickets/{id:guid}/assign", async (Guid id, AssignRequest r, TicketService s, CancellationToken ct) => (await s.AssignAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/tickets/{id:guid}/status", async (Guid id, TicketStatusRequest r, TicketService s, CancellationToken ct) => (await s.SetStatusAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/tickets/{id:guid}/work", async (Guid id, WorkRequest r, TicketService s, CancellationToken ct) => (await s.WorkAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/tickets/{id:guid}/parts", async (Guid id, PartRequest r, TicketService s, CancellationToken ct) => (await s.PartAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/tickets/{id:guid}/costs", async (Guid id, CostRequest r, TicketService s, CancellationToken ct) => (await s.CostAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/tickets/{id:guid}/block", async (Guid id, BlockRequest r, TicketService s, CancellationToken ct) => (await s.BlockAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/tickets/{id:guid}/resolve", async (Guid id, ResolveRequest r, TicketService s, CancellationToken ct) => (await s.ResolveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/stock/items", async (string? search, Osampim.Modules.Inventory.Contracts.IPurchaseStock s, CancellationToken ct) => Results.Ok(await s.SearchAsync(search, 50, ct))).RequireAuthorization(M);
        g.MapGet("/stock/locations", async (Osampim.Modules.Inventory.Contracts.IPurchaseStock s, MaintenanceContext c, CancellationToken ct) => Results.Ok(await s.LocationsAsync(await c.BranchAsync(ct), ct))).RequireAuthorization(M);

        // Schedules
        g.MapGet("/schedules", async (PlanningService s, CancellationToken ct) => Results.Ok(await s.SchedulesAsync(ct))).RequireAuthorization(V);
        g.MapPost("/schedules", async (SaveScheduleRequest r, PlanningService s, CancellationToken ct) => (await s.SaveScheduleAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/schedules/{id:guid}", async (Guid id, SaveScheduleRequest r, PlanningService s, CancellationToken ct) => (await s.SaveScheduleAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/schedules/generate", async (PlanningService s, CancellationToken ct) => Results.Ok(await s.GenerateAsync(ct))).RequireAuthorization(M);

        // Property meters and fuel
        g.MapGet("/meters", async (PlanningService s, CancellationToken ct) => Results.Ok(await s.MetersAsync(ct))).RequireAuthorization(V);
        g.MapPost("/meters", async (SaveUtilityMeterRequest r, PlanningService s, CancellationToken ct) => (await s.SaveMeterAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/meters/{id:guid}", async (Guid id, SaveUtilityMeterRequest r, PlanningService s, CancellationToken ct) => (await s.SaveMeterAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/readings", async (Guid? meterId, DateOnly? from, DateOnly? to, PlanningService s, CancellationToken ct) => Results.Ok(await s.ReadingsAsync(meterId, from, to, ct))).RequireAuthorization(V);
        g.MapPost("/readings", async (RecordUtilityRequest r, PlanningService s, CancellationToken ct) => (await s.RecordReadingAsync(r, ct)).ToHttp()).RequireAuthorization(R);
        g.MapGet("/fuel", async (Guid? assetId, DateOnly? from, DateOnly? to, PlanningService s, CancellationToken ct) => Results.Ok(await s.FuelAsync(assetId, from, to, ct))).RequireAuthorization(V);
        g.MapPost("/fuel", async (RecordFuelRequest r, PlanningService s, CancellationToken ct) => (await s.RecordFuelAsync(r, ct)).ToHttp()).RequireAuthorization(R);

        // Assets
        var a = app.MapGroup("/api/assets").WithTags("Assets");
        a.MapGet("/", async (string? search, string? category, bool? includeDisposed, AssetService s, CancellationToken ct) => Results.Ok(await s.ListAsync(search, category, includeDisposed ?? false, ct))).RequireAuthorization(C);
        a.MapGet("/{id:guid}", async (Guid id, AssetService s, TicketService t, PlanningService p, CancellationToken ct) => (await s.HistoryAsync(id, t, p, ct)).ToHttp()).RequireAuthorization(AV);
        a.MapPost("/", async (SaveAssetRequest r, AssetService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(AM);
        a.MapPut("/{id:guid}", async (Guid id, SaveAssetRequest r, AssetService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(AM);
        a.MapPost("/{id:guid}/meter", async (Guid id, MeterRequest r, PlanningService p, AssetService s, CancellationToken ct) => (await p.SetMeterAsync(id, r.Reading, s, ct)).ToHttp()).RequireAuthorization(R);
        a.MapPost("/{id:guid}/dispose", async (Guid id, DisposeAssetRequest r, AssetService s, CancellationToken ct) => (await s.DisposeAsync(id, r, ct)).ToHttp()).RequireAuthorization(AM);
        a.MapGet("/depreciation", async (AssetService s, CancellationToken ct) => Results.Ok(await s.RunsAsync(ct))).RequireAuthorization(AV);
        a.MapGet("/depreciation/preview", async (int year, int month, AssetService s, CancellationToken ct) => Results.Ok(await s.PreviewAsync(year, month, ct))).RequireAuthorization(AV);
        a.MapPost("/depreciation", async (RunDepreciationRequest r, AssetService s, CancellationToken ct) => (await s.RunAsync(r, ct)).ToHttp()).RequireAuthorization(AM);
        a.MapGet("/accounts", async (MaintenanceContext c, CancellationToken ct) => Results.Ok(await c.MoneyAccountsAsync(ct))).RequireAuthorization(AM);
    }
}

public sealed record CloseRequest(bool Reopen, string? Note);
public sealed record MeterRequest(decimal Reading);
