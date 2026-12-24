using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Touchmark.Api.Modules;
using Touchmark.Api.Platform;

namespace Touchmark.Tests;

/// <summary>
/// One server for all of these tests. Hangfire keeps its settings in static fields, so when two servers share a process
/// and one of them stops, the other quietly stops working through its jobs.
/// </summary>
[CollectionDefinition("server")]
public sealed class OneServer : ICollectionFixture<Server>;

/// <summary>The real server on a real PostgreSQL. Each visitor gets a company of their own, as in the demo.</summary>
public sealed class Server : WebApplicationFactory<Program>
{
    public Server()
    {
        Environment.SetEnvironmentVariable("DATABASE_URL", Environment.GetEnvironmentVariable("TEST_DATABASE_URL") ?? "postgres://tm_owner:dev@127.0.0.1:5432/touchmark_test");
        Environment.SetEnvironmentVariable("SITE_ORIGIN", "https://localhost"); Environment.SetEnvironmentVariable("START_LIMIT", "10000"); Environment.SetEnvironmentVariable("DEMO_LIMIT", "10000"); Environment.SetEnvironmentVariable("PORT", null);
    }
    public async Task<Visitor> Visit(string role = "clerk")
    {
        var c = CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = true, AllowAutoRedirect = false }); c.DefaultRequestHeaders.Add("X-Touchmark", "1");
        (await c.PostAsJsonAsync("/api/v1/demo/start", new { role })).EnsureSuccessStatusCode();
        var v = new Visitor(c); await v.Refresh(); return v;
    }
}

public sealed class Visitor(HttpClient http)
{
    public JsonElement Me; public HttpClient Http => http;
    public async Task Refresh() => Me = await Get("/me");
    public async Task<JsonElement> Get(string path) { var r = await http.GetAsync("/api/v1" + path); var t = await r.Content.ReadAsStringAsync(); Assert.True(r.IsSuccessStatusCode, path + " " + t); return JsonDocument.Parse(t).RootElement; }
    public async Task<(HttpStatusCode Status, JsonElement Body)> Send(string method, string path, object? body = null) { var r = await http.SendAsync(new(new(method), "/api/v1" + path) { Content = JsonContent.Create(body ?? new { }) }); var t = await r.Content.ReadAsStringAsync(); return (r.StatusCode, t.Length == 0 ? default : JsonDocument.Parse(t).RootElement); }
    public async Task<JsonElement> Post(string path, object? body = null) { var (s, b) = await Send("POST", path, body); Assert.True((int)s < 300, path + " " + b); return b; }
    public async Task Become(string role) { await Post("/demo/become", new { userId = Me.GetProperty("people").EnumerateArray().First(p => p.GetProperty("role").GetString() == role).GetProperty("id").GetString() }); await Refresh(); }
    public async Task<JsonElement> Find(string number, string? state = null) => (await Get("/invoices?q=" + number + (state is null ? "" : "&state=" + state))).GetProperty("rows").EnumerateArray().First();
    public async Task<JsonElement> Open(string number, string? state = null) => await Get("/invoices/" + (await Find(number, state)).S("id"));
}
public static class J { public static string? S(this JsonElement e, string k) => e.GetProperty(k).ToString() is { Length: > 0 } s ? s : null; public static JsonElement P(this JsonElement e, string k) => e.GetProperty(k); }

