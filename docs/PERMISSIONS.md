# Permission matrix

Permissions are strings (`module.action`) declared in `src/Osampim.Shared/Security/Permissions.cs` and enforced per endpoint
with `.RequireAuthorization("<permission>")`. Roles are sets of permissions; `*` grants everything. Scoping is separate from
permission: every user has a tenant, optionally a home branch and a list of allowed outlets; a terminal binds a session to one outlet.

Legend: ● full, ○ view only, – none. Blank areas are delivered in later phases but the permissions already exist.

| Area / permission group | Super Admin | Owner | GM | Accountant | Receptionist | Rest. Mgr | Waiter | Cashier | Chef | Bartender | Storekeeper | Procurement | HR Mgr | Housekeeper | Maintenance | Security | Vendor | Auditor |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| identity.users / roles | ● | ● | ●/○ | – | – | ○ | – | – | – | – | – | – | ● | – | – | – | – | ○ |
| org (company, branches, outlets, terminals, taxes, settings) | ● | ● | ● | ○ | ○ | ○ | – | – | – | – | – | – | ○ | – | – | – | – | ○ |
| catalogue (products, prices) | ● | ● | ● | ○ | – | ● | ○ | ○ | ○ | ○ | ○ | ○ | – | – | – | – | own | ○ |
| sales.sell | ● | ● | ● | – | ● | ● | ● | ● | – | ● | – | – | – | – | – | – | own | – |
| sales.void / refund / discount / price_override | ● | ● | ● | – | – | ● | – | discount≤limit | – | – | – | – | – | – | – | – | own | – |
| sales.room_charge (charge bills to in-house rooms) | ● | ● | ● | – | ● | ● | – | ● | – | ● | – | – | – | – | – | – | – | – |
| sales.cash_session.* / open_drawer / reprint | ● | ● | ● | ○ | ● | ● | – | ● | – | ● | – | – | – | – | – | – | own | ○ |
| sales.kitchen.view / bump | ● | ● | ● | – | – | ● | ○ | – | ● | ● | – | – | – | – | – | – | – | – |
| sales.tables.manage | ● | ● | ● | – | – | ● | ● | – | – | ● | – | – | – | – | – | – | – | – |
| inventory.view / manage / adjust / transfer / count | ● | ● | ● | ○ | – | ○/transfer | – | – | ○/transfer | ○/transfer | ● | ○ | – | ○ | ○ | – | own | ○ |
| procurement.* (requisition, approve, po, grn, invoice) | ● | ● | approve | invoice/pay | – | requisition | – | – | requisition | requisition | requisition/grn | ● | – | requisition | requisition | – | – | ○ |
| frontdesk.* (reservations, checkin/out, folio, rates, night_audit) | ● | ● | ● | folio.adjust, night_audit | ● (not rates) | – | – | – | – | – | – | – | – | ○ | – | – | – | ○ |
| housekeeping.* / laundry.* | ● | ● | ● | – | ○ | – | – | – | – | – | – | – | – | ● | – | – | – | ○ |
| maintenance.* / assets.* | ● | ● | ● | assets ○ | ticket.create | ticket.create | – | – | ticket.create | ticket.create | – | – | – | ticket.create | ● | ticket.create | – | ○ |
| events.* | ● | ● | ● | ○ | ● | ○ | – | – | ○ | – | – | – | – | – | – | – | – | ○ |
| vendors.* (manage, settle, utilities) | ● | ● | ● | settle | – | – | – | – | – | – | – | – | – | – | – | – | own ○ | ○ |
| cloud.view / cloud.manage (Sprint 4.5: owners' dashboards on the hub / adding properties and linking this server) | ● | ● | ● | – | – | – | – | – | – | – | – | – | – | – | – | – | – | ○ |
| memberships.view / manage / checkin (Sprint 5.1: members, plans, payments / the door) | ● | ● | ● | ○ | ● | – | – | – | – | – | – | – | – | – | – | – | – | ○ |
| intelligence.view / intelligence.flags / intelligence.manage (Sprint 5.2: assistant, briefs, forecasts and price suggestions / till flags / AI settings; applying prices needs frontdesk.rates.manage, scanning invoices accounting.expense.create) | ● | ● | ● | view, flags | – | view, flags | – | – | – | – | – | – | – | – | – | – | – | ○ |
| devices.manage / devices.keys / automation.manage (Sprint 5.3: time clocks and staff clock numbers / cutting and closing room keys / rules and custom fields; custom field values follow the record's own view and edit permissions) | ● | ● | ● | – | keys | – | – | – | – | – | – | – | clocks | – | – | – | – | – |
| system.licence.manage / system.branding.manage / system.api.manage (Sprint 5.1: installing a licence / white label / API keys and webhooks) | ● | ● | – | – | – | – | – | – | – | – | – | – | – | – | – | – | – | – |
| system.update (Sprint 5.4: checking for and installing server updates; given to Hotel Owner on new installs, existing installs add it to the role under Settings → Roles) | ● | ● | – | – | – | – | – | – | – | – | – | – | – | – | – | – | – | – |
| memberships.daypass (Sprint 5.5: selling day passes at a facility desk; Facility Attendant role) | ● | ● | – | – | – | – | – | – | – | – | – | – | – | – | – | – | – | – |
| hr.* (employees, attendance, rosters, leave; Sprint 4.4: `hr.announcements.manage` posts staff notices — HR Manager; swap approvals need `hr.rosters.manage`, details-change approvals `hr.employees.manage`; employees use notices, swaps and details changes with `hr.self`) | ● | ● | ● | ○ | – | rosters own dept | self | self | self | self | self | self | ● | self | self | self | – | ○ |
| payroll.* (run, approve, pay) | ● | ● | approve | ● | – | – | – | – | – | – | – | – | run | – | – | – | – | ○ |
| accounting.* (journals, periods, bank, petty cash, budgets, statements) | ● | ● | ○ + approve | ● | – | – | – | – | – | – | – | – | – | – | – | – | – | ○ |
| crm.* (guests, loyalty, campaigns) | ● | ● | ● | ○ | ● | ● | ○ | ○ | – | – | – | – | – | – | – | – | – | ○ |
| portal.* (online bookings, booking site, QR codes, enquiries, channel manager) | ● | ● | ● | – | view, enquiries | view, qr | – | – | – | – | – | – | – | – | – | – | – | ○ |
| payments.view / manage / einvoice.manage (gateway payments, refunds, payouts, GRA E-VAT) | ● | ● | ● | ● | – | view | – | – | – | – | – | – | – | – | – | – | – | ○ |
| payments.manual_verify (record mobile money by hand when the gateway is required) | ● | ● | ● | – | – | ● | – | – | – | – | – | – | – | – | – | – | – | – |
| reports.view / financial / export | ● | ● | ● | ● | own | own outlet | – | own | – | – | stock | purchasing | hr | – | – | – | own | ● |
| system.audit.view / backups / sync / modules | ● | ● | audit ○ | audit ○ | – | – | – | – | – | – | – | – | – | – | – | audit ○ | – | audit ○ |
| security.incidents / visitors | ● | ● | ● | – | ○ | – | – | – | – | – | – | – | – | – | – | ● | – | ○ |

QR requests from tables are accepted with `sales.sell`; releasing an unpaid online booking needs `frontdesk.reservations.manage`. Roles created before Sprint 4.2 keep their permissions: add the portal ones in Settings → Roles.

Gateway prompts are started with the right to take that payment: `sales.sell` (bills), `frontdesk.reservations.manage` (booking deposits), `frontdesk.folio.post` (folios). With `payments.require_gateway_momo` = true, mobile money recorded by hand (reference typed from the payer's message) needs `payments.manual_verify`; the payment notes "Verified by hand" and who received it. Roles created before Sprint 4.3 do not get the `payments.*` permissions: add them in Settings → Roles.

Approval limits (configurable per role in Settings → Approvals): discount %, refund amount, void after send, stock adjustment value, petty-cash expense, PO value.
Anything above a role's limit requires a supervisor/manager PIN override, which is recorded in the audit log with both users.

The **Guest** role exists for the Phase 4 guest portal only (own reservations, folio, requests) and never grants back-office access.
