using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Dtos;
using Osampim.Modules.Procurement.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Procurement.Endpoints;

public static class ProcurementEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/procurement").WithTags("Procurement");
        string V = Permissions.ProcurementView;

        g.MapGet("/settings", async (ProcurementContext s, CancellationToken ct) => Results.Ok(await s.SettingsAsync(ct))).RequireAuthorization(V);
        g.MapGet("/dashboard", async (InsightService s, CancellationToken ct) => Results.Ok(await s.DashboardAsync(ct))).RequireAuthorization(V);
        g.MapGet("/items", async (string? search, IPurchaseStock s, CancellationToken ct) => Results.Ok(await s.SearchAsync(search, 200, ct))).RequireAuthorization(V);
        g.MapGet("/accounts", async (IPayablesGateway s, CancellationToken ct) => Results.Ok(await s.AccountsAsync(ct))).RequireAuthorization(V);
        g.MapGet("/budget-check", async (string department, DateOnly? date, decimal? amount, ProcurementContext s, CancellationToken ct) =>
            Results.Ok(await s.BudgetCheckAsync(department, date ?? s.Today, amount ?? 0, null, null, ct))).RequireAuthorization(V);

        // Requisitions
        g.MapGet("/requisitions", async (RequisitionStatus? status, string? department, bool? mine, RequisitionService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(status, department, mine == true, ct))).RequireAuthorization(V);
        g.MapGet("/requisitions/{id:guid}", async (Guid id, RequisitionService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/requisitions", async (SaveRequisitionRequest r, RequisitionService s, CancellationToken ct) => (await s.SaveAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.RequisitionCreate);
        g.MapPost("/requisitions/{id:guid}/submit", async (Guid id, RequisitionService s, CancellationToken ct) => (await s.SubmitAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.RequisitionCreate);
        g.MapPost("/requisitions/{id:guid}/decide", async (Guid id, DecisionRequest r, RequisitionService s, CancellationToken ct) => (await s.DecideAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RequisitionApprove);
        g.MapPost("/requisitions/{id:guid}/cancel", async (Guid id, ReasonRequest r, RequisitionService s, CancellationToken ct) => (await s.CancelAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RequisitionCreate);

        // Quotations
        g.MapGet("/rfqs", async (RfqStatus? status, SourcingService s, CancellationToken ct) => Results.Ok(await s.ListAsync(status, ct))).RequireAuthorization(V);
        g.MapGet("/rfqs/{id:guid}", async (Guid id, SourcingService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/rfqs", async (CreateRfqRequest r, SourcingService s, CancellationToken ct) => (await s.CreateAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);
        g.MapPut("/rfqs/{id:guid}/quotes", async (Guid id, SaveQuoteRequest r, SourcingService s, CancellationToken ct) => (await s.SaveQuoteAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);
        g.MapDelete("/rfqs/{id:guid}/quotes/{quoteId:guid}", async (Guid id, Guid quoteId, SourcingService s, CancellationToken ct) => (await s.RemoveQuoteAsync(id, quoteId, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);
        g.MapPost("/rfqs/{id:guid}/award", async (Guid id, AwardRequest r, SourcingService s, CancellationToken ct) => (await s.AwardAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);
        g.MapPost("/rfqs/{id:guid}/cancel", async (Guid id, ReasonRequest r, SourcingService s, CancellationToken ct) => (await s.CancelAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);

        // Purchase orders
        g.MapGet("/orders", async (PurchaseOrderStatus? status, Guid? supplierId, string? search, OrderService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(status, supplierId, search, ct))).RequireAuthorization(V);
        g.MapGet("/orders/{id:guid}", async (Guid id, OrderService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/orders", async (SaveOrderRequest r, OrderService s, CancellationToken ct) => (await s.SaveAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);
        g.MapPost("/orders/{id:guid}/submit", async (Guid id, SubmitOrderRequest r, OrderService s, CancellationToken ct) => (await s.SubmitAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);
        g.MapPost("/orders/{id:guid}/decide", async (Guid id, DecisionRequest r, OrderService s, CancellationToken ct) => (await s.DecideAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderApprove);
        g.MapPost("/orders/{id:guid}/cancel", async (Guid id, ReasonRequest r, OrderService s, CancellationToken ct) => (await s.CancelAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);
        g.MapPost("/orders/{id:guid}/close", async (Guid id, ReasonRequest r, OrderService s, CancellationToken ct) => (await s.CloseAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PurchaseOrderCreate);

        // Receiving and returns
        g.MapGet("/receipts", async (Guid? orderId, OrderService s, CancellationToken ct) => Results.Ok(await s.ReceiptsAsync(orderId, ct))).RequireAuthorization(V);
        g.MapGet("/receipts/{id:guid}", async (Guid id, OrderService s, CancellationToken ct) => (await s.ReceiptAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/receipts", async (ReceiveRequest r, OrderService s, CancellationToken ct) => (await s.ReceiveAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.GoodsReceive);
        g.MapGet("/returns", async (Guid? orderId, OrderService s, CancellationToken ct) => Results.Ok(await s.ReturnsAsync(orderId, ct))).RequireAuthorization(V);
        g.MapPost("/returns", async (ReturnRequest r, OrderService s, CancellationToken ct) => (await s.ReturnAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.GoodsReceive);

        // Invoices and payments
        g.MapGet("/invoices", async (InvoiceStatus? status, Guid? orderId, SettlementService s, CancellationToken ct) => Results.Ok(await s.InvoicesAsync(status, orderId, ct))).RequireAuthorization(V);
        g.MapGet("/invoices/{id:guid}", async (Guid id, SettlementService s, CancellationToken ct) => (await s.InvoiceAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/invoices", async (VerifyInvoiceRequest r, SettlementService s, CancellationToken ct) => (await s.VerifyAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.SupplierInvoiceVerify);
        g.MapPost("/invoices/{id:guid}/release", async (Guid id, ReleaseRequest r, SettlementService s, CancellationToken ct) => (await s.ReleaseAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.SupplierPaymentApprove);
        g.MapPost("/invoices/{id:guid}/reject", async (Guid id, ReasonRequest r, SettlementService s, CancellationToken ct) => (await s.RejectAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.SupplierPaymentApprove);
        g.MapGet("/payables", async (Guid? supplierId, SettlementService s, CancellationToken ct) => Results.Ok(await s.PayablesAsync(supplierId, ct))).RequireAuthorization(V);
        g.MapGet("/payments", async (PaymentRequestStatus? status, SettlementService s, CancellationToken ct) => Results.Ok(await s.RequestsAsync(status, ct))).RequireAuthorization(V);
        g.MapPost("/payments", async (CreatePaymentRequest r, SettlementService s, CancellationToken ct) => (await s.RequestAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.SupplierInvoiceVerify);
        g.MapPost("/payments/{id:guid}/decide", async (Guid id, DecisionRequest r, SettlementService s, CancellationToken ct) => (await s.DecideAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.SupplierPaymentApprove);
        g.MapPost("/debit-notes/apply", async (ApplyDebitNoteRequest r, SettlementService s, CancellationToken ct) => (await s.ApplyDebitNoteAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.SupplierPaymentApprove);

        // Suppliers, prices, budgets
        g.MapGet("/suppliers", async (InsightService s, CancellationToken ct) => Results.Ok(await s.SuppliersAsync(ct))).RequireAuthorization(V);
        g.MapPost("/suppliers", async (PayableSupplierSave r, IPayablesGateway s, CancellationToken ct) => (await s.SaveSupplierAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.SuppliersManage);
        g.MapPut("/suppliers/{id:guid}", async (Guid id, PayableSupplierSave r, IPayablesGateway s, CancellationToken ct) => (await s.SaveSupplierAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.SuppliersManage);
        g.MapPut("/suppliers/{id:guid}/profile", async (Guid id, SaveProfileRequest r, InsightService s, CancellationToken ct) => (await s.SaveProfileAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.SuppliersManage);
        g.MapGet("/price-history", async (Guid? itemId, Guid? supplierId, string? search, InsightService s, CancellationToken ct) =>
            Results.Ok(await s.PriceHistoryAsync(itemId, supplierId, search, ct))).RequireAuthorization(V);
        g.MapGet("/budgets", async (int? year, InsightService s, ProcurementContext c, CancellationToken ct) => Results.Ok(await s.BudgetsAsync(year ?? c.Today.Year, ct))).RequireAuthorization(V);
        g.MapPost("/budgets", async (SaveBudgetRequest r, InsightService s, CancellationToken ct) => (await s.SaveBudgetAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.BudgetsManage);
        g.MapPut("/budgets/{id:guid}", async (Guid id, SaveBudgetRequest r, InsightService s, CancellationToken ct) => (await s.SaveBudgetAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.BudgetsManage);
        g.MapDelete("/budgets/{id:guid}", async (Guid id, InsightService s, CancellationToken ct) => (await s.DeleteBudgetAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.BudgetsManage);
    }
}
