using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Automation.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Automation.Endpoints;

public static class AutomationEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        // Everyone's own inbox and tasks (every plan).
        var me = app.MapGroup("/api/inbox").RequireAuthorization().WithTags("Inbox");
        me.MapGet("", async (bool? unread, int? take, MyInboxService s, CancellationToken ct) => Results.Ok(await s.ListAsync(unread == true, take ?? 50, ct)));
        me.MapPost("/{id:guid}/read", async (Guid id, MyInboxService s, CancellationToken ct) => (await s.ReadAsync(id, ct)).ToHttp());
        me.MapPost("/read-all", async (MyInboxService s, CancellationToken ct) => Results.Ok(new { read = await s.ReadAllAsync(ct) }));
        me.MapGet("/tasks", async (bool? all, bool? done, MyInboxService s, CancellationToken ct) => Results.Ok(await s.TasksAsync(all == true, done != true, ct)));
        me.MapPost("/tasks/{id:guid}/done", async (Guid id, DoneRequest r, MyInboxService s, CancellationToken ct) => (await s.DoneAsync(id, r, ct)).ToHttp());

        const string M = Permissions.AutomationManage;
        var g = app.MapGroup("/api/automation").RequireAuthorization().WithTags("Automation");
        g.MapGet("/catalogue", async (RuleService s, CancellationToken ct) => Results.Ok(await s.CatalogueAsync(ct))).RequireAuthorization(M);
        g.MapGet("/rules", async (RuleService s, CancellationToken ct) => Results.Ok(await s.ListAsync(ct))).RequireAuthorization(M);
        g.MapPost("/rules", async (SaveRuleRequest r, RuleService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/rules/{id:guid}", async (Guid id, SaveRuleRequest r, RuleService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/rules/{id:guid}/active", async (Guid id, bool on, RuleService s, CancellationToken ct) => (await s.SetActiveAsync(id, on, ct)).ToHttp()).RequireAuthorization(M);
        g.MapDelete("/rules/{id:guid}", async (Guid id, RuleService s, CancellationToken ct) => (await s.DeleteAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/rules/{id:guid}/runs", async (Guid id, RuleService s, CancellationToken ct) => Results.Ok(await s.RunsAsync(id, ct))).RequireAuthorization(M);
        g.MapPost("/rules/test", async (TestRuleRequest r, RuleService s, CancellationToken ct) => Results.Ok(await s.TestAsync(r, ct))).RequireAuthorization(M);

        // Field definitions are readable by anyone signed in (the forms need them); values follow the record's own permissions.
        g.MapGet("/fields", async (string? entity, FieldService s, CancellationToken ct) => Results.Ok(await s.ListAsync(entity, ct)));
        g.MapPost("/fields", async (SaveFieldRequest r, FieldService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/fields/{id:guid}", async (Guid id, SaveFieldRequest r, FieldService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/values/{entity}/{recordId:guid}", async (string entity, Guid recordId, FieldService s, CancellationToken ct) => (await s.ValuesAsync(entity, recordId, ct)).ToHttp());
        g.MapPut("/values/{entity}/{recordId:guid}", async (string entity, Guid recordId, SaveValuesRequest r, FieldService s, CancellationToken ct) =>
            (await s.SaveValuesAsync(entity, recordId, r, ct)).ToHttp());
    }
}
