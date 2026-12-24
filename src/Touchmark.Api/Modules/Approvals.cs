using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Touchmark.Api.Platform;
using Touchmark.Domain;
using Touchmark.Domain.Approvals;

namespace Touchmark.Api.Modules;

public static class Approvals
{
    public sealed record DecisionBody(string Decision, int Version, string? Reason, Passkeys.Proof? Passkey);
    public sealed record QuestionBody(string Question);
    public sealed record AnswerBody(string Answer);

    /// <summary>Only what this person may decide: right rank, five checks passed, and not their own work.</summary>
    public static async Task<List<Row>> Waiting(Tx tx, Person me)
    {
        var rules = await tx.ActiveRules();
        var rows = await tx.Rows("""
            select i.id, i.number, i.total, i.due_date, i.mark, i.version, i.should_pay, i.credit_amount, s.name as supplier, (select string_agg(l.description, ', ' order by l.line_no) from invoice_line l where l.tenant_id = i.tenant_id and l.invoice_id = i.id) as what,
              exists (select from invoice_touch t where t.tenant_id = i.tenant_id and t.invoice_id = i.id and t.user_id = @me) as mine,
              array(select d.role from approval_decision d where d.tenant_id = i.tenant_id and d.invoice_id = i.id and d.decision = 'approve' and d.undone_at is null) as done,
              exists (select from approval_question q where q.tenant_id = i.tenant_id and q.invoice_id = i.id and q.answered_at is null) as asked
            from invoice i join supplier s on s.tenant_id = i.tenant_id and s.id = i.supplier_id where i.state = 'waiting_approval' order by i.due_date, i.total desc
            """, new { me = me.Id });
        foreach (var r in rows) r["nextRole"] = Authority.NextRole(r.Get<decimal>("total"), rules.Bands, r.Get<string[]>("done"));
        return [.. rows.Where(r => Authority.Refusal(new(me.Id, me.Name, me.Role, r.Get<bool>("mine")), r["nextRole"] as string, r.Get<string>("mark"), 0, 0) is null)];
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/approvals", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var rows = await Waiting(tx, me);
            var hidden = await tx.Value<long>("select count(*) from invoice where state = 'waiting_approval'") - rows.Count;
            return new { rows, hidden };
        }).Needs(Can.Approve);

        api.MapPost("/approvals/{id:guid}/decision", async (Guid id, DecisionBody b, HttpContext http, Db db, IConfiguration c) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var i = await tx.Lock(id);
            if (i.Get<string>("state") != "waiting_approval") throw Problem.Conflict("INVOICE_CHANGED", "This invoice changed while you were looking at it.", "It is no longer waiting for approval.");
            var rules = await tx.ActiveRules(); var total = i.Get<decimal>("total"); var number = i.Get<string>("number");
            var done = (await tx.Rows("select role from approval_decision where invoice_id = @id and decision = 'approve' and undone_at is null", new { id })).Select(r => r.Get<string>("role")).ToArray();
            var next = Authority.NextRole(total, rules.Bands, done);
            var mine = await tx.Value<bool>("select exists (select from invoice_touch where invoice_id = @id and user_id = @me)", new { id, me = me.Id })
                || await tx.Value<bool>("select exists (select from approval_decision where invoice_id = @id and user_id = @me and undone_at is null)", new { id, me = me.Id });
            if (Authority.Refusal(new(me.Id, me.Name, me.Role, mine), next, i.Get<string>("mark"), b.Version, i.Get<int>("version")) is { } why)
                throw b.Version != i.Get<int>("version") ? Problem.Conflict("INVOICE_CHANGED", why, "Look at the new version before you decide.") : Problem.Refused(why);

            if (b.Decision == "reject")
            {
                if (string.IsNullOrWhiteSpace(b.Reason)) throw Problem.Invalid("Say why in one sentence.");
                await tx.Run("insert into approval_decision (tenant_id, invoice_id, invoice_version, role, user_id, decision, reason, method) values (@tenant, @id, @Version, @next, @me, 'reject', @Reason, 'session')", new { id, b.Version, next, me = me.Id, b.Reason });
                await Invoices.Reject(tx, id, b.Reason.Trim(), me);
                await tx.Write(me.Name, "Rejected, " + b.Reason.Trim(), number, new { total });
            }
            else if (b.Decision == "approve")
            {
                var method = await Passkeys.StepUp(tx, me, "decide", b.Passkey, Auth.Site(http, c));
                await tx.Run("insert into approval_decision (tenant_id, invoice_id, invoice_version, role, user_id, decision, method) values (@tenant, @id, @Version, @next, @me, 'approve', @method)", new { id, b.Version, next, me = me.Id, method });
                var after = Authority.NextRole(total, rules.Bands, [.. done, next!]);
                if (after is null)
                {
                    await tx.Run("update invoice set state = 'approved', mark = '111111', approved_at = now(), version = version + 1 where id = @id", new { id });
                    await tx.Event(id, "Approved", $"RM {Money.Text(total)}, by {method}", me.Name, "good", "approved");
                }
                else await tx.Event(id, "First approval given", $"Now with the {InvoiceService.RoleName(after)}", me.Name, "good");
                await tx.Write(me.Name, $"Approved, RM {Money.Text(total)}", number, new { method, version = b.Version, rules = rules.Number });
            }
            else throw Problem.Invalid("The decision must be approve or reject.");
            await tx.Commit(); return Results.Ok(new { ok = true, state = b.Decision == "reject" ? "rejected" : "approved" });
        }).Needs(Can.Approve);

        api.MapPost("/approvals/{id:guid}/undo", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var i = await tx.Lock(id);
            if (i.Get<string>("state") is not ("approved" or "waiting_approval")) throw Problem.Conflict("INVOICE_CHANGED", "This approval can no longer be undone.");
            var n = await tx.Run("update approval_decision set undone_at = now() where invoice_id = @id and user_id = @me and decision = 'approve' and undone_at is null and at > now() - interval '60 seconds'", new { id, me = me.Id });
            if (n == 0) throw Problem.Conflict("TOO_LATE", "An approval can be undone for 60 seconds, by the person who gave it.");
            await tx.Run("update invoice set state = 'waiting_approval', mark = '11111w', approved_at = null, version = version + 1 where id = @id", new { id });
            await tx.Event(id, "Approval undone", "Within 60 seconds", me.Name, "wait", "waiting_approval");
            await tx.Write(me.Name, "Undid an approval", i.Get<string>("number"));
            await tx.Commit(); return new { ok = true };
        }).Needs(Can.Approve);

        api.MapPost("/approvals/{id:guid}/question", async (Guid id, QuestionBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Question)) throw Problem.Invalid("Write the question.");
            await using var tx = await db.For(me.Tenant); var i = await tx.Lock(id);
            await tx.Run("insert into approval_question (tenant_id, invoice_id, asked_by, question) values (@tenant, @id, @me, @q)", new { id, me = me.Id, q = b.Question.Trim() });
            await tx.Event(id, "Question asked", b.Question.Trim(), me.Name, "wait"); await tx.Commit(); return new { ok = true };
        }).Needs(Can.Approve);
        api.MapPost("/questions/{id:guid}/answer", async (Guid id, AnswerBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Answer)) throw Problem.Invalid("Write the answer.");
            await using var tx = await db.For(me.Tenant);
            var invoice = await tx.Value<Guid?>("update approval_question set answer = @a, answered_at = now() where id = @id and answered_at is null returning invoice_id", new { id, a = b.Answer.Trim() }) ?? throw Problem.NotFound("This question");
            await tx.Event(invoice, "Question answered", b.Answer.Trim(), me.Name); await tx.Commit(); return new { ok = true };
        }).Needs(Can.EditInvoices);

        // ---------------------------------------------------------------- exports
        const string ready = "from invoice i join supplier s on s.tenant_id = i.tenant_id and s.id = i.supplier_id left join purchase_order o on o.tenant_id = i.tenant_id and upper(o.number) = upper(i.order_number) and o.supplier_id = i.supplier_id left join supplier_bank_account b on b.tenant_id = s.tenant_id and b.supplier_id = s.id and b.state = 'verified' where i.state = 'approved'";
        const string clear = " and i.approved_at < now() - interval '60 seconds' and s.state <> 'blocked' and not exists (select from bank_change c where c.tenant_id = s.tenant_id and c.supplier_id = s.id and c.state in ('open','waiting'))";
        api.MapGet("/exports", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return new
            {
                next = await tx.Rows($"select i.id, i.number, s.name as supplier, coalesce(o.account_code, '5000') || ' ' || coalesce(o.cost_centre, 'General stock') as account, i.due_date, i.total - coalesce(i.credit_amount, 0) as pay, (true{clear}) as clear {ready} order by i.due_date"),
                batches = await tx.Rows("select b.id, b.number, b.count, b.control_total, b.state, b.created_at, u.name as by, encode(b.sha256, 'hex') as fingerprint from export_batch b left join app_user u on u.tenant_id = b.tenant_id and u.id = b.created_by order by b.number desc limit 12"),
            };
        }).Needs(Can.Export);
        api.MapPost("/exports", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            await tx.Run("select pg_advisory_xact_lock(hashtextextended(@tenant::text, 7))");
            var rows = await tx.Rows($"select i.id, i.number, s.name as supplier, s.registration_no, coalesce(o.account_code, '5000') as account, coalesce(o.cost_centre, 'General stock') as cost, i.invoice_date, i.due_date, i.total, coalesce(i.credit_amount, 0) as credit, i.credit_number, b.last4, i.order_number {ready}{clear} order by i.due_date, i.number for update of i");
            if (rows.Count == 0) throw Problem.Invalid("Nothing is ready to export.", "Approvals can be undone for 60 seconds, so a new one joins after that.");
            var number = (await tx.Value<int?>("select max(number) from export_batch") ?? 0) + 1; var sum = rows.Sum(r => r.Get<decimal>("total") - r.Get<decimal>("credit"));
            var csv = Csv(number, rows, sum); var id = Guid.CreateVersion7();
            await tx.Run("insert into export_batch (tenant_id, id, number, count, control_total, file, sha256, created_by) values (@tenant, @id, @number, @count, @sum, @csv, @sha, @me)", new { id, number, count = rows.Count, sum, csv, sha = SHA256.HashData(Encoding.UTF8.GetBytes(csv)), me = me.Id });
            foreach (var r in rows)
            {
                var inv = r.Get<Guid>("id");
                await tx.Run("update invoice set state = 'exported', exported_at = now(), export_batch_id = @id, version = version + 1 where id = @inv", new { id, inv });
                await tx.Event(inv, "Exported", $"Batch {number}", me.Name, "good", "exported");
            }
            await tx.Write(me.Name, $"Sent export batch, {rows.Count} invoices", $"Batch {number}", new { controlTotal = sum });
            await tx.Commit(); return new { id, number, count = rows.Count, controlTotal = sum };
        }).Needs(Can.Export);
        api.MapGet("/exports/{id:guid}/file", async (Guid id, HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            var b = await tx.Must("select number, file from export_batch where id = @id", new { id }, "This batch");
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(b.Get<string>("file"))).ToArray(), "text/csv", $"touchmark-batch-{b.Get<int>("number")}.csv");
        }).Needs(Can.Export);
        api.MapPost("/exports/{id:guid}/received", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var n = await tx.Value<int?>("update export_batch set state = 'received', received_at = now() where id = @id and state = 'sent' returning number", new { id }) ?? throw Problem.Conflict("BATCH_CLOSED", "This batch is already closed.");
            await tx.Write(me.Name, "Marked as received", $"Batch {n}"); await tx.Commit(); return new { ok = true };
        }).Needs(Can.Export);
    }

    private static string Csv(int batch, List<Row> rows, decimal sum)
    {
        var b = new StringBuilder("batch,invoice,supplier,registration,account_code,cost_centre,invoice_date,due_date,order,invoice_total,credit_note,credit,to_pay,account_ending\r\n");
        foreach (var r in rows)
            b.AppendJoin(',', new object?[] { batch, r["number"], r["supplier"], r["registrationNo"], r["account"], r["cost"], r["invoiceDate"], r["dueDate"], r["orderNumber"], r["total"], r["creditNumber"], r["credit"], r.Get<decimal>("total") - r.Get<decimal>("credit"), r["last4"] }.Select(Cell)).Append("\r\n");
        return b.Append(CultureInfo.InvariantCulture, $"{batch},CONTROL,{rows.Count} invoices,,,,,,,,,,{sum:0.00},\r\n").ToString();
    }
    /// <summary>Text that a spreadsheet would run as a formula is made harmless. Numbers stay numbers.</summary>
    public static string Cell(object? v)
    {
        if (v is null) return "";
        if (v is decimal d) return d.ToString("0.00", CultureInfo.InvariantCulture);
        if (v is DateOnly day) return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (v is int n) return n.ToString(CultureInfo.InvariantCulture);
        var s = v.ToString()!;
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r') s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
