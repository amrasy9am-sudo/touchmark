# Every page

24 pages, each loaded only when it is opened. For each one: who sees it, what it is for, what is on it, why it looks the way it does, and what it asks the API for. All names, companies, numbers and accounts are invented.

The language behind the pages is in [design.md](design.md).

- **Getting in**: [Start](#start), [Your account](#your-account)
- **Invoices**: [Today](#today), [Invoices](#invoices), [Add invoices](#add-invoices), [Reading bench](#reading-bench), [Invoice record](#invoice-record), [Match](#match), [Match: a different bank account](#match-a-different-bank-account), [Match: two copies](#match-two-copies), [Match: no order](#match-no-order), [On hold](#on-hold)
- **Deciding**: [Approvals](#approvals)
- **Orders and goods**: [Purchase orders](#purchase-orders), [New order](#new-order), [Order](#order), [Goods in](#goods-in), [Receive goods](#receive-goods)
- **Suppliers**: [Suppliers](#suppliers), [Supplier and bank change](#supplier-and-bank-change)
- **Paying and learning**: [Exports](#exports), [Insight](#insight), [How well we read](#how-well-we-read)
- **Control**: [Audit trail](#audit-trail), [People and roles](#people-and-roles), [Rules](#rules), [System health](#system-health)
- [On a phone](#on-a-phone)

## Getting in

### Start

Step into an invented company in one press.

![Start](screens/welcome.webp)

| | |
|---|---|
| **Address** | `/` |
| **Seen by** | Anyone |
| **Uses** | `POST /demo/start` |

**On the page**

- The cover shows the three papers and the pewter mark, so the story is told before any text is read.
- Six people, each with one line about their day. Pressing one prepares a private company and signs in.
- The six questions of the mark, in order.

**Why it is like this.** No sign-up form, because the first minute decides whether someone looks further. If the free server is asleep, the page says it is waking up and does not leave the person guessing.

### Your account

Register a passkey, see when the demo ends, leave.

![Your account](screens/account.webp)

| | |
|---|---|
| **Address** | `/account` |
| **Seen by** | Everyone |
| **Uses** | `GET /me`, `POST /auth/passkey/register-options`, `POST /auth/passkey/register`, `POST /auth/sign-out` |

**On the page**

- Passkeys on this account, with the device and date.
- When the company and everything in it is deleted.

**Why it is like this.** From the first passkey on, every approval asks for it.

## Invoices

### Today

Answers one question: what needs me now?

![Today](screens/today.webp)

| | |
|---|---|
| **Address** | `/today` |
| **Seen by** | Those who see invoices |
| **Uses** | `GET /today`, `POST /questions/{id}/answer` |

**On the page**

- Five counts from reading to export. Each leads to its list.
- **Start here**: every invoice that needs a person, with its mark, the reason in one sentence and the next step.
- Questions from approvers, answered in place.
- Amounts due in the next 7, 14 and 30 days, and what happened lately.

**Why it is like this.** Counts are doors, not decoration. The list explains itself, so nobody opens an invoice only to find out why it is there.

### Invoices

Find any invoice.

![Invoices](screens/invoices.webp)

| | |
|---|---|
| **Address** | `/invoices` |
| **Seen by** | Those who see invoices |
| **Uses** | `GET /invoices` |

**On the page**

- One search box for number, supplier, order or amount.
- States as tags with their counts, which filter when pressed.
- A mark in front of each row.

**Why it is like this.** The column of marks can be scanned faster than words. `J`, `K` and `Enter` work here.

### Add invoices

From a file to a checked invoice.

![Add invoices](screens/intake.webp)

| | |
|---|---|
| **Address** | `/invoices/add` |
| **Seen by** | Accounts clerk, finance manager |
| **Uses** | `POST /documents`, `POST /documents/sample/{kind}`, `GET /documents` |

**On the page**

- Drop files, or choose them. PDF, JPG and PNG up to 15 MB and 30 pages.
- Seven sample pages for the demo, each showing one situation.
- Latest files with the result as it arrives, including pages that contain instructions to software.

**Why it is like this.** Uploading does not block. A person can leave, and reading carries on. A refused file says why.

### Reading bench

Confirm only what the reader doubted.

![Reading bench](screens/bench.webp)

| | |
|---|---|
| **Address** | `/invoices/:id/read` |
| **Seen by** | Accounts clerk, finance manager |
| **Uses** | `GET /invoices/{id}`, `PATCH /invoices/{id}/fields`, `POST /invoices/{id}/confirm` |

**On the page**

- The page on the left, with the place of the current field outlined.
- Ten fields on the right. Doubtful ones are yellow and say why.
- Lines that can be corrected, with a running total against the subtotal.

**Why it is like this.** `Tab` skips settled fields. The reader's original value is kept beside every correction, which is what the accuracy page is built from.

### Invoice record

Everything about one invoice, for ever.

![Invoice record](screens/record.webp)

| | |
|---|---|
| **Address** | `/invoices/:id` |
| **Seen by** | Those who see invoices |
| **Uses** | `GET /invoices/{id}`, `POST /invoices/{id}/notes` |

**On the page**

- The page, the mark at full size with a sentence for each side, and the details.
- What happened, in order, with the person and time.
- Notes and questions, which cannot be edited later.

**Why it is like this.** An auditor should not need a second screen. It prints without buttons.

### Match

Show what does not line up, and settle it.

![Match](screens/match.webp)

| | |
|---|---|
| **Address** | `/invoices/:id/match` |
| **Seen by** | Those who see invoices |
| **Uses** | `GET /invoices/{id}`, `POST /invoices/{id}/credit`, `link-order`, `link-line`, `not-a-copy`, `reject` |

**On the page**

- Order, received and invoice as three bars. The missing part is hatched in red.
- Prices the same way.
- Below the perforation: what the invoice says, what we should pay, the overcharge, and how it was worked out.
- The one action that settles this cause, and a ready message to the supplier with the exact figures.

**Why it is like this.** This is the screen the product is built around. The person sees the difference before reading it.

### Match: a different bank account

The common shape of invoice fraud.

![Match: a different bank account](screens/bank-match.webp)

| | |
|---|---|
| **Address** | `/invoices/:id/match` |
| **Seen by** | Those who see invoices |
| **Uses** | `POST /invoices/{id}/bank-change` |

**On the page**

- Both accounts, large, by their last four digits.
- The goods agree, and the invoice is still stopped.

**Why it is like this.** There is no button to accept the new account here. It leads to a separate process with a second person.

### Match: two copies

The same bill, sent twice.

![Match: two copies](screens/copy.webp)

| | |
|---|---|
| **Address** | `/invoices/:id/match` |
| **Seen by** | Those who see invoices |
| **Uses** | `POST /invoices/{id}/reject`, `POST /invoices/{id}/not-a-copy` |

**On the page**

- Both pages side by side, with when each arrived and where it stands.

**Why it is like this.** Certain copies can only be rejected. Possible ones, with the same supplier, date and total, ask a person, because monthly bills look alike.

### Match: no order

A bill nobody can place.

![Match: no order](screens/no-order.webp)

| | |
|---|---|
| **Address** | `/invoices/:id/match` |
| **Seen by** | Those who see invoices |
| **Uses** | `POST /invoices/{id}/link-order` |

**On the page**

- What was billed, and which documents are missing.

**Why it is like this.** Linking accepts only orders of this supplier.

### On hold

Everything that stopped, by cause.

![On hold](screens/holds.webp)

| | |
|---|---|
| **Address** | `/invoices/on-hold` |
| **Seen by** | Those who see invoices |
| **Uses** | `GET /exceptions`, `POST /exceptions/{id}/next-step`, `POST /exceptions/{id}/assign` |

**On the page**

- Causes with their counts, which filter the list.
- For each invoice: what is wrong, the difference in ringgit, the owner, its age and the next step.

**Why it is like this.** Every hold has one owner. A hold without a next step looks unfinished on purpose.

## Deciding

### Approvals

Decide with the facts in view.

![Approvals](screens/approvals.webp)

| | |
|---|---|
| **Address** | `/approvals` |
| **Seen by** | Finance manager, finance director, managing director |
| **Uses** | `GET /approvals`, `POST /approvals/{id}/decision`, `undo`, `question` |

**On the page**

- Only invoices that passed five checks, within this person's limit and not touched by them.
- The amount, what it is for, order against goods against invoice.
- How it compares with this supplier's last year.
- Approve, ask a question, or reject with a reason. Approving can be undone for 60 seconds.

**Why it is like this.** On a phone the three buttons stay within reach of the thumb. The comparison with the past matters more than another chart.

## Orders and goods

### Purchase orders

What was promised, arrived and was billed.

![Purchase orders](screens/orders.webp)

| | |
|---|---|
| **Address** | `/orders` |
| **Seen by** | Everyone except the administrator |
| **Uses** | `GET /orders` |

**On the page**

- Two small bars for each order: goods in yellow, billing in blue.
- A state in words, such as Part delivered or Billed more than received.
- Closed orders are folded away.

**Why it is like this.** A blue bar longer than the yellow one is the whole warning. The storekeeper sees the same list without prices.

### New order

Raise an order.

![New order](screens/order-new.webp)

| | |
|---|---|
| **Address** | `/orders/new` |
| **Seen by** | Accounts clerk, finance manager |
| **Uses** | `POST /orders` |

**On the page**

- Supplier, cost centre, date needed, and lines with a running total.

**Why it is like this.** Another person approves it before goods or invoices can use it.

### Order

One order and its paper trail.

![Order](screens/order.webp)

| | |
|---|---|
| **Address** | `/orders/:id` |
| **Seen by** | Everyone except the administrator |
| **Uses** | `GET /orders/{id}`, `POST /orders/{id}/approve`, `close` |

**On the page**

- Ordered, received and billed for each line.
- What is left, worked out and never typed.
- Order, goods notes and invoices in order of time, in their paper colours.

**Why it is like this.** Closing the balance needs a reason, because later invoices will stop.

### Goods in

Which delivery is at the door?

![Goods in](screens/goods.webp)

| | |
|---|---|
| **Address** | `/goods` |
| **Seen by** | Storekeeper |
| **Uses** | `GET /orders` |

**On the page**

- A card for each order still expected, by supplier, with what is still to come.

**Why it is like this.** Cards and not a table: this page is used standing up, on a tablet.

### Receive goods

Count what the driver brought.

![Receive goods](screens/receive.webp)

| | |
|---|---|
| **Address** | `/goods/:id` |
| **Seen by** | Storekeeper |
| **Uses** | `GET /orders/{id}`, `POST /goods-receipts` |

**On the page**

- One number, very large, with plus and minus.
- All arrived, or none arrived, in one press.
- If something is short: not on the truck, arrived damaged, or wrong item.
- A note for accounts.

**Why it is like this.** No prices anywhere, so the count cannot be bent to fit a bill. A lost connection keeps the count on the device.

## Suppliers

### Suppliers

Who we pay, and how well their paperwork does.

![Suppliers](screens/suppliers.webp)

| | |
|---|---|
| **Address** | `/suppliers` |
| **Seen by** | Those who see suppliers |
| **Uses** | `GET /suppliers`, `POST /suppliers` |

**On the page**

- Last four digits of the account, terms, value in twelve months.
- How many of their invoices pass the first time.
- Add a supplier. The new one cannot be paid until its account is verified.

**Why it is like this.** The share that passes first time starts useful conversations with suppliers.

### Supplier and bank change

Four steps between a new account and the first payment.

![Supplier and bank change](screens/supplier.webp)

| | |
|---|---|
| **Address** | `/suppliers/:id` |
| **Seen by** | Those who see suppliers |
| **Uses** | `GET /suppliers/{id}`, `POST /bank-changes/{id}/call`, `evidence`, `agree`, `cancel`, `fraud`, `POST /suppliers/{id}/block` |

**On the page**

- Old and new account.
- The steps with who did each and when. Only the next possible one has a button.
- The contact we trust, and since when.
- Two ways out: keep the old account, or mark as fraud.

**Why it is like this.** The phone number shown is the one we already held, never the one on the invoice. The page says why it is being slow.

## Paying and learning

### Exports

Hand approved invoices to the accounting system.

![Exports](screens/exports.webp)

| | |
|---|---|
| **Address** | `/exports` |
| **Seen by** | Accounts clerk, finance manager |
| **Uses** | `GET /exports`, `POST /exports`, `GET /exports/{id}/file`, `POST /exports/{id}/received` |

**On the page**

- The next batch with account codes and a control total.
- Invoices that wait for the undo minute or a bank check are marked.
- Earlier batches, their files, and whether they were received.

**Why it is like this.** It says plainly that Touchmark never moves money.

### Insight

Is it working?

![Insight](screens/insight.webp)

| | |
|---|---|
| **Address** | `/insight` |
| **Seen by** | Those who see insight |
| **Uses** | `GET /insight` |

**On the page**

- Share of invoices that needed nobody until approval, by month.
- Overcharges stopped before payment, by cause.
- Days from arrival to approval, the middle and the slowest tenth.

**Why it is like this.** Three answers, not twelve charts. The page says that the history is invented for the demo.

### How well we read

Is the reader honest about its doubt?

![How well we read](screens/accuracy.webp)

| | |
|---|---|
| **Address** | `/insight/accuracy` |
| **Seen by** | Those who see insight |
| **Uses** | `GET /insight/accuracy` |

**On the page**

- Right first time, by field.
- What it called sure, fairly sure and unsure, against what was actually right.
- The latest corrections.

**Why it is like this.** The number that matters is how many fields were marked sure and turned out wrong, so it has its own sentence.

## Control

### Audit trail

Prove that nothing was changed afterwards.

![Audit trail](screens/audit.webp)

| | |
|---|---|
| **Address** | `/audit` |
| **Seen by** | Finance manager and above, administrator, auditor |
| **Uses** | `GET /audit`, `POST /audit/verify`, `GET /audit/export`, `POST /demo/tamper` |

**On the page**

- Every act, sealed to the one before it. A row opens to show its seals.
- Verify the chain, or export it for an auditor.
- In the demo: change an entry directly in the database, then watch it be found by number.

**Why it is like this.** Trust is shown by breaking it. The picture shows a chain that was tampered with.

### People and roles

Who may do what.

![People and roles](screens/people.webp)

| | |
|---|---|
| **Address** | `/people` |
| **Seen by** | Administrator |
| **Uses** | `GET /people`, `POST /people`, `POST /people/{id}/end`, `POST /delegations` |

**On the page**

- Role, approval limit, how they sign in, last seen.
- Invite someone, set away cover, end access.
- The two duties that are always kept apart, in words.

**Why it is like this.** Ending access takes effect at once and asks for the name to be typed. Cover passes the work, not the limit.

### Rules

Who approves what, and how close is close enough.

![Rules](screens/rules.webp)

| | |
|---|---|
| **Address** | `/rules` |
| **Seen by** | Finance roles, administrator |
| **Uses** | `GET /rules`, `POST /rules/drafts`, `GET /rules/trial`, `POST /rules/agree` |

**On the page**

- Value bands, tolerances, versions.
- Try a price tolerance on the last 90 days before anyone agrees to it.

**Why it is like this.** The result is one sentence: this draft saves so many reviews and costs so much.

### System health

Is anything stuck?

![System health](screens/health.webp)

| | |
|---|---|
| **Address** | `/health` |
| **Seen by** | Administrator |
| **Uses** | `GET /health/summary`, `POST /jobs/{id}/retry` |

**On the page**

- Database answer time, time to read a page, waiting and stuck jobs.
- The latest jobs, with tries and a button to try again.
- Which reader is working, and whether anything leaves the server.

**Why it is like this.** Four numbers, green unless something needs a person.

## On a phone

Counting goods and approving happen away from a desk, so they were designed for a phone first. No page is wider than the screen, and a test checks it.

![Match, receiving goods and approving on a phone](screens/phone.webp)
