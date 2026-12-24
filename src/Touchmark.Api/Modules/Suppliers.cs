using Touchmark.Api.Platform;

namespace Touchmark.Api.Modules;

public static class Suppliers
{
    public sealed record NewSupplier(string Name, string? RegistrationNo, int TermsDays, string? ContactName, string? ContactPhone, string? ContactEmail, string? Bank, string? AccountNumber);
    public sealed record ReasonBody(string Reason);
    public sealed record CallBody(string Note);
    public sealed record AgreeBody(Passkeys.Proof? Passkey);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/suppliers", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return await tx.Rows("""
                select s.id, s.name, s.terms_days, s.state, b.last4, c.id as change_id, count(i.id) as invoices, coalesce(sum(i.total), 0) as billed,
                  round(100.0 * count(i.id) filter (where i.touches = 0 and i.stopped_cause is null) / nullif(count(i.id), 0))::int as first_time
                from supplier s left join supplier_bank_account b on b.tenant_id = s.tenant_id and b.supplier_id = s.id and b.state = 'verified'
                  left join bank_change c on c.tenant_id = s.tenant_id and c.supplier_id = s.id and c.state in ('open','waiting')
                  left join invoice i on i.tenant_id = s.tenant_id and i.supplier_id = s.id and i.received_at > now() - interval '1 year' and i.state <> 'rejected'
                group by s.tenant_id, s.id, b.last4, c.id order by billed desc, s.name
                """);
        }).Needs(Can.SeeSuppliers);

        api.MapGet("/suppliers/{id:guid}", async (Guid id, HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return new
            {
                supplier = await tx.Must("select id, name, registration_no, tax_no, terms_days, state, block_reason, delivery_allowance, contact_name, contact_phone, contact_email, contact_added_by, contact_added_at, created_at from supplier where id = @id", new { id }, "This supplier"),
                accounts = await tx.Rows("select id, bank, last4, state, source, created_at from supplier_bank_account where supplier_id = @id order by created_at desc", new { id }),
                change = await tx.One("select c.*, a.name as caller, e.name as evidence_person, g.name as agreer, i.number as invoice from bank_change c left join app_user a on a.tenant_id = c.tenant_id and a.id = c.caller_id left join app_user e on e.tenant_id = c.tenant_id and e.id = c.evidence_by left join app_user g on g.tenant_id = c.tenant_id and g.id = c.agreed_by left join invoice i on i.tenant_id = c.tenant_id and i.id = c.invoice_id where c.supplier_id = @id order by c.opened_at desc limit 1", new { id }),
                invoices = await tx.Rows("select id, number, total, state, mark, received_at from invoice where supplier_id = @id order by received_at desc limit 12", new { id }),
                held = await tx.Rows("select id, number, total from invoice where supplier_id = @id and state in ('on_hold','approved','waiting_approval') order by total desc", new { id }),
            };
        }).Needs(Can.SeeSuppliers);

        api.MapPost("/suppliers", async (NewSupplier b, HttpContext http, Db db, Vault vault) =>
        {
            var me = http.Me(); if (b.Name?.Trim() is not { Length: > 1 and <= 120 } name) throw Problem.Invalid("The supplier needs a name.");
            await using var tx = await db.For(me.Tenant);
            if (await tx.Value<bool>("select exists (select from supplier where lower(name) = lower(@name) or (@r <> '' and registration_no = @r))", new { name, r = b.RegistrationNo?.Trim() ?? "" })) throw Problem.Conflict("ALREADY_THERE", "A supplier with this name or registration number already exists.");
            
            var s = new Supplier { Name = name, RegistrationNo = b.RegistrationNo?.Trim(), TermsDays = b.TermsDays, State = "new", ContactName = b.ContactName, ContactPhone = b.ContactPhone, ContactEmail = b.ContactEmail, ContactAddedBy = me.Name };
            tx.Ef.Suppliers.Add(s); await tx.Ef.SaveChangesAsync(); var id = s.Id;
            if (Vault.Digits(b.AccountNumber ?? "") is { Length: >= 8 and <= 20 } n) await OpenChange(tx, id, await AddAccount(tx, vault, id, b.Bank ?? "Bank", n, "Typed in by " + me.Name), null);
            await tx.Write(me.Name, "Added a supplier", name); await tx.Commit(); return Results.Created($"/suppliers/{id}", new { id });
        }).Needs(Can.EditSuppliers);

        api.MapPost("/suppliers/{id:guid}/block", async (Guid id, ReasonBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Reason)) throw Problem.Invalid("Say why in one sentence.");
            await using var tx = await db.For(me.Tenant);
            var name = await tx.Value<string>("update supplier set state = 'blocked', block_reason = @r where id = @id returning name", new { id, r = b.Reason.Trim() }) ?? throw Problem.NotFound("This supplier");
            await tx.RecheckHeld("The supplier was blocked", supplier: id);
            await tx.Write(me.Name, "Blocked a supplier, " + b.Reason.Trim(), name); await tx.Commit(); return new { ok = true };
        }).Needs(Can.VerifyBank);
        api.MapPost("/suppliers/{id:guid}/unblock", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var name = await tx.Value<string>("update supplier set state = 'good', block_reason = null where id = @id and state = 'blocked' returning name", new { id }) ?? throw Problem.NotFound("This block");
            await tx.RecheckHeld("The supplier was unblocked", supplier: id);
            await tx.Write(me.Name, "Unblocked a supplier", name); await tx.Commit(); return new { ok = true };
        }).Needs(Can.VerifyBank);

        // The four steps. Each one unlocks the next, and the database refuses to skip any of them.
        api.MapPost("/invoices/{id:guid}/bank-change", async (Guid id, HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant); var i = await tx.Lock(id);
            if (i["bankEncrypted"] is not byte[] secret || i["supplierId"] is not Guid s) throw Problem.Invalid("This invoice shows no bank account.");
            if (await tx.Value<bool>("select exists (select from supplier_bank_account where supplier_id = @s and state = 'verified' and fingerprint = @f)", new { s, f = i.Get<string>("bankFingerprint") })) throw Problem.Invalid("This account is already verified.");
            if (await tx.One("select id from bank_change where supplier_id = @s and state in ('open','waiting')", new { s }) is { } open) return new { supplierId = s, id = open.Get<Guid>("id") };
            var account = Guid.CreateVersion7();
            await tx.Run("insert into supplier_bank_account (tenant_id, id, supplier_id, bank, number_encrypted, last4, fingerprint, state, source) values (@tenant, @account, @s, @bank, @secret, @l, @f, 'pending', @src)", new { account, s, bank = i.Maybe<string>("bankName") ?? "Bank not stated", secret, l = i.Get<string>("bankLast4"), f = i.Get<string>("bankFingerprint"), src = "Invoice " + i.Get<string>("number") });
            var change = await OpenChange(tx, s, account, id);
            await tx.Event(id, "Bank change opened", "Four steps before the new account can be used", me.Name, "wait");
            await tx.Write(me.Name, "Opened a bank change", i.Get<string>("number"), new { ending = i.Get<string>("bankLast4") }); await tx.Commit();
            return new { supplierId = s, id = change };
        }).Needs(Can.SeeInvoices);

        api.MapPost("/bank-changes/{id:guid}/call", async (Guid id, CallBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Note)) throw Problem.Invalid("Write who answered and what they said.");
            await using var tx = await db.For(me.Tenant); var c = await Change(tx, id);
            if (c["calledAt"] is not null) throw Problem.Conflict("STEP_DONE", "The call is already recorded.");
            await tx.Run("update bank_change set caller_id = @me, call_note = @n, called_at = now() where id = @id", new { id, me = me.Id, n = b.Note.Trim() });
            await tx.Write(me.Name, "Recorded supplier call, bank change", c.Get<string>("supplier"), new { note = b.Note.Trim() }); await tx.Commit(); return new { ok = true };
        }).Needs(Can.VerifyBank);
        api.MapPost("/bank-changes/{id:guid}/evidence", async (Guid id, CallBody b, HttpContext http, Db db) =>
        {
            var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Note)) throw Problem.Invalid("Say what was received, such as a bank letter and its date.");
            await using var tx = await db.For(me.Tenant); var c = await Change(tx, id);
            if (c["calledAt"] is null) throw Problem.Invalid("Call the supplier first, on the number we already hold.");
            if (c["evidenceAt"] is not null) throw Problem.Conflict("STEP_DONE", "The evidence is already recorded.");
            await tx.Run("update bank_change set evidence_name = @n, evidence_by = @me, evidence_at = now() where id = @id", new { id, me = me.Id, n = b.Note.Trim() });
            await tx.Write(me.Name, "Recorded bank evidence", c.Get<string>("supplier"), new { evidence = b.Note.Trim() }); await tx.Commit(); return new { ok = true };
        }).Needs(Can.EditSuppliers);
        api.MapPost("/bank-changes/{id:guid}/agree", async (Guid id, AgreeBody b, HttpContext http, Db db, IConfiguration cfg) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant); var c = await Change(tx, id);
            if (c["evidenceAt"] is null) throw Problem.Invalid("The call and the evidence come first.");
            if (c["agreedAt"] is not null) throw Problem.Conflict("STEP_DONE", "This change is already agreed.");
            if (c["callerId"] is Guid caller && caller == me.Id) throw Problem.Refused("You made the call, so a second person has to agree.");
            var method = await Passkeys.StepUp(tx, me, "decide", b.Passkey, Auth.Site(http, cfg));
            await tx.Run("update bank_change set agreed_by = @me, agreed_at = now(), live_from = now() + interval '24 hours', state = 'waiting' where id = @id", new { id, me = me.Id });
            await tx.Run("insert into job (tenant_id, kind, target, run_after) values (@tenant, 'bank_live', @id, now() + interval '24 hours')", new { id });
            await tx.Write(me.Name, "Agreed a bank change", c.Get<string>("supplier"), new { method }); await tx.Commit(); return new { ok = true };
        }).Needs(Can.VerifyBank);
        api.MapPost("/bank-changes/{id:guid}/cancel", (Guid id, ReasonBody b, HttpContext http, Db db) => End(id, b, http, db, false)).Needs(Can.VerifyBank);
        api.MapPost("/bank-changes/{id:guid}/fraud", (Guid id, ReasonBody b, HttpContext http, Db db) => End(id, b, http, db, true)).Needs(Can.VerifyBank);
    }

    private static async Task<IResult> End(Guid id, ReasonBody b, HttpContext http, Db db, bool fraud)
    {
        var me = http.Me(); if (string.IsNullOrWhiteSpace(b.Reason)) throw Problem.Invalid("Say why in one sentence.");
        await using var tx = await db.For(me.Tenant); var c = await Change(tx, id); var why = b.Reason.Trim();
        await tx.Run("update bank_change set state = @s, closed_at = now() where id = @id", new { id, s = fraud ? "fraud" : "cancelled" });
        await tx.Run("update supplier_bank_account set state = 'refused' where id = @a", new { a = c.Get<Guid>("newAccount") });
        if (fraud && c["invoiceId"] is Guid inv && await tx.Value<string>("select state from invoice where id = @inv", new { inv }) == "on_hold") await Invoices.Reject(tx, inv, "Suspected fraud: " + why, me);
        await tx.Write(me.Name, fraud ? "Marked as suspected fraud" : "Cancelled a bank change", c.Get<string>("supplier"), new { why }); await tx.Commit();
        return Results.Ok(new { ok = true });
    }

    private static async Task<Row> Change(Tx tx, Guid id)
    {
        var c = await tx.Must("select c.*, s.name as supplier from bank_change c join supplier s on s.tenant_id = c.tenant_id and s.id = c.supplier_id where c.id = @id for update of c", new { id }, "This bank change");
        return c.Get<string>("state") is "open" or "waiting" ? c : throw Problem.Conflict("CHANGE_CLOSED", "This bank change is closed.");
    }
    public static async Task<Guid> AddAccount(Tx tx, Vault vault, Guid supplier, string bank, string number, string source, string state = "pending")
    {
        var id = Guid.CreateVersion7();
        await tx.Run("insert into supplier_bank_account (tenant_id, id, supplier_id, bank, number_encrypted, last4, fingerprint, state, source) values (@tenant, @id, @supplier, @bank, @e, @l, @f, @state, @source)", new { id, supplier, bank, e = vault.Encrypt(number, tx.Tenant), l = number[^4..], f = vault.Fingerprint(number, tx.Tenant), state, source });
        return id;
    }
    private static async Task<Guid> OpenChange(Tx tx, Guid supplier, Guid account, Guid? invoice)
    {
        var id = Guid.CreateVersion7();
        await tx.Run("insert into bank_change (tenant_id, id, supplier_id, old_account, new_account, invoice_id) values (@tenant, @id, @supplier, (select id from supplier_bank_account where supplier_id = @supplier and state = 'verified'), @account, @invoice)", new { id, supplier, account, invoice });
        return id;
    }

    /// <summary>Runs when the 24 hours have passed, and checks the clock in the database once more.</summary>
    public static async Task MakeLive(Db db, Guid tenant, Guid id)
    {
        await using var tx = await db.For(tenant);
        var c = await tx.One("select c.supplier_id, c.old_account, c.new_account, s.name from bank_change c join supplier s on s.tenant_id = c.tenant_id and s.id = c.supplier_id where c.id = @id and c.state = 'waiting' and c.live_from <= now() for update of c", new { id });
        if (c is null) return;
        await tx.Run("update supplier_bank_account set state = 'retired' where supplier_id = @s and state = 'verified'", new { s = c.Get<Guid>("supplierId") });
        await tx.Run("update supplier_bank_account set state = 'verified' where id = @a", new { a = c.Get<Guid>("newAccount") });
        await tx.Run("update supplier set state = 'good' where id = @s and state = 'new'", new { s = c.Get<Guid>("supplierId") });
        await tx.Run("update bank_change set state = 'live', closed_at = now() where id = @id", new { id });
        await tx.RecheckHeld("The new account was verified", supplier: c.Get<Guid>("supplierId"));
        await tx.Write("System", "New bank account went live", c.Get<string>("name")); await tx.Commit();
    }
}
