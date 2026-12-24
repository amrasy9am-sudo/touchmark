using System.Diagnostics;
using System.Globalization;
using Touchmark.Api.Modules;
using Touchmark.Api.Platform;

namespace Touchmark.Api.Reading;

/// <summary>From a stored file to an invoice whose certain fields are filled in and whose doubtful ones wait for a person.</summary>
public sealed class ReadingService(Db db, Vault vault, ModelReader model, IConfiguration config)
{
    public static readonly string[] Required = ["supplier", "invoice_number", "invoice_date", "total"];

    public async Task Run(Guid tenant, Guid document, CancellationToken stop)
    {
        byte[] file; string type; int pages; List<string> suppliers; Guid? uploader; bool mayUseModel;
        await using (var tx = await db.For(tenant))
        {
            var d = await tx.Must("select d.content_type, d.pages, d.uploaded_by, d.state, b.content from document d join blob b on b.sha256 = d.sha256 where d.id = @document", new { document }, "This file");
            if (d.Get<string>("state") is "read" or "refused" or "other") return;
            (file, type, pages, uploader) = (d.Get<byte[]>("content"), d.Get<string>("contentType"), d.Get<int>("pages"), d.Maybe<Guid?>("uploadedBy"));
            suppliers = [.. (await tx.Rows("select name from supplier")).Select(r => r.Get<string>("name"))];
            mayUseModel = model.Ready && await tx.Value<long>("select count(*) from extraction_run where created_at > now() - interval '1 day' and reader like '%+%' and reader not like 'ocr%'") < (config.GetValue<int?>("READER_DAILY_LIMIT") ?? 20);
            await tx.Run("update document set state = 'reading' where id = @document", new { document });
            await tx.Commit();
        }

        var clock = Stopwatch.StartNew();
        var text = await PageTools.Text(file, type, pages);
        var result = LayoutReader.Read(text, suppliers);
        if (mayUseModel && text.Pages.Count > 0)
        {
            // Account numbers are painted over first. On a page where one may be present but cannot be placed, nothing is sent.
            var account = result.Fields["bank_account"];
            var mentions = text.Words.Any(w => w.Text.StartsWith("account", StringComparison.OrdinalIgnoreCase));
            if (account.Box is not null || !mentions)
            {
                var pictures = new List<byte[]>();
                foreach (var p in text.Pages.Take(3))
                    if (await PageTools.DrawHidden(file, type, p.Page, account.Box is not null && account.Page == p.Page ? [account.Box] : [], p) is { } picture) pictures.Add(picture);
                if (pictures.Count > 0 && await model.Read(pictures, stop) is { } answer) result = ModelReader.Combine(result, answer, text, model.Name);
            }
        }
        await Store(tenant, document, result, text, uploader, (int)clock.ElapsedMilliseconds);
    }

