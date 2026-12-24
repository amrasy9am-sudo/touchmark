using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Touchmark.Api.Platform;
using Touchmark.Domain;
using Touchmark.Domain.Approvals;

namespace Touchmark.Api.Modules;

public static class Control
{
    public sealed record Invite(string Name, string Email, string Role, DateOnly? AccessEnds);
    public sealed record RoleBody(string Role);
    public sealed record CoverBody(Guid FromUser, Guid ToUser, DateOnly StartsOn, DateOnly EndsOn);
    public sealed record DraftBody(InvoiceService.BandRow[] Bands, decimal PricePercent, decimal PriceCap, string? Note);

    public static void Map(RouteGroupBuilder api)
    {
        // ---------------------------------------------------------------- insight
        api.MapGet("/insight", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return new
            {
                flow = await tx.Rows("select to_char(date_trunc('month', received_at), 'YYYY-MM') as month, count(*) as invoices, round(100.0 * count(*) filter (where touches = 0 and stopped_cause is null) / count(*), 1) as untouched from invoice where received_at > date_trunc('month', now()) - interval '11 months' and state <> 'rejected' group by 1 order by 1"),
                savings = await tx.Rows("select case stopped_cause when 'quantity_high' then 'Quantity' when 'price_high' then 'Price' else 'Sent twice' end as cause, sum(stopped_amount) as amount, count(*) as invoices from invoice where stopped_amount > 0 and ((state in ('approved','exported') and stopped_cause in ('quantity_high','price_high')) or (state = 'rejected' and stopped_cause in ('quantity_high','price_high','certain_copy'))) and received_at > now() - interval '1 year' group by 1 order by 2 desc"),
                time = await tx.Rows("select to_char(date_trunc('month', received_at), 'YYYY-MM') as month, (percentile_cont(0.5) within group (order by extract(epoch from approved_at - received_at)) / 86400)::numeric(8,1) as middle, (percentile_cont(0.9) within group (order by extract(epoch from approved_at - received_at)) / 86400)::numeric(8,1) as slowest from invoice where approved_at is not null and received_at > date_trunc('month', now()) - interval '3 months' group by 1 order by 1 desc"),
            };
        }).Needs(Can.SeeInsight);

