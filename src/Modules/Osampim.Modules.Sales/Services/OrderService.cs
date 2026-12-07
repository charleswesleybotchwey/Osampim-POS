using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Events;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Sales.Services;

public sealed class OrderService
{
    private readonly SalesDbContext _db;
    private readonly ICatalogueReader _catalogue;
    private readonly ITaxDirectory _taxes;
    private readonly ISettingsReader _settings;
    private readonly INumberSequences _numbers;
    private readonly ITerminalDirectory _terminals;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;

    public OrderService(SalesDbContext db, ICatalogueReader catalogue, ITaxDirectory taxes, ISettingsReader settings, INumberSequences numbers,
        ITerminalDirectory terminals, ICurrentUser user, IClock clock)
    {
        _db = db; _catalogue = catalogue; _taxes = taxes; _settings = settings; _numbers = numbers; _terminals = terminals; _user = user; _clock = clock;
    }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    public async Task<Result<OrderDto>> UpsertAsync(Guid id, UpsertOrderRequest req, CancellationToken ct)
    {
        var outletId = req.OutletId ?? _user.OutletId;
        if (outletId is null) return Error.Validation("An outlet is required (register this device as a terminal or pass outletId).");
        if (_user.OutletId is not null && outletId != _user.OutletId) return Error.Forbidden("This terminal sells only in its own outlet.");
        if (req.Lines is null || req.Lines.Count == 0) return Error.Validation("An order needs at least one line.");
        if (req.PriceLevel != PriceLevel.Regular && !_user.Has(Permissions.PosPriceLevel)) return Error.Forbidden("You are not allowed to change the price level.");
        var hasDiscount = req.DiscountType != DiscountType.None && req.DiscountValue > 0 || req.Lines.Any(l => l.DiscountType != DiscountType.None && l.DiscountValue > 0);
        if (hasDiscount && !_user.Has(Permissions.PosDiscount)) return Error.Forbidden("You are not allowed to give discounts.");
        if (hasDiscount && string.IsNullOrWhiteSpace(req.DiscountReason) && req.DiscountType != DiscountType.None) return Error.Validation("A reason is required for the discount.");

        var order = await _db.Orders.Include(o => o.Lines).ThenInclude(l => l.Modifiers).Include(o => o.Payments).FirstOrDefaultAsync(o => o.Id == id, ct);
        var isNew = order is null;
        if (order is not null)
        {
            if (order.CompanyId != CompanyId) return Error.NotFound("Order");
            if (order.Status is OrderStatus.Closed or OrderStatus.Void) return Error.Conflict($"Order {order.Number} is already {order.Status.ToString().ToLowerInvariant()}.");
            if (req.Version is not null && req.Version != order.Version) return Error.Conflict("The order was changed on another terminal. Reload it and try again.");
            if (order.Payments.Any(p => p.Status == PaymentStatus.Confirmed) && order.PriceLevel != req.PriceLevel) return Error.Conflict("Price level cannot change after a payment.");
        }

        var branchId = _user.BranchId;
        if (branchId is null)
        {
            var t = _user.TerminalId is null ? null : await _terminals.FindByIdAsync(_user.TerminalId.Value, ct);
            branchId = t?.BranchId;
        }
        if (branchId is null) return Error.Validation("No branch in session.");

        var now = _clock.UtcNow;
        var pricing = await _catalogue.GetPricingAsync(req.Lines.Select(l => l.ProductId), CompanyId, outletId.Value, req.PriceLevel, now, ct);

        if (order is null)
        {
            order = new Order(id)
            {
                CompanyId = CompanyId, BranchId = branchId.Value, OutletId = outletId.Value, TerminalId = _user.TerminalId,
                Number = await _numbers.NextAsync(branchId.Value, "ORD", "ORD", ct), OpenedAt = req.OpenedAt ?? now, WaiterId = _user.UserId
            };
            _db.Orders.Add(order); // client-generated id keeps offline replays idempotent
        }

        order.LocalNumber = req.LocalNumber ?? order.LocalNumber;
        order.Type = req.Type; order.PriceLevel = req.PriceLevel; order.CustomerName = req.CustomerName; order.CustomerId = req.CustomerId;
        order.TableId = req.TableId; order.TableName = req.TableName; order.Covers = req.Covers; order.Notes = req.Notes;
        order.DiscountType = req.DiscountType; order.DiscountValue = req.DiscountValue; order.DiscountReason = req.DiscountReason;
        if (order.Status == OrderStatus.Held) order.Status = OrderStatus.Open;

        // Lines: upsert by client id, remove missing. Existing lines keep their captured price unless the product/qty changed level.
        order.Lines.RemoveAll(l => req.Lines.All(r => r.Id != l.Id));
        var sort = 0;
        foreach (var r in req.Lines)
        {
            if (r.Qty <= 0 && !r.IsVoided) return Error.Validation("Quantity must be greater than zero.");
            if (!pricing.TryGetValue(r.ProductId, out var p)) return Error.Validation($"Product {r.ProductId} is not sold in this outlet.");
            if (!p.IsActive && !order.Lines.Any(l => l.Id == r.Id)) return Error.Validation($"{p.Name} is sold out or inactive.");

            var line = order.Lines.FirstOrDefault(l => l.Id == r.Id);
            if (line is null)
            {
                line = new OrderLine(r.Id) { Order = order, OrderId = order.Id, ProductId = p.ProductId, UnitPrice = p.UnitPrice, PriceLevel = p.LevelUsed };
                order.Lines.Add(line);
            }
            else if (line.ProductId != p.ProductId) return Error.Validation("A line's product cannot change; remove it and add a new line.");

            line.Sku = p.Sku; line.Name = p.Name; line.CategoryId = p.CategoryId; line.Station = p.Station; line.TaxExempt = p.TaxExempt; line.TrackStock = p.TrackStock;
            line.Qty = r.Qty; line.Notes = r.Notes; line.SortOrder = sort++;
            line.DiscountType = r.DiscountType; line.DiscountValue = r.DiscountValue;
            if (r.IsVoided && !line.IsVoided)
            {
                if (!_user.Has(Permissions.PosVoid)) return Error.Forbidden("You are not allowed to void lines.");
                if (string.IsNullOrWhiteSpace(r.VoidReason)) return Error.Validation("A reason is required to void a line.");
                line.IsVoided = true; line.VoidReason = r.VoidReason;
            }

            // Modifiers (validated against the product's groups)
            var wanted = (r.ModifierIds ?? new()).ToList();
            var options = p.Modifiers.ToDictionary(m => m.ModifierId);
            if (wanted.Any(w => !options.ContainsKey(w))) return Error.Validation($"Invalid option for {p.Name}.");
            line.Modifiers.RemoveAll(m => !wanted.Contains(m.ModifierId));
            foreach (var w in wanted.Where(w => line.Modifiers.All(m => m.ModifierId != w)))
                line.Modifiers.Add(new OrderLineModifier { OrderLine = line, OrderLineId = line.Id, ModifierId = w, Name = options[w].Name, PriceDelta = options[w].PriceDelta });
            line.ModifiersTotal = line.Modifiers.Sum(m => m.PriceDelta);
        }

        await RecalculateAsync(order, ct);
        order.Version++;
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    public async Task<Result<OrderDto>> HoldAsync(Guid id, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status != OrderStatus.Open) return Error.Conflict("Only open orders can be held.");
        order.Status = OrderStatus.Held; order.Version++;
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    public async Task<Result<OrderDto>> ResumeAsync(Guid id, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status != OrderStatus.Held) return Error.Conflict("Only held orders can be resumed.");
        order.Status = OrderStatus.Open; order.Version++;
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    public async Task<Result<OrderDto>> VoidAsync(Guid id, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) return Error.Validation("A reason is required.");
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status is OrderStatus.Closed or OrderStatus.Void) return Error.Conflict("Closed orders are refunded, not voided.");
        if (order.Payments.Any(p => p.Status == PaymentStatus.Confirmed)) return Error.Conflict("Reverse the payments before voiding.");
        order.Status = OrderStatus.Void; order.VoidReason = reason.Trim(); order.VoidedBy = _user.UserId; order.ClosedAt = _clock.UtcNow; order.Version++;
        order.Raise(new OrderVoided(order.Id, order.CompanyId, order.BranchId, order.OutletId, order.Number, order.VoidReason));
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    public async Task<Result<OrderDto>> PayAsync(Guid id, PayOrderRequest req, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status == OrderStatus.Void) return Error.Conflict("The order is void.");
        if (order.Status == OrderStatus.Closed)
        {
            // Idempotent replay: all payments already known → return current state.
            if (req.Payments.All(p => order.Payments.Any(x => x.Id == p.Id))) return ToDto(order);
            return Error.Conflict($"Order {order.Number} is already closed.");
        }
        if (order.Lines.All(l => l.IsVoided)) return Error.Validation("The order has no lines.");