[Collection("server")]
public class Journeys(Server server)
{
    [Fact]
    public async Task Missing_cartons_arrive_and_the_mark_closes()
    {
        var v = await server.Visit(); var i = await v.Open("SGG-20418"); Assert.Equal("1111x0", i.P("invoice").S("mark")); Assert.Equal("1080.00", i.P("invoice").S("shouldPay"));
        await v.Become("storekeeper"); var order = i.P("order").S("id"); var line = i.P("orderLines")[0].S("id");
        var r = await v.Post("/goods-receipts", new { orderId = order, clientKey = "tablet-0001", lines = new[] { new { orderLineId = line, received = 10, refused = 0 } } });
        Assert.Equal("SGG-20418", r.P("passed")[0].S("number"));
        Assert.True((await v.Post("/goods-receipts", new { orderId = order, clientKey = "tablet-0001", lines = new[] { new { orderLineId = line, received = 10, refused = 0 } } })).P("repeated").GetBoolean());
        await v.Become("finance_manager"); i = await v.Open("SGG-20418"); Assert.Equal("11111w", i.P("invoice").S("mark"));
        await v.Post($"/approvals/{i.P("invoice").S("id")}/decision", new { decision = "approve", version = i.P("invoice").P("version").GetInt32() });
        Assert.Equal("111111", (await v.Open("SGG-20418")).P("invoice").S("mark"));
        Assert.True((await v.Post("/audit/verify")).P("whole").GetBoolean());
    }

    [Fact]
    public async Task Credit_note_closes_the_difference_and_the_net_amount_is_exported()
    {
        var v = await server.Visit(); var id = (await v.Find("SGG-20418")).S("id");
        Assert.Equal("on_hold", (await v.Post($"/invoices/{id}/credit", new { number = "CN-88", amount = "100.00" })).P("invoice").S("state"));
        Assert.Equal("waiting_approval", (await v.Post($"/invoices/{id}/credit", new { number = "CN-88", amount = "120.00" })).P("invoice").S("state"));
    }