        api.MapGet("/insight/accuracy", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return new
            {
                fields = await tx.Rows("select f.field, count(*) as read, round(100.0 * count(*) filter (where f.corrected_by is null) / count(*), 1) as correct from field_reading f join invoice i on i.tenant_id = f.tenant_id and i.id = f.invoice_id where i.state not in ('reading','needs_reading') and f.original is not null and f.field <> 'lines' group by 1 order by 3 desc, 1"),
                certainty = await tx.Rows("select f.certainty, count(*) as fields, round(100.0 * count(*) filter (where f.corrected_by is null) / count(*), 1) as correct, count(*) filter (where f.corrected_by is not null) as wrong from field_reading f join invoice i on i.tenant_id = f.tenant_id and i.id = f.invoice_id where i.state not in ('reading','needs_reading') and f.original is not null and f.field <> 'lines' group by 1 order by case f.certainty when 'sure' then 1 when 'fairly' then 2 else 3 end"),
                corrected = await tx.Rows("select f.original, f.value, f.field, s.name as supplier, count(*) as times from field_reading f join invoice i on i.tenant_id = f.tenant_id and i.id = f.invoice_id left join supplier s on s.tenant_id = i.tenant_id and s.id = i.supplier_id where f.corrected_by is not null and f.original is not null group by 1, 2, 3, 4 order by max(f.corrected_at) desc limit 8"),
                invoices = await tx.Value<long>("select count(distinct f.invoice_id) from field_reading f"),
                reader = await tx.Rows("select reader, count(*) as runs, percentile_cont(0.5) within group (order by milliseconds)::int as middle from extraction_run group by 1 order by 2 desc"),
            };
        }).Needs(Can.SeeInsight);

        // ---------------------------------------------------------------- audit trail
        api.MapGet("/audit", async (long? before, string? q, HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return new
            {
                rows = await tx.Rows("select sequence, at, actor, action, record, detail, encode(prev_seal, 'hex') as previous, encode(seal, 'hex') as seal from audit_entry where (@before is null or sequence < @before) and (@like is null or actor ilike @like or action ilike @like or record ilike @like) order by sequence desc limit 40", new { before, like = string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim()}%" }),
                total = await tx.Value<long>("select count(*) from audit_entry"),
            };
        }).Needs(Can.SeeAudit);
        api.MapPost("/audit/verify", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant); var v = await tx.Verify();
            return new { v.Whole, v.Checked, v.FirstBad, v.Sentence };
        }).Needs(Can.SeeAudit);
        api.MapGet("/audit/export", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            var rows = await tx.Rows("select sequence, at, actor, action, record, detail, encode(prev_seal, 'hex') as previous, encode(seal, 'hex') as seal from audit_entry order by sequence");
            var text = string.Join("\n", rows.Select(r => JsonSerializer.Serialize(r, Json.Options)));
            return Results.File(System.Text.Encoding.UTF8.GetBytes(text), "application/x-ndjson", "touchmark-audit.ndjson");
        }).Needs(Can.SeeAudit);
        // For the demonstration: act as someone with direct access to the database, and change history.
        api.MapPost("/demo/tamper", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); if (!me.Demo) throw Problem.NotFound("This address");
            await using var tx = await db.For(me.Tenant, asSystem: true);
            if (!(await tx.Verify()).Whole) throw Problem.Conflict("ALREADY_BROKEN", "The chain is already broken. Put the entry back first.");
            var n = await tx.Value<long?>("update audit_entry set action = replace(action, 'RM ', 'RM 9') where tenant_id = @tenant and sequence = (select max(sequence) from audit_entry where tenant_id = @tenant and action like 'Approved, RM %') returning sequence") ?? throw Problem.Invalid("There is no approval to change yet.");
            await tx.Commit(); return new { sequence = n };
        }).Needs(Can.SeeAudit);
        api.MapPost("/demo/untamper", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); if (!me.Demo) throw Problem.NotFound("This address");
            await using var tx = await db.For(me.Tenant, asSystem: true);
            if ((await tx.Verify()).FirstBad is not { } bad) return new { ok = true };
            await tx.Run("update audit_entry set action = replace(action, 'RM 9', 'RM ') where tenant_id = @tenant and sequence = @bad", new { bad });
            await tx.Commit(); return new { ok = true };
        }).Needs(Can.SeeAudit);
        api.MapPost("/demo/skip-wait/{id:guid}", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (!me.Demo) throw Problem.NotFound("This address");
            await using (var tx = await db.For(me.Tenant))
            {
                if (await tx.Run("update bank_change set agreed_at = agreed_at - interval '24 hours 1 minute', live_from = live_from - interval '24 hours 1 minute' where id = @id and state = 'waiting'", new { id }) == 0) throw Problem.NotFound("This waiting change");
                await tx.Write(me.Name, "Demo: moved the clock forward 24 hours", "Bank change"); await tx.Commit();
            }
            await Suppliers.MakeLive(db, me.Tenant, id); return new { ok = true };
        }).Needs(Can.SeeSuppliers);

        // ---------------------------------------------------------------- people
        api.MapGet("/people", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant); var rules = await tx.ActiveRules();
            decimal? Limit(string role) => rules.Bands.Where(b => b.Roles.Contains(role) && b.UpTo != decimal.MaxValue).Select(b => (decimal?)b.UpTo).Max();
            var people = await tx.Rows("select u.id, u.name, u.initials, u.email, u.role, u.state, u.access_ends, u.last_seen, (select count(*) from passkey_credential p where p.tenant_id = u.tenant_id and p.user_id = u.id) as passkeys from app_user u order by u.state, u.name");
            foreach (var p in people) p["limit"] = Limit(p.Get<string>("role"));
            return new { people, cover = await tx.Rows("select d.id, d.starts_on, d.ends_on, a.name as from_name, b.name as to_name from delegation d join app_user a on a.tenant_id = d.tenant_id and a.id = d.from_user join app_user b on b.tenant_id = d.tenant_id and b.id = d.to_user where d.ends_on >= current_date order by d.starts_on") };
        }).Needs(Can.SeePeople);
        api.MapPost("/people", async (Invite b, HttpContext http, Db db) =>
        {
            var me = http.Me(); var name = b.Name?.Trim() ?? "";
            if (name.Length is < 2 or > 80 || !System.Net.Mail.MailAddress.TryCreate(b.Email, out _)) throw Problem.Invalid("A name and a working email address are needed.");
            if (Can.For(b.Role).Length < 2) throw Problem.Invalid("Choose a role.");
            await using var tx = await db.For(me.Tenant);
            if (await tx.Ef.Users.AnyAsync(u => u.Email == b.Email)) throw Problem.Conflict("ALREADY_THERE", "Someone with this email is already here.");
            tx.Ef.Users.Add(new AppUser { Name = name, Email = b.Email, Role = b.Role, State = "invited", AccessEnds = b.AccessEnds, Initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0]))) });
            await tx.Ef.SaveChangesAsync(); await tx.Write(me.Name, $"Invited as {InvoiceService.RoleName(b.Role)}", name); await tx.Commit(); return Results.Created("/people", new { ok = true });
        }).Needs(Can.ManagePeople);
        api.MapPost("/people/{id:guid}/end", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var u = await tx.Ef.Users.SingleOrDefaultAsync(x => x.Id == id) ?? throw Problem.NotFound("This person");
            if (u.Role == "administrator" && await tx.Ef.Users.CountAsync(x => x.Role == "administrator" && x.State == "active") < 2) throw Problem.Refused("This is the last administrator. Add another one first.");
            u.State = "ended"; await tx.Ef.SaveChangesAsync();
            await tx.Run("update exception_case set owner_id = (select id from app_user where role = 'finance_manager' and state = 'active' limit 1) where owner_id = @id and closed_at is null", new { id });
            await tx.Write(me.Name, "Ended access", u.Name); await tx.Commit();
            await using (var sys = await db.System()) { await sys.Run("delete from user_session where tenant_id = @t and user_id = @id", new { t = me.Tenant, id }); await sys.Commit(); }
            return Results.Ok(new { ok = true });
        }).Needs(Can.ManagePeople);
        api.MapPost("/delegations", async (CoverBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (b.EndsOn < b.StartsOn) throw Problem.Invalid("The last day is before the first.");
            await using var tx = await db.For(me.Tenant);
            var from = await tx.Ef.Users.SingleOrDefaultAsync(x => x.Id == b.FromUser) ?? throw Problem.NotFound("This person"); var to = await tx.Ef.Users.SingleOrDefaultAsync(x => x.Id == b.ToUser && x.State == "active") ?? throw Problem.NotFound("This person");
            if (Authority.Rank(to.Role) <= 0 || Authority.Rank(to.Role) < Authority.Rank(from.Role)) throw Problem.Refused("The covering person needs at least the same approval role. Cover passes the work, not the limit.");
            tx.Ef.Delegations.Add(new Delegation { FromUser = from.Id, ToUser = to.Id, StartsOn = b.StartsOn, EndsOn = b.EndsOn }); await tx.Ef.SaveChangesAsync();
            await tx.Write(me.Name, $"Set away cover, {to.Name}", from.Name, new { b.StartsOn, b.EndsOn }); await tx.Commit(); return new { ok = true };
        }).Needs(Can.ManagePeople);

        // ---------------------------------------------------------------- rules
        api.MapGet("/rules", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            var rows = await tx.Rows("select r.number, r.state, r.bands::text as bands, r.price_percent, r.price_cap, r.note, r.active_from, r.proposed_by, p.name as proposer, a.name as agreer from rule_version r left join app_user p on p.tenant_id = r.tenant_id and p.id = r.proposed_by left join app_user a on a.tenant_id = r.tenant_id and a.id = r.agreed_by order by r.number desc");
            foreach (var r in rows) r["bands"] = JsonSerializer.Deserialize<JsonElement>(r.Get<string>("bands"));
            return new { versions = rows, delivery = await tx.Rows("select name, delivery_allowance from supplier where delivery_allowance > 0 order by name") };
        }).Needs(Can.SeeRules);
        api.MapPost("/rules/drafts", async (DraftBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); var bands = b.Bands.Select(x => new ValueBand(x.UpTo ?? decimal.MaxValue, x.Roles)).ToArray();
            if (Authority.Problem(bands) is { } why) throw Problem.Invalid(why);
            if (bands.SelectMany(x => x.Roles).Any(r => Authority.Rank(r) == 0)) throw Problem.Invalid("Only approver roles can approve.");
            if (b.PricePercent is < 0 or > 0.25m || b.PriceCap is < 0 or > 1000) throw Problem.Invalid("The price tolerance must be between 0% and 25%, and the cap between RM 0 and RM 1,000.");
            await using var tx = await db.For(me.Tenant); await tx.Run("delete from rule_version where state = 'draft'");
            var n = (await tx.Value<int?>("select max(number) from rule_version") ?? 0) + 1;
            await tx.Run("insert into rule_version (tenant_id, number, state, bands, price_percent, price_cap, note, proposed_by) values (@tenant, @n, 'draft', @j::jsonb, @PricePercent, @PriceCap, @Note, @me)", new { n, j = JsonSerializer.Serialize(b.Bands, Json.Options), b.PricePercent, b.PriceCap, b.Note, me = me.Id });
            await tx.Write(me.Name, "Proposed a rule change", $"Rules version {n}", new { b.PricePercent, b.PriceCap }); await tx.Commit(); return new { number = n };
        }).Needs(Can.ProposeRules);
        // Replays the last 90 days of price differences against the draft and the rules of today.
        api.MapGet("/rules/trial", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant); var now = await tx.ActiveRules();
            var d = await tx.One("select price_percent, price_cap from rule_version where state = 'draft'"); if (d is null) return Results.Ok(new { lines = 0 });
            var lines = await tx.Rows("""
                select distinct on (i.id, l.line_no) c.price_gap, c.pay_quantity, p.unit_price, c.extra_quantity from invoice i join invoice_line l on l.tenant_id = i.tenant_id and l.invoice_id = i.id join purchase_order_line p on p.tenant_id = l.tenant_id and p.id = l.order_line_id
                join check_run r on r.tenant_id = i.tenant_id and r.invoice_id = i.id join check_line c on c.tenant_id = r.tenant_id and c.run_id = r.id and c.line_no = l.line_no
                where i.received_at > now() - interval '90 days' order by i.id, l.line_no, r.at
                """);
            object Count(decimal percent, decimal cap)
            {
                int held = 0; decimal through = 0;
                foreach (var l in lines)
                {
                    var gap = l.Maybe<decimal?>("priceGap") ?? 0; var limit = Math.Min(Money.Sen(l.Get<decimal>("unitPrice") * (l.Maybe<decimal?>("payQuantity") ?? 0) * percent), cap);
                    if (gap > limit) held++; else if (gap > 0) through += gap;
                }
                return new { held, through };
            }
            return Results.Ok(new { lines = lines.Count, now = Count(now.Tolerance.PricePercent, now.Tolerance.PriceCap), draft = Count(d.Get<decimal>("pricePercent"), d.Get<decimal>("priceCap")) });
        }).Needs(Can.SeeRules);
        api.MapPost("/rules/agree", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var d = await tx.Must("select number, proposed_by from rule_version where state = 'draft' for update", null, "A draft");
            if (d["proposedBy"] is Guid p && p == me.Id) throw Problem.Refused("You proposed this change, so a second person has to agree.");
            var n = d.Get<int>("number");
            await tx.Run("update rule_version set state = 'retired' where state = 'active'"); await tx.Run("update rule_version set state = 'active', agreed_by = @me, active_from = now() where number = @n", new { n, me = me.Id });
            await tx.Write(me.Name, "Agreed a rule change", $"Rules version {n}"); await tx.Commit(); return new { ok = true };
        }).Needs(Can.AgreeRules);

        // ---------------------------------------------------------------- health
        api.MapGet("/health/summary", async (HttpContext http, Db db, Reading.ModelReader model, IConfiguration c) =>
        {
            var me = http.Me(); var clock = System.Diagnostics.Stopwatch.StartNew();
            await using var tx = await db.For(me.Tenant); await tx.Value<int?>("select 1"); var database = clock.Elapsed.TotalMilliseconds;
            await using var sys = await db.System();
            return new
            {
                database = Math.Round(database, 1), reader = new { model = model.Ready ? model.Name : null, limit = c.GetValue<int?>("READER_DAILY_LIMIT") ?? 20 },
                reading = await tx.Value<int?>("select percentile_cont(0.5) within group (order by milliseconds)::int from extraction_run"),
                jobs = await sys.Rows("select j.id, j.kind, j.state, j.tries, j.message, j.created_at, j.finished_at, extract(epoch from j.finished_at - j.started_at)::numeric(10,1) as seconds from job j where j.tenant_id = @t order by j.id desc limit 15", new { t = me.Tenant }),
                waiting = await sys.Value<long>("select count(*) from job where tenant_id = @t and state in ('waiting','running') and run_after <= now()", new { t = me.Tenant }), stuck = await sys.Value<long>("select count(*) from job where tenant_id = @t and state = 'stuck'", new { t = me.Tenant }),
                started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(), memory = Environment.WorkingSet / 1048576,
            };
        }).Needs(Can.SeeHealth);
        api.MapPost("/jobs/{id:long}/retry", async (long id, HttpContext http, Db db, JobQueue queue) =>
        {
            var me = http.Me(); await using var sys = await db.System();
            if (await sys.Run("update job set state = 'waiting', tries = 0, run_after = now(), message = null where id = @id and tenant_id = @t and state = 'stuck'", new { id, t = me.Tenant }) == 0) throw Problem.NotFound("This stuck job");
            await sys.Commit(); queue.Ring(); return new { ok = true };
        }).Needs(Can.SeeHealth);
    }
}