        var now = _clock.UtcNow;
        foreach (var p in req.Payments)
        {
            if (order.Payments.Any(x => x.Id == p.Id)) continue; // replay
            if (p.Amount <= 0) return Error.Validation("Payment amount must be positive.");
            switch (p.Method)
            {
                case PaymentMethod.Complimentary when !_user.Has(Permissions.PosComplimentary):
                    return Error.Forbidden("You are not allowed to mark bills complimentary.");
                case PaymentMethod.Complimentary when string.IsNullOrWhiteSpace(p.Note):
                    return Error.Validation("A reason is required for a complimentary bill.");
                case PaymentMethod.MobileMoney or PaymentMethod.Card or PaymentMethod.BankTransfer when string.IsNullOrWhiteSpace(p.Reference):
                    return Error.Validation($"{p.Method} payments need the transaction reference.");
                case PaymentMethod.RoomCharge or PaymentMethod.Voucher or PaymentMethod.CustomerCredit:
                    return Error.Validation($"{p.Method} is enabled in a later sprint.");
            }
            var payment = new Payment(p.Id)
            {
                CompanyId = order.CompanyId, BranchId = order.BranchId, Order = order, OrderId = order.Id, Method = p.Method, Amount = OrderCalculator.R2(p.Amount),
                Tendered = p.Method == PaymentMethod.Cash ? p.Tendered : null, Reference = p.Reference?.Trim(), Provider = p.Provider, Note = p.Note,
                ReceivedBy = _user.UserId, VerifiedBy = p.Method == PaymentMethod.Cash ? null : _user.UserId, ReceivedAt = now, TerminalId = _user.TerminalId,
                Status = PaymentStatus.Confirmed
            };
            order.Payments.Add(payment);
        }

