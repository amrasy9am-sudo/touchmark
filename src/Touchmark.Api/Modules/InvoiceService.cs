using System.Text.RegularExpressions;
using Npgsql;
using Touchmark.Api.Platform;
using Touchmark.Domain;
using Touchmark.Domain.Approvals;
using Touchmark.Domain.Checks;
using Touchmark.Domain.Matching;

namespace Touchmark.Api.Modules;

public sealed record Rules(int Number, ValueBand[] Bands, Tolerance Tolerance);

/// <summary>Loads facts, runs the plain-code checks, and moves the invoice. All inside one transaction.</summary>
public static partial class InvoiceService
{
    public static async Task<Rules> ActiveRules(this Tx tx)
    {
        var r = await tx.Must("select number, bands::text as bands, price_percent, price_cap from rule_version where state = 'active'", null, "An active rule");
        return new(r.Get<int>("number"), Bands(r.Get<string>("bands")), new(0, r.Get<decimal>("pricePercent"), r.Get<decimal>("priceCap")));
    }
    public static ValueBand[] Bands(string json) => System.Text.Json.JsonSerializer.Deserialize<BandRow[]>(json, Json.Options)!.Select(b => new ValueBand(b.UpTo ?? decimal.MaxValue, b.Roles)).ToArray();
    public sealed record BandRow(decimal? UpTo, string[] Roles);

    public static Task Event(this Tx tx, Guid invoice, string title, string detail, string actor = "System", string tone = "plain", string? state = null) =>
        tx.Run("insert into invoice_event (tenant_id, invoice_id, title, detail, actor, tone, state) values (@tenant, @invoice, @title, @detail, @actor, @tone, @state)", new { invoice, title, detail, actor, tone, state });

    public static async Task Touch(this Tx tx, Guid invoice, Person who, string how)
    {
        await tx.Run("insert into invoice_touch (tenant_id, invoice_id, user_id, how) values (@tenant, @invoice, @user, @how) on conflict do nothing", new { invoice, user = who.Id, how });
        if (how != "uploaded") await tx.Run("update invoice set touches = touches + 1 where id = @invoice", new { invoice });
    }

    /// <summary>Links each line to an order line: an accepted name first, then the same words, then a person's choice.</summary>
    public static async Task LinkLines(this Tx tx, Guid invoice)
    {
        var lines = await tx.Rows("""
            select l.id, l.description, i.supplier_id, o.id as order_id from invoice_line l join invoice i on i.tenant_id = l.tenant_id and i.id = l.invoice_id
            left join purchase_order o on o.tenant_id = i.tenant_id and upper(o.number) = upper(i.order_number) and o.supplier_id = i.supplier_id
            where l.invoice_id = @invoice and not l.chosen_by_person
            """, new { invoice });
        if (lines.Count == 0) return;
        if (lines[0]["orderId"] is not Guid order) { await tx.Run("update invoice_line set order_line_id = null where invoice_id = @invoice", new { invoice }); return; }
        var options = await tx.Rows("select id, item from purchase_order_line where order_id = @order", new { order });
        var aliases = (await tx.Rows("select their_name, item from item_alias where supplier_id = @s", new { s = lines[0].Get<Guid>("supplierId") })).ToDictionary(a => a.Get<string>("theirName"), a => a.Get<string>("item"));
        foreach (var l in lines)
        {
            var name = l.Get<string>("description"); var key = Key(name);
            var known = aliases.TryGetValue(key, out var item) ? options.FirstOrDefault(o => o.Get<string>("item") == item) : null;
            var ranked = options.Select(o => (o, Score: Likeness(name, o.Get<string>("item")))).OrderByDescending(x => x.Score).ToList();
            var best = known ?? (ranked.Count > 0 && ranked[0].Score >= 0.6 && (ranked.Count == 1 || ranked[1].Score < ranked[0].Score) ? ranked[0].o : null);
            await tx.Run("update invoice_line set order_line_id = @to where id = @id", new { to = best?.Get<Guid>("id"), id = l.Get<Guid>("id") });
        }
    }

    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NotWord();
    public static string Key(string s) => NotWord().Replace(s.ToLowerInvariant(), " ").Trim();
    public static double Likeness(string a, string b)
    {
        var x = Key(a).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(); var y = Key(b).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        return x.Count == 0 || y.Count == 0 ? 0 : (double)x.Intersect(y).Count() / x.Union(y).Count();
    }

