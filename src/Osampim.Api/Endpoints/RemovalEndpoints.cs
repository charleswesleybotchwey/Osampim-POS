using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Security;

namespace Osampim.Api.Endpoints;

/// <summary>
/// Sprint 5.5 — delete set-up items (products, categories, room types, rooms, outlets, tills, tables, membership plans, facilities), including the
/// sample data a new install starts with. Something already used in sales, bookings or stock is never deleted: it is switched off instead,
/// so the history it belongs to stays whole, and the answer says where it is used.
/// <para>
/// Uses are found by column name across every module's tables (all modules share one database), so a table added later is checked too.
/// "Goes with" tables hold the item's own settings (its prices, its staff list) and are deleted along with it.
/// </para>
/// </summary>
public static class RemovalEndpoints
{
    public sealed record Kind(string Label, string Table, string Column, string Permission, Type Context, Type Entity, string[] GoesWith, string[] Ignore, params string[] After);
    public sealed record Use(string What, long Count);
    public sealed record RemovalResult(string Result, string Message, IReadOnlyList<Use> UsedIn);

    public static readonly IReadOnlyDictionary<string, Kind> Kinds = new Dictionary<string, Kind>
    {
        ["product"] = new("product", "catalogue.products", "product_id", Permissions.CatalogueManage,
            typeof(Osampim.Modules.Catalogue.Persistence.CatalogueDbContext), typeof(Osampim.Modules.Catalogue.Domain.Product),
            new[] { "catalogue.prices", "catalogue.product_modifier_groups", "inventory.recipe_lines" }, new[] { "inventory.items" },
            // A stock item linked to the product stays, unlinked.
            "UPDATE inventory.items SET product_id = NULL WHERE product_id = @id"),
        ["category"] = new("category", "catalogue.categories", "category_id", Permissions.CatalogueManage,
            typeof(Osampim.Modules.Catalogue.Persistence.CatalogueDbContext), typeof(Osampim.Modules.Catalogue.Domain.Category),
            Array.Empty<string>(), Array.Empty<string>()),
        ["room-type"] = new("room type", "frontdesk.room_types", "room_type_id", Permissions.RoomsManage,
            typeof(Osampim.Modules.FrontDesk.Persistence.FrontDeskDbContext), typeof(Osampim.Modules.FrontDesk.Domain.RoomType),
            new[] { "frontdesk.rate_plan_prices", "frontdesk.rate_seasons", "frontdesk.day_use_packages", "intelligence.price_suggestions" }, Array.Empty<string>()),
        ["room"] = new("room", "frontdesk.rooms", "room_id", Permissions.RoomsManage,
            typeof(Osampim.Modules.FrontDesk.Persistence.FrontDeskDbContext), typeof(Osampim.Modules.FrontDesk.Domain.Room),
            new[] { "frontdesk.room_blocks" }, Array.Empty<string>()),
        ["outlet"] = new("outlet", "org.outlets", "outlet_id", Permissions.OrganisationManage,
            typeof(Osampim.Modules.Organisation.Persistence.OrganisationDbContext), typeof(Osampim.Modules.Organisation.Domain.Outlet),
            new[] { "catalogue.prices", "sales.happy_hours", "sales.dining_tables", "sales.dining_areas", "portal.qr_points" }, new[] { "inventory.locations" },
            // The outlet's stock location stays as a plain store.
            "UPDATE inventory.locations SET outlet_id = NULL WHERE outlet_id = @id"),
        ["terminal"] = new("till", "org.terminals", "terminal_id", Permissions.TerminalsManage,
            typeof(Osampim.Modules.Organisation.Persistence.OrganisationDbContext), typeof(Osampim.Modules.Organisation.Domain.Terminal),
            new[] { "identity.refresh_tokens" }, new[] { "identity.login_audits" }),
        ["table"] = new("table", "sales.dining_tables", "table_id", Permissions.TablesManage,
            typeof(Osampim.Modules.Sales.Persistence.SalesDbContext), typeof(Osampim.Modules.Sales.Domain.DiningTable),
            new[] { "portal.qr_points" }, Array.Empty<string>()),
        ["area"] = new("dining area", "sales.dining_areas", "area_id", Permissions.TablesManage,
            typeof(Osampim.Modules.Sales.Persistence.SalesDbContext), typeof(Osampim.Modules.Sales.Domain.DiningArea),
            Array.Empty<string>(), Array.Empty<string>()),
        ["membership-plan"] = new("membership plan", "memberships.plans", "plan_id", Permissions.MembershipsManage,
            typeof(Osampim.Modules.Memberships.Persistence.MembershipsDbContext), typeof(Osampim.Modules.Memberships.Domain.MembershipPlan),
            Array.Empty<string>(), Array.Empty<string>()),
        ["facility"] = new("facility", "memberships.facilities", "facility_id", Permissions.MembershipsManage,
            typeof(Osampim.Modules.Memberships.Persistence.MembershipsDbContext), typeof(Osampim.Modules.Memberships.Domain.Facility),
            new[] { "memberships.facility_staff" }, Array.Empty<string>(),
            "UPDATE memberships.plans SET facility_ids = array_remove(facility_ids, @id::text) WHERE @id::text = ANY(facility_ids)"),
    };