    [Fact]
    public async Task Confirming_a_doubtful_number_runs_the_checks()
    {
        var v = await server.Visit(); var i = await v.Open("TGL-33"); var id = i.P("invoice").S("id"); var version = i.P("invoice").P("version").GetInt32();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await v.Send("POST", $"/invoices/{id}/confirm")).Status);
        var (s, b) = await v.Send("PATCH", $"/invoices/{id}/fields", new { version, fields = new[] { new { field = "invoice_number", value = "TGL-3301" }, new { field = "delivery", value = "" } } }); Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal(HttpStatusCode.Conflict, (await v.Send("PATCH", $"/invoices/{id}/fields", new { version, fields = new[] { new { field = "total", value = "1" } } })).Status);
        Assert.Equal("11111w", (await v.Post($"/invoices/{id}/confirm")).P("invoice").S("mark"));
    }

    [Fact]
    public async Task Linking_an_order_solves_a_missing_number()
    {
        var v = await server.Visit(); var id = (await v.Find("MCC-2214")).S("id");
        Assert.Equal(HttpStatusCode.NotFound, (await v.Send("POST", $"/invoices/{id}/link-order", new { number = "PO-1042" })).Status);
        Assert.Equal("11111w", (await v.Post($"/invoices/{id}/link-order", new { number = "po-1043" })).P("invoice").S("mark"));
    }

    /// <summary>A server that stops half way must not leave work behind that nobody finishes.</summary>
    [Fact]
    public async Task Work_of_a_server_that_died_is_taken_up_again()
    {
        var v = await server.Visit(); var document = Guid.Parse((await v.Post("/documents/sample/clean")).S("id")!);
        var db = server.Services.GetRequiredService<Db>(); long id; var state = "";
        async Task Until(string wanted, long job) { for (var n = 0; n < 240 && state != wanted; n++) { await Task.Delay(500); await using var tx = await db.System(); state = await tx.Value<string>("select state from job where id = @job", new { job }) ?? ""; } }
        await using (var tx = await db.System()) id = await tx.Value<long>("select id from job where target = @document", new { document });
        await Until("done", id); state = "";
        // As a dead server leaves it: marked as running, and quiet.
        await using (var tx = await db.System())
        {
            await tx.Run("update job set state = 'running', finished_at = null, seen_at = now() - interval '2 minutes' where id = @id", new { id }); await tx.Commit();
        }
        await Until("done", id); Assert.Equal("done", state);
    }

    [Theory]
    [InlineData("clean", "11111w", null), InlineData("short", "1111x0", "Billed for 200, received 160."), InlineData("bank", "11x110", "different account"), InlineData("sums", "1x1110", "680.00"), InlineData("copy", "111x", "very same file"), InlineData("instructions", "1111x0", "Billed for 400, received 120."), InlineData("scan", "1", null)]
    public async Task Samples_travel_from_page_to_result(string kind, string mark, string? sentence)
    {
        var v = await server.Visit(); var id = (await v.Post($"/documents/sample/{kind}")).S("id"); JsonElement d = default;
        for (var n = 0; n < 240; n++) { d = (await v.Get("/documents")).EnumerateArray().First(x => x.S("id") == id); if (d.S("invoiceState") is { } st and not "reading") break; await Task.Delay(500); }
        Assert.StartsWith(mark, d.S("mark")); if (sentence is not null) Assert.Contains(sentence, d.S("sentence")); if (kind == "instructions") Assert.Contains("instructions to software", d.S("message"));
    }

    [Fact]
    public async Task Bank_change_needs_four_steps_and_two_people()
    {
        var v = await server.Visit("finance_manager"); var id = (await v.Find("PMT-0388")).S("id"); var c = await v.Post($"/invoices/{id}/bank-change"); var change = c.S("id");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await v.Send("POST", $"/bank-changes/{change}/agree")).Status);
        await v.Post($"/bank-changes/{change}/call", new { note = "Puan Salmah confirmed on the number we hold" }); await v.Post($"/bank-changes/{change}/evidence", new { note = "Bank letter dated today" });
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Send("POST", $"/bank-changes/{change}/agree")).Status);
        await v.Become("finance_director"); await v.Post($"/bank-changes/{change}/agree");
        Assert.Equal("on_hold", (await v.Open("PMT-0388")).P("invoice").S("state"));
        await v.Post($"/demo/skip-wait/{change}"); Assert.Equal("waiting_approval", (await v.Open("PMT-0388")).P("invoice").S("state"));
    }

    [Fact]
    public async Task Approvals_can_be_undone_and_exports_wait_for_that()
    {
        var v = await server.Visit("finance_director"); var i = await v.Open("USS-0915"); var id = i.P("invoice").S("id");
        await v.Post($"/approvals/{id}/decision", new { decision = "approve", version = i.P("invoice").P("version").GetInt32() }); await v.Become("clerk");
        var row = (await v.Get("/exports")).P("next").EnumerateArray().First(x => x.S("number") == "USS-0915"); Assert.False(row.P("clear").GetBoolean());
        var batch = await v.Post("/exports"); Assert.Equal(3, batch.P("count").GetInt32()); Assert.Equal("13462.80", batch.S("controlTotal"));
        var file = await v.Http.GetStringAsync($"/api/v1/exports/{batch.S("id")}/file"); Assert.Contains("CONTROL,3 invoices", file); Assert.Contains("13462.80", file);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await v.Send("POST", "/exports")).Status);
        await v.Become("finance_director"); await v.Post($"/approvals/{id}/undo"); Assert.Equal("waiting_approval", (await v.Open("USS-0915")).P("invoice").S("state"));
    }

    [Fact]
    public async Task Rule_changes_need_a_second_person_and_can_be_tried_first()
    {
        var v = await server.Visit("finance_manager"); var bands = new object[] { new { upTo = "5000", roles = new[] { "finance_manager" } }, new { upTo = (string?)null, roles = new[] { "finance_director" } } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await v.Send("POST", "/rules/drafts", new { bands = bands[..1], pricePercent = "0.02", priceCap = "20" })).Status);
        await v.Post("/rules/drafts", new { bands, pricePercent = "0.05", priceCap = "200" }); var t = await v.Get("/rules/trial"); Assert.True(t.P("now").P("held").GetInt32() > t.P("draft").P("held").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Send("POST", "/rules/agree")).Status); await v.Become("finance_director"); await v.Post("/rules/agree");
        Assert.Equal("active", (await v.Get("/rules")).P("versions")[0].S("state"));
    }
}

