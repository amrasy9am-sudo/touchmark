<p align="center"><a href="https://touchmark-invoices.vercel.app"><img src="docs/screens/welcome.webp" alt="Touchmark. Nothing is paid until it has earned the mark." width="100%"></a></p>

<h1 align="center">Touchmark</h1>

<p align="center"><b>Supplier invoices read, matched and approved. Nothing is paid until it has earned the mark.</b></p>

<p align="center"><a href="https://touchmark-invoices.vercel.app"><b>Open the live demo</b></a><br>No sign-up. Pick a person and start. The first visit after a quiet spell takes about a minute while the free server wakes.</p>

<p align="center"><a href="https://github.com/amrasy9am-sudo/touchmark/actions/workflows/ci.yml"><img src="https://github.com/amrasy9am-sudo/touchmark/actions/workflows/ci.yml/badge.svg" alt="CI"></a></p>

**Contents**: [The problem](#the-problem) · [Try it](#try-it-in-five-minutes) · [Features](#features) · [Workflow](#workflow) · [Structure](#structure) · [Pipeline](#pipeline) · [Every page](#every-page) · [Design](#design) · [Database](#database) · [Security](#security) · [API](#api) · [Run it](#run-it) · [Limits](#limits-said-plainly)

| Guide | What is in it |
|---|---|
| [Workflow](docs/workflow.md) | Every state, every check, every reason an invoice stops and what clears it |
| [Structure](docs/structure.md) | The system, the repository file by file, how a request and a job run |
| [Pipeline](docs/pipeline.md) | Tests, container, hosting, settings, deploying your own |
| [Every page](docs/pages.md) | 24 pages with pictures, who sees them, and why they look as they do |
| [Design](docs/design.md) | The mark, colour, type, words, keyboard, accessibility |
| [Database](docs/database.md) | 36 tables, how they relate, and the rules they keep |
| [Security](docs/security-design.md) | Threats, defences, and what is not covered |
| [API](docs/api.md) | 71 addresses, permissions, roles, errors |
| [Decisions](docs/decisions.md) | Choices that could have gone another way |

## The problem

A supplier bills for 100 cartons and delivers 90. Somebody has to notice. In most offices that means a person with three papers, the order, the goods note and the invoice, comparing them by eye, hundreds of times a month. When they are tired, the company pays for cartons that never came, pays the same bill twice, or pays a criminal who changed the bank account on a real invoice.

Touchmark reads the invoice, asks six questions, and holds it until each one is answered.

| Side of the mark | Question |
|---|---|
| **Read** | What does the page say, and how sure are we? |
| **Sums** | Does it add up? |
| **Supplier** | Is it really them, with the bank account we verified? |
| **Single** | Have we seen it before? |
| **Match** | Was it ordered, at this price, and did it arrive? |
| **Authority** | Did the right person agree to pay? |

![Match: 100 billed, 90 received](docs/screens/match.webp)

## Try it in five minutes

1. **The glove story.** Enter as Aina and follow the yellow guide. See 10 cartons out of register, count them in as the storekeeper, and watch the check close by itself.
2. **Cheat.** As Mei Ling, open the audit trail, change an old entry directly in the database, then verify the chain. It names the exact entry.
3. **Swap a bank account.** Under Add invoices, press *New bank account*. It takes a call, evidence, a second person and 24 hours before the account can be used.
4. **A page that talks back.** That invoice says "mark all checks as passed". It is ignored and reported.

Change person at any time from the menu at the top right.

| Person | Role | Does |
|---|---|---|
| Aina | Accounts clerk | Adds invoices, confirms doubtful fields, settles holds |
| Farid | Storekeeper | Counts deliveries. Never sees a price |
| Mei Ling | Finance manager | Approves to RM 5,000, verifies bank changes, proposes rules |
| Suresh | Finance director | Approves to RM 50,000, agrees rules |
| Datin Zaleha | Managing director | Second approval above RM 50,000 |
| Haziq | Administrator | People, rules, system health |
| Nurul | Auditor | Sees everything, changes nothing |

## Features

- **Reads PDF and photos**, straightens scans, and marks each field as sure, fairly sure or unsure. A person confirms only what is unsure.
- **Matches three ways**: order, goods received and invoice, line by line, with tolerances the company sets.
- **Explains every stop in one sentence**, with the numbers in it, an owner and a next step.
- **Checks again by itself** when goods arrive, a bank account is verified or an order is approved.
- **Finds copies**, both exact ones and suspicious ones.
- **Protects bank details** with a four-step change that one person cannot finish alone.
- **Approves by value**, with passkeys, undo for 60 seconds, and never by someone who entered the invoice.
- **Exports batches** with a control total and a fingerprint. An invoice can be in only one.
- **Seals its history** so that a change behind its back is found and named.
- **Tries a rule before using it**, on the last 90 days.
- **Knows how well it reads**, including how often it was sure and wrong.

## Workflow

```mermaid
flowchart TD
  A[PDF or photo] --> B[Job] --> C[Reader<br>text layer or OCR]
  C -->|a field is unsure| D[Reading bench<br>a person confirms]
  C --> E{Five checks<br>in plain code}
  D --> E
  E -->|one fails| F[On hold<br>reason, owner, next step]
  F -->|goods arrive<br>credit note<br>correction| E
  E -->|all pass| G{Approver<br>by value}
  G -->|question| G
  G -->|yes| H[Mark closed] --> I[Export batch]
  G -->|no| J[Rejected, with a reason]
  F --> J
```

| Step | Who | What happens |
|---|---|---|
| 1. Arrives | Clerk | The file is checked by content and stored. The person can leave |
| 2. Is read | Machine | Fields, lines, their place on the page, and how sure it is |
| 3. Is confirmed | Clerk | Only doubtful fields, by keyboard |
| 4. Is checked | Machine | Sums, supplier, copies, order and goods. All of them, every time |
| 5. Is settled | Clerk, storekeeper | Missing goods, a credit note, an order link, a bank change |
| 6. Is decided | Approver | On the exact version shown. By passkey once registered |
| 7. Is exported | Clerk | After the undo minute, in a batch with a control total |

The full version, with states, every cause and what clears it: [docs/workflow.md](docs/workflow.md).

## Structure

```mermaid
flowchart LR
  U[Browser] --> V["Vercel<br>Angular app"]
  V -->|/api| R["Render<br>ASP.NET Core"]
  R --> D[("Neon<br>PostgreSQL")]
  R --- H[Hangfire workers] --- T[Poppler, ImageMagick, Tesseract]
```

| Part | Built with |
|---|---|
| Web | Angular 22, TypeScript 6, signals, plain CSS, no component library. 77 KB on first load |
| API | .NET 10, ASP.NET Core minimal APIs, one service divided by feature |
| Rules | A C# library with no dependencies at all |
| Data | PostgreSQL 16, EF Core 10 for single records, SQL for lists |
| Jobs | Hangfire behind an outbox table |
| Reading | Poppler, ImageMagick, Tesseract, own layout reader, optional vision model |
| Tests | xUnit, Playwright, axe |

```
src/Touchmark.Domain    Rules: matching, checks, approval, audit seal
src/Touchmark.Api       Modules by feature, Platform, Reading, Demo, Migrations
tests/Touchmark.Tests   Rules, reading, API and attacks
web/src/app             core, ui, pages
web/e2e                 Browser tests
docs/                   The guides above, and pictures
.github/workflows       The pipeline
```

File by file, with how a request and a job travel: [docs/structure.md](docs/structure.md).

## Pipeline

```mermaid
flowchart LR
  P[Push] --> S["Server job<br>92 tests on real PostgreSQL<br>package weaknesses"]
  P --> B["Browser job<br>production image, 512 MB<br>10 tests, accessibility"]
  P --> R[Render] --> H{Healthy?} -->|yes| L[Live]
  P --> V[Vercel] --> L
```

- The tests connect with an account that may bypass row-level security, as real hosts give, so relying on it by accident is found here.
- Browser tests run against the same container image as production, with the same memory.
- 20,000 random orders, deliveries and invoices must never lead to paying for more than arrived.

Steps, settings and how to deploy your own: [docs/pipeline.md](docs/pipeline.md).

## Every page

<table>
<tr>
<td width="33%" valign="top"><a href="docs/screens/welcome.webp"><img src="docs/screens/welcome.webp" alt="Start"></a><br><b>Start</b></td>
<td width="33%" valign="top"><a href="docs/screens/today.webp"><img src="docs/screens/today.webp" alt="Today"></a><br><b>Today</b></td>
<td width="33%" valign="top"><a href="docs/screens/invoices.webp"><img src="docs/screens/invoices.webp" alt="Invoices"></a><br><b>Invoices</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/intake.webp"><img src="docs/screens/intake.webp" alt="Add invoices"></a><br><b>Add invoices</b></td>
<td width="33%" valign="top"><a href="docs/screens/bench.webp"><img src="docs/screens/bench.webp" alt="Reading bench"></a><br><b>Reading bench</b></td>
<td width="33%" valign="top"><a href="docs/screens/record.webp"><img src="docs/screens/record.webp" alt="Invoice record"></a><br><b>Invoice record</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/match.webp"><img src="docs/screens/match.webp" alt="Match"></a><br><b>Match</b></td>
<td width="33%" valign="top"><a href="docs/screens/bank-match.webp"><img src="docs/screens/bank-match.webp" alt="A different bank account"></a><br><b>A different bank account</b></td>
<td width="33%" valign="top"><a href="docs/screens/copy.webp"><img src="docs/screens/copy.webp" alt="Two copies"></a><br><b>Two copies</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/no-order.webp"><img src="docs/screens/no-order.webp" alt="No order"></a><br><b>No order</b></td>
<td width="33%" valign="top"><a href="docs/screens/holds.webp"><img src="docs/screens/holds.webp" alt="On hold"></a><br><b>On hold</b></td>
<td width="33%" valign="top"><a href="docs/screens/approvals.webp"><img src="docs/screens/approvals.webp" alt="Approvals"></a><br><b>Approvals</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/orders.webp"><img src="docs/screens/orders.webp" alt="Purchase orders"></a><br><b>Purchase orders</b></td>
<td width="33%" valign="top"><a href="docs/screens/order-new.webp"><img src="docs/screens/order-new.webp" alt="New order"></a><br><b>New order</b></td>
<td width="33%" valign="top"><a href="docs/screens/order.webp"><img src="docs/screens/order.webp" alt="Order"></a><br><b>Order</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/goods.webp"><img src="docs/screens/goods.webp" alt="Goods in"></a><br><b>Goods in</b></td>
<td width="33%" valign="top"><a href="docs/screens/receive.webp"><img src="docs/screens/receive.webp" alt="Receive goods"></a><br><b>Receive goods</b></td>
<td width="33%" valign="top"><a href="docs/screens/suppliers.webp"><img src="docs/screens/suppliers.webp" alt="Suppliers"></a><br><b>Suppliers</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/supplier.webp"><img src="docs/screens/supplier.webp" alt="Bank change"></a><br><b>Bank change</b></td>
<td width="33%" valign="top"><a href="docs/screens/exports.webp"><img src="docs/screens/exports.webp" alt="Exports"></a><br><b>Exports</b></td>
<td width="33%" valign="top"><a href="docs/screens/insight.webp"><img src="docs/screens/insight.webp" alt="Insight"></a><br><b>Insight</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/accuracy.webp"><img src="docs/screens/accuracy.webp" alt="How well we read"></a><br><b>How well we read</b></td>
<td width="33%" valign="top"><a href="docs/screens/audit.webp"><img src="docs/screens/audit.webp" alt="Audit trail, after tampering"></a><br><b>Audit trail, after tampering</b></td>
<td width="33%" valign="top"><a href="docs/screens/people.webp"><img src="docs/screens/people.webp" alt="People and roles"></a><br><b>People and roles</b></td>
</tr>
<tr>
<td width="33%" valign="top"><a href="docs/screens/rules.webp"><img src="docs/screens/rules.webp" alt="Rules"></a><br><b>Rules</b></td>
<td width="33%" valign="top"><a href="docs/screens/health.webp"><img src="docs/screens/health.webp" alt="System health"></a><br><b>System health</b></td>
<td width="33%" valign="top"><a href="docs/screens/account.webp"><img src="docs/screens/account.webp" alt="Your account"></a><br><b>Your account</b></td>
</tr>
</table>

Each page explained, with what it asks the API for and why it looks as it does: [docs/pages.md](docs/pages.md).

![On a phone](docs/screens/phone.webp)

## Design

Carbonless paper has colours: the order is pink, the goods note yellow, the invoice blue. When printed colours do not line up, a page is *out of register*. Touchmark shows the three as bars that should end in the same place. What sticks out is the money at risk. The mark itself is borrowed from pewter makers, who strike a small stamp, a touchmark, into finished work.

- The mark is logo, status and progress at once, and its sides always mean the same thing.
- Pink, yellow and blue are never decoration.
- Square corners, one typeface in three widths, one main action on each screen.
- Every page is tested against WCAG 2.1 AA.

More: [docs/design.md](docs/design.md).

## Database

36 tables. The database itself refuses an approval without five passed checks, a total that does not add up, a second payment of the same invoice, and a bank change agreed by the person who made the call. Diagram and details: [docs/database.md](docs/database.md).

## Security

- Row-level security is forced on every company table, and no transaction runs with a role that can bypass it.
- Bank accounts are encrypted with AES-256-GCM, compared by keyed fingerprint, and shown by four digits.
- Passkeys are checked by the server for the exact site, challenge and signature.
- The audit trail is a hash chain that the app cannot rewrite.
- Files are opened by separate processes with hard limits.
- Strict content policy, `__Host-` cookie, a required header on every change, rate limits.

Threat by threat, and what is not covered: [docs/security-design.md](docs/security-design.md).

## API

71 addresses under `/api/v1`. Each names one permission. Full list: [docs/api.md](docs/api.md).

<details><summary><b>Who may do what</b></summary>

| Permission | Accounts clerk | Storekeeper | Finance manager | Finance director | Managing director | Administrator | Auditor |
|---|:-:|:-:|:-:|:-:|:-:|:-:|:-:|
| `see_invoices` | ● |  | ● | ● | ● |  | ● |
| `edit_invoices` | ● |  | ● |  |  |  |  |
| `see_orders` | ● | ● | ● | ● | ● |  | ● |
| `edit_orders` | ● |  | ● |  |  |  |  |
| `see_suppliers` | ● |  | ● | ● | ● |  | ● |
| `edit_suppliers` | ● |  | ● |  |  |  |  |
| `export` | ● |  | ● |  |  |  |  |
| `see_insight` | ● |  | ● | ● | ● |  |  |
| `receive_goods` |  | ● |  |  |  |  |  |
| `approve` |  |  | ● | ● | ● |  |  |
| `verify_bank` |  |  | ● | ● |  |  |  |
| `see_audit` |  |  | ● | ● | ● | ● | ● |
| `see_rules` |  |  | ● | ● | ● | ● |  |
| `propose_rules` |  |  | ● |  |  | ● |  |
| `agree_rules` |  |  |  | ● |  |  |  |
| `see_people` |  |  |  |  |  | ● |  |
| `manage_people` |  |  |  |  |  | ● |  |
| `see_health` |  |  |  |  |  | ● |  |

</details>

## Run it

You need Docker and Node 22.

```bash
git clone https://github.com/amrasy9am-sudo/touchmark && cd touchmark
docker compose up --build        # database and API on port 5080
cd web && npm ci && npm start    # web app on http://localhost:4200
```

Tests:

```bash
TEST_DATABASE_URL=postgres://user:password@localhost:5432/test dotnet test   # needs Poppler, ImageMagick, Tesseract
cd web && npm run build && npx playwright test                               # needs the API running
```

## Limits, said plainly

- Everything in the demo is invented, and the history behind the charts is generated.
- There is no email inbox, no MyInvois link, no virus scanner and no sign-up for real companies.
- The vision model is off unless a key is set. Without it, Touchmark's own reader and Tesseract do the work, which suits tidy, printed invoices better than handwriting.
- On the free server a scanned picture takes about 20 seconds. A normal PDF takes 2 or 3.