    public static async Task<Row> Lock(this Tx tx, Guid id) => await tx.Must("select * from invoice where id = @id for update", new { id }, "This invoice");

    /// <summary>Runs all four checks again. Any earlier result is kept beside the new one.</summary>
    public static async Task RunChecks(this Tx tx, Guid id, string why)
    {
        var i = await tx.Lock(id);
        if (i.Get<string>("state") is not ("checking" or "on_hold" or "waiting_approval" or "needs_reading")) return;
        await tx.Run("delete from match_allocation a using invoice_line l where l.tenant_id = a.tenant_id and l.id = a.invoice_line_id and l.invoice_id = @id", new { id });
        await tx.LinkLines(id);
        var rules = await tx.ActiveRules();
        var supplierId = i.Maybe<Guid?>("supplierId");

        var s = supplierId is null ? null : await tx.One("""
            select s.name, s.state, s.delivery_allowance, b.fingerprint, b.last4 from supplier s
            left join supplier_bank_account b on b.tenant_id = s.tenant_id and b.supplier_id = s.id and b.state = 'verified' where s.id = @supplierId
            """, new { supplierId });
        var order = supplierId is null || i.Maybe<string>("orderNumber") is not { Length: > 0 } number ? null
            : await tx.One("select id, number, state from purchase_order where upper(number) = upper(@number) and supplier_id = @supplierId and state <> 'waiting_approval'", new { number, supplierId });
        List<Row> orderLines = [];
        if (order is not null)
        {
            var oid = order.Get<Guid>("id");
            // Held until commit: a second invoice for the same goods waits here, then sees the new balance.
            await tx.Run("select id from purchase_order_line where order_id = @oid order by id for update", new { oid });
            orderLines = await tx.Rows("""
                select l.id, l.item, l.unit, l.quantity, l.unit_price,
                  coalesce((select sum(g.received) from goods_receipt_line g where g.tenant_id = l.tenant_id and g.order_line_id = l.id), 0) as received,
                  coalesce((select sum(a.quantity) from match_allocation a where a.tenant_id = l.tenant_id and a.order_line_id = l.id), 0) as billed
                from purchase_order_line l where l.order_id = @oid order by l.line_no
                """, new { oid });
        }
        var lines = await tx.Rows("select id, line_no, description, quantity, unit_price, discount, amount, order_line_id from invoice_line where invoice_id = @id order by line_no", new { id });
        var copies = supplierId is null ? [] : await Copies(tx, i, id, supplierId.Value);

        var fact = new InvoiceFact(i.Get<string>("number"), i.Get<DateOnly>("invoiceDate"), i.Get<DateOnly>("dueDate"), i.Get<decimal>("subtotal"), i.Get<decimal>("tax"), i.Get<decimal>("delivery"), i.Get<decimal>("total"),
            i.Maybe<string>("orderNumber"), i.Maybe<string>("bankLast4"), i.Maybe<string>("bankFingerprint"),
            [.. lines.Select(l => new InvoiceLineFact(l.Get<int>("lineNo"), l.Get<string>("description"), l.Get<decimal>("quantity"), l.Get<decimal>("unitPrice"), l.Get<decimal>("discount"), l.Get<decimal>("amount"), l.Maybe<Guid?>("orderLineId")))]);
        var outcome = CheckRunner.Run(new(fact,
            s is null ? null : new(s.Get<string>("name"), s.Get<string>("state"), s.Maybe<string>("fingerprint"), s.Maybe<string>("last4"), s.Get<decimal>("deliveryAllowance")),
            order is null ? null : new(order.Get<string>("number"), order.Get<string>("state"), [.. orderLines.Select(l => new OrderLineFact(l.Get<Guid>("id"), l.Get<string>("item"), l.Get<string>("unit"), l.Get<decimal>("quantity"), l.Get<decimal>("unitPrice"), l.Get<decimal>("received"), l.Get<decimal>("billed")))]),
            copies, rules.Tolerance, i.Maybe<decimal?>("creditAmount") is { } c ? new(i.Maybe<string>("creditNumber") ?? "", c) : null));

        List<SideResult> sides = [SideResult.Struck(Side.Read, i.Get<int>("touches") == 0 ? "Clear, nothing corrected" : "Confirmed by a person"), .. outcome.Sides];
        var pass = sides.All(x => x.State == SideState.Struck);
        if (pass) sides.Add(SideResult.Waiting(Side.Authority, "approval", "Waiting for an approver"));
        var mark = Mark.Of(sides);
        var version = i.Get<int>("version") + 1;
        var run = Guid.CreateVersion7();
        await tx.Run("insert into check_run (tenant_id, id, invoice_id, invoice_version, rules_version) values (@tenant, @run, @id, @version, @rules)", new { run, id, version, rules = rules.Number });
        foreach (var x in sides)
            await tx.Run("insert into check_result values (@tenant, @run, @side, @state, @Sentence, @Cause, @Difference)", new { run, side = (int)x.Side, state = x.State.ToString().ToLowerInvariant(), x.Sentence, x.Cause, x.Difference });
        foreach (var l in outcome.Lines)
            await tx.Run("insert into check_line values (@tenant, @run, @LineNumber, @OrderLineId, @Sentence, @ok, @may, @pay, @should, @over, @extra, @gap, @limit)",
                new { run, l.LineNumber, l.OrderLineId, l.Sentence, ok = l.Result?.Passed ?? false, may = l.Result?.MayBill, pay = l.Result?.PayQuantity, should = l.Result?.ShouldPay, over = l.Result?.Over, extra = l.Result?.ExtraQuantity, gap = l.Result?.PriceGap, limit = l.Result?.PriceLimit });

        var before = i.Get<string>("mark");
        if (pass)
        {
            try
            {
                await tx.Run("savepoint live");
                await tx.Run("update invoice set state = 'waiting_approval', mark = @mark, version = @version, rules_version = @rules, should_pay = @pay, stopped_amount = credit_amount, stopped_cause = case when credit_amount is null then null else stopped_cause end where id = @id",
                    new { id, mark, version, rules = rules.Number, pay = outcome.ShouldPay });
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                // The database has the last word: two uploads at the same instant cannot both become live.
                await tx.Run("rollback to savepoint live");
                await Hold(tx, id, version, mark[..3] + "x10", [SideResult.Failed(Side.Single, Causes.CertainCopy, $"{i.Get<string>("number")} is already in progress for this supplier.", fact.Total)], outcome.ShouldPay, rules.Number);
                return;
            }
            foreach (var l in outcome.Lines.Where(l => l.Result is { PayQuantity: > 0 }))
                await tx.Run("insert into match_allocation values (@tenant, @line, @OrderLineId, @q)", new { line = lines.First(x => x.Get<int>("lineNo") == l.LineNumber).Get<Guid>("id"), l.OrderLineId, q = l.Result!.PayQuantity });
            await tx.Run("update exception_case set closed_at = now() where invoice_id = @id and closed_at is null", new { id });
            var role = Authority.NextRole(fact.Total, rules.Bands, [])!;
            await tx.Event(id, before.Contains('x') ? "Every check passes now" : "Five checks struck", $"{why}. {(before.Contains('x') ? sides[4].Sentence : "Read, Sums, Supplier, Single and Match")}", tone: "good", state: "waiting_approval");
            await tx.Event(id, $"Sent to the {RoleName(role)}", $"RM {Money.Text(fact.Total)} is theirs to decide", tone: "wait");
        }
        else await Hold(tx, id, version, mark, [.. sides.Where(x => x.State is SideState.Failed or SideState.Waiting)], outcome.ShouldPay, rules.Number);
    }

