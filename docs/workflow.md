# Workflow

How an invoice travels from a page to a payment batch, who does what, and what can stop it.

- [The whole journey](#the-whole-journey)
- [States of an invoice](#states-of-an-invoice)
- [Reading a page](#reading-a-page)
- [The five checks](#the-five-checks)
- [What each stop looks like, and what clears it](#what-each-stop-looks-like-and-what-clears-it)
- [Goods arrive late](#goods-arrive-late)
- [Approval](#approval)
- [A changed bank account](#a-changed-bank-account)
- [Export](#export)
- [Changing the rules](#changing-the-rules)

## The whole journey

```mermaid
sequenceDiagram
  autonumber
  actor C as Accounts clerk
  participant W as Web
  participant A as API
  participant J as Job worker
  participant D as PostgreSQL
  actor S as Storekeeper
  actor M as Approver
  C->>W: Drops a PDF or photo
  W->>A: POST /documents
  A->>A: Type by content, size, pages, lock
  A->>D: File, document and job in one transaction
  A-->>W: 202 Accepted
  J->>D: Takes the job
  J->>J: Reads the page
  J->>D: Fields with certainty, then the checks
  alt A field is unsure
    C->>W: Confirms it on the reading bench
  end
  alt A check fails
    A-->>C: On hold, with one sentence saying why
    S->>A: Records the missing goods
    A->>D: Checks every held invoice of that order again
  end
  M->>A: Approves the exact version on screen
  C->>A: Exports the batch
  A->>D: Batch, control total, audit entries
```

## States of an invoice

```mermaid
stateDiagram-v2
  [*] --> reading
  reading --> needs_reading: a required field is unsure
  reading --> checking: every field is settled
  needs_reading --> checking: a person confirms
  checking --> on_hold: a side fails
  checking --> waiting_approval: five sides struck
  on_hold --> checking: goods, credit note, correction, order linked
  on_hold --> rejected
  needs_reading --> rejected: not an invoice
  waiting_approval --> approved: every needed role has agreed
  waiting_approval --> rejected
  approved --> waiting_approval: undone within 60 seconds
  approved --> exported: in a batch
  exported --> [*]
  rejected --> [*]
```

The database guards these states as well. A row cannot be `waiting_approval` unless its mark starts with `11111`, and cannot be `approved` or `exported` unless the mark is `111111`.

The mark is six characters, one for each side: `1` struck, `0` not started, `x` failed, `w` waiting for a person.

## Reading a page

```mermaid
flowchart TD
  F[File] --> T{Type by its first bytes}
  T -->|not PDF, PNG or JPEG| R[Refused with a reason]
  T -->|PDF| P[pdftotext gives words and positions]
  T -->|picture, or PDF without text| O[Straighten, remove table rules, whiten, Tesseract]
  P --> L[Layout reader finds fields, lines and their boxes]
  O --> L
  L --> V{Vision model connected?}
  V -->|no, the default| C[Certainty for each field]
  V -->|yes| M[Account number painted over, model gives a second opinion]
  M --> K[Trusted only where the page agrees]
  K --> C
  C -->|sure or fairly sure| S[Settled]
  C -->|unsure| B[Reading bench]
```

- Every field keeps the original reading, the final value, how sure the reader was, the reason for doubt, and where it was found on the page.
- Supplier, invoice number, invoice date and total are required. A missing one always goes to a person.
- A letter among digits is doubted. `TGL-33O1` asks whether the third character is a zero.
- Text on a page that speaks to software is reported in the history. No check looks at it.

## The five checks

All of them run every time, so a person sees every problem at once. They are plain C# in [`src/Touchmark.Domain`](../src/Touchmark.Domain).

| Side | Passes when |
|---|---|
| **1 Read** | Every required field is settled, by the reader or by a person |
| **2 Sums** | Quantity × price equals each amount (within RM 0.01), and subtotal, tax and delivery equal the total (within RM 0.05) |
| **3 Supplier** | The supplier is known and not blocked, and the account on the page is the one we verified |
| **4 Single** | No earlier invoice has the same file, or the same supplier and number |
| **5 Match** | Every line is on the order, at the agreed price, for goods that arrived and were not billed before |

The sixth side, **Authority**, closes when the right person approves.

### How a line is matched

```
may bill     = received − already billed
pay quantity = the smaller of invoiced and may bill
price gap    = (invoice price − order price) × pay quantity
price limit  = the smaller of 1% and RM 5.00      (set in Rules)
passes       = nothing extra in quantity, and the price gap is inside the limit
should pay   = pay quantity × invoice price, or the order price when the gap is too large
```

The glove story: 100 cartons ordered at RM 12.00, 90 received, 100 billed. May bill 90, extra 10, should pay RM 1,080.00, over by RM 120.00.

## What each stop looks like, and what clears it

The most serious cause is shown first, followed by "and 2 more".

| Cause | Sentence on screen | Cleared by |
|---|---|---|
| Bank account changed | This asks for payment to a different account. It ends 8830, and we hold 1126. | The four-step bank change |
| Supplier blocked | … is blocked. Nothing can be paid to them. | Unblocking the supplier |
| Certain copy | This is the same as KP-7731, received 22 December. It is the very same file. | Rejecting the copy |
| Supplier unknown | We have no supplier with this name. | Choosing or adding the supplier |
| Sums wrong | Subtotal, tax and delivery make RM 580.00, but the total says RM 680.00. | Correcting the reading, or rejecting |
| Order not found | PO-… does not exist for this supplier. | Linking the right order |
| No order number | There is no order number on this invoice. | Linking an order |
| Item not on order | Line 2 is not on PO-1042. | Choosing the order line, which is remembered for the supplier |
| Goods not received | Nothing has been received on this order yet. | The storekeeper's count |
| Quantity high | Billed for 100, received 90. | More goods, or a credit note for the exact difference |
| Price high | RM 1.50 a box more than the order. | A credit note for the exact difference |
| Possible copy | This may be a copy of USS-1700. Same supplier, date and total. | A person says they are different |

## Goods arrive late

```mermaid
flowchart LR
  A[Storekeeper counts] --> B[Goods note saved]
  B --> C[Every held invoice on that order is checked again]
  C -->|passes now| D[To the approver]
  C -->|still short| E[Stays on hold, with new figures]
```

The storekeeper never sees prices, on screen or in the API's answers. If the connection drops, the count stays on the device and is sent later. The same count sent twice is recorded once.

## Approval

| Invoice value | Who decides |
|---|---|
| Up to RM 5,000.00 | Finance manager |
| RM 5,000.01 to RM 50,000.00 | Finance director |
| Above RM 50,000.00 | Finance director, then managing director |

- An approver sees only what passed five checks and is within their limit.
- No one can approve an invoice they entered or corrected. One person cannot give both approvals.
- A higher role may stand in for a lower one, never the other way round.
- A decision names the version on screen. If the invoice changed, the decision is refused.
- Once a person has a passkey, approval needs it.
- An approval can be undone for 60 seconds, by the person who gave it.

## A changed bank account

```mermaid
flowchart TD
  A[Invoice asks for a different account] --> B[Invoice on hold]
  B --> C[1. Call the contact on the number we already hold]
  C -->|they changed nothing| X[Marked as fraud<br>Invoice rejected]
  C --> D[2. Record a bank letter or statement header]
  D --> E[3. A second person agrees]
  E --> F[4. Wait 24 hours]
  F --> G[Account goes live<br>Held invoices are checked again]
```

The database itself refuses an agreement by the caller, an agreement without evidence, and a start sooner than 24 hours.

## Export

- Only approved invoices whose undo minute has passed, for suppliers without an open bank change.
- Each batch has a number, a count, a control total and a SHA-256 fingerprint. An invoice belongs to one batch only.
- The file is CSV. Cells that could be read as a formula by a spreadsheet are made harmless.
- Touchmark prepares payments. It never moves money.

## Changing the rules

A draft can be tried on the last 90 days before anyone agrees to it: how many reviews it saves, and how much overcharge it lets through. The finance director agrees, never the person who proposed it. Old invoices keep the version of the rules they were checked with.
