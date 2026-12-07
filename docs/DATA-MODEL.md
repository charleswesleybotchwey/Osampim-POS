# Data model (ERD)

One PostgreSQL database, one schema per module. Conventions: `id uuid` PK (client-generatable), `company_id` (tenant) on every root,
`branch_id` on operational rows, audit columns (`created_at/by`, `updated_at/by`, soft delete), `xmin` optimistic concurrency, money as `numeric(18,4)`,
snake_case names. Only key attributes are shown; `*` marks an append-only ledger-style table.

## org / identity (Sprint 1.0 — implemented)

```mermaid
erDiagram
  COMPANY ||--o{ BRANCH : has
  BRANCH ||--o{ OUTLET : has
  OUTLET ||--o{ TERMINAL : has
  COMPANY ||--o{ TAX_COMPONENT : configures
  BRANCH ||--o{ SETTING : overrides
  BRANCH ||--o{ NUMBER_SEQUENCE : numbers
  USER }o--o{ ROLE : user_roles
  USER ||--o{ REFRESH_TOKEN : has
  USER ||--o{ LOGIN_AUDIT : logs
  COMPANY { uuid id  string name  string tin  string currency  string time_zone }
  BRANCH { uuid id  uuid company_id  string code  string name  bool is_default  time business_day_start }
  OUTLET { uuid id  uuid branch_id  string code  enum type  bool track_tables  bool send_to_kitchen  uuid vendor_id }
  TERMINAL { uuid id  uuid outlet_id  string code  string device_key_hash  bool allow_offline  int next_local_sequence }
  TAX_COMPONENT { uuid id  string code  numeric rate  enum mode  int apply_order  bool included_in_price }
  USER { uuid id  string username  string password_hash  string pin_hash  uuid branch_id  uuid[] allowed_outlet_ids }
  ROLE { uuid id  string name  bool is_system  text[] permissions }
```
Shared: `audit.audit_logs*`, `infra.outbox_messages*`.

## catalogue (Sprint 1.1)

```mermaid
erDiagram
  CATEGORY ||--o{ PRODUCT : groups
  PRODUCT ||--o{ PRODUCT_BARCODE : has
  PRODUCT ||--o{ PRICE : "priced per level/outlet"
  PRODUCT }o--o{ MODIFIER_GROUP : offers
  MODIFIER_GROUP ||--o{ MODIFIER : contains
  PRODUCT ||--o{ RECIPE_LINE : "consumes (BOM)"
  PRODUCT ||--o{ COMBO_LINE : bundles
  PROMOTION ||--o{ PROMOTION_RULE : applies
  CATEGORY { uuid id  uuid company_id  string name  uuid parent_id  string kitchen_station  int sort_order }
  PRODUCT { uuid id  uuid company_id  string sku  string name  enum kind "retail|menu|service|room_extra"  uuid category_id  uuid inventory_item_id  bool track_stock  string image_url  bool is_active }
  PRICE { uuid id  uuid product_id  enum level "regular|vip|wholesale|promo"  uuid outlet_id  numeric amount  bool tax_inclusive  time from  time to  date valid_from  date valid_to }
  MODIFIER { uuid id  uuid group_id  string name  numeric price_delta  uuid inventory_item_id  numeric qty }
  RECIPE_LINE { uuid product_id  uuid inventory_item_id  numeric qty  string unit  numeric yield_pct }
```

## sales (Sprints 1.1–1.2, 2.3–2.4)

