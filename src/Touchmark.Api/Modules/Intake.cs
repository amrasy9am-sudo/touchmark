using System.Security.Cryptography;
using Touchmark.Api.Platform;
using Touchmark.Api.Reading;

namespace Touchmark.Api.Modules;

public static class Intake
{
    public static async Task<Guid> Store(Tx tx, byte[] file, string type, string name, int pages, string source, Guid? by, bool read = true)
    {
        var sha = SHA256.HashData(file); var id = Guid.CreateVersion7();
        await tx.Run("insert into blob (sha256, content) values (@sha, @file) on conflict do nothing", new { sha, file });
        await tx.Run("insert into document (tenant_id, id, sha256, name, content_type, size, pages, source, uploaded_by) values (@tenant, @id, @sha, @name, @type, @size, @pages, @source, @by)",
            new { id, sha, name = name.Length > 120 ? name[^120..] : name, type, size = file.Length, pages, source, by });
        if (read) await tx.Run("insert into job (tenant_id, kind, target) values (@tenant, 'read', @id)", new { id });
        return id;
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/documents", async (HttpContext http, Db db, JobQueue queue) =>
        {
            var me = http.Me();
            var form = await http.Request.ReadFormAsync();
            var f = form.Files.Count == 1 ? form.Files[0] : throw Problem.Invalid("Send one file in each request.");
            if (f.Length is 0 or > PageTools.MaxBytes) throw Problem.Invalid(f.Length == 0 ? "This file is empty." : "This file is larger than 15 MB.");
            using var m = new MemoryStream(); await f.CopyToAsync(m); var bytes = m.ToArray();
            var type = PageTools.TypeOf(bytes) ?? throw Problem.Invalid("Not accepted. Upload a PDF, JPG or PNG.");
            var (pages, no) = await PageTools.Inspect(bytes, type);
            if (no is not null) throw Problem.Invalid(no.Why);
            await using var tx = await db.For(me.Tenant);
            if (me.Demo && await tx.Value<long>("select count(*) from document where source = 'upload'") >= 25) throw new Problem(429, "DEMO_LIMIT", "A demo visit can add up to 25 files.");
            var same = await tx.One("select d.name, d.created_at from document d where sha256 = @sha order by created_at limit 1", new { sha = SHA256.HashData(bytes) });
            var id = await Store(tx, bytes, type, f.FileName, pages, "upload", me.Id);
            await tx.Write(me.Name, "Added a file", f.FileName, new { id, size = bytes.Length });
            await tx.Commit(); queue.Ring();
            return Results.Accepted(null, new { id, sameAs = same?.Get<string>("name") });
        }).Needs(Can.EditInvoices).RequireRateLimiting("upload").DisableAntiforgery();

        api.MapPost("/documents/sample/{kind}", async (string kind, HttpContext http, Db db, JobQueue queue) =>
        {
            var me = http.Me(); if (!me.Demo) throw Problem.NotFound("This address");
            await using var tx = await db.For(me.Tenant);
            var (name, file, type) = await Demo.Samples.Make(tx, kind);
            var id = await Store(tx, file, type, name, 1, "sample", me.Id);
            await tx.Write(me.Name, "Added a sample page", name, new { id });
            await tx.Commit(); queue.Ring();
            return Results.Accepted(null, new { id });
        }).Needs(Can.EditInvoices).RequireRateLimiting("upload");

        api.MapGet("/documents", async (HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            return await tx.Rows("""
                select d.id, d.name, d.size, d.pages, d.state, d.message, d.source, d.created_at, i.id as invoice_id, i.number, i.state as invoice_state, i.mark, e.sentence,
                  (select count(*) from field_reading r where r.tenant_id = i.tenant_id and r.invoice_id = i.id and not r.settled) as unsettled
                from document d left join invoice i on i.tenant_id = d.tenant_id and i.document_id = d.id left join exception_case e on e.tenant_id = i.tenant_id and e.invoice_id = i.id and e.closed_at is null
                order by d.created_at desc limit 12
                """);
        }).Needs(Can.EditInvoices);

        api.MapGet("/documents/{id:guid}/pages/{page:int}", async (Guid id, int page, HttpContext http, Db db) =>
        {
            var me = http.Me(); byte[]? image; string type; byte[] file;
            await using (var tx = await db.For(me.Tenant))
            {
                image = await tx.Value<byte[]>("select image from document_page where document_id = @id and page = @page", new { id, page });
                if (image is not null) return Picture(http, image);
                var d = await tx.Must("select d.content_type, d.pages, b.content from document d join blob b on b.sha256 = d.sha256 where d.id = @id", new { id }, "This page");
                if (page < 1 || page > d.Get<int>("pages")) throw Problem.NotFound("This page");
                (type, file) = (d.Get<string>("contentType"), d.Get<byte[]>("content"));
            }
            image = await PageTools.Draw(file, type, page) ?? throw Problem.Invalid("This page could not be drawn.");
            var (width, height) = PageTools.PngSize(image);
            await using (var tx = await db.For(me.Tenant))
            {
                await tx.Run("insert into document_page (tenant_id, document_id, page, width, height, image) values (@tenant, @id, @page, @width, @height, @image) on conflict do nothing", new { id, page, width, height, image });
                await tx.Commit();
            }
            return Picture(http, image);
        }).Needs(Can.SeeInvoices);

        api.MapGet("/documents/{id:guid}/original", async (Guid id, HttpContext http, Db db) =>
        {
            await using var tx = await db.For(http.Me().Tenant);
            var d = await tx.Must("select d.name, d.content_type, b.content from document d join blob b on b.sha256 = d.sha256 where d.id = @id", new { id }, "This file");
            return Results.File(d.Get<byte[]>("content"), "application/octet-stream", d.Get<string>("name"));
        }).Needs(Can.SeeInvoices);
    }
    private static IResult Picture(HttpContext http, byte[] png) { http.Response.Headers.CacheControl = "private, max-age=3600"; return Results.File(png, "image/png"); }
}
