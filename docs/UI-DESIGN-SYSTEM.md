# UI design system

Implemented in `apps/web/src/index.css` (tokens) and `apps/web/src/components/ui/*` (primitives). shadcn/ui conventions on Tailwind v4.

## Principles
1. **One system, three layouts.** Desktop (≥1280 px: sidebar + dense data tables), tablet (768–1279 px: icon rail, two-pane POS, large targets), phone (<768 px: top bar + bottom tabs, single pane). Screens are composed per device, not scaled.
2. **Touch first on operational screens.** POS, KDS, housekeeping and waiter screens use `.pos-mode`: ≥48 px targets, 16 px+ text, no hover-only affordances, keypads instead of free text where possible.
3. **Status is colour + text + icon**, never colour alone (accessibility).
4. **Money is right-aligned, tabular, 2 dp, GH₵ prefix.** Negative amounts in destructive colour with a leading minus.
5. **Every destructive or financial action confirms with its reason** in the same dialog; approvals ask for the supervisor PIN inline.

## Tokens
| Token | Light | Dark | Use |
|---|---|---|---|
| `background` / `foreground` | near-white / slate-900 | slate-950 / slate-100 | page |
| `card` | white | slate-900 | panels, tables |
| `primary` | navy `oklch(0.28 0.05 262)` | amber | primary buttons, active tabs |
| `accent` | amber `oklch(0.82 0.16 75)` | amber | brand highlights, PIN dots, toggles |
| `secondary` / `muted` | slate-100 | slate-800 | chips, table headers |
| `destructive` | red | red | voids, refunds, delete |
| `success` / `warning` | green / amber | | status badges |
| `sidebar*` | navy | near-black | navigation |
| radius | 12 px (16 px in POS mode) | | |
| type | Inter / system-ui; mono for codes, SKUs, references | | |

Spacing scale: Tailwind default (4 px base). Page padding 12 px (phone) / 24 px (desktop). Card padding 20 px.

## Components (available)
Button (default/accent/destructive/outline/secondary/ghost/link; sm/default/lg/xl/icon; `loading`), Input, Select, Textarea, Label/Field (label + hint), Card, Badge (status variants), Dialog (title/description, scrollable), Dropdown menu, Switch/SwitchField, Table (THead/TBody/TR/TH/TD/EmptyRow), PageHeader, Loading, ErrorBox, OnlineBadge.

## Components (to add with their sprints)
Numeric keypad & amount tender pad (1.2), product tile grid & cart (1.1), ticket card & station columns (2.4), floor-plan canvas (2.3), tape chart / calendar (2.1), data-table with sorting, column chooser and export (1.5), chart primitives (1.5, see dataviz skill), toast with undo, command palette (global search), notification centre.

## Patterns
* **List → dialog edit** for configuration screens (as in Settings).
* **Two-pane POS**: left catalogue (tabs by category, search, barcode focus), right cart (lines, totals, tax breakdown, actions). Tablet portrait collapses to tabs.
* **KDS**: full-screen, dark by default, columns per state or per station, ticket age colour thresholds (green <8 min, amber <15, red ≥15 — configurable).
* **Tape chart**: rooms as rows, dates as columns, drag to move/extend with permission.
* **Offline**: the online/offline badge is always visible; queued items show a counter; conflicts open a resolution sheet.
* **Empty states** explain the first action; **errors** show the server's `detail` verbatim.