```mermaid
erDiagram
  ORDER ||--|{ ORDER_LINE : contains
  ORDER_LINE ||--o{ ORDER_LINE_MODIFIER : with
  ORDER ||--o{ PAYMENT : "settled by"
  ORDER ||--o{ TICKET : "sent as"
  TICKET ||--|{ TICKET_LINE : lists
  ORDER }o--o| TABLE : "seated at"
  FLOOR ||--o{ TABLE : contains
  CASH_SESSION ||--o{ PAYMENT : records
  CASH_SESSION ||--o{ CASH_MOVEMENT : "pay in/out"
  ORDER ||--o{ DISCOUNT : applies
  ORDER ||--o{ REFUND : "reversed by"
  REFUND ||--|{ REFUND_LINE : lists
  ORDER ||--o{ RECEIPT_PRINT : printed
  ORDER { uuid id  uuid branch_id  uuid outlet_id  uuid terminal_id  string local_number  string fiscal_number  enum type "dine_in|takeaway|delivery|room_service|retail"  enum status "open|held|sent|served|closed|void"  uuid table_id  uuid customer_id  uuid folio_id  uuid waiter_id  int covers  numeric subtotal  numeric discount_total  numeric service_charge  numeric tax_total  numeric total  jsonb tax_lines  timestamptz opened_at  timestamptz closed_at  uuid client_uuid }
  ORDER_LINE { uuid id  uuid order_id  uuid product_id  string name  numeric qty  numeric unit_price  enum price_level  numeric line_total  string station  enum status  string notes  uuid voided_by  string void_reason  int course }
  PAYMENT { uuid id  uuid order_id  uuid folio_id  enum method "cash|momo|card|transfer|room|voucher|credit|complimentary"  numeric amount  numeric tendered  numeric change  enum status "pending|confirmed|failed|reversed|refunded"  string reference  string provider  uuid verified_by  uuid cash_session_id  uuid client_uuid }
  CASH_SESSION { uuid id  uuid terminal_id  uuid cashier_id  numeric opening_float  numeric expected_cash  numeric counted_cash  numeric variance  string variance_reason  timestamptz opened_at  timestamptz closed_at  uuid closed_by }
  TICKET { uuid id  uuid order_id  string station  int number  enum status "new|acknowledged|preparing|ready|served|cancelled"  bool priority  timestamptz sent_at  timestamptz ready_at }
  TABLE { uuid id  uuid floor_id  string name  int capacity  enum shape  int x  int y  enum status "free|seated|billed|reserved|dirty" }
```
`PAYMENT`, `REFUND`, `CASH_MOVEMENT` are append-only; reversals are new rows.

## inventory (Sprint 1.3)

```mermaid
erDiagram
  ITEM ||--o{ ITEM_UNIT : "converts"
  ITEM ||--o{ STOCK_MOVEMENT : moves
  LOCATION ||--o{ STOCK_MOVEMENT : at
  ITEM ||--o{ BATCH : lots
  STOCK_MOVEMENT }o--o| BATCH : from
  TRANSFER ||--|{ TRANSFER_LINE : lists
  STOCK_COUNT ||--|{ STOCK_COUNT_LINE : lists
  ITEM ||--o{ REORDER_LEVEL : "per location"
  ITEM { uuid id  uuid company_id  string sku  string name  uuid category_id  string base_unit  enum costing "fifo|weighted"  bool track_batches  bool track_expiry  bool is_asset }
  ITEM_UNIT { uuid item_id  string unit  numeric factor "e.g. carton=24 bottle" }
  LOCATION { uuid id  uuid branch_id  string code  string name  enum kind "main_store|outlet_store|kitchen|bar|housekeeping|vendor" }
  STOCK_MOVEMENT { uuid id  uuid item_id  uuid location_id  numeric qty "signed, base unit"  numeric unit_cost  enum kind "receipt|issue|transfer_out|transfer_in|sale|return|adjustment|wastage|count"  string reason  uuid ref_id  uuid batch_id  timestamptz at  uuid by }
  BATCH { uuid id  uuid item_id  string lot  date expiry  numeric unit_cost }
  TRANSFER { uuid id  uuid from_location_id  uuid to_location_id  enum status "requested|approved|issued|received|rejected"  uuid requested_by  uuid approved_by }
  STOCK_COUNT { uuid id  uuid location_id  enum scope  enum status "open|submitted|approved|posted"  timestamptz counted_at }
```
Stock on hand = Σ `STOCK_MOVEMENT.qty` per item/location (materialised view `inventory.stock_on_hand` refreshed by trigger).

## frontdesk (Sprints 2.1–2.2)

