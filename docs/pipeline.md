# Pipeline

```mermaid
flowchart LR
  P[Push to main] --> S & B
  subgraph CI["GitHub Actions"]
    S["server<br>93 tests on PostgreSQL 16<br>known weaknesses in packages"]
    B["browser<br>builds the production image<br>runs it with 512 MB<br>10 browser tests"]
  end
  P --> R[Render builds the API image]
  P --> V[Vercel builds the web app]
  R --> H{"/api/v1/ping answers?"}
  H -->|yes| L[New version takes over]
  H -->|no| O[Old version stays]
```

The workflow is [`.github/workflows/ci.yml`](../.github/workflows/ci.yml).

## The server job

| Step | Why |
|---|---|
| PostgreSQL 16 as a service | The rules in the database are part of the product, so nothing is faked |
| Create `tm_owner` with `bypassrls` | Hosts such as Neon give an account like this. Code that quietly relied on the account's own limits would fail here first |
| Install Poppler, ImageMagick, Tesseract | Reading is tested on real pages, clean and scanned |
| `dotnet test` | Rules, reading, API journeys, isolation, tampering, concurrency, hostile files |
| `dotnet list package --vulnerable` | Fails when a package, or a package behind it, has a known weakness |

## The browser job

| Step | Why |
|---|---|
| `docker build` | The same image as production, with its strict ImageMagick policy |
| `docker run --memory 512m` | The same memory as the free plan |
| `npm audit` and `ng build` | Known weaknesses in what is shipped, type errors in every template |
| `playwright test` | The journeys below, behind the real content policy |

## What is tested

**93 server tests**

| Group | Examples |
|---|---|
| Matching | Worked situations, and 20,000 random ones that must never pay for more than arrived |
| Checks | Sums, accounts, copies, credit notes, two lines sharing the same goods |
| Approval | Value bands, own work, lower and higher roles, old versions, gaps between bands |
| Audit chain | Changed, removed and resealed entries are named |
| Reading | Clean page, scanned page, a letter among digits, impossible dates, masking, a page that gives orders |
| Journeys | Late goods, credit note, linking an order, bank change, undo and export, rule change |
| Defences | One company reaching for another, roles, two approvals at once, tampering, other sites, hostile files, ended access, passkeys |

**10 browser tests**: the glove story from start to end, a file read without a person, the reading bench by keyboard alone, a bank change with two people, passkey registration and use, a stolen link, every page against WCAG 2.1 AA with axe, no page wider than a phone, a decision on a phone, and nothing covering its buttons.

## Hosting

| Part | Host | Set by |
|---|---|---|
| Web | Vercel | [`web/vercel.json`](../web/vercel.json): build, `/api` proxy, content policy, caching |
| API | Render, Docker, Singapore | [`Dockerfile`](../Dockerfile), [`render.yaml`](../render.yaml) |
| Database | Neon, PostgreSQL, Singapore | Migrations at start |

Render and Vercel start on every push to `main`, at the same time as the tests. `render.yaml` describes the same service for anyone who prefers a blueprint, with one difference: it waits for the tests to pass first.

### Settings

| Name | Needed | What it is |
|---|---|---|
| `DATABASE_URL` | Yes | Direct address, not the pooled one |
| `SITE_ORIGIN` | Yes | Address of the web app. Passkeys are tied to it |
| `DEMO_LIMIT` | No | Demo companies at one time |
| `START_LIMIT` | No | Demo starts for one address in ten minutes |
| `TOUCHMARK_MASTER_KEY` | No | 64 hexadecimal characters. Without it a key is made and kept in the database, out of the app role's reach |
| `READER_URL`, `READER_KEY`, `READER_MODEL` | No | A vision model for a second opinion |
| `READER_DAILY_LIMIT` | No | Pages a day sent to it, for each company |

## Deploying your own

1. Create a PostgreSQL 16 database and copy its **direct** address.
2. On Render, create a web service from this repository with Docker, and set `DATABASE_URL`, `SITE_ORIGIN` and the health path `/api/v1/ping`.
3. Put the service's address in the `rewrites` of `web/vercel.json`.
4. On Vercel, import the repository with `web` as the root directory.
5. Set `SITE_ORIGIN` to the final web address, exactly.
