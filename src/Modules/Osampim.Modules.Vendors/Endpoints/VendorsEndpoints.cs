using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Vendors.Domain;
using Osampim.Modules.Vendors.Dtos;
using Osampim.Modules.Vendors.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Vendors.Endpoints;

public static class VendorsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/vendors").WithTags("Vendors");
        string V = Permissions.VendorsView, M = Permissions.VendorsManage, U = Permissions.VendorUtilities, S = Permissions.VendorSettle;

        // Vendor portal (the vendor's own logins)
        g.MapGet("/portal", async (DateOnly? from, DateOnly? to, StatementService s, CancellationToken ct) => (await s.PortalAsync(from, to, ct)).ToHttp()).RequireAuthorization(Permissions.VendorPortal);

        g.MapGet("/", async (bool? includeInactive, VendorService s, CancellationToken ct) => Results.Ok(await s.ListAsync(includeInactive ?? false, ct))).RequireAuthorization(V);
        g.MapGet("/performance", async (DateOnly from, DateOnly to, StatementService s, CancellationToken ct) => Results.Ok(await s.PerformanceAsync(from, to, ct))).RequireAuthorization(V);
        g.MapGet("/{id:guid}", async (Guid id, VendorService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/", async (SaveVendorRequest r, VendorService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/{id:guid}", async (Guid id, SaveVendorRequest r, VendorService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);

        // Contracts
        g.MapPost("/{id:guid}/contracts", async (Guid id, SaveContractRequest r, VendorService s, CancellationToken ct) => (await s.SaveContractAsync(id, null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/{id:guid}/contracts/{contractId:guid}", async (Guid id, Guid contractId, SaveContractRequest r, VendorService s, CancellationToken ct) => (await s.SaveContractAsync(id, contractId, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/{id:guid}/contracts/{contractId:guid}/terminate", async (Guid id, Guid contractId, TerminateContractRequest r, VendorService s, CancellationToken ct) => (await s.TerminateContractAsync(id, contractId, r, ct)).ToHttp()).RequireAuthorization(M);

        // Documents
        g.MapPost("/{id:guid}/documents", async (Guid id, UploadDocumentRequest r, VendorService s, CancellationToken ct) => (await s.UploadAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/{id:guid}/documents/{docId:guid}", async (Guid id, Guid docId, VendorService s, CancellationToken ct) =>
            await s.DownloadAsync(id, docId, ct) is { } f ? Results.File(f.Bytes, f.ContentType, f.Name) : Results.NotFound()).RequireAuthorization(V);
        g.MapDelete("/{id:guid}/documents/{docId:guid}", async (Guid id, Guid docId, VendorService s, CancellationToken ct) => (await s.DeleteDocumentAsync(id, docId, ct)).ToHttp()).RequireAuthorization(M);

        // Meters and readings
        g.MapGet("/meters", async (Guid? vendorId, VendorService s, CancellationToken ct) => Results.Ok(await s.MetersAsync(vendorId, ct))).RequireAuthorization(V);
        g.MapPost("/meters", async (SaveMeterRequest r, VendorService s, CancellationToken ct) => (await s.SaveMeterAsync(null, r, ct)).ToHttp()).RequireAuthorization(U);
        g.MapPut("/meters/{id:guid}", async (Guid id, SaveMeterRequest r, VendorService s, CancellationToken ct) => (await s.SaveMeterAsync(id, r, ct)).ToHttp()).RequireAuthorization(U);
        g.MapGet("/readings", async (Guid? vendorId, DateOnly? from, DateOnly? to, VendorService s, CancellationToken ct) => Results.Ok(await s.ReadingsAsync(vendorId, from, to, ct))).RequireAuthorization(V);
        g.MapPost("/readings", async (RecordReadingRequest r, VendorService s, CancellationToken ct) => (await s.RecordReadingAsync(r, ct)).ToHttp()).RequireAuthorization(U);
        g.MapDelete("/readings/{id:guid}", async (Guid id, VendorService s, CancellationToken ct) => (await s.DeleteReadingAsync(id, ct)).ToHttp()).RequireAuthorization(U);

        // Charges and credits
        g.MapGet("/charges", async (Guid? vendorId, bool? unbilled, VendorService s, CancellationToken ct) => Results.Ok(await s.ChargesAsync(vendorId, unbilled ?? false, ct))).RequireAuthorization(V);
        g.MapPost("/charges", async (AddChargeRequest r, VendorService s, CancellationToken ct) => (await s.AddChargeAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapDelete("/charges/{id:guid}", async (Guid id, VendorService s, CancellationToken ct) => (await s.DeleteChargeAsync(id, ct)).ToHttp()).RequireAuthorization(M);

        // Statements and settlement
        g.MapGet("/statements", async (Guid? vendorId, StatementStatus? status, StatementService s, CancellationToken ct) => Results.Ok(await s.ListAsync(vendorId, status, ct))).RequireAuthorization(V);
        g.MapGet("/statements/{id:guid}", async (Guid id, StatementService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/statements", async (PrepareStatementRequest r, StatementService s, CancellationToken ct) => (await s.PrepareAsync(r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/statements/{id:guid}/issue", async (Guid id, StatementService s, CancellationToken ct) => (await s.IssueAsync(id, ct)).ToHttp()).RequireAuthorization(S);
        g.MapDelete("/statements/{id:guid}", async (Guid id, StatementService s, CancellationToken ct) => (await s.DeleteDraftAsync(id, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/statements/{id:guid}/settle", async (Guid id, SettleRequest r, StatementService s, CancellationToken ct) => (await s.SettleAsync(id, r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapGet("/accounts", async (Osampim.Modules.Accounting.Contracts.IPayablesGateway a, CancellationToken ct) =>
            Results.Ok((await a.AccountsAsync(ct)).Where(x => x.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash"))).RequireAuthorization(S);
    }
}
