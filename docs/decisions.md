# Decisions

Short notes on choices that could have gone another way.

**Decimals travel as text.** JavaScript numbers cannot hold every amount exactly, so the API sends `"1200.00"`, never `1200.0`.

**Rules live apart from everything else.** `Touchmark.Domain` has no database, no web and no clock. The same input always gives the same answer, so 20,000 random orders, deliveries and invoices can be tried in a second.

**PostgreSQL keeps companies apart, not the code.** Each request opens a transaction as the role `tm_app` with one company set. Row-level security is forced on every table. A forgotten `where` returns nothing instead of someone else's invoices.

**A queue table comes before Hangfire.** Work is written to `job` in the same transaction as the change that caused it. If the process stops between the two, nothing is lost and nothing runs for a change that was rolled back.

**EF Core for single records, plain SQL for lists.** EF Core tracks and saves one record well. The matching and reporting queries are clearer in SQL. Both use the same transaction.

**Files are kept in the database.** The first design used object storage. Pages here are small and live for two hours, so one place to back up and one set of access rules won.

**The page asks again instead of holding a line open.** SignalR was in the first design. On hosting that sleeps, asking every few seconds is simpler and recovers by itself.

**A machine never decides.** The reader gives values and says how sure it is. Ordinary code does the checks, and a person approves. Text on an invoice that looks like an instruction is reported and has no effect.

**The visitor's address is the first one in the forwarded list.** It can be forged by someone who calls the API directly. It is used only to slow down the starting of demo companies, and a fixed cap on their number stands behind it.

**No transaction uses the rights of the account we connect with.** The first live version did, for work above companies. Our test account was bound by row-level security, but the one Neon gives may bypass it, so preparing a second demo company saw the first one's rows and failed. That work now runs as `tm_system`, which cannot bypass the rules, and the tests connect with an account that can.

**One page at a time, by a gate in memory and not a lock in the database.** Hangfire can hold a lock in PostgreSQL so that jobs run one by one. When a server stopped half way the lock stayed behind, and nobody's invoice was read for ten minutes. A failing pipeline showed it. The gate now lives in the process and goes with it.

**A job has a heartbeat, and the job table alone decides about trying again.** Work held by a server that died used to wait ten minutes. Now a job that has gone quiet for 45 seconds is taken up by whoever is alive. Hangfire only runs jobs. It no longer keeps a second opinion on retries.