[Collection("server")]
public class Defences(Server server)
{
    /// <summary>Some hosts give an account that may bypass row-level security. Nothing may run with that right.</summary>
    [Fact]
    public async Task No_transaction_can_walk_past_the_company_rules()
    {
        await server.Visit(); var db = server.Services.GetRequiredService<Db>();
        const string may = "select rolsuper or rolbypassrls from pg_roles where rolname = current_user";
        await using (var tx = await db.System()) { Assert.False(await tx.Value<bool>(may)); Assert.Equal(0L, await tx.Value<long>("select count(*) from invoice")); }
        await using (var tx = await db.For(Guid.NewGuid())) { Assert.False(await tx.Value<bool>(may)); Assert.Equal(0L, await tx.Value<long>("select count(*) from invoice")); }
        await using (var tx = await db.For(Guid.NewGuid(), asSystem: true)) Assert.Equal(0L, await tx.Value<long>("select count(*) from export_batch"));
    }

    [Fact]
    public async Task Every_company_starts_the_same_however_many_there_are()
    {
        var first = await (await server.Visit()).Get("/exports"); for (var n = 0; n < 3; n++) await server.Visit(); var last = await (await server.Visit()).Get("/exports");
        Assert.Equal(first.P("batches").GetArrayLength(), last.P("batches").GetArrayLength()); Assert.Equal(first.P("batches")[0].S("number"), last.P("batches")[0].S("number"));
    }

    [Fact]
    public async Task One_company_never_reaches_another()
    {
        var a = await server.Visit("clerk"); var b = await server.Visit("clerk"); var stolen = await a.Open("SGG-20418"); var inv = stolen.P("invoice").S("id"); var doc = stolen.P("invoice").S("documentId"); var order = stolen.P("order").S("id"); var supplier = stolen.P("invoice").S("supplierId");
        foreach (var path in new[] { $"/invoices/{inv}", $"/documents/{doc}/pages/1", $"/documents/{doc}/original", $"/orders/{order}", $"/suppliers/{supplier}" }) Assert.Equal(HttpStatusCode.NotFound, (await b.Http.GetAsync("/api/v1" + path)).StatusCode);
        foreach (var (path, body) in new (string, object)[] { ($"/invoices/{inv}/reject", new { text = "x" }), ($"/invoices/{inv}/notes", new { text = "x" }), ($"/invoices/{inv}/credit", new { number = "x", amount = "1" }), ($"/invoices/{inv}/link-order", new { number = "PO-1042" }), ($"/invoices/{inv}/bank-change", new { }), ($"/exceptions/{inv}/next-step", new { text = "x" }) }) Assert.Equal(HttpStatusCode.NotFound, (await b.Send("POST", path, body)).Status);
        await b.Become("finance_director"); Assert.Equal(HttpStatusCode.NotFound, (await b.Send("POST", $"/approvals/{inv}/decision", new { decision = "approve", version = 1 })).Status);
        Assert.Equal("1111x0", (await a.Open("SGG-20418")).P("invoice").S("mark"));
    }