        var paid = order.Payments.Where(x => x.Status == PaymentStatus.Confirmed).Sum(x => x.Amount);
        if (paid > order.Total + 0.005m)
        {
            // Over-payment is only meaningful for cash (change); cap the cash payment and record change.
            var cash = order.Payments.LastOrDefault(x => x.Method == PaymentMethod.Cash && x.Status == PaymentStatus.Confirmed);
            if (cash is null) return Error.Validation("Payments exceed the bill total.");
            var excess = OrderCalculator.R2(paid - order.Total);
            cash.Tendered ??= cash.Amount;
            cash.Amount = OrderCalculator.R2(cash.Amount - excess);
            cash.Change = OrderCalculator.R2((cash.Tendered ?? cash.Amount) - cash.Amount);
            paid = order.Total;
        }
        order.AmountPaid = OrderCalculator.R2(paid);
        order.ChangeDue = order.Payments.Where(x => x.Change is > 0).Sum(x => x.Change!.Value);

        if (order.AmountPaid >= order.Total)
        {
            order.Status = OrderStatus.Closed; order.ClosedAt = now; order.CashierId = _user.UserId;
            order.Raise(new OrderClosed(order.Id, order.CompanyId, order.BranchId, order.OutletId, order.Number, order.Total, order.TaxTotal, now,
                order.Lines.Where(l => !l.IsVoided).Select(l => new OrderClosedLine(l.ProductId, l.Sku, l.Qty, l.LineTotal, l.TrackStock, l.Modifiers.Select(m => m.ModifierId).ToList())).ToList()));
        }
        order.Version++;
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    public async Task<ReceiptDto?> ReceiptAsync(Guid id, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct, tracking: false);
        if (order is null) return null;
        var settings = await _settings.GetAllAsync(order.BranchId, ct);
        settings.TryGetValue("receipt.header", out var header);
        settings.TryGetValue("receipt.footer", out var footer);
        var width = settings.TryGetValue("receipt.paper_width_mm", out var w) && int.TryParse(w, out var mm) ? mm : 80;
        return new ReceiptDto(ToDto(order), header ?? string.Empty, footer ?? string.Empty, width, "GHS");
    }

    public async Task<OrderDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct, tracking: false);
        return order is null ? null : ToDto(order);
    }

    public async Task<PagedResult<OrderSummaryDto>> ListAsync(Guid? outletId, OrderStatus? status, DateTimeOffset? from, DateTimeOffset? to, string? search, PageRequest pr, CancellationToken ct)
    {
        var q = _db.Orders.AsNoTracking().Where(o => o.CompanyId == CompanyId);
        var outlet = outletId ?? _user.OutletId;
        if (outlet is not null) q = q.Where(o => o.OutletId == outlet);
        else if (_user.BranchId is not null) q = q.Where(o => o.BranchId == _user.BranchId);
        if (status is not null) q = q.Where(o => o.Status == status);
        if (from is not null) q = q.Where(o => o.OpenedAt >= from);
        if (to is not null) q = q.Where(o => o.OpenedAt <= to);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search.Trim()}%";
            q = q.Where(o => EF.Functions.ILike(o.Number, like) || (o.LocalNumber != null && EF.Functions.ILike(o.LocalNumber, like)) || (o.CustomerName != null && EF.Functions.ILike(o.CustomerName, like)));
        }
        var total = await q.LongCountAsync(ct);
        var items = await q.OrderByDescending(o => o.OpenedAt).Skip(pr.Skip).Take(pr.Take)
            .Select(o => new OrderSummaryDto(o.Id, o.Number, o.LocalNumber, o.Type, o.Status, o.CustomerName, o.TableName, o.Lines.Count(l => !l.IsVoided), o.Total, o.AmountPaid, o.OpenedAt, o.ClosedAt, o.CashierId))
            .ToListAsync(ct);
        return new PagedResult<OrderSummaryDto>(items, pr.Page, pr.Take, total);
    }

    // ---- helpers ----

    private Task<Order?> LoadAsync(Guid id, CancellationToken ct, bool tracking = true)
    {
        var q = _db.Orders.Include(o => o.Lines).ThenInclude(l => l.Modifiers).Include(o => o.Payments).Where(o => o.Id == id && o.CompanyId == CompanyId);
        return (tracking ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
    }

    private async Task RecalculateAsync(Order order, CancellationToken ct)
    {
        var taxes = await _taxes.GetActiveAsync(order.CompanyId, ct);
        var inclusive = !string.Equals(await _settings.GetAsync(order.BranchId, "pos.prices_include_tax", ct), "false", StringComparison.OrdinalIgnoreCase);
        var scSetting = await _settings.GetAsync(order.BranchId, "pos.service_charge_percent", ct);
        var serviceCharge = order.Type is OrderType.DineIn or OrderType.RoomService && decimal.TryParse(scSetting, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var pct) ? pct / 100m : 0m;
        OrderCalculator.Compute(order, taxes, inclusive, serviceCharge);
    }

    public static OrderDto ToDto(Order o) => new(o.Id, o.Number, o.LocalNumber, o.BranchId, o.OutletId, o.TerminalId, o.Type, o.Status, o.PriceLevel, o.CustomerName, o.CustomerId,
        o.TableId, o.TableName, o.Covers, o.WaiterId, o.CashierId, o.Notes, o.DiscountType, o.DiscountValue, o.DiscountReason, o.Subtotal, o.DiscountAmount,
        o.ServiceChargeRate, o.ServiceChargeAmount, o.TaxTotal, o.PricesIncludeTax, o.Total,
        JsonSerializer.Deserialize<List<TaxLineDto>>(o.TaxLinesJson, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new(),
        o.AmountPaid, o.ChangeDue, o.Balance, o.OpenedAt, o.ClosedAt, o.VoidReason, o.Version,
        o.Lines.OrderBy(l => l.SortOrder).Select(l => new OrderLineDto(l.Id, l.ProductId, l.Sku, l.Name, l.Station, l.Qty, l.UnitPrice, l.PriceLevel, l.ModifiersTotal,
            l.DiscountType, l.DiscountValue, l.DiscountAmount, l.LineTotal, l.TaxExempt, l.Notes, l.SortOrder, l.IsVoided, l.VoidReason,
            l.Modifiers.Select(m => new OrderLineModifierDto(m.ModifierId, m.Name, m.PriceDelta)).ToList())).ToList(),
        o.Payments.OrderBy(p => p.ReceivedAt).Select(p => new PaymentDto(p.Id, p.Method, p.Amount, p.Tendered, p.Change, p.Status, p.Reference, p.Provider, p.Note, p.ReceivedBy, p.ReceivedAt, p.ReversalOfId)).ToList());
}
