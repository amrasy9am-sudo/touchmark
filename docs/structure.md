# Structure

## The system

```mermaid
flowchart TB
  subgraph Browser
    UI[Angular app]
  end
  subgraph Vercel
    ST[Static files and security headers]
    RW["/api is passed on"]
  end
  subgraph Render["Render, Singapore"]
    subgraph API["ASP.NET Core, one container"]
      MW[Headers, session, permission, rate limits]
      MOD[Modules by feature]
      DOM[Touchmark.Domain<br>rules without database or web]
      OUT[Outbox dispatcher] --> HF[Hangfire workers]
      RD[Reading: Poppler, ImageMagick, Tesseract]
    end
  end
  subgraph Neon["Neon, Singapore"]
    DB[(PostgreSQL<br>row-level security)]
  end
  VM[Vision model<br>optional, off by default]
  UI --> ST
  UI --> RW --> MW --> MOD --> DOM
  MOD --> DB
  HF --> RD --> DOM
  HF --> DB
  OUT --> DB
  RD -.-> VM
```

One deployable service, divided inside by feature. A small team can run it, and a part can be moved out later because the rules do not know about the rest.

## The repository

```
touchmark/
├── src/
│   ├── Touchmark.Domain/            Rules only. No packages, no database, no clock
│   │   ├── Money.cs                 Rounding to the sen, text for people
│   │   ├── Matching/LineMatcher.cs  One invoice line against order and goods
│   │   ├── Checks/Sides.cs          The six sides, causes and their order of seriousness
│   │   ├── Checks/CheckRunner.cs    Sums, Supplier, Single, Match, credit notes
│   │   ├── Approvals/Authority.cs   Value bands, who may decide, why not
│   │   └── Audit/Seal.cs            The hash chain and its verification
│   └── Touchmark.Api/
│       ├── Program.cs               Start-up, limits, jobs
│       ├── Migrations/              001 schema, 002 system role. Run at start, once each
│       ├── Modules/                 One file for each feature
│       │   ├── Auth.cs              Demo entry, sessions, passkeys
│       │   ├── Intake.cs            Uploads, samples, redrawn pages
│       │   ├── InvoiceService.cs    Runs the checks, holds, rechecks
│       │   ├── Invoices.cs          Lists, record, corrections, holds
│       │   ├── Approvals.cs         Decisions, undo, questions, export
│       │   ├── Orders.cs            Purchase orders, goods received
│       │   ├── Suppliers.cs         Suppliers, bank changes
│       │   └── Control.cs           Insight, audit, people, rules, health
│       ├── Platform/                Shared ground
│       │   ├── Db.cs                Transactions, roles, small SQL mapper, migrator
│       │   ├── TouchmarkContext.cs  EF Core entities for single records
│       │   ├── Security.cs          Encryption, permissions, sessions
│       │   ├── Audit.cs             Writes sealed entries
│       │   ├── Jobs.cs              Outbox, runner, clean-up
│       │   ├── Json.cs              Decimals as text
│       │   └── Web.cs               Headers, errors, permission check
│       ├── Reading/                 From page to fields
│       │   ├── PageTools.cs         Poppler, ImageMagick and Tesseract under limits
│       │   ├── Words.cs             The layout reader
│       │   ├── ModelReader.cs       Optional vision model
│       │   └── ReadingService.cs    Stores the result, starts the checks
│       └── Demo/                    The invented company and its sample pages
├── tests/Touchmark.Tests/           Rules, reading, API and attacks
├── web/
│   ├── src/app/core/                API client, session, formats, passkeys
│   ├── src/app/ui/                  Mark, lanes, paper, dialogs, guide
│   ├── src/app/pages/               24 pages, each loaded when needed
│   ├── src/styles.css               Colours, type and controls
│   ├── e2e/                         Browser tests
│   ├── scripts/serve.mjs            Serves the build the way production does
│   └── vercel.json                  Hosting, proxy, content policy
├── deploy/imagemagick-policy.xml    Only the picture formats we need
├── docs/                            You are here
├── .github/workflows/ci.yml         The pipeline
├── Dockerfile                       The API image
├── docker-compose.yml               Database and API on one machine
└── render.yaml                      The API service
```

## How a request passes through

1. **Vercel** serves the app and passes `/api` on, so the browser only ever talks to one address and the cookie stays first-party.
2. **Headers and errors.** Every failure becomes Problem Details with a sentence a person can act on.
3. **Same-site check.** Anything but `GET` needs the header `X-Touchmark: 1`.
4. **Session.** The cookie's token is hashed and looked up. The session names the company.
5. **Permission.** Every address names one permission or is marked open. A test fails if one does not.
6. **Transaction.** Opened as `tm_app` with that company set. Row-level security filters the rest.
7. **Rules.** The module gathers facts, `Touchmark.Domain` decides, the module stores the result, its history and a sealed audit entry together.

## How background work runs

```mermaid
flowchart TD
  A[Request] -->|same transaction| B[(job)]
  A -->|after commit| C((bell))
  C --> D[Dispatcher] -->|for update skip locked| B
  D --> E[Hangfire] --> F[Job runner]
  F -->|done| B
  F -->|fails| G[Again after 15 s, 60 s, 300 s] --> F
  G -->|fourth failure| H[Stuck, shown on System health]
```

The dispatcher also looks every 15 seconds. A running job says every 10 seconds that it is alive, and one that has been quiet for 45 seconds is taken up again, because its server stopped half way. Every job is safe to run twice. A sweep every ten minutes removes demo companies that have ended.

## Choices worth explaining

See [decisions.md](decisions.md).
