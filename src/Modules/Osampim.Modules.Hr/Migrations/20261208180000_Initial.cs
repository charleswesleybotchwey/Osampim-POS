using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Hr.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "hr");

            migrationBuilder.CreateTable(
                name: "employees",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    first_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    last_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    other_names = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    gender = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    date_of_birth = table.Column<DateOnly>(type: "date", nullable: true),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    email = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    address = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    emergency_contact = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ghana_card = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ssnit_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    department = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    position = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    employment_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    hire_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    end_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    basic_salary = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    hourly_rate = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    pay_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    bank_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    bank_account = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    momo_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ssnit_exempt = table.Column<bool>(type: "boolean", nullable: false),
                    non_resident = table.Column<bool>(type: "boolean", nullable: false),
                    annual_leave_days = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pin_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    qr_token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employees", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "employee_pay_items",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    percent = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_pay_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_employee_pay_items_employees_employee_id",
                        column: x => x.employee_id,
                        principalSchema: "hr",
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pay_components",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    taxable = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pay_components", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "salary_structures",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    basic_salary = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salary_structures", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "salary_structure_items",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    structure_id = table.Column<Guid>(type: "uuid", nullable: false),
                    component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    percent = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salary_structure_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_salary_structure_items_salary_structures_structure_id",
                        column: x => x.structure_id,
                        principalSchema: "hr",
                        principalTable: "salary_structures",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "shift_types",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    start = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    break_minutes = table.Column<int>(type: "integer", nullable: false),
                    color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shift_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "roster_entries",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_roster_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "attendance_records",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    clock_in = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    clock_out = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    shift_type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    late_minutes = table.Column<int>(type: "integer", nullable: false),
                    worked_minutes = table.Column<int>(type: "integer", nullable: false),
                    overtime_minutes = table.Column<int>(type: "integer", nullable: false),
                    overtime_approved = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    edited_by = table.Column<Guid>(type: "uuid", nullable: true),
                    edit_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attendance_records", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leave_types",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    days_per_year = table.Column<int>(type: "integer", nullable: false),
                    paid = table.Column<bool>(type: "boolean", nullable: false),
                    calendar_days = table.Column<bool>(type: "boolean", nullable: false),
                    uses_employee_entitlement = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leave_requests",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    leave_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from = table.Column<DateOnly>(type: "date", nullable: false),
                    to = table.Column<DateOnly>(type: "date", nullable: false),
                    days = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_requests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "public_holidays",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_public_holidays", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "employee_loans",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    instalment = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    balance = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    start_period = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_loans", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "payroll_runs",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    headcount = table.Column<int>(type: "integer", nullable: false),
                    gross = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    ssnit_employee = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    ssnit_employer = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    paye = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    loan_deductions = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    other_deductions = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    net = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    prepared_by = table.Column<Guid>(type: "uuid", nullable: true),
                    prepared_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    paid_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "payslips",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    employee_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    department = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    position = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ssnit_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ghana_card = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    pay_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    pay_to = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    basic = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    allowances = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    overtime = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    gross = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    ssnit_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    ssnit_employee = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    ssnit_employer = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    taxable_income = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    paye = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    loan_deductions = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    other_deductions = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    net = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    days_paid = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    unpaid_leave_days = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    overtime_hours = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    hours_worked = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payslips", x => x.id);
                    table.ForeignKey(
                        name: "fk_payslips_payroll_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "hr",
                        principalTable: "payroll_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payslip_lines",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    loan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payslip_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_payslip_lines_payslips_payslip_id",
                        column: x => x.payslip_id,
                        principalSchema: "hr",
                        principalTable: "payslips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "appraisals",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    reviewer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewer_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    overall_score = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    strengths = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    improvements = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    goals = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    employee_comment = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appraisals", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "appraisal_scores",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    appraisal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    criterion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    score = table.Column<int>(type: "integer", nullable: false),
                    comment = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appraisal_scores", x => x.id);
                    table.ForeignKey(
                        name: "fk_appraisal_scores_appraisals_appraisal_id",
                        column: x => x.appraisal_id,
                        principalSchema: "hr",
                        principalTable: "appraisals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "staff_meals",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    meal = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    charged = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_meals", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_employees_company_id_number",
                schema: "hr",
                table: "employees",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employees_qr_token",
                schema: "hr",
                table: "employees",
                column: "qr_token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employees_user_id",
                schema: "hr",
                table: "employees",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_pay_items_employee_id",
                schema: "hr",
                table: "employee_pay_items",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_pay_components_company_id_code",
                schema: "hr",
                table: "pay_components",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_salary_structures_company_id_name",
                schema: "hr",
                table: "salary_structures",
                columns: new[] { "company_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_salary_structure_items_structure_id",
                schema: "hr",
                table: "salary_structure_items",
                column: "structure_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_types_company_id_code",
                schema: "hr",
                table: "shift_types",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_roster_entries_company_id_date",
                schema: "hr",
                table: "roster_entries",
                columns: new[] { "company_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_roster_entries_employee_id_date",
                schema: "hr",
                table: "roster_entries",
                columns: new[] { "employee_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_attendance_records_company_id_date",
                schema: "hr",
                table: "attendance_records",
                columns: new[] { "company_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_records_employee_id_date",
                schema: "hr",
                table: "attendance_records",
                columns: new[] { "employee_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_leave_types_company_id_code",
                schema: "hr",
                table: "leave_types",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_leave_requests_company_id_status",
                schema: "hr",
                table: "leave_requests",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_leave_requests_employee_id_from",
                schema: "hr",
                table: "leave_requests",
                columns: new[] { "employee_id", "from" });

            migrationBuilder.CreateIndex(
                name: "ix_public_holidays_company_id_date",
                schema: "hr",
                table: "public_holidays",
                columns: new[] { "company_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employee_loans_branch_id_number",
                schema: "hr",
                table: "employee_loans",
                columns: new[] { "branch_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employee_loans_employee_id_status",
                schema: "hr",
                table: "employee_loans",
                columns: new[] { "employee_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_payroll_runs_branch_id_year_month",
                schema: "hr",
                table: "payroll_runs",
                columns: new[] { "branch_id", "year", "month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payslips_employee_id",
                schema: "hr",
                table: "payslips",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslips_run_id",
                schema: "hr",
                table: "payslips",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_lines_payslip_id",
                schema: "hr",
                table: "payslip_lines",
                column: "payslip_id");

            migrationBuilder.CreateIndex(
                name: "ix_appraisals_employee_id",
                schema: "hr",
                table: "appraisals",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_appraisal_scores_appraisal_id",
                schema: "hr",
                table: "appraisal_scores",
                column: "appraisal_id");

            migrationBuilder.CreateIndex(
                name: "ix_staff_meals_company_id_date",
                schema: "hr",
                table: "staff_meals",
                columns: new[] { "company_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_staff_meals_employee_id_date",
                schema: "hr",
                table: "staff_meals",
                columns: new[] { "employee_id", "date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staff_meals",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "appraisal_scores",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "appraisals",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "payslip_lines",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "payslips",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "payroll_runs",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "employee_loans",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "public_holidays",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "leave_requests",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "leave_types",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "attendance_records",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "roster_entries",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "shift_types",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "salary_structure_items",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "salary_structures",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "pay_components",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "employee_pay_items",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "employees",
                schema: "hr");
        }
    }
}