    private static async Task Hold(Tx tx, Guid id, int version, string mark, SideResult[] problems, decimal shouldPay, int rules)
    {
        var worst = problems.OrderBy(p => Array.IndexOf(Causes.Seriousness, p.Cause)).First();
        var saving = worst.Cause is Causes.QuantityHigh or Causes.PriceHigh ? worst.Difference : null;
        await tx.Run("update invoice set state = 'on_hold', mark = @mark, version = @version, rules_version = @rules, should_pay = @pay, stopped_amount = coalesce(@saving, case when @Cause = 'certain_copy' then total end), stopped_cause = @Cause where id = @id",
            new { id, mark, version, rules, pay = shouldPay, saving, worst.Cause });
        await tx.Run("""
            insert into exception_case (tenant_id, invoice_id, cause, sentence, more, difference, owner_id) values (@tenant, @id, @Cause, @Sentence, @more, @Difference,
              (select id from app_user where role = case when @Cause in ('bank_changed','price_high') then 'finance_manager' else 'clerk' end and state = 'active' order by email limit 1))
            on conflict (tenant_id, invoice_id) do update set cause = excluded.cause, sentence = excluded.sentence, more = excluded.more, difference = excluded.difference,
              opened_at = case when exception_case.closed_at is null then exception_case.opened_at else now() end, closed_at = null
            """, new { id, worst.Cause, worst.Sentence, more = problems.Length - 1, worst.Difference });
        await tx.Event(id, "Put on hold", worst.Sentence, tone: "bad", state: "on_hold");
    }

