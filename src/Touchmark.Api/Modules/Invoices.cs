using System.Globalization;
using Touchmark.Api.Platform;
using Touchmark.Api.Reading;
using Touchmark.Domain;

namespace Touchmark.Api.Modules;

public static class Invoices
{
    public sealed record FieldChange(string Field, string? Value);
    public sealed record LineBody(string Description, decimal Quantity, decimal UnitPrice, decimal Amount);
    public sealed record FieldsBody(FieldChange[]? Fields, LineBody[]? Lines, int Version);
    public sealed record TextBody(string? Text);
    public sealed record LinkBody(int LineNo, Guid OrderLineId);
    public sealed record OrderBody(string Number);
    public sealed record CreditBody(string Number, decimal Amount);
    public sealed record StepBody(string Text, DateOnly? On);
    public sealed record AssignBody(Guid UserId);

    private const string List = """
        select i.id, i.number, s.name as supplier, i.order_number, i.invoice_date, i.due_date, i.total, i.mark, i.state, i.received_at, i.source, e.sentence, e.cause
        from invoice i left join supplier s on s.tenant_id = i.tenant_id and s.id = i.supplier_id left join exception_case e on e.tenant_id = i.tenant_id and e.invoice_id = i.id and e.closed_at is null
        """;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/today", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            return new
            {
                counts = await Counts(tx),
                start = await tx.Rows(List + " where i.state in ('needs_reading','on_hold') order by (i.due_date <= current_date + 3) desc nulls last, coalesce(e.difference, i.total) desc limit 8"),
                due = await tx.One("select coalesce(sum(total) filter (where due_date <= current_date + 7), 0) as week, coalesce(sum(total) filter (where due_date between current_date + 8 and current_date + 14), 0) as fortnight, coalesce(sum(total) filter (where due_date between current_date + 15 and current_date + 30), 0) as month from invoice where state in ('waiting_approval','approved')"),
                events = await tx.Rows("select ev.title, ev.detail, ev.actor, ev.at, i.number, i.id from invoice_event ev join invoice i on i.tenant_id = ev.tenant_id and i.id = ev.invoice_id where ev.at > now() - interval '3 days' and ev.tone in ('good','bad') order by ev.id desc limit 6"),
                questions = await tx.Rows("select q.id, q.question, q.at, i.number, i.id as invoice_id, u.name from approval_question q join invoice i on i.tenant_id = q.tenant_id and i.id = q.invoice_id join app_user u on u.tenant_id = q.tenant_id and u.id = q.asked_by where q.answered_at is null order by q.at"),
            };
        }).Needs(Can.SeeInvoices);

        api.MapGet("/invoices", async (string? state, string? q, Guid? supplier, string? before, HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            DateTimeOffset? cursor = DateTimeOffset.TryParse(before, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var c) ? c : null;
            decimal? amount = decimal.TryParse(q, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var a) ? a : null;
            var states = state switch { null or "" or "all" => null, _ => state.Split(',') };
            var rows = await tx.Rows(List + """

                where (@states::text[] is null or i.state = any(@states)) and (@supplier is null or i.supplier_id = @supplier) and (@cursor is null or i.received_at < @cursor)
                  and (@like is null or i.number ilike @like or s.name ilike @like or i.order_number ilike @like or i.total = @amount)
                order by i.received_at desc limit 26
                """, new { states = (object?)states ?? Array.Empty<string>(), supplier, cursor, like = string.IsNullOrWhiteSpace(q) ? null : "%" + q.Trim().Replace("%", "\\%").Replace("_", "\\_") + "%", amount }.WithStates(states));
            return new { rows = rows.Take(25), more = rows.Count > 25, counts = await Counts(tx) };
        }).Needs(Can.SeeInvoices);

        api.MapGet("/invoices/{id:guid}", async (Guid id, HttpContext http, Db db) => { await using var tx = await db.For(http.Me().Tenant); return await Detail(tx, id, http.Me()); }).Needs(Can.SeeInvoices);

        api.MapPatch("/invoices/{id:guid}/fields", async (Guid id, FieldsBody b, HttpContext http, Db db, Vault vault) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var i = await Editable(tx, id, b.Version);
            foreach (var c in b.Fields ?? []) await SetField(tx, i, c, me, vault);
            if (b.Lines is { Length: > 0 and <= 200 } lines)
            {
                if (lines.Any(l => l.Quantity <= 0 || string.IsNullOrWhiteSpace(l.Description))) throw Problem.Invalid("Each line needs a description and a quantity above zero.");
                await ReadingService.SaveLines(tx, id, lines.Select(l => new ReadLine(l.Description.Trim(), l.Quantity, null, l.UnitPrice, l.Amount)));
                await tx.Run("update field_reading set settled = true, corrected_by = @me, corrected_at = now(), value = 'typed in' where invoice_id = @id and field = 'lines'", new { id, me = me.Id });
                await tx.Run("update invoice set subtotal = (select sum(amount) from invoice_line where invoice_id = @id) where id = @id and subtotal = 0", new { id });
                await tx.Touch(id, me, "typed lines");
            }
            await tx.Run("update invoice set version = version + 1 where id = @id", new { id });
            await tx.Commit();
            await using var again = await db.For(me.Tenant); return await Detail(again, id, me);
        }).Needs(Can.EditInvoices);

        api.MapPost("/invoices/{id:guid}/confirm", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var i = await tx.Lock(id);
            if (i.Get<string>("state") is not ("needs_reading" or "on_hold")) throw Problem.Conflict("INVOICE_CHANGED", "This invoice is no longer waiting for a person.");
            var open = await tx.Rows("select field from field_reading where invoice_id = @id and not settled", new { id });
            if (open.Count > 0) throw Problem.Invalid($"{open.Count} field{(open.Count == 1 ? " still needs" : "s still need")} you.");
            if (i["supplierId"] is null) throw Problem.Invalid("Choose a supplier first.");
            if (i["invoiceDate"] is null || i.Get<decimal>("total") <= 0) throw Problem.Invalid("The invoice date and the total are needed.");
            if (await tx.Value<long>("select count(*) from invoice_line where invoice_id = @id", new { id }) == 0) throw Problem.Invalid("At least one line is needed.");
            await tx.Run("update invoice set state = 'checking', mark = '100000' where id = @id", new { id });
            await tx.Event(id, "Reading confirmed", "Every field is settled", me.Name);
            await tx.RunChecks(id, "Confirmed by " + me.Name);
            await tx.Write(me.Name, "Confirmed the reading", i.Get<string>("number"));
            await tx.Commit();
            await using var again = await db.For(me.Tenant); return await Detail(again, id, me);
        }).Needs(Can.EditInvoices);

        api.MapPost("/invoices/{id:guid}/link-order", (Guid id, OrderBody b, HttpContext http, Db db) => Change(http, db, id, async (tx, i, me) =>
        {
            var o = await tx.Must("select number from purchase_order where upper(number) = upper(@n) and supplier_id = @s", new { n = b.Number.Trim(), s = i["supplierId"] as Guid? }, $"Order {b.Number} for this supplier");
            await tx.Run("update invoice set order_number = @n where id = @id", new { id, n = o.Get<string>("number") });
            await tx.Event(id, "Linked to an order", o.Get<string>("number"), me.Name);
            return "Linked an order";
        }, "Linked to an order")).Needs(Can.EditInvoices);

        api.MapPost("/invoices/{id:guid}/link-line", (Guid id, LinkBody b, HttpContext http, Db db) => Change(http, db, id, async (tx, i, me) =>
        {
            var o = await tx.Must("select l.item from purchase_order_line l join purchase_order p on p.tenant_id = l.tenant_id and p.id = l.order_id where l.id = @x and p.supplier_id = @s", new { x = b.OrderLineId, s = i["supplierId"] as Guid? }, "This order line");
            var name = await tx.Value<string>("update invoice_line set order_line_id = @x, chosen_by_person = true where invoice_id = @id and line_no = @n returning description", new { x = b.OrderLineId, id, n = b.LineNo }) ?? throw Problem.NotFound("This line");
            // Remembered, so the same name is matched without a person next time.
            await tx.Run("insert into item_alias values (@tenant, @s, @key, @item) on conflict (tenant_id, supplier_id, their_name) do update set item = excluded.item, uses = item_alias.uses + 1", new { s = i.Get<Guid>("supplierId"), key = InvoiceService.Key(name), item = o.Get<string>("item") });
            await tx.Event(id, "Item matched by a person", $"“{name}” is {o.Get<string>("item")}", me.Name);
            return "Matched an item";
        }, "Item matched")).Needs(Can.EditInvoices);

        api.MapPost("/invoices/{id:guid}/not-a-copy", (Guid id, HttpContext http, Db db) => Change(http, db, id, async (tx, i, me) =>
        {
            if (i.Get<string>("mark")[3] != 'w') throw Problem.Invalid("Only a possible copy can be answered this way.");
            await tx.Run("update invoice set not_copy_of = not_copy_of || array(select o.id from invoice o where o.id <> @id and o.supplier_id = invoice.supplier_id and o.total = invoice.total and o.invoice_date = invoice.invoice_date) where id = @id", new { id });
            await tx.Event(id, "Not a copy", "Checked side by side", me.Name);
            return "Answered a possible copy";
        }, "Answered by " + http.Me().Name)).Needs(Can.EditInvoices);

        api.MapPost("/invoices/{id:guid}/credit", (Guid id, CreditBody b, HttpContext http, Db db) => Change(http, db, id, async (tx, i, me) =>
        {
            if (string.IsNullOrWhiteSpace(b.Number) || b.Amount <= 0) throw Problem.Invalid("Type the credit note number and an amount above zero.");
            if (b.Amount >= i.Get<decimal>("total")) throw Problem.Invalid("A credit note cannot be as large as the invoice.");
            await tx.Run("update invoice set credit_number = @Number, credit_amount = @Amount where id = @id", new { id, Number = b.Number.Trim(), Amount = Money.Sen(b.Amount) });
            await tx.Event(id, "Credit note recorded", $"{b.Number.Trim()}, RM {Money.Text(b.Amount)}", me.Name);
            return "Recorded a credit note";
        }, "Credit note recorded")).Needs(Can.EditInvoices);

        api.MapPost("/invoices/{id:guid}/reject", async (Guid id, TextBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Text)) throw Problem.Invalid("Say why in one sentence.");
            await using var tx = await db.For(me.Tenant); var i = await tx.Lock(id);
            if (i.Get<string>("state") is "approved" or "exported" or "rejected") throw Problem.Conflict("INVOICE_CHANGED", "This invoice can no longer be rejected here.");
            await Reject(tx, id, b.Text.Trim(), me);
            await tx.Write(me.Name, "Rejected, " + b.Text.Trim(), i.Get<string>("number"), new { total = i.Get<decimal>("total") });
            await tx.Commit(); return new { ok = true };
        }).Needs(Can.EditInvoices);

        api.MapPost("/invoices/{id:guid}/notes", async (Guid id, TextBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Text) || b.Text.Length > 1000) throw Problem.Invalid("A note needs between 1 and 1,000 characters.");
            await using var tx = await db.For(me.Tenant); await tx.Must("select id from invoice where id = @id", new { id }, "This invoice");
            tx.Ef.Notes.Add(new InvoiceNote { InvoiceId = id, Text = b.Text.Trim(), UserId = me.Id, Author = me.Name }); await tx.Ef.SaveChangesAsync();
            await tx.Commit(); return new { ok = true };
        }).Needs(Can.SeeInvoices);

        api.MapGet("/exceptions", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return new
            {
                rows = await tx.Rows("""
                    select i.id, i.number, i.mark, i.total, s.name as supplier, e.cause, e.sentence, e.more, e.difference, e.opened_at, e.next_step, e.next_on, u.name as owner, e.owner_id
                    from exception_case e join invoice i on i.tenant_id = e.tenant_id and i.id = e.invoice_id left join supplier s on s.tenant_id = i.tenant_id and s.id = i.supplier_id left join app_user u on u.tenant_id = e.tenant_id and u.id = e.owner_id
                    where e.closed_at is null and i.state = 'on_hold' order by e.opened_at
                    """),
                people = await tx.Rows("select id, name, role from app_user where state = 'active' and role in ('clerk','finance_manager') order by name"),
            };
        }).Needs(Can.SeeInvoices);
        api.MapPost("/exceptions/{id:guid}/next-step", async (Guid id, StepBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Text)) throw Problem.Invalid("Write the next step.");
            await using var tx = await db.For(me.Tenant);
            if (await tx.Run("update exception_case set next_step = @t, next_on = @On where invoice_id = @id and closed_at is null", new { id, t = b.Text.Trim(), b.On }) == 0) throw Problem.NotFound("This hold");
            await tx.Event(id, "Next step", b.Text.Trim(), me.Name); await tx.Commit(); return new { ok = true };
        }).Needs(Can.EditInvoices);
        api.MapPost("/exceptions/{id:guid}/assign", async (Guid id, AssignBody b, HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            var who = await tx.Must("select name from app_user where id = @u and state = 'active' and role in ('clerk','finance_manager')", new { u = b.UserId }, "This person");
            if (await tx.Run("update exception_case set owner_id = @u where invoice_id = @id and closed_at is null", new { id, u = b.UserId }) == 0) throw Problem.NotFound("This hold");
            await tx.Event(id, "Given to " + who.Get<string>("name"), "", http.Me().Name); await tx.Commit(); return new { ok = true };
        }).Needs(Can.EditInvoices);
    }

    private static object WithStates(this object a, string[]? states)
    {
        // An empty filter means every state; the array itself must still have a type.
        dynamic d = a;
        return new { states = states ?? ["reading", "received", "needs_reading", "checking", "on_hold", "waiting_approval", "approved", "exported", "rejected"], supplier = (Guid?)d.supplier, cursor = (DateTimeOffset?)d.cursor, like = (string?)d.like, amount = (decimal?)d.amount };
    }

    public static Task<Row?> Counts(Tx tx) => tx.One("""
        select count(*) as all, count(*) filter (where state = 'needs_reading') as needs_reading, count(*) filter (where state = 'on_hold') as on_hold,
          count(*) filter (where state = 'waiting_approval') as waiting_approval, count(*) filter (where state = 'approved') as approved, count(*) filter (where state = 'exported') as exported,
          count(*) filter (where state = 'rejected') as rejected, count(*) filter (where state in ('received','reading','checking')) as reading,
          coalesce(sum(total) filter (where state = 'on_hold'), 0) as held_value, coalesce(sum(total - coalesce(credit_amount, 0)) filter (where state = 'approved'), 0) as ready_value,
          count(*) filter (where state = 'exported' and exported_at >= date_trunc('month', now())) as exported_this_month, count(*) filter (where received_at >= date_trunc('month', now())) as received_this_month
        from invoice
        """);

    public static async Task Reject(Tx tx, Guid id, string why, Person me)
    {
        await tx.Run("delete from match_allocation a using invoice_line l where l.tenant_id = a.tenant_id and l.id = a.invoice_line_id and l.invoice_id = @id", new { id });
        await tx.Run("update invoice set state = 'rejected', reject_reason = @why, version = version + 1 where id = @id", new { id, why });
        await tx.Run("update exception_case set closed_at = now() where invoice_id = @id and closed_at is null", new { id });
        await tx.Event(id, "Rejected", why, me.Name, "bad", "rejected");
    }

    private static async Task<Row> Editable(Tx tx, Guid id, int version)
    {
        var i = await tx.Lock(id);
        if (i.Get<int>("version") != version) throw Problem.Conflict("INVOICE_CHANGED", "Someone else changed this invoice.", "Look at the new version before you decide.");
        if (i.Get<string>("state") is not ("needs_reading" or "on_hold")) throw Problem.Conflict("INVOICE_CHANGED", "This invoice can no longer be edited.");
        return i;
    }

    private static async Task<IResult> Change(HttpContext http, Db db, Guid id, Func<Tx, Row, Person, Task<string>> work, string why)
    {
        var me = http.Me();
        await using (var tx = await db.For(me.Tenant))
        {
            var i = await tx.Lock(id);
            if (i.Get<string>("state") != "on_hold") throw Problem.Conflict("INVOICE_CHANGED", "This invoice is no longer on hold.");
            var action = await work(tx, i, me);
            await tx.Touch(id, me, action);
            await tx.RunChecks(id, why);
            await tx.Write(me.Name, action, i.Get<string>("number"));
            await tx.Commit();
        }
        await using var again = await db.For(me.Tenant);
        return Results.Ok(await Detail(again, id, me));
    }

    private static async Task SetField(Tx tx, Row i, FieldChange c, Person me, Vault vault)
    {
        var id = i.Get<Guid>("id"); var v = c.Value?.Trim() is { Length: > 0 } t ? t : null; string? shown = v;
        DateOnly Day() => LayoutReader.Date(v ?? "") ?? throw Problem.Invalid("This date does not exist. Try a form such as 7 January 2027.");
        decimal Amount() => v is null ? 0 : LayoutReader.Amount(v) ?? throw Problem.Invalid($"“{v}” is not an amount.");
        switch (c.Field)
        {
            case "invoice_number": if (v is null || v.Length > 60) throw Problem.Invalid("The invoice number is needed."); await tx.Run("update invoice set number = @v where id = @id", new { v, id }); break;
            case "invoice_date":
                var d = Day(); shown = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                await tx.Run("update invoice set invoice_date = @d, due_date = greatest(coalesce(due_date, @d), @d) where id = @id", new { d, id }); break;
            case "due_date": var due = v is null ? i.Get<DateOnly>("invoiceDate").AddDays(30) : Day(); shown = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); await tx.Run("update invoice set due_date = @due where id = @id", new { due, id }); break;
            case "order_number": shown = v?.ToUpperInvariant(); await tx.Run("update invoice set order_number = @shown where id = @id", new { shown, id }); break;
            case "supplier":
                var s = await tx.Must("select id, terms_days from supplier where name = @v", new { v }, "This supplier");
                await tx.Run("update invoice set supplier_id = @s, due_date = coalesce(due_date, invoice_date + @days) where id = @id", new { s = s.Get<Guid>("id"), days = s.Get<int>("termsDays"), id }); break;
            case "subtotal": await tx.Run("update invoice set subtotal = @a where id = @id", new { a = Amount(), id }); break;
            case "tax": await tx.Run("update invoice set tax = @a where id = @id", new { a = Amount(), id }); break;
            case "delivery": await tx.Run("update invoice set delivery = @a where id = @id", new { a = Amount(), id }); break;
            case "total": await tx.Run("update invoice set total = @a where id = @id", new { a = Amount(), id }); break;
            case "bank_account":
                if (v is null) { await tx.Run("update invoice set bank_last4 = null, bank_fingerprint = null, bank_encrypted = null where id = @id", new { id }); break; }
                var n = Vault.Digits(v); if (n.Length is < 8 or > 20) { if (v.StartsWith('•')) break; throw Problem.Invalid("An account number has between 8 and 20 digits."); }
                await tx.Run("update invoice set bank_last4 = @l, bank_fingerprint = @f, bank_encrypted = @e where id = @id", new { l = n[^4..], f = vault.Fingerprint(n, tx.Tenant), e = vault.Encrypt(n, tx.Tenant), id }); shown = "•••• " + n[^4..]; break;
            case "bank_name": await tx.Run("update invoice set bank_name = @v where id = @id", new { v, id }); break;
            default: throw Problem.Invalid("This field cannot be changed.");
        }
        var before = await tx.One("select value from field_reading where invoice_id = @id and field = @Field", new { id, c.Field });
        var changed = before?.Maybe<string>("value") != shown;
        await tx.Run("""
            insert into field_reading (tenant_id, invoice_id, field, value, certainty, settled, corrected_by, corrected_at) values (@tenant, @id, @Field, @shown, 'sure', true, @me, now())
            on conflict (tenant_id, invoice_id, field) do update set value = @shown, settled = true, corrected_by = case when @changed then @me else field_reading.corrected_by end, corrected_at = case when @changed then now() else field_reading.corrected_at end
            """, new { id, c.Field, shown, me = me.Id, changed });
        if (!changed) { await tx.Touch(id, me, "confirmed a field"); return; }
        await tx.Touch(id, me, "corrected a field");
        await tx.Event(id, "Field corrected", $"{c.Field.Replace('_', ' ')}: {before?.Maybe<string>("value") ?? "blank"} to {shown ?? "blank"}", me.Name);
        await tx.Write(me.Name, $"Corrected {c.Field.Replace('_', ' ')}", i.Get<string>("number"), new { before = before?.Maybe<string>("value"), after = shown });
    }

    public static async Task<object> Detail(Tx tx, Guid id, Person me)
    {
        var i = await tx.Must("""
            select i.id, i.document_id, i.supplier_id, s.name as supplier, i.number, i.invoice_date, i.due_date, i.order_number, i.bank_last4, i.bank_name, i.subtotal, i.tax, i.delivery, i.total, i.should_pay, i.state, i.mark, i.version, i.rules_version, i.source, i.received_at, i.approved_at, i.touches, i.reject_reason,
              i.credit_number, i.credit_amount, o.id as order_id, o.cost_centre, d.pages, d.name as file, d.message, s.contact_name, s.contact_email, b.number as batch
            from invoice i left join supplier s on s.tenant_id = i.tenant_id and s.id = i.supplier_id left join document d on d.tenant_id = i.tenant_id and d.id = i.document_id
              left join purchase_order o on o.tenant_id = i.tenant_id and upper(o.number) = upper(i.order_number) and o.supplier_id = i.supplier_id left join export_batch b on b.tenant_id = i.tenant_id and b.id = i.export_batch_id
            where i.id = @id
            """, new { id }, "This invoice");
        var order = i["orderId"] as Guid?;
        var run = await tx.Value<Guid?>("select id from check_run where invoice_id = @id order by at desc, id desc limit 1", new { id });
        return new
        {
            invoice = i,
            lines = await tx.Rows("""
                select l.line_no, l.description, l.quantity, l.unit_price, l.discount, l.amount, l.order_line_id, p.item, p.unit, p.quantity as ordered, p.unit_price as order_price,
                  coalesce((select sum(g.received) from goods_receipt_line g where g.tenant_id = p.tenant_id and g.order_line_id = p.id), 0) as received,
                  c.sentence, c.passed, c.may_bill, c.pay_quantity, c.should_pay, c.over_by, c.extra_quantity, c.price_gap, c.price_limit
                from invoice_line l left join purchase_order_line p on p.tenant_id = l.tenant_id and p.id = l.order_line_id left join check_line c on c.tenant_id = l.tenant_id and c.run_id = @run and c.line_no = l.line_no
                where l.invoice_id = @id order by l.line_no
                """, new { id, run }),
            sides = await tx.Rows("select side, state, sentence, cause, difference from check_result where run_id = @run order by side", new { run }),
            fields = await tx.Rows("select field, original, value, certainty, reason, page, box, settled, corrected_by is not null as corrected from field_reading where invoice_id = @id", new { id }),
            events = await tx.Rows("select title, detail, tone, actor, at from invoice_event where invoice_id = @id order by id desc", new { id }),
            notes = await tx.Rows("select text, author, at from invoice_note where invoice_id = @id order by at", new { id }),
            questions = await tx.Rows("select q.id, q.question, q.answer, q.at, q.answered_at, u.name from approval_question q join app_user u on u.tenant_id = q.tenant_id and u.id = q.asked_by where q.invoice_id = @id order by q.at", new { id }),
            order = order is null ? null : await tx.One("select o.id, o.number, o.placed_on, o.state, u.name as by from purchase_order o left join app_user u on u.tenant_id = o.tenant_id and u.id = coalesce(o.approved_by, o.raised_by) where o.id = @order", new { order }),
            orderLines = order is null ? [] : await tx.Rows("select id, line_no, item, unit, quantity, unit_price from purchase_order_line where order_id = @order order by line_no", new { order }),
            receipts = order is null ? [] : await tx.Rows("select g.number, g.received_at, g.note, u.name as by from goods_receipt g left join app_user u on u.tenant_id = g.tenant_id and u.id = g.received_by where g.order_id = @order order by g.received_at", new { order }),
            copy = i.Get<string>("mark")[3] is 'x' or 'w' ? await tx.One("select o.id, o.number, o.state, o.received_at, o.document_id, o.total, o.invoice_date from invoice o join invoice i on i.tenant_id = o.tenant_id and i.id = @id where o.id <> i.id and o.supplier_id = i.supplier_id and o.state <> 'rejected' and (o.clean_number = i.clean_number or (o.total = i.total and o.invoice_date = i.invoice_date)) order by o.received_at limit 1", new { id }) : null,
            hold = await tx.One("select cause, sentence, more, difference, next_step, next_on, opened_at from exception_case where invoice_id = @id and closed_at is null", new { id }),
            bankChange = await tx.One("select b.id, b.state from bank_change b join invoice i on i.tenant_id = b.tenant_id and i.supplier_id = b.supplier_id where i.id = @id and b.state in ('open','waiting')", new { id }),
            usual = i["supplierId"] is Guid sid ? await tx.One("select count(*) as invoices, percentile_cont(0.5) within group (order by total)::numeric(18,2) as middle, max(total) as largest from invoice where supplier_id = @sid and id <> @id and state in ('approved','exported') and received_at > now() - interval '1 year'", new { sid, id }) : null,
            decisions = await tx.Rows("select d.decision, d.role, d.method, d.at, d.reason, u.name from approval_decision d join app_user u on u.tenant_id = d.tenant_id and u.id = d.user_id where d.invoice_id = @id and d.undone_at is null order by d.at", new { id }),
            mine = await tx.One("select how from invoice_touch where invoice_id = @id and user_id = @me", new { id, me = me.Id }),
        };
    }
}
