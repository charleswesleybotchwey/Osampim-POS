using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.FrontDesk.Domain;

namespace Osampim.Modules.FrontDesk.Persistence;

public sealed class FrontDeskDbContext : ModuleDbContext
{
    public const string SchemaName = "frontdesk";
    public FrontDeskDbContext(DbContextOptions<FrontDeskDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<RoomType> RoomTypes => Set<RoomType>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<RoomBlock> RoomBlocks => Set<RoomBlock>();
    public DbSet<RatePlan> RatePlans => Set<RatePlan>();
    public DbSet<RatePlanPrice> RatePlanPrices => Set<RatePlanPrice>();
    public DbSet<RateSeason> RateSeasons => Set<RateSeason>();
    public DbSet<CorporateAccount> CorporateAccounts => Set<CorporateAccount>();
    public DbSet<Guest> Guests => Set<Guest>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ReservationRoom> ReservationRooms => Set<ReservationRoom>();
    public DbSet<ReservationNight> ReservationNights => Set<ReservationNight>();
    public DbSet<ReservationDeposit> ReservationDeposits => Set<ReservationDeposit>();
    public DbSet<Stay> Stays => Set<Stay>();
    public DbSet<Folio> Folios => Set<Folio>();
    public DbSet<FolioPosting> FolioPostings => Set<FolioPosting>();
    public DbSet<RoomMove> RoomMoves => Set<RoomMove>();
    public DbSet<BusinessDay> BusinessDays => Set<BusinessDay>();
    public DbSet<NightAudit> NightAudits => Set<NightAudit>();
    public DbSet<CorporateInvoice> CorporateInvoices => Set<CorporateInvoice>();
    public DbSet<CorporateInvoiceLine> CorporateInvoiceLines => Set<CorporateInvoiceLine>();
    public DbSet<InvoicePayment> InvoicePayments => Set<InvoicePayment>();
    public DbSet<HousekeepingTask> HousekeepingTasks => Set<HousekeepingTask>();
    public DbSet<HousekeepingTaskItem> HousekeepingTaskItems => Set<HousekeepingTaskItem>();
    public DbSet<HousekeepingChecklist> HousekeepingChecklists => Set<HousekeepingChecklist>();
    public DbSet<MinibarItem> MinibarItems => Set<MinibarItem>();
    public DbSet<MinibarCharge> MinibarCharges => Set<MinibarCharge>();
    public DbSet<LostItem> LostItems => Set<LostItem>();
    public DbSet<LaundryPrice> LaundryPrices => Set<LaundryPrice>();
    public DbSet<LaundryOrder> LaundryOrders => Set<LaundryOrder>();
    public DbSet<LaundryOrderLine> LaundryOrderLines => Set<LaundryOrderLine>();
    public DbSet<LinenType> LinenTypes => Set<LinenType>();
    public DbSet<LinenMovement> LinenMovements => Set<LinenMovement>();
    public DbSet<StayRequest> StayRequests => Set<StayRequest>();
    public DbSet<DayUsePackage> DayUsePackages => Set<DayUsePackage>();
    public DbSet<DayUseStay> DayUseStays => Set<DayUseStay>();
    public DbSet<DayUseCharge> DayUseCharges => Set<DayUseCharge>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<RoomType>(b =>
        {
            b.ToTable("room_types"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(512);
            b.Property(x => x.BedType).HasMaxLength(32);
        });
        mb.Entity<Room>(b =>
        {
            b.ToTable("rooms"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Building).HasMaxLength(32);
            b.Property(x => x.Features).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.Property(x => x.Housekeeping).HasConversion<string>().HasMaxLength(16);
            b.HasOne(x => x.RoomType).WithMany().HasForeignKey(x => x.RoomTypeId).OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<RoomBlock>(b =>
        {
            b.ToTable("room_blocks"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reason).HasMaxLength(256).IsRequired();
            b.HasIndex(x => new { x.RoomId, x.From, x.To });
        });
        mb.Entity<RatePlan>(b =>
        {
            b.ToTable("rate_plans"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(512);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.HasMany(x => x.Prices).WithOne(p => p.RatePlan).HasForeignKey(p => p.RatePlanId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Seasons).WithOne(p => p.RatePlan).HasForeignKey(p => p.RatePlanId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<RatePlanPrice>(b =>
        {
            b.ToTable("rate_plan_prices"); b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.RatePlanId, x.RoomTypeId }).IsUnique();
        });
        mb.Entity<RateSeason>(b =>
        {
            b.ToTable("rate_seasons"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
        });
        mb.Entity<CorporateAccount>(b =>
        {
            b.ToTable("corporate_accounts"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.ContactName).HasMaxLength(128);
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.Email).HasMaxLength(128);
            b.Property(x => x.Tin).HasMaxLength(32);
            b.Property(x => x.Address).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(512);
        });
        mb.Entity<Guest>(b =>
        {
            b.ToTable("guests"); b.HasKey(x => x.Id);
            b.Property(x => x.FullName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.Email).HasMaxLength(128);
            b.Property(x => x.Nationality).HasMaxLength(64);
            b.Property(x => x.IdType).HasMaxLength(32);
            b.Property(x => x.IdNumber).HasMaxLength(64);
            b.Property(x => x.Address).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.HasIndex(x => new { x.CompanyId, x.Phone });
            b.HasIndex(x => new { x.CompanyId, x.FullName });
        });
        mb.Entity<Reservation>(b =>
        {
            b.ToTable("reservations"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ExternalReference).HasMaxLength(64);
            b.Property(x => x.GroupName).HasMaxLength(128);
            b.Property(x => x.Notes).HasMaxLength(1024);
            b.Property(x => x.SpecialRequests).HasMaxLength(1024);
            b.Property(x => x.CancelReason).HasMaxLength(256);
            b.HasIndex(x => new { x.BranchId, x.Arrival });
            b.HasIndex(x => new { x.BranchId, x.Departure });
            b.HasIndex(x => x.GuestId);
            b.HasOne(x => x.Guest).WithMany().HasForeignKey(x => x.GuestId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Rooms).WithOne(r => r.Reservation).HasForeignKey(r => r.ReservationId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Deposits).WithOne(d => d.Reservation).HasForeignKey(d => d.ReservationId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<ReservationRoom>(b =>
        {
            b.ToTable("reservation_rooms"); b.HasKey(x => x.Id);
            b.Property(x => x.GuestName).HasMaxLength(128);
            b.HasIndex(x => new { x.RoomTypeId, x.Arrival, x.Departure });
            b.HasIndex(x => x.RoomId);
            b.HasMany(x => x.Nights).WithOne(n => n.ReservationRoom).HasForeignKey(n => n.ReservationRoomId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<ReservationNight>(b =>
        {
            b.ToTable("reservation_nights"); b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.ReservationRoomId, x.Date }).IsUnique();
        });
        mb.Entity<ReservationDeposit>(b =>
        {
            b.ToTable("reservation_deposits"); b.HasKey(x => x.Id);
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.Note).HasMaxLength(256);
        });
        mb.Entity<Stay>(b =>
        {
            b.ToTable("stays"); b.HasKey(x => x.Id);
            b.Property(x => x.GuestName).HasMaxLength(128).IsRequired();
            b.Property(x => x.PortalToken).HasMaxLength(32);
            b.HasIndex(x => x.PortalToken);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => new { x.BranchId, x.Status });
            b.HasIndex(x => x.ReservationRoomId);
            b.HasIndex(x => x.RoomId);
            b.HasIndex(x => x.FolioId);
        });
        mb.Entity<Folio>(b =>
        {
            b.ToTable("folios"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => x.ReservationId);
            b.HasMany(x => x.Postings).WithOne(p => p.Folio).HasForeignKey(p => p.FolioId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<FolioPosting>(b =>
        {
            b.ToTable("folio_postings"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.SourceType).HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(256);
            b.HasIndex(x => x.FolioId);
            b.HasIndex(x => new { x.SourceType, x.SourceId });
            b.HasIndex(x => x.BusinessDate);
        });
        mb.Entity<RoomMove>(b =>
        {
            b.ToTable("room_moves"); b.HasKey(x => x.Id);
            b.Property(x => x.Reason).HasMaxLength(256).IsRequired();
            b.HasIndex(x => x.StayId);
        });
        mb.Entity<BusinessDay>(b =>
        {
            b.ToTable("business_days"); b.HasKey(x => x.Id);
            b.HasIndex(x => x.BranchId).IsUnique();
        });
        mb.Entity<NightAudit>(b =>
        {
            b.ToTable("night_audits"); b.HasKey(x => x.Id);
            b.Property(x => x.RunByName).HasMaxLength(128);
            b.Property(x => x.Report).HasColumnType("jsonb");
            b.HasIndex(x => new { x.BranchId, x.BusinessDate }).IsUnique();
        });
        mb.Entity<CorporateInvoice>(b =>
        {
            b.ToTable("corporate_invoices"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.HasIndex(x => x.CorporateAccountId);
            b.HasMany(x => x.Lines).WithOne(l => l.Invoice).HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Payments).WithOne(l => l.Invoice).HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<CorporateInvoiceLine>(b =>
        {
            b.ToTable("corporate_invoice_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.HasIndex(x => x.InvoiceId);
        });
        mb.Entity<InvoicePayment>(b =>
        {
            b.ToTable("invoice_payments"); b.HasKey(x => x.Id);
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reference).HasMaxLength(64);
            b.HasIndex(x => x.InvoiceId);
        });

        // ---- Sprint 2.5: housekeeping & laundry ----
        mb.Entity<HousekeepingTask>(b =>
        {
            b.ToTable("housekeeping_tasks"); b.HasKey(x => x.Id);
            b.Property(x => x.RoomNumber).HasMaxLength(16).IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.AssignedName).HasMaxLength(128);
            b.Property(x => x.InspectorName).HasMaxLength(128);
            b.Property(x => x.InspectionNote).HasMaxLength(256);
            b.Property(x => x.SkipReason).HasMaxLength(128);
            b.Property(x => x.Notes).HasMaxLength(256);
            b.HasIndex(x => new { x.BranchId, x.Date });
            b.HasIndex(x => x.RoomId);
            b.HasIndex(x => x.AssignedTo);
            b.HasMany(x => x.Items).WithOne(i => i.Task).HasForeignKey(i => i.TaskId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<HousekeepingTaskItem>(b =>
        {
            b.ToTable("housekeeping_task_items"); b.HasKey(x => x.Id);
            b.Property(x => x.Label).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.TaskId);
        });
        mb.Entity<HousekeepingChecklist>(b =>
        {
            b.ToTable("housekeeping_checklists"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => new { x.CompanyId, x.Kind }).IsUnique();
        });
        mb.Entity<MinibarItem>(b =>
        {
            b.ToTable("minibar_items"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.CompanyId);
        });
        mb.Entity<MinibarCharge>(b =>
        {
            b.ToTable("minibar_charges"); b.HasKey(x => x.Id);
            b.Property(x => x.RoomNumber).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.PostedAt });
            b.HasMany(x => x.Lines).WithOne(l => l.Charge).HasForeignKey(l => l.ChargeId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<MinibarChargeLine>(b =>
        {
            b.ToTable("minibar_charge_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.ChargeId);
        });
        mb.Entity<LostItem>(b =>
        {
            b.ToTable("lost_items"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.RoomNumber).HasMaxLength(16);
            b.Property(x => x.Place).HasMaxLength(128);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.Category).HasMaxLength(32).IsRequired();
            b.Property(x => x.FoundBy).HasMaxLength(128).IsRequired();
            b.Property(x => x.StoredAt).HasMaxLength(128);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.GuestName).HasMaxLength(128);
            b.Property(x => x.ContactPhone).HasMaxLength(32);
            b.Property(x => x.ReturnedTo).HasMaxLength(128);
            b.Property(x => x.Notes).HasMaxLength(512);
        });
        mb.Entity<LaundryPrice>(b =>
        {
            b.ToTable("laundry_prices"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.CompanyId);
        });
        mb.Entity<LaundryOrder>(b =>
        {
            b.ToTable("laundry_orders"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.RoomNumber).HasMaxLength(16).IsRequired();
            b.Property(x => x.GuestName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Notes).HasMaxLength(256);
            b.HasIndex(x => new { x.BranchId, x.Status });
            b.HasIndex(x => x.StayId);
            b.HasMany(x => x.Lines).WithOne(l => l.Order).HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<LaundryOrderLine>(b =>
        {
            b.ToTable("laundry_order_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.ItemName).HasMaxLength(64).IsRequired();
            b.Property(x => x.Service).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(128);
            b.HasIndex(x => x.OrderId);
        });
        mb.Entity<LinenType>(b =>
        {
            b.ToTable("linen_types"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.CompanyId);
        });
        mb.Entity<LinenMovement>(b =>
        {
            b.ToTable("linen_movements"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.FromState).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(256);
            b.Property(x => x.ByName).HasMaxLength(128);
            b.HasIndex(x => new { x.BranchId, x.LinenTypeId });
        });
        mb.Entity<StayRequest>(b =>
        {
            b.ToTable("stay_requests"); b.HasKey(x => x.Id);
            b.Property(x => x.RoomNumber).HasMaxLength(16).IsRequired();
            b.Property(x => x.GuestName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Details).HasMaxLength(512);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Response).HasMaxLength(256);
            b.Property(x => x.HandledByName).HasMaxLength(128);
            b.HasIndex(x => new { x.BranchId, x.Status });
            b.HasIndex(x => x.StayId);
        });
        mb.Entity<DayUsePackage>(b =>
        {
            b.ToTable("day_use_packages"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.SortOrder });
        });
        mb.Entity<DayUseStay>(b =>
        {
            b.ToTable("day_use_stays"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.Property(x => x.RoomNumber).HasMaxLength(16).IsRequired();
            b.Property(x => x.PackageName).HasMaxLength(64).IsRequired();
            b.Property(x => x.GuestName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.IdNumber).HasMaxLength(64);
            b.Property(x => x.EndedByName).HasMaxLength(128);
            b.Property(x => x.SoldByName).HasMaxLength(128).IsRequired();
            b.Property(x => x.VoidReason).HasMaxLength(256);
            b.Property(x => x.Note).HasMaxLength(256);
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.HasIndex(x => new { x.BranchId, x.EndedAt });
            b.HasIndex(x => x.RoomId);
            b.HasMany(x => x.Charges).WithOne(l => l.Stay).HasForeignKey(l => l.StayId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<DayUseCharge>(b =>
        {
            b.ToTable("day_use_charges"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(160).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.HasIndex(x => new { x.BranchId, x.BusinessDate });
            b.HasIndex(x => x.StayId);
        });
    }
}