    private static async Task<List<CopyFact>> Copies(Tx tx, Row i, Guid id, Guid supplier)
    {
        var rows = await tx.Rows("""
            select o.number, o.state, o.received_at, o.clean_number = i.clean_number as same_number,
              exists (select from document a, document b where a.tenant_id = o.tenant_id and a.id = o.document_id and b.tenant_id = i.tenant_id and b.id = i.document_id and a.sha256 = b.sha256) as same_file
            from invoice i join invoice o on o.tenant_id = i.tenant_id and o.id <> i.id and o.supplier_id = @supplier and o.state <> 'rejected'
             and (o.received_at < i.received_at or o.state in ('waiting_approval','approved','exported')) and not o.id = any(i.not_copy_of)
            where i.id = @id and (o.clean_number = i.clean_number or (o.total = i.total and o.invoice_date = i.invoice_date))
            order by same_number desc, o.received_at limit 5
            """, new { id, supplier });
        return [.. rows.Select(r => new CopyFact(r.Get<string>("number"), r.Get<string>("state"), DateOnly.FromDateTime(r.Get<DateTimeOffset>("receivedAt").AddHours(8).DateTime),
            r.Get<bool>("sameNumber") || r.Get<bool>("sameFile"), r.Get<bool>("sameFile") ? "It is the very same file" : r.Get<bool>("sameNumber") ? "Same supplier and number" : "Same supplier, date and total"))];
    }

    /// <summary>Goods arrived, an account went live, an order changed: look again at what was waiting for it.</summary>
    public static async Task RecheckHeld(this Tx tx, string why, Guid? order = null, Guid? supplier = null)
    {
        var held = await tx.Rows("""
            select i.id from invoice i left join purchase_order o on o.tenant_id = i.tenant_id and upper(o.number) = upper(i.order_number) and o.supplier_id = i.supplier_id
            where i.state in ('on_hold','waiting_approval') and (o.id = @order or i.supplier_id = @supplier) order by i.received_at
            """, new { order, supplier });
        foreach (var h in held) await tx.RunChecks(h.Get<Guid>("id"), why);
    }

    public static string RoleName(string role) => role.Replace('_', ' ') switch { "clerk" => "accounts clerk", var r => r };
}
