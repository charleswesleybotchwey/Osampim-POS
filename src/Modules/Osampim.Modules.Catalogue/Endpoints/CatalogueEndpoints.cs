using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Domain;
using Osampim.Modules.Catalogue.Dtos;
using Osampim.Modules.Catalogue.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Catalogue.Endpoints;

public static class CatalogueEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        MapCategories(app);
        MapProducts(app);
        MapModifierGroups(app);
        MapSnapshot(app);
    }

    private static Guid Company(ICurrentUser u) => u.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    // ---------- Categories ----------
    private static void MapCategories(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/catalogue/categories").WithTags("Catalogue");

        g.MapGet("/", async (bool? includeInactive, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var q = db.Categories.AsNoTracking().Where(c => c.CompanyId == Company(user));
            if (includeInactive != true) q = q.Where(c => c.IsActive);
            var rows = await q.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new { c, Count = c.Products.Count }).ToListAsync(ct);
            return Results.Ok(rows.Select(x => ToDto(x.c, x.Count)));
        }).RequireAuthorization(Permissions.CatalogueView);

        g.MapPost("/", async (SaveCategoryRequest req, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var name = req.Name.Trim();
            if (await db.Categories.AnyAsync(c => c.CompanyId == Company(user) && c.Name == name, ct)) return Results.Problem("Category already exists.", statusCode: 409);
            var c = new Category { CompanyId = Company(user), Name = name };
            Apply(c, req);
            db.Categories.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/catalogue/categories/{c.Id}", ToDto(c, 0));
        }).RequireAuthorization(Permissions.CatalogueManage);

        g.MapPut("/{id:guid}", async (Guid id, SaveCategoryRequest req, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var c = await db.Categories.Include(x => x.Products).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == Company(user), ct);
            if (c is null) return Results.NotFound();
            c.Name = req.Name.Trim();
            Apply(c, req);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(c, c.Products.Count));
        }).RequireAuthorization(Permissions.CatalogueManage);

        g.MapDelete("/{id:guid}", async (Guid id, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var c = await db.Categories.Include(x => x.Products).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == Company(user), ct);
            if (c is null) return Results.NotFound();
            if (c.Products.Count > 0) return Results.Problem("Move or delete the category's products first.", statusCode: 409);
            db.Categories.Remove(c);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.CatalogueManage);

        static void Apply(Category c, SaveCategoryRequest req)
        {
            c.ParentId = req.ParentId; c.Station = Clean(req.Station); c.Color = req.Color; c.ImageUrl = req.ImageUrl; c.SortOrder = req.SortOrder; c.IsActive = req.IsActive;
        }
    }

    // ---------- Products ----------
    private static void MapProducts(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/catalogue/products").WithTags("Catalogue");

        g.MapGet("/", async (string? search, Guid? categoryId, bool? includeInactive, int? page, int? pageSize, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var pr = new PageRequest(page ?? 1, pageSize ?? 100);
            var q = Query(db).Where(p => p.CompanyId == Company(user));
            if (includeInactive != true) q = q.Where(p => p.IsActive);
            if (categoryId is not null) q = q.Where(p => p.CategoryId == categoryId);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                var like = $"%{s}%";
                q = q.Where(p => EF.Functions.ILike(p.Name, like) || EF.Functions.ILike(p.Sku, like) || p.Barcodes.Contains(s));
            }
            var total = await q.LongCountAsync(ct);
            var items = await q.OrderBy(p => p.Category.SortOrder).ThenBy(p => p.SortOrder).ThenBy(p => p.Name).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
            return Results.Ok(new PagedResult<ProductDto>(items.Select(x => ToDto(x)).ToList(), pr.Page, pr.Take, total));
        }).RequireAuthorization(Permissions.CatalogueView);

        g.MapGet("/{id:guid}", async (Guid id, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var p = await Query(db).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == Company(user), ct);
            return p is null ? Results.NotFound() : Results.Ok(ToDto(p));
        }).RequireAuthorization(Permissions.CatalogueView);

        g.MapPost("/", async (SaveProductRequest req, CatalogueDbContext db, ICurrentUser user, IOutletScope scope, CancellationToken ct) =>
        {
            if (await VendorRuleAsync(scope, null, req, ct) is { } denied) return Results.Problem(denied, statusCode: 403);
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.Problem("Name the product.", statusCode: 400);
            var sku = await Osampim.Shared.Codes.PickAsync(req.Sku, req.Name, c => db.Products.IgnoreQueryFilters().AnyAsync(p => p.CompanyId == Company(user) && p.Sku == c, ct), 12);
            if (await db.Products.AnyAsync(p => p.CompanyId == Company(user) && p.Sku == sku, ct)) return Results.Problem("SKU already exists.", statusCode: 409);
            var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == req.CategoryId && c.CompanyId == Company(user), ct);
            if (category is null) return Results.Problem("Category not found.", statusCode: 400);
            var validation = Validate(req);
            if (validation is not null) return Results.Problem(validation, statusCode: 400);

            var p = new Product { CompanyId = Company(user), Sku = sku, Category = category, CategoryId = category.Id };
            await ApplyAsync(p, req, db, Company(user), ct);
            db.Products.Add(p);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/catalogue/products/{p.Id}", ToDto(p));
        }).RequireAuthorization(Permissions.CatalogueManage);

        g.MapPut("/{id:guid}", async (Guid id, SaveProductRequest req, CatalogueDbContext db, ICurrentUser user, IOutletScope scope, CancellationToken ct) =>
        {
            var p = await Query(db, tracking: true).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == Company(user), ct);
            if (p is null) return Results.NotFound();
            if (await VendorRuleAsync(scope, p, req, ct) is { } denied) return Results.Problem(denied, statusCode: 403);
            var validation = Validate(req);
            if (validation is not null) return Results.Problem(validation, statusCode: 400);
            if (p.CategoryId != req.CategoryId)
            {
                var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == req.CategoryId && c.CompanyId == Company(user), ct);
                if (category is null) return Results.Problem("Category not found.", statusCode: 400);
                p.Category = category; p.CategoryId = category.Id;
            }
            await ApplyAsync(p, req, db, Company(user), ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(p));
        }).RequireAuthorization(Permissions.CatalogueManage);

        g.MapDelete("/{id:guid}", async (Guid id, CatalogueDbContext db, ICurrentUser user, IOutletScope scope, CancellationToken ct) =>
        {
            var p = await db.Products.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == Company(user), ct);
            if (p is null) return Results.NotFound();
            if (await scope.RestrictedToAsync(ct) is { } only && (p.OutletIds.Count == 0 || p.OutletIds.Any(o => !only.Contains(o)))) return Results.Problem("That product is not yours to remove.", statusCode: 403);
            p.IsActive = false;
            db.Products.Remove(p); // soft delete via interceptor; sales history keeps its own copy of name/price
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.CatalogueManage);

        // Vendor users manage only products sold solely in their own outlets.
        static async Task<string?> VendorRuleAsync(IOutletScope scope, Product? existing, SaveProductRequest req, CancellationToken ct)
        {
            if (await scope.RestrictedToAsync(ct) is not { } only) return null;
            if (existing is not null && (existing.OutletIds.Count == 0 || existing.OutletIds.Any(o => !only.Contains(o)))) return "That product belongs to the hotel's menu; you can change only your own products.";
            var outlets = req.OutletIds ?? new List<Guid>();
            if (outlets.Count == 0 || outlets.Any(o => !only.Contains(o))) return "Your products must be sold only in your own outlet(s); choose your outlet.";
            return null;
        }

        static string? Validate(SaveProductRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return "Name is required.";
            if (req.Prices is null || req.Prices.Count == 0) return "At least one price is required.";
            if (req.Prices.Any(p => p.Amount < 0)) return "Prices cannot be negative.";
            if (!req.Prices.Any(p => p.Level == Contracts.PriceLevel.Regular && p.OutletId == null)) return "A regular price for all outlets is required.";
            return null;
        }

        static async Task ApplyAsync(Product p, SaveProductRequest req, CatalogueDbContext db, Guid companyId, CancellationToken ct)
        {
            p.Name = req.Name.Trim(); p.ShortName = string.IsNullOrWhiteSpace(req.ShortName) ? null : req.ShortName.Trim();
            p.Kind = req.Kind; p.Description = req.Description; p.ImageUrl = req.ImageUrl; p.Station = Clean(req.Station);
            p.TrackStock = req.TrackStock; p.TaxExempt = req.TaxExempt; p.SoldByWeight = req.SoldByWeight; p.IsActive = req.IsActive; p.IsSoldOut = req.IsSoldOut; p.SortOrder = req.SortOrder;
            p.Barcodes = (req.Barcodes ?? new()).Select(b => b.Trim()).Where(b => b.Length > 0).Distinct().ToList();
            p.OutletIds = req.OutletIds ?? new();

            // Prices: upsert by id, remove missing.
            var incoming = req.Prices ?? new();
            p.Prices.RemoveAll(existing => incoming.All(i => i.Id != existing.Id));
            foreach (var i in incoming)
            {
                var price = i.Id is null ? null : p.Prices.FirstOrDefault(x => x.Id == i.Id);
                if (price is null) { price = new Price { Product = p, ProductId = p.Id }; p.Prices.Add(price); }
                price.Level = i.Level; price.OutletId = i.OutletId; price.Amount = i.Amount;
                price.FromTime = i.FromTime; price.ToTime = i.ToTime; price.ValidFrom = i.ValidFrom; price.ValidTo = i.ValidTo;
            }

            // Modifier groups
            var groupIds = (req.ModifierGroupIds ?? new()).Distinct().ToList();
            var valid = await db.ModifierGroups.Where(g => g.CompanyId == companyId && groupIds.Contains(g.Id)).Select(g => g.Id).ToListAsync(ct);
            p.ModifierGroups.RemoveAll(x => !valid.Contains(x.GroupId));
            var order = 0;
            foreach (var gid in groupIds.Where(valid.Contains))
            {
                var link = p.ModifierGroups.FirstOrDefault(x => x.GroupId == gid);
                if (link is null) p.ModifierGroups.Add(new ProductModifierGroup { Product = p, ProductId = p.Id, GroupId = gid, SortOrder = order });
                else link.SortOrder = order;
                order++;
            }
        }
    }

    // ---------- Modifier groups ----------
    private static void MapModifierGroups(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/catalogue/modifier-groups").WithTags("Catalogue");

        g.MapGet("/", async (CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var rows = await db.ModifierGroups.AsNoTracking().Include(x => x.Modifiers).Where(x => x.CompanyId == Company(user)).OrderBy(x => x.Name).ToListAsync(ct);
            return Results.Ok(rows.Select(x => ToDto(x)));
        }).RequireAuthorization(Permissions.CatalogueView);

        g.MapPost("/", async (SaveModifierGroupRequest req, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var grp = new ModifierGroup { CompanyId = Company(user) };
            var err = Apply(grp, req);
            if (err is not null) return Results.Problem(err, statusCode: 400);
            db.ModifierGroups.Add(grp);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/catalogue/modifier-groups/{grp.Id}", ToDto(grp));
        }).RequireAuthorization(Permissions.CatalogueManage);

        g.MapPut("/{id:guid}", async (Guid id, SaveModifierGroupRequest req, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var grp = await db.ModifierGroups.Include(x => x.Modifiers).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == Company(user), ct);
            if (grp is null) return Results.NotFound();
            var err = Apply(grp, req);
            if (err is not null) return Results.Problem(err, statusCode: 400);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(grp));
        }).RequireAuthorization(Permissions.CatalogueManage);

        g.MapDelete("/{id:guid}", async (Guid id, CatalogueDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var grp = await db.ModifierGroups.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == Company(user), ct);
            if (grp is null) return Results.NotFound();
            if (await db.ProductModifierGroups.AnyAsync(x => x.GroupId == id, ct)) return Results.Problem("Detach the group from its products first.", statusCode: 409);
            db.ModifierGroups.Remove(grp);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.CatalogueManage);

        static string? Apply(ModifierGroup grp, SaveModifierGroupRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return "Name is required.";
            if (req.MinSelect < 0 || req.MaxSelect < 1 || req.MinSelect > req.MaxSelect) return "Invalid min/max selection.";
            if (req.Modifiers.Count == 0) return "Add at least one option.";
            grp.Name = req.Name.Trim(); grp.MinSelect = req.MinSelect; grp.MaxSelect = req.MaxSelect; grp.IsActive = req.IsActive;
            grp.Modifiers.RemoveAll(m => req.Modifiers.All(i => i.Id != m.Id));
            foreach (var i in req.Modifiers)
            {
                var m = i.Id is null ? null : grp.Modifiers.FirstOrDefault(x => x.Id == i.Id);
                if (m is null) { m = new Modifier { Group = grp, GroupId = grp.Id }; grp.Modifiers.Add(m); }
                m.Name = i.Name.Trim(); m.PriceDelta = i.PriceDelta; m.IsActive = i.IsActive; m.SortOrder = i.SortOrder;
            }
            return null;
        }
    }

    // ---------- Snapshot for terminals ----------
    private static void MapSnapshot(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/catalogue/snapshot", async (Guid? outletId, HttpContext http, CatalogueDbContext db, ICurrentUser user, IOutletScope scope, CancellationToken ct) =>
        {
            var companyId = Company(user);
            var outlet = outletId ?? user.OutletId;
            if (await scope.RestrictedToAsync(ct) is { } only && (outlet is null || !only.Contains(outlet.Value)))
                outlet = only.Count > 0 ? only.OrderBy(x => x).First() : Guid.Empty;
            // A vendor's outlet sells only the vendor's own products, never the hotel's all-outlet menu.
            var vendorOutlet = outlet is { } vo && await scope.VendorForOutletAsync(vo, ct) is not null;
            var latest = await db.Products.Where(p => p.CompanyId == companyId).MaxAsync(p => (DateTimeOffset?)(p.UpdatedAt ?? p.CreatedAt), ct) ?? DateTimeOffset.MinValue;
            var latestCat = await db.Categories.Where(p => p.CompanyId == companyId).MaxAsync(p => (DateTimeOffset?)(p.UpdatedAt ?? p.CreatedAt), ct) ?? DateTimeOffset.MinValue;
            var latestMod = await db.ModifierGroups.Where(p => p.CompanyId == companyId).MaxAsync(p => (DateTimeOffset?)(p.UpdatedAt ?? p.CreatedAt), ct) ?? DateTimeOffset.MinValue;
            var version = new[] { latest, latestCat, latestMod }.Max().ToUnixTimeMilliseconds().ToString();
            var etag = $"\"{version}-{outlet}\"";
            if (http.Request.Headers.IfNoneMatch.ToString() == etag) return Results.StatusCode(StatusCodes.Status304NotModified);

            var categories = (await db.Categories.AsNoTracking().Where(c => c.CompanyId == companyId && c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct)).Select(c => ToDto(c, 0)).ToList();
            var products = (await Query(db).Where(p => p.CompanyId == companyId && p.IsActive).OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync(ct))
                .Where(p => outlet is null || (p.OutletIds.Count == 0 && !vendorOutlet) || p.OutletIds.Contains(outlet.Value)).Select(x => ToDto(x)).ToList();
            var groups = (await db.ModifierGroups.AsNoTracking().Include(x => x.Modifiers).Where(x => x.CompanyId == companyId && x.IsActive).ToListAsync(ct)).Select(x => ToDto(x)).ToList();
            http.Response.Headers.ETag = etag;
            return Results.Ok(new CatalogueSnapshotDto(version, categories, products, groups));
        }).RequireAuthorization(Permissions.PosSell).WithTags("Catalogue");
    }

    // ---------- helpers ----------
    private static IQueryable<Product> Query(CatalogueDbContext db, bool tracking = false)
    {
        var q = db.Products.Include(p => p.Category).Include(p => p.Prices).Include(p => p.ModifierGroups).AsQueryable();
        return tracking ? q : q.AsNoTracking();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();

    internal static CategoryDto ToDto(Category c, int count) => new(c.Id, c.Name, c.ParentId, c.Station, c.Color, c.ImageUrl, c.SortOrder, c.IsActive, count);
    internal static ProductDto ToDto(Product p) => new(p.Id, p.Sku, p.Name, p.ShortName, p.Kind, p.CategoryId, p.Category?.Name ?? string.Empty, p.Description, p.ImageUrl,
        p.Station ?? p.Category?.Station, p.TrackStock, p.TaxExempt, p.IsActive, p.IsSoldOut, p.SortOrder, p.Barcodes, p.OutletIds,
        p.Prices.OrderBy(x => x.Level).Select(x => new PriceDto(x.Id, x.Level, x.OutletId, x.Amount, x.FromTime, x.ToTime, x.ValidFrom, x.ValidTo)).ToList(),
        p.ModifierGroups.OrderBy(x => x.SortOrder).Select(x => x.GroupId).ToList(), p.SoldByWeight);
    internal static ModifierGroupDto ToDto(ModifierGroup g) => new(g.Id, g.Name, g.MinSelect, g.MaxSelect, g.IsActive,
        g.Modifiers.OrderBy(m => m.SortOrder).ThenBy(m => m.Name).Select(m => new ModifierDto(m.Id, m.Name, m.PriceDelta, m.IsActive, m.SortOrder)).ToList());
}