```mermaid
erDiagram
  ROOM_TYPE ||--o{ ROOM : has
  ROOM_TYPE ||--o{ RATE_PLAN : priced
  RATE_PLAN ||--o{ RATE_RULE : "seasons/weekends/corporate"
  RESERVATION ||--|{ RESERVATION_ROOM : books
  RESERVATION }o--|| GUEST : for
  RESERVATION }o--o| CORPORATE_ACCOUNT : billed_to
  RESERVATION_ROOM ||--o| STAY : "becomes on check-in"
  STAY ||--|{ FOLIO : bills
  FOLIO ||--o{ FOLIO_POSTING : "lines*"
  FOLIO ||--o{ PAYMENT : settled
  STAY ||--o{ ROOM_MOVE : moved
  ROOM ||--o{ ROOM_STATUS_LOG : "status*"
  NIGHT_AUDIT ||--o{ FOLIO_POSTING : posts
  ROOM { uuid id  uuid branch_id  string number  int floor  uuid room_type_id  enum status "vacant_clean|vacant_dirty|occupied|out_of_order|blocked"  bool dnd }
  RATE_PLAN { uuid id  uuid room_type_id  string name  numeric base_rate  numeric extra_adult  numeric child  bool tax_inclusive }
  RESERVATION { uuid id  uuid branch_id  string number  enum kind "individual|group|corporate|walk_in"  date arrival  date departure  enum status "tentative|confirmed|checked_in|checked_out|cancelled|no_show"  numeric deposit_required  string source }
  FOLIO { uuid id  uuid stay_id  int number  enum status "open|closed"  numeric balance }
  FOLIO_POSTING { uuid id  uuid folio_id  date business_date  enum kind "room|tax|extra|pos|laundry|minibar|deposit|payment|adjustment"  string description  numeric amount  uuid source_id  uuid posted_by  uuid reversal_of }
```

## vendors (Sprint 3.4)

```mermaid
erDiagram
  VENDOR ||--o{ VENDOR_CONTRACT : signs
  VENDOR ||--o{ OUTLET : operates
  VENDOR ||--o{ UTILITY_READING : metered
  VENDOR ||--o{ VENDOR_STATEMENT : "monthly"
  VENDOR_STATEMENT ||--|{ STATEMENT_LINE : "sales, commission, rent, utilities, payments"
  VENDOR_STATEMENT ||--o{ SETTLEMENT : paid
  VENDOR { uuid id  uuid company_id  string name  string business_type  string contact  bool is_active }
  VENDOR_CONTRACT { uuid id  uuid vendor_id  date start  date end  numeric rent  enum rent_period "monthly|annual"  numeric revenue_share_pct  string document_url }
```

## procurement (Sprint 3.2)

```mermaid
erDiagram
  SUPPLIER ||--o{ PURCHASE_ORDER : receives
  REQUISITION ||--|{ REQUISITION_LINE : lists
  REQUISITION ||--o{ QUOTATION : "quoted by"
  QUOTATION ||--o| PURCHASE_ORDER : "becomes"
  PURCHASE_ORDER ||--|{ PO_LINE : lists
  PURCHASE_ORDER ||--o{ GRN : "received as"
  GRN ||--|{ GRN_LINE : lists
  PURCHASE_ORDER ||--o{ SUPPLIER_INVOICE : billed
  SUPPLIER_INVOICE ||--o{ SUPPLIER_PAYMENT : paid
  REQUISITION { uuid id  uuid branch_id  string number  uuid department_id  enum status "draft|submitted|approved|rejected|ordered"  uuid approved_by }
  PURCHASE_ORDER { uuid id  string number  uuid supplier_id  enum status "draft|approved|sent|partially_received|received|closed|cancelled"  numeric total  uuid budget_id }
  SUPPLIER_INVOICE { uuid id  uuid po_id  string supplier_ref  numeric amount  enum match_status "matched|variance"  enum status "pending|approved|paid" }
```

## hr (Sprint 3.3)