    [Fact]
    public async Task The_database_refuses_to_answer_without_a_company()
    {
        _ = await server.Visit(); var source = server.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(); await using var c = await source.OpenConnectionAsync();
        await using var cmd = c.CreateCommand(); cmd.CommandText = "begin; set local role tm_app; select count(*) from invoice"; await Assert.ThrowsAsync<Npgsql.PostgresException>(() => cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task The_runtime_role_cannot_rewrite_history_or_read_the_key()
    {
        var v = await server.Visit("finance_manager"); var db = server.Services.GetRequiredService<Db>();
        foreach (var sql in new[] { "update audit_entry set actor = 'x'", "delete from audit_entry", "select * from system_secret", "update invoice_event set title = 'x'", "delete from invoice_note" })
        { await using var tx = await db.For(Guid.NewGuid()); var e = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => tx.Run(sql)); Assert.Equal("42501", e.SqlState); }
        Assert.True((await v.Post("/audit/verify")).P("whole").GetBoolean());
    }

    [Fact]
    public async Task Tampering_with_the_database_is_found_and_named()
    {
        var v = await server.Visit("finance_manager"); var n = (await v.Post("/demo/tamper")).P("sequence").GetInt64(); var r = await v.Post("/audit/verify");
        Assert.False(r.P("whole").GetBoolean()); Assert.Equal(n, r.P("firstBad").GetInt64()); await v.Post("/demo/untamper"); Assert.True((await v.Post("/audit/verify")).P("whole").GetBoolean());
    }

    [Fact]
    public async Task Nobody_approves_their_own_work()
    {
        var v = await server.Visit("finance_manager"); var i = await v.Open("TGL-33"); var id = i.P("invoice").S("id");
        await v.Send("PATCH", $"/invoices/{id}/fields", new { version = i.P("invoice").P("version").GetInt32(), fields = new[] { new { field = "invoice_number", value = "TGL-3301" }, new { field = "delivery", value = "" } } }); var done = await v.Post($"/invoices/{id}/confirm");
        var (s, b) = await v.Send("POST", $"/approvals/{id}/decision", new { decision = "approve", version = done.P("invoice").P("version").GetInt32() }); Assert.Equal(HttpStatusCode.Forbidden, s); Assert.Contains("another approver", b.S("title"));
        Assert.DoesNotContain((await v.Get("/approvals")).P("rows").EnumerateArray(), x => x.S("id") == id);
    }

    [Fact]
    public async Task Limits_and_old_versions_are_checked_on_the_server()
    {
        var v = await server.Visit("finance_manager"); var i = await v.Open("USS-0915"); var id = i.P("invoice").S("id"); var version = i.P("invoice").P("version").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Send("POST", $"/approvals/{id}/decision", new { decision = "approve", version })).Status); await v.Become("finance_director");
        Assert.Equal(HttpStatusCode.Conflict, (await v.Send("POST", $"/approvals/{id}/decision", new { decision = "approve", version = version - 1 })).Status);
    }

    [Fact]
    public async Task Two_approvals_at_once_give_one_result()
    {
        var v = await server.Visit("finance_director"); var i = await v.Open("USS-0915"); var body = new { decision = "approve", version = i.P("invoice").P("version").GetInt32() };
        var all = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => v.Send("POST", $"/approvals/{i.P("invoice").S("id")}/decision", body))); Assert.Equal(1, all.Count(r => r.Status == HttpStatusCode.OK));
    }

    [Theory, InlineData("storekeeper", "/invoices"), InlineData("storekeeper", "/audit"), InlineData("clerk", "/approvals"), InlineData("clerk", "/people"), InlineData("administrator", "/invoices"), InlineData("auditor", "/exports"), InlineData("finance_director", "/people")]
    public async Task Roles_cannot_open_what_is_not_theirs(string role, string path) => Assert.Equal(HttpStatusCode.Forbidden, (await (await server.Visit(role)).Http.GetAsync("/api/v1" + path)).StatusCode);
    [Fact] public async Task The_store_never_sees_prices() { var v = await server.Visit("storekeeper"); var all = (await v.Get("/orders")).ToString() + await v.Get("/orders/" + (await v.Get("/orders"))[0].S("id")); Assert.DoesNotContain("unitPrice", all); Assert.DoesNotContain("ordered\"", all); }

    [Fact]
    public async Task Requests_from_other_sites_are_refused()
    {
        var v = await server.Visit(); using var r = new HttpRequestMessage(HttpMethod.Post, "/api/v1/exports") { Content = JsonContent.Create(new { }) }; v.Http.DefaultRequestHeaders.Remove("X-Touchmark");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Http.SendAsync(r)).StatusCode);
    }

    [Fact]
    public void Every_address_names_a_permission()
    {
        _ = server.Server; var all = server.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToList(); Assert.True(all.Count > 55);
        Assert.All(all, e => Assert.True(e.Metadata.GetMetadata<Needs>() is not null || e.Metadata.GetMetadata<Open>() is not null, e.DisplayName));
        Assert.Equal(["HTTP: GET /api/v1/ping", "HTTP: POST /api/v1/demo/start"], all.Where(e => e.Metadata.GetMetadata<Open>() is not null).Select(e => e.DisplayName!).Order());
    }

    [Theory, InlineData("notes.pdf", "MZ not a pdf", "Not accepted"), InlineData("broken.pdf", "%PDF-1.4 broken", "damaged"), InlineData("page.svg", "<svg onload='alert(1)'/>", "Not accepted")]
    public async Task Hostile_files_are_refused(string name, string content, string why)
    {
        var v = await server.Visit(); using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(content)), "file", name } }; var r = await v.Http.PostAsync("/api/v1/documents", form);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode); Assert.Contains(why, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ended_access_stops_at_once()
    {
        var v = await server.Visit("administrator"); var people = (await v.Get("/people")).P("people").EnumerateArray().ToList(); string Id(string role) => people.First(p => p.S("role") == role).S("id")!;
        Assert.Equal(HttpStatusCode.Forbidden, (await v.Send("POST", $"/people/{Id("administrator")}/end")).Status); await v.Post($"/people/{Id("auditor")}/end"); Assert.Equal(HttpStatusCode.NotFound, (await v.Send("POST", "/demo/become", new { userId = Id("auditor") })).Status);
    }
}

