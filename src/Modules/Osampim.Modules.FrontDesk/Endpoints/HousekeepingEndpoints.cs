using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Endpoints;

/// <summary>Sprint 2.5: housekeeping, minibar, lost and found, guest laundry and linen.</summary>
public static class HousekeepingEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/housekeeping").WithTags("Housekeeping");
        string V = Permissions.HousekeepingView, T = Permissions.HousekeepingTasks, A = Permissions.HousekeepingAssign;

        g.MapGet("/board", async (HousekeepingService s, CancellationToken ct) => Results.Ok(await s.BoardAsync(ct))).RequireAuthorization(V);
        g.MapGet("/tasks", async (Guid? assignedTo, bool? mine, HousekeepingService s, CancellationToken ct) => Results.Ok(await s.TasksAsync(assignedTo, mine ?? false, ct))).RequireAuthorization(V);
        g.MapPost("/tasks", async (CreateTaskRequest r, HousekeepingService s, CancellationToken ct) => (await s.CreateAsync(r, ct)).ToHttp()).RequireAuthorization(A);
        g.MapPost("/tasks/generate", async (HousekeepingService s, CancellationToken ct) => Results.Ok(await s.GenerateAsync(ct))).RequireAuthorization(A);
        g.MapPost("/tasks/assign", async (AssignTasksRequest r, HousekeepingService s, CancellationToken ct) => (await s.AssignAsync(r, ct)).ToHttp(n => Results.Ok(new { assigned = n }))).RequireAuthorization(A);
        g.MapPost("/tasks/auto-assign", async (AutoAssignRequest r, HousekeepingService s, CancellationToken ct) => (await s.AutoAssignAsync(r, ct)).ToHttp(n => Results.Ok(new { assigned = n }))).RequireAuthorization(A);
        g.MapPost("/tasks/{id:guid}/start", async (Guid id, HousekeepingService s, CancellationToken ct) => (await s.StartAsync(id, ct)).ToHttp()).RequireAuthorization(T);
        g.MapPost("/tasks/{id:guid}/items/{itemId:guid}/toggle", async (Guid id, Guid itemId, HousekeepingService s, CancellationToken ct) => (await s.ToggleItemAsync(id, itemId, ct)).ToHttp()).RequireAuthorization(T);
        g.MapPost("/tasks/{id:guid}/cleaned", async (Guid id, HousekeepingService s, CancellationToken ct) => (await s.CleanedAsync(id, ct)).ToHttp()).RequireAuthorization(T);
        g.MapPost("/tasks/{id:guid}/skip", async (Guid id, SkipTaskRequest r, HousekeepingService s, CancellationToken ct) => (await s.SkipAsync(id, r, ct)).ToHttp()).RequireAuthorization(T);
        g.MapPost("/tasks/{id:guid}/inspect", async (Guid id, InspectRequest r, HousekeepingService s, CancellationToken ct) => (await s.InspectAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.HousekeepingInspect);
        g.MapGet("/staff", async (HousekeepingService s, CancellationToken ct) => Results.Ok(await s.StaffAsync(ct))).RequireAuthorization(V);
        g.MapPut("/rooms/{id:guid}/dnd", async (Guid id, DndRequest r, HousekeepingService s, CancellationToken ct) => (await s.SetDndAsync(id, r.On, ct)).ToHttp()).RequireAuthorization(T);
        g.MapGet("/checklists", async (HousekeepingService s, CancellationToken ct) => Results.Ok(await s.ChecklistsAsync(ct))).RequireAuthorization(V);
        g.MapPut("/checklists", async (SaveChecklistRequest r, HousekeepingService s, CancellationToken ct) => (await s.SaveChecklistAsync(r, ct)).ToHttp()).RequireAuthorization(A);

        // Minibar
        g.MapGet("/minibar/items", async (HousekeepingService s, CancellationToken ct) => Results.Ok(await s.MinibarItemsAsync(ct))).RequireAuthorization(V);
        g.MapPost("/minibar/items", async (SaveMinibarItemRequest r, HousekeepingService s, CancellationToken ct) => (await s.SaveMinibarItemAsync(null, r, ct)).ToHttp()).RequireAuthorization(A);
        g.MapPut("/minibar/items/{id:guid}", async (Guid id, SaveMinibarItemRequest r, HousekeepingService s, CancellationToken ct) => (await s.SaveMinibarItemAsync(id, r, ct)).ToHttp()).RequireAuthorization(A);
        g.MapPost("/minibar/charges", async (MinibarChargeRequest r, HousekeepingService s, CancellationToken ct) => (await s.ChargeMinibarAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.HousekeepingMinibar);
        g.MapGet("/minibar/charges", async (DateOnly? from, DateOnly? to, HousekeepingService s, CancellationToken ct) => Results.Ok(await s.MinibarChargesAsync(from, to, ct))).RequireAuthorization(V);
        g.MapGet("/minibar/consumption", async (DateOnly? from, DateOnly? to, HousekeepingService s, CancellationToken ct) => Results.Ok(await s.MinibarConsumptionAsync(from, to, ct))).RequireAuthorization(V);

        // Lost and found
        string L = Permissions.LostFound;
        g.MapGet("/lost-found", async (LostItemStatus? status, string? search, HousekeepingService s, CancellationToken ct) => Results.Ok(await s.LostItemsAsync(status, search, ct))).RequireAuthorization(V);
        g.MapPost("/lost-found", async (SaveLostItemRequest r, HousekeepingService s, CancellationToken ct) => (await s.SaveLostItemAsync(null, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPut("/lost-found/{id:guid}", async (Guid id, SaveLostItemRequest r, HousekeepingService s, CancellationToken ct) => (await s.SaveLostItemAsync(id, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPost("/lost-found/{id:guid}/return", async (Guid id, ReturnLostItemRequest r, HousekeepingService s, CancellationToken ct) =>
            (await s.CloseLostItemAsync(id, LostItemStatus.Returned, r.ReturnedTo, r.ContactPhone, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPost("/lost-found/{id:guid}/dispose", async (Guid id, DisposeLostItemRequest r, HousekeepingService s, CancellationToken ct) =>
            (await s.CloseLostItemAsync(id, LostItemStatus.Disposed, r.Note, null, ct)).ToHttp()).RequireAuthorization(L);

        // Guest laundry and linen
        var l = app.MapGroup("/api/laundry").WithTags("Laundry");
        string M = Permissions.LaundryManage;
        l.MapGet("/prices", async (GuestLaundryService s, CancellationToken ct) => Results.Ok(await s.PricesAsync(ct))).RequireAuthorization(V);
        l.MapPost("/prices", async (SaveLaundryPriceRequest r, GuestLaundryService s, CancellationToken ct) => (await s.SavePriceAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        l.MapPut("/prices/{id:guid}", async (Guid id, SaveLaundryPriceRequest r, GuestLaundryService s, CancellationToken ct) => (await s.SavePriceAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        l.MapGet("/orders", async (bool? active, GuestLaundryService s, CancellationToken ct) => Results.Ok(await s.OrdersAsync(active ?? true, ct))).RequireAuthorization(V);
        l.MapPost("/orders", async (CreateLaundryOrderRequest r, GuestLaundryService s, CancellationToken ct) => (await s.CreateOrderAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        l.MapPost("/orders/{id:guid}/status", async (Guid id, LaundryStatusRequest r, GuestLaundryService s, CancellationToken ct) => (await s.SetStatusAsync(id, r.Status, ct)).ToHttp()).RequireAuthorization(M);
        l.MapGet("/linen/types", async (GuestLaundryService s, CancellationToken ct) => Results.Ok(await s.LinenTypesAsync(ct))).RequireAuthorization(V);
        l.MapPost("/linen/types", async (SaveLinenTypeRequest r, GuestLaundryService s, CancellationToken ct) => (await s.SaveLinenTypeAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        l.MapPut("/linen/types/{id:guid}", async (Guid id, SaveLinenTypeRequest r, GuestLaundryService s, CancellationToken ct) => (await s.SaveLinenTypeAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        l.MapGet("/linen/summary", async (GuestLaundryService s, CancellationToken ct) => Results.Ok(await s.LinenSummaryAsync(ct))).RequireAuthorization(V);
        l.MapPost("/linen/movements", async (LinenMoveRequest r, GuestLaundryService s, CancellationToken ct) => (await s.MoveLinenAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        l.MapGet("/linen/movements", async (Guid? typeId, GuestLaundryService s, CancellationToken ct) => Results.Ok(await s.LinenMovementsAsync(typeId, ct))).RequireAuthorization(V);
    }
}
