using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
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
    private readonly CashSessionService _sessions;
    private readonly IOperationClock _op;
    private readonly IRoomChargeDirectory _rooms;
    private readonly IBranchDirectory _branches;
    private readonly IStockAvailability _stock;
    private readonly KitchenService _kitchen;
    private readonly IOutletScope _scope;
    private readonly Osampim.Modules.Crm.Contracts.ICoupons _coupons;
    private readonly Osampim.Modules.Crm.Contracts.ILoyaltyWallet _wallet;
    private readonly IGatewayCharges _gateway;
    private readonly IFiscalReceipts _fiscal;
    private readonly IUserDirectory _users;

    public OrderService(SalesDbContext db, ICatalogueReader catalogue, ITaxDirectory taxes, ISettingsReader settings, INumberSequences numbers,
        ITerminalDirectory terminals, ICurrentUser user, IClock clock, CashSessionService sessions, IOperationClock op,
        IRoomChargeDirectory rooms, IBranchDirectory branches, IStockAvailability stock, KitchenService kitchen, IOutletScope scope,
        Osampim.Modules.Crm.Contracts.ICoupons coupons, Osampim.Modules.Crm.Contracts.ILoyaltyWallet wallet, IGatewayCharges gateway, IFiscalReceipts fiscal, IUserDirectory users)
    {
        _scope = scope; _coupons = coupons; _wallet = wallet; _gateway = gateway; _fiscal = fiscal; _users = users;
        _db = db; _catalogue = catalogue; _taxes = taxes; _settings = settings; _numbers = numbers; _terminals = terminals; _user = user; _clock = clock; _sessions = sessions; _op = op; _rooms = rooms; _branches = branches; _stock = stock; _kitchen = kitchen;
    }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    public async Task<Result<OrderDto>> UpsertAsync(Guid id, UpsertOrderRequest req, CancellationToken ct)
    {
        var outletId = req.OutletId ?? _user.OutletId;
        if (outletId is null && await _scope.RestrictedToAsync(ct) is { Count: 1 } single) outletId = single.First();   // a vendor's own outlet
        if (outletId is null) return Error.Validation("An outlet is required (register this device as a terminal or pass outletId).");
        if (_user.OutletId is not null && outletId != _user.OutletId) return Error.Forbidden("This terminal sells only in its own outlet.");
        if (await _scope.RestrictedToAsync(ct) is { } only && !only.Contains(outletId.Value)) return Error.Forbidden("You can sell only in your own outlet.");
        if (req.Lines is null || req.Lines.Count == 0) return Error.Validation("An order needs at least one line.");

        if (req.IsQuotation && !_user.Has(Permissions.PosQuotations)) return Error.Forbidden("You are not allowed to create quotations.");
        // Line discounts are checked line by line below: lines carrying a happy-hour price or a comp keep them without the discount right.
        // A coupon sets the bill discount itself (checked by CRM), so it needs no discount right.
        var coupon = string.IsNullOrWhiteSpace(req.CouponCode) ? null : req.CouponCode.Trim().ToUpperInvariant().Replace(" ", "");
        var hasDiscount = coupon is null && req.DiscountType != DiscountType.None && req.DiscountValue > 0;
        if (req.Type == OrderType.Tab)
        {
            if (!_user.Has(Permissions.BarTabs)) return Error.Forbidden("You are not allowed to run tabs.");
            if (string.IsNullOrWhiteSpace(req.CustomerName)) return Error.Validation("A tab needs the guest's name.");
        }
        if (hasDiscount && string.IsNullOrWhiteSpace(req.DiscountReason) && req.DiscountType != DiscountType.None) return Error.Validation("A reason is required for the discount.");

        var order = await _db.Orders.Include(o => o.Lines).ThenInclude(l => l.Modifiers).Include(o => o.Payments).Include(o => o.Refunds).ThenInclude(r => r.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        // Rights are needed to set a price level or a bill discount, not to keep one a supervisor already gave (e.g. adding a QR order to the bill).
        var levelChanged = req.PriceLevel != (order?.PriceLevel ?? PriceLevel.Regular);
        if (req.PriceLevel != PriceLevel.Regular && levelChanged && !_user.Has(Permissions.PosPriceLevel)) return Error.Forbidden("You are not allowed to change the price level.");
        var discountChanged = order is null || order.DiscountType != req.DiscountType || order.DiscountValue != req.DiscountValue || order.CouponCode is not null;
        if (hasDiscount && discountChanged && !_user.Has(Permissions.PosDiscount)) return Error.Forbidden("You are not allowed to give discounts.");
        if (order is not null)
        {
            if (order.CompanyId != CompanyId) return Error.NotFound("Order");
            if (order.Status is OrderStatus.Closed or OrderStatus.Void) return Error.Conflict($"Order {order.Number} is already {order.Status.ToString().ToLowerInvariant()}.");
            if (order.Status == OrderStatus.Quotation && !req.IsQuotation) return Error.Conflict("Convert the quotation to a sale first.");
            if (order.Status != OrderStatus.Quotation && req.IsQuotation) return Error.Conflict("An order cannot be turned into a quotation.");
            if (req.Version is not null && req.Version != order.Version) return Error.Conflict("The order was changed on another terminal. Reload it and try again.");
            if (order.Payments.Any(p => p.Status == PaymentStatus.Confirmed) && order.PriceLevel != req.PriceLevel) return Error.Conflict("Price level cannot change after a payment.");
        }

        var branchId = _user.BranchId;
        if (branchId is null)
        {
            var t = _user.TerminalId is null ? null : await _terminals.FindByIdAsync(_user.TerminalId.Value, ct);
            branchId = t?.BranchId;
        }
        // Head-office users without a home branch sell in the outlet they name: its branch applies.
        branchId ??= (await _branches.ListOutletsAsync(null, ct)).FirstOrDefault(o => o.OutletId == outletId)?.BranchId;
        if (branchId is null) return Error.Validation("No branch in session.");

        // Prices are taken as of the capture time, so an offline sale keeps the price the customer saw.
        var now = _op.UtcNow;
        var pricing = await _catalogue.GetPricingAsync(req.Lines.Select(l => l.ProductId), CompanyId, outletId.Value, req.PriceLevel, now, ct);

        if (order is null)
        {
            order = new Order(id)
            {
                CompanyId = CompanyId, BranchId = branchId.Value, OutletId = outletId.Value, TerminalId = _user.TerminalId,
                Number = req.IsQuotation ? await _numbers.NextAsync(branchId.Value, "QUO", "QUO", ct) : await _numbers.NextAsync(branchId.Value, "ORD", "ORD", ct),
                OpenedAt = req.OpenedAt ?? now, WaiterId = _user.UserId, Status = req.IsQuotation ? OrderStatus.Quotation : OrderStatus.Open
            };
            _db.Orders.Add(order); // client-generated id keeps offline replays idempotent
        }

        if (_op.CapturedOfflineAt is { } capturedAt) order.CapturedOfflineAt ??= capturedAt;
        order.LocalNumber = req.LocalNumber ?? order.LocalNumber;
        order.Type = req.Type; order.PriceLevel = req.PriceLevel; order.CustomerName = req.CustomerName; order.CustomerId = req.CustomerId;
        if (req.TableId is { } tableId && tableId != order.TableId)
        {
            var table = await _db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId && t.CompanyId == CompanyId && t.IsActive, ct);
            if (table is null) return Error.Validation("That table does not exist.");
            if (table.OutletId != order.OutletId) return Error.Validation($"Table {table.Name} belongs to another outlet.");
            order.TableName = table.Name;
            table.NeedsClearing = false;
            if (order.Version == 0 && table.WaiterId is not null && req.WaiterId is null) order.WaiterId = table.WaiterId; // the table's section waiter
        }
        else if (req.TableId is null) order.TableName = req.TableName;
        order.TableId = req.TableId; order.Covers = Math.Max(0, req.Covers); order.Notes = req.Notes;
        if (req.WaiterId is { } waiterId && waiterId != order.WaiterId)
        {
            if (waiterId != _user.UserId && !_user.Has(Permissions.TablesManage) && order.Version > 0) return Error.Forbidden("Only a supervisor can give a bill to another waiter.");
            order.WaiterId = waiterId;
        }
        order.CustomerPhone = req.CustomerPhone?.Trim(); order.DeliveryAddress = req.DeliveryAddress?.Trim(); order.RoomNumber = req.RoomNumber?.Trim();
        if (req.Type == OrderType.Delivery && order.DeliveryStatus == DeliveryStatus.None) order.DeliveryStatus = DeliveryStatus.Pending;
        if (req.Type != OrderType.Delivery) order.DeliveryStatus = DeliveryStatus.None;
        order.DiscountType = req.DiscountType; order.DiscountValue = req.DiscountValue; order.DiscountReason = req.DiscountReason;
        if (req.Type == OrderType.Tab) order.TabLimit = req.TabLimit is > 0 ? req.TabLimit : null; else order.TabLimit = null;
        if (order.Status == OrderStatus.Held) order.Status = OrderStatus.Open;
        if (req.IsQuotation) order.QuoteValidUntil = req.QuoteValidUntil ?? DateOnly.FromDateTime(now.DateTime).AddDays(14);

        // Lines: upsert by client id, remove missing. Existing lines keep their captured price unless the product/qty changed level.
        var removedSent = order.Lines.FirstOrDefault(l => l.SentQty > 0 && !l.IsVoided && req.Lines.All(r => r.Id != l.Id));
        if (removedSent is not null) return Error.Conflict($"{removedSent.Name} was sent to the {removedSent.Station}; void it with a reason instead of removing it.");
        // Voided lines stay on the order for the audit trail; the till drops them from its cart once saved.
        order.Lines.RemoveAll(l => !l.IsVoided && req.Lines.All(r => r.Id != l.Id));
        var local = TimeZoneInfo.ConvertTime(now, _clock.TimeZone).DateTime;
        var happyHours = await _db.HappyHours.AsNoTracking().Where(h => h.CompanyId == CompanyId && h.IsActive && h.DeletedAt == null && (h.OutletId == null || h.OutletId == order.OutletId)).ToListAsync(ct);
        var sort = 0;
        foreach (var r in req.Lines)
        {
            if (r.Qty <= 0 && !r.IsVoided) return Error.Validation("Quantity must be greater than zero.");
            if (!pricing.TryGetValue(r.ProductId, out var p)) return Error.Validation($"Product {r.ProductId} is not sold in this outlet.");
            if (!p.IsActive && !order.Lines.Any(l => l.Id == r.Id)) return Error.Validation($"{p.Name} is sold out or inactive.");

            var line = order.Lines.FirstOrDefault(l => l.Id == r.Id);
            var isNew = line is null;
            if (line is null)
            {
                line = new OrderLine(r.Id) { Order = order, OrderId = order.Id, ProductId = p.ProductId, UnitPrice = p.UnitPrice, PriceLevel = p.LevelUsed };
                order.Lines.Add(line);
                // Happy hour: priced when the item is rung up (an offline sale uses the time it was captured).
                var hh = happyHours.FirstOrDefault(h => KitchenMath.HappyHourApplies(h.Days, h.StartTime, h.EndTime, h.CategoryIds, local, p.CategoryId));
                if (hh is not null && r.DiscountType == DiscountType.None) { line.PromoName = hh.Name; line.DiscountType = DiscountType.Percent; line.DiscountValue = hh.DiscountPct; }
            }
            else if (line.ProductId != p.ProductId) return Error.Validation("A line's product cannot change; remove it and add a new line.");

            line.Sku = p.Sku; line.Name = p.Name; line.CategoryId = p.CategoryId; line.Station = p.Station; line.TaxExempt = p.TaxExempt; line.TrackStock = p.TrackStock;
            if (r.Qty < line.SentQty && !r.IsVoided && !_user.Has(Permissions.PosVoid)) return Error.Forbidden($"{p.Name} was already sent to the {line.Station}; only a supervisor can reduce it.");
            line.Qty = r.Qty; line.Notes = r.Notes; line.SortOrder = sort++;
            if (line.CompReason is not null) { line.DiscountType = DiscountType.Percent; line.DiscountValue = 100m; }
            else if (line.PromoName is not null && (r.DiscountType == DiscountType.None || (r.DiscountType == line.DiscountType && r.DiscountValue == line.DiscountValue))) { /* keep the promotion */ }
            else
            {
                var changed = r.DiscountType != DiscountType.None && r.DiscountValue > 0 && (isNew || r.DiscountType != line.DiscountType || r.DiscountValue != line.DiscountValue);
                if (changed && !_user.Has(Permissions.PosDiscount)) return Error.Forbidden("You are not allowed to give discounts.");
                line.DiscountType = r.DiscountType; line.DiscountValue = r.DiscountValue; line.PromoName = null;
            }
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

        if (_op.CapturedOfflineAt is null && !req.IsQuotation && await SettingOnAsync(order.BranchId, "pos.block_unavailable", false, ct)
            && await ShortageAsync(order, ct) is { } shortage) return shortage;

        order.CouponCode = coupon;
        if (coupon is not null)
        {
            if (req.IsQuotation) return Error.Validation("Coupons are used on sales, not quotations.");
            order.DiscountType = DiscountType.None; order.DiscountValue = 0;
            await RecalculateAsync(order, ct);
            var quote = await _coupons.QuoteAsync(CompanyId, coupon, order.CustomerId, order.Subtotal, order.Id, ct);
            if (!quote.IsSuccess) return quote.Error;
            order.DiscountType = DiscountType.Amount; order.DiscountValue = quote.Value.Discount;
            order.DiscountReason = $"Coupon {quote.Value.Code}: {quote.Value.Description}";
            if (order.DiscountReason.Length > 256) order.DiscountReason = order.DiscountReason[..256];
        }
        await RecalculateAsync(order, ct);
        if (order.Type == OrderType.Tab && order.TabLimit is { } limit && order.Total > limit + 0.004m && _op.CapturedOfflineAt is null)
            return Error.Conflict($"The tab would reach {order.Total:N2}, over its limit of {limit:N2}. Settle part of it or raise the limit.");
        // Items voided or reduced after they reached the kitchen: tell the kitchen now, not at the next send.
        var cancels = await _kitchen.QueueAsync(order, false, ct, cancelsOnly: true);
        order.Version++;
        await _db.SaveChangesAsync(ct);
        await _kitchen.PublishAsync(cancels, ct);
        return ToDto(order);
    }

    private async Task<bool> SettingOnAsync(Guid branchId, string key, bool fallback, CancellationToken ct)
    {
        var v = await _settings.GetAsync(branchId, key, ct);
        return v is null ? fallback : string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Refuses quantities beyond the stock left at the outlet (other open bills count as already sold). Offline replays are never refused: the food was served.</summary>
    private async Task<Error?> ShortageAsync(Order order, CancellationToken ct)
    {
        var lines = order.Lines.Where(l => !l.IsVoided).ToList();
        if (lines.Count == 0) return null;
        var portions = await AvailabilityAsync(order.OutletId, order.BranchId, lines.Select(l => l.ProductId).Distinct().ToList(), order.Id, ct);
        foreach (var g in lines.GroupBy(l => l.ProductId))
            if (portions.TryGetValue(g.Key, out var left) && g.Sum(l => l.Qty) > left)
                return Error.Conflict($"Only {left:0.##} {g.First().Name} left in stock.");
        return null;
    }

    /// <summary>Portions left per stock-tracked product for an outlet, after the other open bills of the outlet.</summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> AvailabilityAsync(Guid outletId, Guid branchId, IReadOnlyList<Guid> productIds, Guid? excludeOrderId, CancellationToken ct)
    {
        var open = await _db.OrderLines.AsNoTracking()
            .Where(l => !l.IsVoided && l.Order.OutletId == outletId && (l.Order.Status == OrderStatus.Open || l.Order.Status == OrderStatus.Held) && l.OrderId != excludeOrderId)
            .Select(l => new { l.ProductId, l.Qty, Mods = l.Modifiers.Select(m => m.ModifierId).ToList() }).ToListAsync(ct);
        return await _stock.PortionsAsync(CompanyId, branchId, outletId, productIds,
            open.Select(o => new PendingSale(o.ProductId, o.Qty, o.Mods)).ToList(), ct);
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
        order.Status = OrderStatus.Void; order.VoidReason = reason.Trim(); order.VoidedBy = _user.UserId; order.ClosedAt = _op.UtcNow; order.Version++;
        var cancels = await _kitchen.QueueAsync(order, false, ct);
        order.Raise(new OrderVoided(order.Id, order.CompanyId, order.BranchId, order.OutletId, order.Number, order.VoidReason));
        await _db.SaveChangesAsync(ct);
        await _kitchen.PublishAsync(cancels, ct);
        return ToDto(order);
    }

    public async Task<Result<OrderDto>> PayAsync(Guid id, PayOrderRequest req, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status == OrderStatus.Void) return Error.Conflict("The order is void.");
        if (_op.CapturedOfflineAt is { } capturedAt) order.CapturedOfflineAt ??= capturedAt;
        if (order.Status == OrderStatus.Closed)
        {
            // Idempotent replay: all payments already known → return current state.
            if (req.Payments.All(p => order.Payments.Any(x => x.Id == p.Id))) return ToDto(order);
            return Error.Conflict($"Order {order.Number} is already closed.");
        }
        if (order.Status == OrderStatus.Quotation) return Error.Conflict("Convert the quotation to a sale before taking payment.");
        if (order.Lines.All(l => l.IsVoided)) return Error.Validation("The order has no lines.");

        var now = _op.UtcNow;
        List<KitchenTicket> sent = new();
        var session = await _sessions.FindOpenAsync(tracking: false, ct);
        if (session is null && req.Payments.Any(p => p.Method == PaymentMethod.Cash && !order.Payments.Any(x => x.Id == p.Id)) && await _sessions.IsRequiredAsync(order.BranchId, ct))
            return Error.Conflict("Open a cash drawer session before taking cash.");
        // Points and vouchers are spent at once (CRM), so they may not go beyond what is still due.
        var stillDue = OrderCalculator.R2(order.Total - PaidAmount(order));
        var wallet = new List<Payment>();
        var viaGateway = new List<(Payment Payment, Guid ChargeId)>();
        foreach (var p in req.Payments)
        {
            if (order.Payments.Any(x => x.Id == p.Id)) continue; // replay
            if (p.GatewayChargeId is not null && p.Method is not (PaymentMethod.MobileMoney or PaymentMethod.Card))
                return Error.Validation("A gateway payment is mobile money or card.");
            // Sales captured offline are taken as recorded at the time: the gateway could not be reached then.
            if (p.GatewayChargeId is null && p.Method == PaymentMethod.MobileMoney && _op.CapturedOfflineAt is null && !await ManualMoMoAllowedAsync(order.BranchId, ct))
                return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
            if (p.Amount <= 0) return Error.Validation("Payment amount must be positive.");
            string? walletRef = null, walletNote = null;
            if (p.Method is PaymentMethod.Points or PaymentMethod.Voucher)
            {
                if (p.Tip > 0) return Error.Validation("Take the tip in cash, card or mobile money.");
                if (OrderCalculator.R2(p.Amount) > stillDue + 0.004m) return Error.Validation($"Only GH₵{stillDue:N2} is due; {(p.Method == PaymentMethod.Points ? "points" : "a voucher")} cannot pay more.");
            }
            if (p.Tip < 0) return Error.Validation("A tip cannot be negative.");
            if (p.Tip > 0 && p.Method == PaymentMethod.Complimentary) return Error.Validation("A complimentary bill cannot carry a tip.");
            switch (p.Method)
            {
                case PaymentMethod.Complimentary when !_user.Has(Permissions.PosComplimentary):
                    return Error.Forbidden("You are not allowed to mark bills complimentary.");
                case PaymentMethod.Complimentary when string.IsNullOrWhiteSpace(p.Note):
                    return Error.Validation("A reason is required for a complimentary bill.");
                case PaymentMethod.MobileMoney or PaymentMethod.Card or PaymentMethod.BankTransfer when p.GatewayChargeId is null && string.IsNullOrWhiteSpace(p.Reference):
                    return Error.Validation($"{p.Method} payments need the transaction reference.");
                case PaymentMethod.RoomCharge:
                    if (p.FolioId is null) return Error.Validation("Choose the guest's room to charge.");
                    var target = await _rooms.FindAsync(order.CompanyId, p.FolioId.Value, ct);
                    if (target is null || target.BranchId != order.BranchId) return Error.Validation("That room is not in this hotel.");
                    if (!target.IsOpen) return Error.Conflict($"Room {target.RoomNumber} has checked out. Take another payment.");
                    if (!target.AllowCharges) return Error.Conflict($"Room {target.RoomNumber} is not allowed to charge to the room. Take another payment.");
                    if (!_user.Has(Permissions.PosRoomCharge)) return Error.Forbidden("You are not allowed to charge bills to rooms.");
                    break;
                case PaymentMethod.CustomerCredit:
                    return Error.Validation("Customer account (on credit) sales are not available yet; bill the company through the front desk.");
                case PaymentMethod.Voucher:
                    if (string.IsNullOrWhiteSpace(p.Reference)) return Error.Validation("Enter the voucher code.");
                    walletRef = CrmCode(p.Reference);
                    break;
                case PaymentMethod.Points:
                    if (order.CustomerId is null) return Error.Validation("Add the loyalty member to the bill to pay with points.");
                    break;
            }
            stillDue = OrderCalculator.R2(stillDue - p.Amount);
            var payment = new Payment(p.Id)
            {
                CompanyId = order.CompanyId, BranchId = order.BranchId, Order = order, OrderId = order.Id, Method = p.Method, Amount = OrderCalculator.R2(p.Amount),
                Tendered = p.Method == PaymentMethod.Cash ? p.Tendered : null, Reference = walletRef ?? p.Reference?.Trim(), Provider = p.Provider, Note = p.Note ?? walletNote,
                ReceivedBy = _user.UserId, VerifiedBy = p.Method == PaymentMethod.Cash ? null : _user.UserId, ReceivedAt = now, TerminalId = _user.TerminalId,
                Status = PaymentStatus.Confirmed, CashSessionId = session?.Id, FolioId = p.Method == PaymentMethod.RoomCharge ? p.FolioId : null, Tip = OrderCalculator.R2(p.Tip)
            };
            if (p.Method == PaymentMethod.RoomCharge && (await _rooms.FindAsync(order.CompanyId, p.FolioId!.Value, ct)) is { } room)
            {
                payment.Reference ??= $"Room {room.RoomNumber}";
                payment.Note ??= room.GuestName;
            }
            if (p.GatewayChargeId is { } chargeId) { payment.VerifiedBy = null; payment.Reference = null; viaGateway.Add((payment, chargeId)); }
            else if (p.Method == PaymentMethod.MobileMoney) payment.Note ??= "Verified by hand";
            order.Payments.Add(payment);
            if (p.Method is PaymentMethod.Points or PaymentMethod.Voucher) wallet.Add(payment);
        }

        var paid = PaidAmount(order);
        if (paid > order.Total + 0.005m)
        {
            // Over-payment is only meaningful for cash (change); cap the cash payment and record change.
            var cash = order.Payments.LastOrDefault(x => x.Method == PaymentMethod.Cash && x.Status == PaymentStatus.Confirmed);
            if (cash is null) return Error.Validation("Payments exceed the bill total.");
            var excess = OrderCalculator.R2(paid - order.Total);
            cash.Tendered ??= cash.Amount;
            cash.Amount = OrderCalculator.R2(cash.Amount - excess);
            cash.Change = OrderCalculator.R2(Math.Max(0m, (cash.Tendered ?? cash.Amount) - cash.Amount - cash.Tip));
            paid = order.Total;
        }
        // Gateway payments: the charge must be verified with the provider, for this bill and this amount (tip included), and not used before.
        var claimed = new List<(Guid ChargeId, Guid PaymentId)>();
        async Task ReleaseClaimsAsync() { foreach (var (c, pid) in claimed) await _gateway.ReleaseAsync(CompanyId, c, pid, ct); }
        foreach (var (payment, chargeId) in viaGateway)
        {
            var claim = await _gateway.ClaimAsync(CompanyId, chargeId, ChargePurposes.Order, order.Id, OrderCalculator.R2(payment.Amount + payment.Tip), payment.Id, ct);
            if (!claim.IsSuccess) { await ReleaseClaimsAsync(); return claim.Error; }
            claimed.Add((chargeId, payment.Id));
            payment.GatewayChargeId = chargeId;
            payment.Reference = claim.Value.Reference;
            payment.Provider = claim.Value.Network ?? claim.Value.Provider;
            payment.Note ??= $"Verified with {claim.Value.Provider}";
        }
        // Spend the points and vouchers last, once every payment has passed its checks; if one is refused, the others are given back.
        var spent = new List<Payment>();
        foreach (var w in wallet)
        {
            Result outcome;
            if (w.Method == PaymentMethod.Voucher)
            {
                var left = await _wallet.RedeemVoucherAsync(CompanyId, w.Reference!, w.Id, w.Amount, order.Number, ct);
                outcome = left.IsSuccess ? Result.Success() : Result.Failure(left.Error);
                if (left.IsSuccess) w.Note ??= $"GH₵{left.Value:N2} left on the voucher";
            }
            else
            {
                var used = await _wallet.RedeemPointsAsync(CompanyId, order.CustomerId!.Value, w.Id, w.Amount, order.Number, ct);
                outcome = used.IsSuccess ? Result.Success() : Result.Failure(used.Error);
                if (used.IsSuccess) { w.Reference = $"{used.Value.Points:N0} points"; w.Note ??= $"{used.Value.BalanceAfter:N0} points left"; }
            }
            if (!outcome.IsSuccess)
            {
                foreach (var done in spent)
                    if (done.Method == PaymentMethod.Points) await _wallet.ReversePointsAsync(CompanyId, done.Id, "Payment not completed", ct);
                    else await _wallet.ReverseVoucherAsync(CompanyId, done.Id, "Payment not completed", ct);
                await ReleaseClaimsAsync();
                return outcome.Error;
            }
            spent.Add(w);
        }
        order.AmountPaid = OrderCalculator.R2(paid);
        order.ChangeDue = order.Payments.Where(x => x.Change is > 0).Sum(x => x.Change!.Value);
        order.TipTotal = TipTotal(order);

        if (order.AmountPaid >= order.Total)
        {
            order.Status = OrderStatus.Closed; order.ClosedAt = now; order.CashierId = _user.UserId;
            // Quick-service bills paid before anyone pressed "send": the kitchen still gets them.
            if (await SettingOnAsync(order.BranchId, "kitchen.send_on_pay", true, ct)) sent = await _kitchen.QueueAsync(order, false, ct);
            await TableFreedAsync(order, ct);
            order.Raise(new OrderClosed(order.Id, order.CompanyId, order.BranchId, order.OutletId, order.Number, order.Total, order.TaxTotal, now,
                order.Lines.Where(l => !l.IsVoided).Select(l => new OrderClosedLine(l.ProductId, l.Sku, l.Qty, l.LineTotal, l.TrackStock, l.Modifiers.Select(m => m.ModifierId).ToList())).ToList(),
                await RoomChargesAsync(order, ct)));
            RaiseCustomerEvents(order, now);
        }
        order.Version++;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { await ReleaseClaimsAsync(); throw; }
        await _kitchen.PublishAsync(sent, ct);
        return ToDto(order);
    }

    /// <summary>Mobile money recorded by hand (reference typed from the payer's message) is allowed unless the property requires the gateway, then only with payments.manual_verify.</summary>
    private async Task<bool> ManualMoMoAllowedAsync(Guid branchId, CancellationToken ct) =>
        _user.Has(Permissions.PaymentsManualVerify) || !await SettingOnAsync(branchId, "payments.require_gateway_momo", false, ct)
        || !(await _gateway.InfoAsync(CompanyId, ct)).Enabled;

    /// <summary>Sends what is new on the bill to the kitchen and bar (one ticket per station); cancellations for anything voided after it was sent.</summary>
    public async Task<Result<OrderDto>> SendAsync(Guid id, bool rush, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status is not (OrderStatus.Open or OrderStatus.Held)) return Error.Conflict($"Bill {order.Number} is {order.Status.ToString().ToLowerInvariant()}.");
        var tickets = await _kitchen.QueueAsync(order, rush, ct);
        if (tickets.Count == 0) return ToDto(order);
        order.Version++;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("The bill changed on another device. Reload it and send again."); }
        await _kitchen.PublishAsync(tickets, ct);
        return ToDto(order);
    }

    /// <summary>On the house: the line is free (100 % off) with the reason and who gave it; null reason takes the comp back.</summary>
    public async Task<Result<OrderDto>> CompAsync(Guid id, Guid lineId, string? reason, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status is not (OrderStatus.Open or OrderStatus.Held)) return Error.Conflict("Only open bills can be changed.");
        if (order.Payments.Any(p => p.Status == PaymentStatus.Confirmed && p.ReversalOfId == null && p.RefundId == null && !order.Payments.Any(r => r.ReversalOfId == p.Id)))
            return Error.Conflict("Part of the bill is paid; reverse the payment first.");
        var line = order.Lines.FirstOrDefault(l => l.Id == lineId && !l.IsVoided);
        if (line is null) return Error.NotFound("Line");
        if (reason is null) { line.CompReason = null; line.CompBy = null; line.DiscountType = DiscountType.None; line.DiscountValue = 0; }
        else
        {
            if (string.IsNullOrWhiteSpace(reason)) return Error.Validation("Say why it is on the house.");
            line.CompReason = reason.Trim(); line.CompBy = _user.UserId; line.DiscountType = DiscountType.Percent; line.DiscountValue = 100m; line.PromoName = null;
        }
        await RecalculateAsync(order, ct);
        order.Version++;
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    /// <summary>Room-charge payments on a closing bill, with the bill's tax shared out pro rata and a short item list for the folio.</summary>
    private async Task<IReadOnlyList<RoomChargeLine>?> RoomChargesAsync(Order order, CancellationToken ct)
    {
        var charges = order.Payments.Where(p => p.Method == PaymentMethod.RoomCharge && p.FolioId != null && p.Status == PaymentStatus.Confirmed && p.ReversalOfId == null
            && !order.Payments.Any(r => r.ReversalOfId == p.Id)).ToList();
        if (charges.Count == 0) return null;
        var outlet = (await _branches.ListOutletsAsync(order.BranchId, ct)).FirstOrDefault(o => o.OutletId == order.OutletId)?.Name ?? "Outlet";
        var summary = string.Join(", ", order.Lines.Where(l => !l.IsVoided).Select(l => l.Qty == 1 ? l.Name : $"{l.Qty:0.##}× {l.Name}"));
        if (summary.Length > 120) summary = summary[..117] + "…";
        return charges.Select(p => new RoomChargeLine(p.Id, p.FolioId!.Value, p.Amount + p.Tip,
            order.Total > 0 ? OrderCalculator.R2(order.TaxTotal * p.Amount / order.Total) : 0m, outlet, summary)).ToList();
    }

    public async Task<IReadOnlyList<ChargeableRoomDto>> ChargeableRoomsAsync(CancellationToken ct)
    {
        var branch = _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId;
        if (branch is null) return Array.Empty<ChargeableRoomDto>();
        return (await _rooms.InHouseAsync(CompanyId, branch.Value, ct)).Where(r => r.IsOpen && r.AllowCharges)
            .Select(r => new ChargeableRoomDto(r.FolioId, r.FolioNumber, r.RoomNumber, r.GuestName, r.Departure)).ToList();
    }

    public async Task<ReceiptDto?> ReceiptAsync(Guid id, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct, tracking: false);
        if (order is null) return null;
        var settings = await _settings.GetAllAsync(order.BranchId, ct);
        settings.TryGetValue("receipt.header", out var header);
        settings.TryGetValue("receipt.footer", out var footer);
        var width = settings.TryGetValue("receipt.paper_width_mm", out var w) && int.TryParse(w, out var mm) ? mm : 80;
        var fiscal = order.Status == OrderStatus.Closed ? await _fiscal.StampAsync(order.CompanyId, "Invoice", order.Id, ct) : null;
        var by = order.CashierId ?? order.WaiterId;
        var cashier = by is { } who ? (await _users.GetNamesAsync(new[] { who }, ct)).GetValueOrDefault(who) : null;
        return new ReceiptDto(ToDto(order), header ?? string.Empty, footer ?? string.Empty, width, "GHS", fiscal, cashier);
    }

    public async Task<OrderDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct, tracking: false);
        return order is null ? null : ToDto(order);
    }

    public async Task<PagedResult<OrderSummaryDto>> ListAsync(Guid? outletId, OrderStatus? status, DateTimeOffset? from, DateTimeOffset? to, string? search, PageRequest pr, CancellationToken ct,
        OrderType? type = null, bool? activeDelivery = null)
    {
        var q = _db.Orders.AsNoTracking().Where(o => o.CompanyId == CompanyId);
        if (type is not null) q = q.Where(o => o.Type == type);
        if (activeDelivery == true) q = q.Where(o => o.Type == OrderType.Delivery && o.Status != OrderStatus.Void && o.Status != OrderStatus.Merged && o.DeliveryStatus != DeliveryStatus.Delivered);
        var outlet = outletId ?? _user.OutletId;
        if (outlet is not null) q = q.Where(o => o.OutletId == outlet);
        else if (_user.BranchId is not null) q = q.Where(o => o.BranchId == _user.BranchId);
        if (await _scope.RestrictedToAsync(ct) is { } only) { var mine = only.ToList(); q = q.Where(o => mine.Contains(o.OutletId)); }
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
            .Select(o => new OrderSummaryDto(o.Id, o.Number, o.LocalNumber, o.Type, o.Status, o.CustomerName, o.TableName, o.Lines.Count(l => !l.IsVoided), o.Total, o.AmountPaid, o.OpenedAt, o.ClosedAt, o.CashierId,
                o.TableId, o.WaiterId, o.DeliveryStatus, o.CustomerPhone, o.OutletId))
            .ToListAsync(ct);
        return new PagedResult<OrderSummaryDto>(items, pr.Page, pr.Take, total);
    }

    // ---- helpers ----

    internal async Task<Order?> LoadAsync(Guid id, CancellationToken ct, bool tracking = true)
    {
        var q = _db.Orders.Include(o => o.Lines).ThenInclude(l => l.Modifiers).Include(o => o.Payments).Include(o => o.Refunds).ThenInclude(r => r.Lines).Where(o => o.Id == id && o.CompanyId == CompanyId);
        var order = await (tracking ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        // Vendor users see only their own outlets' bills.
        return order is not null && await _scope.RestrictedToAsync(ct) is { } only && !only.Contains(order.OutletId) ? null : order;
    }

    internal async Task RecalculateAsync(Order order, CancellationToken ct)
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
            l.Modifiers.Select(m => new OrderLineModifierDto(m.ModifierId, m.Name, m.PriceDelta)).ToList(), l.SentQty, l.PromoName, l.CompReason)).ToList(),
        o.Payments.OrderBy(p => p.ReceivedAt).Select(p => new PaymentDto(p.Id, p.Method, p.Amount, p.Tendered, p.Change, p.Status, p.Reference, p.Provider, p.Note, p.ReceivedBy, p.ReceivedAt, p.ReversalOfId, p.RefundId, p.CashSessionId, p.FolioId, p.Tip, p.GatewayChargeId)).ToList(),
        o.AmountRefunded, o.QuoteValidUntil,
        o.Refunds.OrderBy(r => r.RefundedAt).Select(r => new RefundDto(r.Id, r.OrderId, r.Number, r.Amount, r.Method, r.Reason, r.Reference, r.RefundedBy, r.RefundedAt, r.RestockItems,
            r.Lines.Select(l => new RefundLineDto(l.OrderLineId, l.ProductId, l.Name, l.Qty, l.Amount)).ToList())).ToList(),
        o.CapturedOfflineAt, o.CustomerPhone, o.DeliveryAddress, o.DeliveryStatus, o.RiderName, o.RoomNumber, o.BillPrintedAt, o.TipTotal, o.MergedIntoId, o.TabLimit, o.CouponCode);

    private static string CrmCode(string code) => code.Trim().ToUpperInvariant().Replace(" ", "");

    /// <summary>CRM: the visit and what the guest spent (not counting what went to a room folio or was paid with points, vouchers or on the house), and the coupon used.</summary>
    private static void RaiseCustomerEvents(Order order, DateTimeOffset now)
    {
        if (order.CustomerId is { } guest)
        {
            var notEarning = order.Payments.Where(p => p.Status == PaymentStatus.Confirmed && p.ReversalOfId == null && p.RefundId == null
                && p.Method is PaymentMethod.RoomCharge or PaymentMethod.Points or PaymentMethod.Voucher or PaymentMethod.Complimentary).Sum(p => p.Amount);
            order.Raise(new Osampim.Modules.Crm.Contracts.CustomerActivity(order.CompanyId, order.BranchId, guest, Osampim.Modules.Crm.Contracts.ActivityChannels.Pos, order.Id, null,
                order.Number, $"Bill {order.Number}", Math.Max(0, OrderCalculator.R2(order.Total - notEarning)), now));
        }
        if (order.CouponCode is { } code)
            order.Raise(new Osampim.Modules.Crm.Contracts.CouponRedeemed(order.CompanyId, code, order.Id, order.Number, order.CustomerId, order.DiscountAmount, now));
    }

    internal static decimal TipTotal(Order order) =>
        OrderCalculator.R2(order.Payments.Where(x => x.Status == PaymentStatus.Confirmed && x.RefundId == null && x.ReversalOfId == null).Sum(x => x.Tip));

    /// <summary>When the last bill on a table closes, the table waits to be cleared (setting pos.tables_need_clearing, default on).</summary>
    internal async Task TableFreedAsync(Order order, CancellationToken ct)
    {
        if (order.TableId is not { } tableId) return;
        var others = await _db.Orders.AnyAsync(o => o.TableId == tableId && o.Id != order.Id && (o.Status == OrderStatus.Open || o.Status == OrderStatus.Held), ct);
        if (others || !await SettingOnAsync(order.BranchId, "pos.tables_need_clearing", true, ct)) return;
        var table = await _db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId, ct);
        if (table is not null) table.NeedsClearing = true;
    }

    /// <summary>Confirmed sale payments only. Reversed originals carry status Reversed and the negative reversal row is a ledger entry, so neither counts.</summary>
    internal static decimal PaidAmount(Order order) =>
        order.Payments.Where(x => x.Status == PaymentStatus.Confirmed && x.RefundId == null && x.ReversalOfId == null).Sum(x => x.Amount);

    // ---------- Sprint 1.2 ----------

    public async Task<Result<OrderDto>> ConvertQuotationAsync(Guid id, CancellationToken ct)
    {
        var order = await LoadAsync(id, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Status != OrderStatus.Quotation) return Error.Conflict("Only quotations can be converted.");
        if (order.QuoteValidUntil is not null && order.QuoteValidUntil < DateOnly.FromDateTime(_clock.UtcNow.DateTime)) return Error.Conflict("The quotation has expired; create a new one.");
        order.Status = OrderStatus.Open;
        order.Notes = string.IsNullOrWhiteSpace(order.Notes) ? $"From quotation {order.Number}" : $"{order.Notes} · from quotation {order.Number}";
        order.Number = await _numbers.NextAsync(order.BranchId, "ORD", "ORD", ct);
        order.OpenedAt = _clock.UtcNow;
        order.Version++;
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    public async Task<Result<OrderDto>> RefundAsync(Guid orderId, RefundRequest req, CancellationToken ct)
    {
        var order = await LoadAsync(orderId, ct);
        if (order is null) return Error.NotFound("Order");
        if (order.Refunds.Any(r => r.Id == req.Id)) return ToDto(order); // replay
        if (order.Status != OrderStatus.Closed) return Error.Conflict("Only paid bills can be refunded; void an open order instead.");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("A reason is required.");
        if (req.Method is PaymentMethod.RoomCharge or PaymentMethod.Voucher or PaymentMethod.CustomerCredit or PaymentMethod.Complimentary or PaymentMethod.Points) return Error.Validation("Refund by cash, mobile money, card or transfer.");
        if (order.Payments.Any(p => p.Method == PaymentMethod.RoomCharge && p.ReversalOfId == null && !order.Payments.Any(r => r.ReversalOfId == p.Id)))
            return Error.Conflict("This bill was charged to a room. Correct it on the guest folio at the front desk.");
        if (req.GatewayChargeId is { } gc)
        {
            if (req.Method is not (PaymentMethod.MobileMoney or PaymentMethod.Card)) return Error.Validation("A gateway refund goes back as mobile money or card.");
            if (!order.Payments.Any(p => p.GatewayChargeId == gc && p.Status == PaymentStatus.Confirmed && p.ReversalOfId == null))
                return Error.Validation("That gateway payment did not pay this bill.");
        }
        else if (req.Method != PaymentMethod.Cash && string.IsNullOrWhiteSpace(req.Reference)) return Error.Validation("A reference is required for non-cash refunds.");

        var now = _clock.UtcNow;
        var refund = new Refund(req.Id)
        {
            CompanyId = order.CompanyId, BranchId = order.BranchId, Order = order, OrderId = order.Id, Method = req.Method, Reason = req.Reason.Trim(), Reference = req.Reference?.Trim(),
            RefundedBy = _user.UserId, ApprovedBy = _user.UserId, RefundedAt = now, TerminalId = _user.TerminalId, RestockItems = req.RestockItems
        };

        decimal amount;
        if (req.Lines is { Count: > 0 })
        {
            var discountRatio = order.Subtotal == 0m ? 1m : (order.Subtotal - order.DiscountAmount) / order.Subtotal;
            amount = 0m;
            foreach (var rl in req.Lines)
            {
                var line = order.Lines.FirstOrDefault(l => l.Id == rl.OrderLineId && !l.IsVoided);
                if (line is null) return Error.Validation("Line not found on this bill.");
                var alreadyRefunded = order.Refunds.SelectMany(r => r.Lines).Where(x => x.OrderLineId == line.Id).Sum(x => x.Qty);
                if (rl.Qty <= 0 || rl.Qty > line.Qty - alreadyRefunded) return Error.Validation($"Cannot refund {rl.Qty} × {line.Name}; {line.Qty - alreadyRefunded} refundable.");
                var lineAmount = OrderCalculator.R2(line.LineTotal / line.Qty * rl.Qty * discountRatio);
                refund.Lines.Add(new RefundLine { Refund = refund, RefundId = refund.Id, OrderLineId = line.Id, ProductId = line.ProductId, Name = line.Name, Qty = rl.Qty, Amount = lineAmount });
                amount += lineAmount;
            }
        }
        else
        {
            if (req.Amount is null || req.Amount <= 0) return Error.Validation("Select lines or enter an amount.");
            amount = OrderCalculator.R2(req.Amount.Value);
        }
        if (amount > order.AmountPaid - order.AmountRefunded + 0.005m) return Error.Validation($"Refund exceeds the refundable balance of {order.AmountPaid - order.AmountRefunded:N2}.");
        refund.Amount = amount;

        var session = await _sessions.FindOpenAsync(tracking: false, ct);
        if (session is null && req.Method == PaymentMethod.Cash && await _sessions.IsRequiredAsync(order.BranchId, ct)) return Error.Conflict("Open a cash drawer session before refunding cash.");
        refund.CashSessionId = session?.Id;
        if (req.GatewayChargeId is { } chargeId)
        {
            // The money goes back through the provider first; nothing is recorded here if the provider refuses.
            var sent = await _gateway.RefundAsync(CompanyId, chargeId, amount, refund.Reason, refund.Id, _user.UserId, _user.Username ?? "Cashier", ct);
            if (!sent.IsSuccess) return sent.Error;
            refund.GatewayChargeId = chargeId;
            refund.Reference = sent.Value.Reference ?? $"Gateway refund {sent.Value.Status.ToLowerInvariant()}";
        }
        refund.Number = await _numbers.NextAsync(order.BranchId, "RFD", "RFD", ct);

        order.Refunds.Add(refund);
        order.Payments.Add(new Payment
        {
            CompanyId = order.CompanyId, BranchId = order.BranchId, Order = order, OrderId = order.Id, Method = req.Method, Amount = -amount, Status = PaymentStatus.Refunded,
            Reference = refund.Reference, Note = refund.Reason, ReceivedBy = _user.UserId, ReceivedAt = now, TerminalId = _user.TerminalId, CashSessionId = session?.Id, RefundId = refund.Id,
            GatewayChargeId = refund.GatewayChargeId
        });
        order.AmountRefunded = OrderCalculator.R2(order.AmountRefunded + amount);
        order.Version++;
        order.Raise(new OrderRefunded(order.Id, refund.Id, order.CompanyId, order.BranchId, order.OutletId, order.Number, refund.Number, amount, refund.RestockItems,
            refund.Lines.Select(l => new OrderRefundedLine(l.ProductId, order.Lines.First(x => x.Id == l.OrderLineId).Sku, l.Qty, l.Amount)).ToList()));
        if (order.CustomerId is { } guest)
            order.Raise(new Osampim.Modules.Crm.Contracts.CustomerActivity(order.CompanyId, order.BranchId, guest, Osampim.Modules.Crm.Contracts.ActivityChannels.Pos, refund.Id, order.Id,
                refund.Number, $"Refund on bill {order.Number}", -amount, now));
        await _db.SaveChangesAsync(ct);
        return ToDto(order);
    }

    public async Task<Result<OrderDto>> ReversePaymentAsync(Guid paymentId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) return Error.Validation("A reason is required.");
        var payment = await _db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId && p.CompanyId == CompanyId, ct);
        if (payment is null) return Error.NotFound("Payment");
        var order = await LoadAsync(payment.OrderId, ct);
        if (order is null) return Error.NotFound("Order");
        if (payment.Status != PaymentStatus.Confirmed || payment.RefundId != null || payment.ReversalOfId != null) return Error.Conflict("This payment cannot be reversed.");
        if (payment.Method == PaymentMethod.RoomCharge && order.Status == OrderStatus.Closed) return Error.Conflict("The charge is on the guest folio. Correct it at the front desk.");
        if (order.Payments.Any(p => p.ReversalOfId == paymentId)) return ToDto(order); // replay
        var now = _clock.UtcNow;
        var session = await _sessions.FindOpenAsync(tracking: false, ct);
        // Same id on a retry, so a refund the provider already made is not asked for twice.
        var reversalId = new Guid(System.Security.Cryptography.MD5.HashData(payment.Id.ToByteArray().Concat("reversal"u8.ToArray()).ToArray()));
        string? reference = payment.Reference;
        if (payment.GatewayChargeId is { } chargeId)
        {
            // The payer's money was really taken: it goes back through the provider before the payment is undone here.
            var sent = await _gateway.RefundAsync(CompanyId, chargeId, OrderCalculator.R2(payment.Amount + payment.Tip), reason.Trim(), reversalId, _user.UserId, _user.Username ?? "Cashier", ct);
            if (!sent.IsSuccess) return sent.Error;
            reference = sent.Value.Reference ?? payment.Reference;
        }
        order.Payments.Add(new Payment(reversalId)
        {
            CompanyId = order.CompanyId, BranchId = order.BranchId, Order = order, OrderId = order.Id, Method = payment.Method, Amount = -payment.Amount, Tip = -payment.Tip, Status = PaymentStatus.Reversed,
            Reference = reference, Provider = payment.Provider, ReversalOfId = payment.Id, GatewayChargeId = payment.GatewayChargeId, ReversalReason = reason.Trim(), ReceivedBy = _user.UserId, ReceivedAt = now,
            TerminalId = _user.TerminalId, CashSessionId = session?.Id ?? payment.CashSessionId
        });
        var tracked = order.Payments.First(p => p.Id == paymentId);
        tracked.Status = PaymentStatus.Reversed;
        tracked.ReversalReason = reason.Trim();
        order.AmountPaid = OrderCalculator.R2(PaidAmount(order));
        order.TipTotal = TipTotal(order);
        order.ChangeDue = 0m;
        var wasClosed = order.Status == OrderStatus.Closed;
        if (order.Status == OrderStatus.Closed && order.AmountPaid < order.Total) { order.Status = OrderStatus.Open; order.ClosedAt = null; }
        // The bill was already in the ledger: Accounting takes its sales journal back and posts it again as the bill now stands.
        if (wasClosed)
            order.Raise(new OrderPaymentReversed(order.Id, order.CompanyId, order.BranchId, order.OutletId, order.Number, payment.Id, reversalId, order.Status == OrderStatus.Closed));
        order.Version++;
        await _db.SaveChangesAsync(ct);
        // Points and voucher balances go back to the guest.
        if (payment.Method == PaymentMethod.Points) await _wallet.ReversePointsAsync(CompanyId, payment.Id, reason.Trim(), ct);
        if (payment.Method == PaymentMethod.Voucher) await _wallet.ReverseVoucherAsync(CompanyId, payment.Id, reason.Trim(), ct);
        return ToDto(order);
    }
}