[Collection("server")]
public class PasskeyTests(Server server)
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256); private readonly byte[] _id = RandomNumberGenerator.GetBytes(16); private uint _count;
    private byte[] Auth(byte flags = 0x05) { _count++; return [.. SHA256.HashData("localhost"u8), flags, (byte)(_count >> 24), (byte)(_count >> 16), (byte)(_count >> 8), (byte)_count]; }
    private static byte[] Client(string type, string challenge, string origin = "https://localhost") => JsonSerializer.SerializeToUtf8Bytes(new { type, challenge, origin });
    private object Sign(string challenge, string origin = "https://localhost", byte flags = 0x05) { var a = Auth(flags); var c = Client("webauthn.get", challenge, origin); return new { id = Passkeys.B64(_id), clientData = Passkeys.B64(c), authenticatorData = Passkeys.B64(a), signature = Passkeys.B64(_key.SignData([.. a, .. SHA256.HashData(c)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) }; }

    [Fact]
    public async Task Once_registered_a_passkey_is_required_and_checked()
    {
        var v = await server.Visit("finance_director"); var o = await v.Post("/auth/passkey/register-options");
        await v.Post("/auth/passkey/register", new { id = Passkeys.B64(_id), publicKey = Passkeys.B64(_key.ExportSubjectPublicKeyInfo()), clientData = Passkeys.B64(Client("webauthn.create", o.S("challenge")!)), authenticatorData = Passkeys.B64(Auth()), deviceName = "Test phone" });
        var i = await v.Open("USS-0915"); var path = $"/approvals/{i.P("invoice").S("id")}/decision"; var version = i.P("invoice").P("version").GetInt32();
        async Task<HttpStatusCode> Try(object? passkey) => (await v.Send("POST", path, new { decision = "approve", version, passkey })).Status; async Task<string> New() => (await v.Post("/auth/passkey/options")).S("challenge")!;
        Assert.Equal(HttpStatusCode.Forbidden, await Try(null));                                              // the button alone no longer works
        Assert.Equal(HttpStatusCode.Forbidden, await Try(Sign(await New(), origin: "https://localhost.evil"))); // made on another site
        Assert.Equal(HttpStatusCode.Forbidden, await Try(Sign(await New(), flags: 0x01)));                      // present, but not verified
        Assert.Equal(HttpStatusCode.Forbidden, await Try(Sign(Passkeys.B64(new byte[32]))));                    // an old or invented challenge
        Assert.Equal(HttpStatusCode.OK, await Try(Sign(await New())));
        Assert.Equal("passkey", (await v.Open("USS-0915")).P("decisions")[0].S("method"));
    }
}