```mermaid
erDiagram
  DEPARTMENT ||--o{ EMPLOYEE : staffs
  EMPLOYEE ||--o{ ATTENDANCE : "clocks*"
  EMPLOYEE ||--o{ SHIFT_ASSIGNMENT : rostered
  SHIFT ||--o{ SHIFT_ASSIGNMENT : "slots"
  EMPLOYEE ||--o{ LEAVE_REQUEST : requests
  EMPLOYEE ||--o{ SALARY_STRUCTURE : paid_by
  PAYROLL_RUN ||--|{ PAYSLIP : produces
  EMPLOYEE ||--o{ PAYSLIP : receives
  PAYSLIP ||--|{ PAYSLIP_LINE : "earnings/deductions"
  EMPLOYEE ||--o{ LOAN : borrows
  LOAN ||--|{ LOAN_REPAYMENT : repaid
  EMPLOYEE { uuid id  uuid company_id  uuid user_id  string staff_no  string full_name  uuid department_id  string job_title  date hired_on  string ssnit_no  string ghana_card_no "encrypted" }
  PAYROLL_RUN { uuid id  uuid branch_id  date period_start  date period_end  enum status "draft|approved|posted|paid"  uuid journal_id }
  STATUTORY_RATE { uuid id  string code "SSNIT_T1|SSNIT_T2|PAYE"  jsonb bands  date effective_from }
```

## accounting (Sprints 3.1, 3.6)

```mermaid
erDiagram
  ACCOUNT ||--o{ JOURNAL_LINE : posted_to
  JOURNAL ||--|{ JOURNAL_LINE : "balanced lines*"
  FISCAL_PERIOD ||--o{ JOURNAL : contains
  COST_CENTRE ||--o{ JOURNAL_LINE : tagged
  BANK_ACCOUNT ||--o{ BANK_STATEMENT_LINE : imports
  BANK_STATEMENT_LINE }o--o| JOURNAL_LINE : reconciled_to
  PETTY_CASH_FUND ||--o{ EXPENSE : disburses
  BUDGET ||--|{ BUDGET_LINE : lists
  ASSET ||--o{ DEPRECIATION_ENTRY : "monthly"
  ACCOUNT { uuid id  uuid company_id  string code  string name  enum type "asset|liability|equity|income|expense"  uuid parent_id  bool is_control }
  JOURNAL { uuid id  string number  date date  enum source "manual|sales|payment|purchase|payroll|depreciation|settlement|night_audit"  uuid source_id  string memo  bool posted  uuid reversal_of }
  JOURNAL_LINE { uuid id  uuid journal_id  uuid account_id  numeric debit  numeric credit  uuid cost_centre_id  uuid branch_id }
  FISCAL_PERIOD { uuid id  date start  date end  enum status "open|closed|locked" }
```
Invariant: Σ debit = Σ credit per journal, enforced in code and by a deferred constraint trigger.

## housekeeping / maintenance / events / crm (Sprints 2.5, 3.5, 4.1)

```mermaid
erDiagram
  ROOM ||--o{ HK_TASK : cleaned_by
  HK_TASK ||--o{ HK_CHECKLIST_ITEM : verifies
  LAUNDRY_ORDER ||--|{ LAUNDRY_LINE : items
  LOST_FOUND { uuid id  uuid room_id  string description  enum status }
  ASSET ||--o{ MAINT_TICKET : fails
  MAINT_TICKET ||--o{ MAINT_WORKLOG : repairs
  ASSET ||--o{ METER_READING : metered
  ASSET ||--o{ PM_SCHEDULE : "preventive"
  VENUE ||--o{ EVENT_BOOKING : hosts
  EVENT_BOOKING ||--|{ EVENT_LINE : "packages, catering, rental"
  EVENT_BOOKING ||--o{ EVENT_PAYMENT : instalments
  GUEST ||--o{ GUEST_NOTE : preferences
  GUEST ||--o{ LOYALTY_TXN : "points*"
  GUEST ||--o{ VOUCHER : holds
  GUEST ||--o{ FEEDBACK : gives
  GUEST { uuid id  uuid company_id  string full_name  string phone  string email  string id_type  string id_number "encrypted"  string nationality  enum tier  bool marketing_consent  uuid corporate_id }
```
