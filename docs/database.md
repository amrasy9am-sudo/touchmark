# Database

PostgreSQL 16. 36 tables. The rules that matter most are kept by the database itself, so a mistake in the code cannot break them.

## The main tables

```mermaid
erDiagram
  tenant ||--o{ app_user : has
  tenant ||--o{ supplier : has
  supplier ||--o{ supplier_bank_account : has
  supplier ||--o{ bank_change : has
  supplier ||--o{ purchase_order : receives
  purchase_order ||--|{ purchase_order_line : has
  purchase_order ||--o{ goods_receipt : is_delivered_by
  goods_receipt ||--|{ goods_receipt_line : counts
  document ||--o| invoice : is_read_into
  supplier ||--o{ invoice : sends
  invoice ||--|{ invoice_line : has
  invoice ||--o{ field_reading : has
  invoice ||--o{ check_run : is_checked_by
  check_run ||--|{ check_result : gives
  check_run ||--o{ check_line : explains
  invoice_line ||--o| match_allocation : uses
  purchase_order_line ||--o{ match_allocation : is_billed_by
  invoice ||--o| exception_case : may_be_held_as
  invoice ||--o{ approval_decision : is_decided_by
  export_batch ||--o{ invoice : contains
  tenant ||--o{ audit_entry : keeps
```

## Every table

| Area | Table | Holds |
|---|---|---|
| Company | `tenant` | A company. Demo companies have an end time |
| | `app_user` | People, their role and state |
| | `user_session` | Hashed session tokens |
| | `passkey_credential`, `passkey_challenge` | Public keys, and challenges that are used once |
| | `delegation` | Away cover |
| Suppliers | `supplier` | Terms, contact we trust, block |
| | `supplier_bank_account` | Encrypted number, last four digits, fingerprint, state |
| | `bank_change` | The four steps, with who and when |
| | `item_alias` | What each supplier calls our items |
| Orders | `purchase_order`, `purchase_order_line` | What was agreed |
| | `goods_receipt`, `goods_receipt_line` | What arrived, was refused, and why |
| Documents | `blob` | File contents, once for each SHA-256 |
| | `document`, `document_page` | The file as received, and pages as redrawn |
| | `extraction_run` | Which reader, how long |
| | `field_reading` | Original, value, certainty, reason, place on the page |
| Invoices | `invoice`, `invoice_line` | The invoice, its state, mark and version |
| | `match_allocation` | Which quantity of an order line this invoice uses |
| | `invoice_touch` | Who entered or corrected it, and so may not approve it |
| | `invoice_event`, `invoice_note` | History and notes |
| Checks | `check_run`, `check_result`, `check_line` | Every run, with the rules version it used |
| | `exception_case` | Why it is held, owner, next step |
| Decisions | `rule_version` | Value bands and tolerances |
| | `approval_decision`, `approval_question` | Decisions, how they were confirmed, questions |
| | `export_batch` | File, count, control total, fingerprint |
| Control | `audit_entry` | The sealed chain |
| | `job` | Work to do |
| | `system_secret` | Keys the app made for itself |

## Rules the database keeps

| Rule | How |
|---|---|
| A company sees only its own rows | Row-level security, forced, on every table with a company |
| Five sides before approval | `check`: `waiting_approval` needs a mark starting `11111` |
| Six sides before payment | `check`: `approved` and `exported` need `111111` |
| The total adds up | `check`: subtotal + tax + delivery within RM 0.05 of the total |
| An invoice is paid once | Unique supplier and cleaned number among live invoices |
| One verified account for each supplier | Partial unique index |
| Bank change: two people, evidence first, a full day | Three `check` constraints |
| Nobody approves their own order or rule | `check`: approver differs from the person who raised it |
| One set of rules in force, one draft | Partial unique indexes |
| History stays | The app's role has no right to update or delete audit entries, events, notes or check results |
| A row never points to another company | Foreign keys between company tables include the company |

## Roles

| Role | Used for | Can it bypass row-level security? |
|---|---|---|
| The account from the host | Connecting, and migrations | Perhaps. That is why no transaction uses it as it is |
| `tm_app` | Every request | No |
| `tm_system` | Sessions, jobs, demo companies | No |

Each transaction begins like this:

```sql
begin;
set local role tm_app;
select set_config('app.tenant_id', '…', true);
```

Without a company the policy raises an error or shows nothing. It never shows everybody's rows.

## Numbers and names

- Money is `numeric(18,2)`. Quantities and unit prices are `numeric(18,4)`. Nothing uses floating point.
- `clean_number` is made by the database from the invoice number without spaces, dashes, slashes and dots, so `KP-7731` and `KP 7731` are the same invoice.
- Migrations are plain SQL in [`src/Touchmark.Api/Migrations`](../src/Touchmark.Api/Migrations), run once each at start, behind a lock.