    /// <summary>How each use is named in the answer.</summary>
    private static readonly Dictionary<string, string> Names = new()
    {
        ["sales.order_lines"] = "sales", ["sales.refund_lines"] = "refunds", ["sales.orders"] = "orders", ["sales.payments"] = "payments", ["sales.refunds"] = "refunds",
        ["sales.cash_sessions"] = "cash-ups", ["sales.kitchen_tickets"] = "kitchen tickets", ["sales.dining_tables"] = "tables", ["sales.dining_areas"] = "dining areas",
        ["inventory.items"] = "stock items", ["inventory.recipe_lines"] = "recipes", ["inventory.sale_costs"] = "stock costs of sales", ["inventory.locations"] = "stock locations",
        ["catalogue.products"] = "products", ["catalogue.prices"] = "prices",
        ["frontdesk.rooms"] = "rooms", ["frontdesk.reservation_rooms"] = "reservations", ["frontdesk.stays"] = "stays", ["frontdesk.housekeeping_tasks"] = "housekeeping tasks",
        ["frontdesk.minibar_charges"] = "minibar charges", ["frontdesk.lost_items"] = "lost and found", ["frontdesk.laundry_orders"] = "laundry orders", ["frontdesk.stay_requests"] = "guest requests",
        ["devices.key_cards"] = "room keys", ["maintenance.assets"] = "assets", ["maintenance.tickets"] = "maintenance tickets",
        ["org.terminals"] = "tills", ["accounting.journal_lines"] = "accounting entries", ["accounting.cost_centres"] = "cost centres",
        ["portal.guest_requests"] = "guest requests", ["portal.qr_points"] = "QR codes", ["vendors.vendor_outlets"] = "a vendor's outlets",
        ["memberships.members"] = "members", ["memberships.invoices"] = "membership invoices", ["memberships.visits"] = "visits", ["memberships.day_passes"] = "day passes",
    };

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapDelete("/api/items/{kind}/{id:guid}", async (string kind, Guid id, IServiceProvider sp, ICurrentUser user, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (!Kinds.TryGetValue(kind, out var k)) return Results.NotFound();
            if (!user.Has(k.Permission)) return Results.Forbid();
            var db = (DbContext)sp.GetRequiredService(k.Context);
            var entity = await db.FindAsync(k.Entity, new object[] { id }, ct);
            if (entity is null || !SameCompany(entity, user)) return Results.Problem($"That {k.Label} no longer exists.", statusCode: 404);
            var name = entity.GetType().GetProperty("Name")?.GetValue(entity) as string ?? entity.GetType().GetProperty("Number")?.GetValue(entity) as string ?? k.Label;

            var uses = await UsesAsync(db, k, id, ct);
            if (uses.Count > 0)
            {
                var active = entity.GetType().GetProperty("IsActive");
                var wasOn = active?.GetValue(entity) is true;
                if (wasOn) { active!.SetValue(entity, false); await db.SaveChangesAsync(ct); }
                var where = Words(uses);
                return Results.Ok(new RemovalResult(wasOn ? "switched-off" : "already-off",
                    $"{name} is used in {where}, so it was {(wasOn ? "switched off" : "left switched off")} instead of deleted. Its history stays as it is.", uses));
            }

            var goes = new List<string>();
            foreach (var t in k.GoesWith) if (await ColumnExistsAsync(db, t, k.Column, ct)) goes.Add(t);

            // The database connection retries on failure, so the whole delete runs as one retryable unit (a hand-made transaction
            // outside it is refused by EF).
            var strategy = db.Database.CreateExecutionStrategy();
            var outcome = await strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                var item = await db.FindAsync(k.Entity, new object[] { id }, ct);
                if (item is null) return "gone";
                await using var tx = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002 // table and column names come from the fixed list above and information_schema, never from the request; the id is a parameter
                foreach (var t in goes)
                    await db.Database.ExecuteSqlRawAsync($"DELETE FROM {Quote(t)} WHERE \"{k.Column}\" = {{0}}", new object[] { id }, ct);
#pragma warning restore EF1002
                foreach (var sql in k.After) await db.Database.ExecuteSqlRawAsync(sql.Replace("@id", "{0}"), new object[] { id }, ct);
                FreeCodes(item, id);
                db.Remove(item);
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException e)
                {
                    // Something in its own module still points at it (a link this check does not know by name): keep it, switched off.
                    await tx.RollbackAsync(ct);
                    db.ChangeTracker.Clear();
                    var again = await db.FindAsync(k.Entity, new object[] { id }, ct);
                    if (again?.GetType().GetProperty("IsActive") is { } flag && flag.GetValue(again) is true) { flag.SetValue(again, false); await db.SaveChangesAsync(ct); }
                    logs.CreateLogger("Removal").LogInformation(e, "Could not delete {Kind} {Id}; switched off", k.Label, id);
                    return "linked";
                }
                await tx.CommitAsync(ct);
                return "deleted";
            });
            if (outcome == "gone") return Results.Problem($"That {k.Label} no longer exists.", statusCode: 404);
            if (outcome == "linked")
                return Results.Ok(new RemovalResult("switched-off", $"{name} is still linked to other set-up, so it was switched off instead of deleted.", Array.Empty<Use>()));
            logs.CreateLogger("Removal").LogInformation("{User} deleted {Kind} {Name} ({Id})", user.Username, k.Label, name, id);
            return Results.Ok(new RemovalResult("deleted", $"{name} was deleted.", Array.Empty<Use>()));
        }).RequireAuthorization().WithTags("Setup");
    }

    /// <summary>
    /// Set-up items are kept (hidden) for the audit trail when deleted, so their code, SKU or number is changed to a unique tag: the same code can be
    /// used again straight away (delete the sample "Coke", add your own "Coke").
    /// </summary>
    public static void FreeCodes(object entity, Guid id)
    {
        if (entity is not Osampim.Shared.Domain.ISoftDeletable) return;
        foreach (var name in new[] { "Code", "Sku", "Number" })
            if (entity.GetType().GetProperty(name) is { CanWrite: true } p && p.PropertyType == typeof(string) && p.GetValue(entity) is string v && v.Length > 0)
                p.SetValue(entity, Tag(v, id));
    }

    public static string Tag(string value, Guid id) => value[..Math.Min(value.Length, 9)] + "~" + id.ToString("N")[..6];

    /// <summary>The item is this user's to remove: same company and, for someone tied to one branch, that branch.</summary>
    private static bool SameCompany(object entity, ICurrentUser user)
    {
        if (user.CompanyId is null) return false;
        if (entity.GetType().GetProperty("CompanyId")?.GetValue(entity) is Guid c && c != user.CompanyId) return false;
        if (user.BranchId is { } mine && entity.GetType().GetProperty("BranchId")?.GetValue(entity) is Guid b && b != mine) return false;
        return true;
    }

    private static string Quote(string schemaTable) => string.Join('.', schemaTable.Split('.').Select(p => $"\"{p}\""));

    public static string Words(IReadOnlyList<Use> uses)
    {
        var parts = uses.Select(u => u.Count == 1 ? $"{u.What} (1)" : $"{u.What} ({u.Count:N0})").ToList();
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
    }

    /// <summary>Every other table with a column of this name that holds the item's id, and how many rows.</summary>
    public static async Task<List<Use>> UsesAsync(DbContext db, Kind k, Guid id, CancellationToken ct)
    {
        var skip = new HashSet<string>(k.GoesWith.Concat(k.Ignore).Append(k.Table), StringComparer.OrdinalIgnoreCase);
        var tables = new List<string>();
        var softDeleting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT c.table_schema || '.' || c.table_name FROM information_schema.columns c JOIN information_schema.tables t " +
                                  "ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE' " +
                                  "WHERE c.column_name = @col AND c.table_schema NOT IN ('pg_catalog', 'information_schema') ORDER BY 1";
                Add(cmd, "col", k.Column);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) tables.Add(r.GetString(0));
            }
            await using (var cmd = conn.CreateCommand())
            {
                // Rows already deleted (hidden) elsewhere do not count as uses.
                cmd.CommandText = "SELECT table_schema || '.' || table_name FROM information_schema.columns WHERE column_name = 'is_deleted'";
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) softDeleting.Add(r.GetString(0));
            }
            var uses = new List<Use>();
            foreach (var t in tables.Where(t => !skip.Contains(t)))
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT count(*) FROM {Quote(t)} WHERE \"{k.Column}\" = @id" + (softDeleting.Contains(t) ? " AND NOT is_deleted" : "");
                Add(cmd, "id", id);
                var n = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
                if (n > 0) uses.Add(new Use(Names.GetValueOrDefault(t) ?? t.Split('.')[1].Replace('_', ' '), n));
            }
            return uses;
        }
        finally { if (opened) await conn.CloseAsync(); }
    }

    private static async Task<bool> ColumnExistsAsync(DbContext db, string table, string column, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM information_schema.columns WHERE table_schema || '.' || table_name = @t AND column_name = @c";
            Add(cmd, "t", table); Add(cmd, "c", column);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0;
        }
        finally { if (opened) await conn.CloseAsync(); }
    }

    private static void Add(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter(); p.ParameterName = name; p.Value = value; cmd.Parameters.Add(p);
    }
}