    private async Task Store(Guid tenant, Guid document, ReadResult r, PageText text, Guid? uploader, int ms)
    {
        await using var tx = await db.For(tenant);
        if (await tx.Value<string>("select state from document where id = @document for update", new { document }) != "reading") return;
        string? V(string k) => r.Fields.GetValueOrDefault(k)?.Value;
        decimal N(string k) => LayoutReader.Amount(V(k) ?? "") ?? 0;
        var supplier = await tx.One("select id, terms_days from supplier where name = @n", new { n = V("supplier") });
        var date = LayoutReader.Date(V("invoice_date") ?? ""); var due = LayoutReader.Date(V("due_date") ?? "") ?? date?.AddDays(supplier?.Get<int>("termsDays") ?? 30);
        var account = V("bank_account"); var id = Guid.CreateVersion7();
        var source = await tx.Value<string>("select source from document where id = @document", new { document });

        await tx.Run("""
            insert into invoice (tenant_id, id, document_id, supplier_id, number, invoice_date, due_date, order_number, bank_last4, bank_fingerprint, bank_encrypted, bank_name, subtotal, tax, delivery, total, source, state)
            values (@tenant, @id, @document, @supplier, @number, @date, @due, @order, @last4, @print, @secret, @bank, @sub, @tax, @delivery, @total, @source, 'reading')
            """, new { id, document, supplier = supplier?.Maybe<Guid?>("id"), number = V("invoice_number") ?? "Not read yet", date, due, order = V("order_number"), last4 = account?[^4..], print = account is null ? null : vault.Fingerprint(account, tenant),
                secret = account is null ? null : vault.Encrypt(account, tenant), bank = V("bank_name"), sub = N("subtotal"), tax = N("tax"), delivery = N("delivery"), total = N("total"), source });
        await SaveLines(tx, id, r.Lines);
        await tx.Run("insert into extraction_run (tenant_id, document_id, invoice_id, reader, milliseconds) values (@tenant, @document, @id, @Reader, @ms)", new { document, id, r.Reader, ms });

        var unsure = 0;
        foreach (var (field, v) in r.Fields)
        {
            var level = Required.Contains(field) && v.Value is null ? Certainty.Unsure : v.Certainty;
            if (field == "supplier" && supplier is null) level = Certainty.Unsure;
            if (level == Certainty.Unsure) unsure++;
            var size = v.Page is null ? null : text.Pages.FirstOrDefault(p => p.Page == v.Page);
            var box = v.Box is null || size is null ? null : new[] { v.Box[0] / size.Width, v.Box[1] / size.Height, v.Box[2] / size.Width, v.Box[3] / size.Height };
            var shown = field == "bank_account" && v.Value is { } a ? "•••• " + a[^4..] : v.Value;
            await tx.Run("insert into field_reading (tenant_id, invoice_id, field, original, value, certainty, reason, page, box, settled) values (@tenant, @id, @field, @shown, @shown, @level, @Reason, @Page, @box, @settled)",
                new { id, field, shown, level = level.ToString().ToLowerInvariant(), v.Reason, v.Page, box, settled = level != Certainty.Unsure });
        }
        if (r.Lines.Count == 0)
        {
            unsure++;
            await tx.Run("insert into field_reading (tenant_id, invoice_id, field, certainty, reason) values (@tenant, @id, 'lines', 'unsure', 'No lines could be read. Please type them in.')", new { id });
        }
        await tx.Run("update document set state = 'read', message = @message where id = @document", new { document, message = r.SpeaksToMachines ? "This page contains instructions to software. They were ignored." : null });
        await tx.Event(id, "Received", source switch { "sample" => "A sample page", "email" => "By email", _ => "By upload" });
        await tx.Event(id, "Read by machine", $"{r.Fields.Count(x => x.Value.Value is not null)} fields and {r.Lines.Count} lines, {(unsure == 0 ? "none" : unsure.ToString(CultureInfo.InvariantCulture))} unsure");
        if (r.SpeaksToMachines) await tx.Event(id, "Instructions found on the page", "The page contains text written for software. It was ignored, and no check looks at it.", tone: "bad");
        if (uploader is { } u) await tx.Run("insert into invoice_touch (tenant_id, invoice_id, user_id, how) values (@tenant, @id, @u, 'uploaded') on conflict do nothing", new { id, u });
        if (unsure > 0)
        {
            await tx.Run("update invoice set state = 'needs_reading', mark = 'w00000' where id = @id", new { id });
            await tx.Event(id, "Waiting for a person", $"{unsure} field{(unsure == 1 ? "" : "s")} to confirm", tone: "wait", state: "needs_reading");
        }
        else
        {
            await tx.Run("update invoice set state = 'checking', mark = '100000' where id = @id", new { id });
            await tx.RunChecks(id, "Read clearly");
        }
        await tx.Write("System", "Read a document", V("invoice_number") ?? "Unnamed", new { document, reader = r.Reader, unsure });
        await tx.Commit();
    }

    public static async Task SaveLines(Tx tx, Guid invoice, IEnumerable<ReadLine> lines)
    {
        await tx.Run("delete from invoice_line where invoice_id = @invoice", new { invoice });
        var n = 0;
        foreach (var l in lines)
            await tx.Run("insert into invoice_line (tenant_id, invoice_id, line_no, description, quantity, unit, unit_price, amount) values (@tenant, @invoice, @no, @Description, @Quantity, @Unit, @UnitPrice, @Amount)",
                new { invoice, no = ++n, l.Description, l.Quantity, l.Unit, l.UnitPrice, l.Amount });
    }
}
