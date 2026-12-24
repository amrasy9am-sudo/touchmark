using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Touchmark.Api.Platform;

namespace Touchmark.Api.Modules;

/// <summary>Passkeys, checked with the platform's own ECDSA. The private key never leaves the person's device.</summary>
public static class Passkeys
{
    public sealed record Registration(string Id, string PublicKey, string ClientData, string AuthenticatorData, string DeviceName);
    public sealed record Proof(string Id, string ClientData, string AuthenticatorData, string Signature);

    public static byte[] B64(string s) { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=')); }
    public static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static async Task<string> Challenge(Tx tx, Guid user, string purpose)
    {
        var c = RandomNumberGenerator.GetBytes(32);
        await tx.Run("insert into passkey_challenge values (@tenant, @user, @purpose, @c, now() + interval '3 minutes') on conflict (tenant_id, user_id, purpose) do update set challenge = excluded.challenge, expires_at = excluded.expires_at", new { user, purpose, c });
        return B64(c);
    }

    private static async Task CheckClient(Tx tx, Guid user, string purpose, string type, byte[] clientData, byte[] auth, string site)
    {
        var expected = await tx.Value<byte[]>("delete from passkey_challenge where user_id = @user and purpose = @purpose and expires_at > now() returning challenge", new { user, purpose })
            ?? throw Problem.Refused("The passkey request took too long. Please try again.");
        using var d = JsonDocument.Parse(clientData);
        var origin = d.RootElement.GetProperty("origin").GetString()!;
        var ok = d.RootElement.GetProperty("type").GetString() == type
            && CryptographicOperations.FixedTimeEquals(B64(d.RootElement.GetProperty("challenge").GetString()!), expected)
            && origin == site && auth.Length >= 37
            && CryptographicOperations.FixedTimeEquals(auth.AsSpan(0, 32), SHA256.HashData(Encoding.UTF8.GetBytes(new Uri(site).Host)))
            && (auth[32] & 0x05) == 0x05; // person present, and verified by face, finger or PIN
        if (!ok) throw Problem.Refused("The passkey could not be verified.");
    }

    public static async Task Register(Tx tx, Guid user, Registration r, string site)
    {
        var client = B64(r.ClientData); var auth = B64(r.AuthenticatorData);
        await CheckClient(tx, user, "register", "webauthn.create", client, auth, site);
        var key = B64(r.PublicKey);
        using var ec = ECDsa.Create(); ec.ImportSubjectPublicKeyInfo(key, out _);
        if (ec.KeySize != 256) throw Problem.Invalid("This kind of passkey is not supported.");
        var name = r.DeviceName.Trim(); name = name.Length is > 0 and <= 60 ? name : "My device";
        await tx.Run("insert into passkey_credential (tenant_id, user_id, credential_id, public_key, counter, device_name) values (@tenant, @user, @id, @key, @n, @name)", new { user, id = B64(r.Id), key, n = Counter(auth), name });
    }

    public static async Task Verify(Tx tx, Guid user, string purpose, Proof p, string site)
    {
        var client = B64(p.ClientData); var auth = B64(p.AuthenticatorData);
        await CheckClient(tx, user, purpose, "webauthn.get", client, auth, site);
        var c = await tx.One("select id, public_key, counter from passkey_credential where user_id = @user and credential_id = @id for update", new { user, id = B64(p.Id) }) ?? throw Problem.Refused("This passkey is not registered to you.");
        using var ec = ECDsa.Create(); ec.ImportSubjectPublicKeyInfo(c.Get<byte[]>("publicKey"), out _);
        byte[] signed = [.. auth, .. SHA256.HashData(client)];
        if (!ec.VerifyData(signed, B64(p.Signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) throw Problem.Refused("The passkey could not be verified.");
        long now = Counter(auth), before = c.Get<long>("counter");
        if (before > 0 && now <= before) throw Problem.Refused("This passkey may have been copied. Speak to your administrator.");
        await tx.Run("update passkey_credential set counter = @now where id = @id", new { now, id = c.Get<Guid>("id") });
    }
    private static long Counter(byte[] a) => (uint)(a[33] << 24 | a[34] << 16 | a[35] << 8 | a[36]);

    /// <summary>
    /// The proof asked for at an important moment. A person with a passkey must use it. In a demo company, a person
    /// without one may confirm with a button, and the record says exactly that.
    /// </summary>
    public static async Task<string> StepUp(Tx tx, Person me, string purpose, Proof? proof, string site)
    {
        var has = await tx.Value<bool>("select exists (select from passkey_credential where user_id = @u)", new { u = me.Id });
        if (proof is not null) { await Verify(tx, me.Id, purpose, proof, site); return "passkey"; }
        if (has) throw new Problem(403, "PASSKEY_NEEDED", "Please confirm with your passkey.");
        return me.Demo ? "demo confirmation" : throw new Problem(403, "PASSKEY_NEEDED", "Register a passkey before you approve anything.");
    }
}

public static class Auth
{
    public sealed record StartBody(string Role);
    public sealed record BecomeBody(Guid UserId);
    public static string Site(HttpContext h, IConfiguration c) => c["SITE_ORIGIN"]?.TrimEnd('/') ?? $"{h.Request.Scheme}://{h.Request.Host}";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/ping", () => new { ok = true }).IsOpen();
        // Each visitor gets a private copy of the demo company. It ends after two hours.
        api.MapPost("/demo/start", async (StartBody b, HttpContext http, Db db, Sessions sessions, Vault vault, IConfiguration config) =>
        {
            await using (var tx = await db.System())
                if (await tx.Value<long>("select count(*) from tenant where is_demo and expires_at > now()") >= (config.GetValue<int?>("DEMO_LIMIT") ?? 60)) throw new Problem(503, "DEMO_FULL", "The demo is full right now. Please try again in a few minutes.");
            var (tenant, people) = await Demo.Seeder.Create(db, vault, DateTimeOffset.UtcNow);
            var user = people.TryGetValue(b.Role, out var id) ? id : people["clerk"];
            await sessions.Start(http, tenant, user, TimeSpan.FromHours(2));
            return Results.Ok(new { ok = true });
        }).IsOpen().RequireRateLimiting("start");

        api.MapPost("/demo/become", async (BecomeBody b, HttpContext http, Db db, Sessions sessions) =>
        {
            var me = http.Me(); if (!me.Demo) throw Problem.NotFound("This address");
            await using (var tx = await db.For(me.Tenant))
                await tx.Must("select id from app_user where id = @id and state = 'active'", new { id = b.UserId }, "This person");
            await sessions.Start(http, me.Tenant, b.UserId, me.DemoEnds!.Value - DateTimeOffset.UtcNow);
            await sessions.End(me.TokenHash);
            return new { ok = true };
        }).Needs(Can.Self);

        api.MapGet("/me", async (HttpContext http, Db db) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            await tx.Run("update app_user set last_seen = now() where id = @id", new { id = me.Id });
            var company = await tx.Value<string>("select name from tenant");
            var people = me.Demo ? await tx.Rows("select id, name, initials, role from app_user where state = 'active' order by case role when 'clerk' then 1 when 'storekeeper' then 2 when 'finance_manager' then 3 when 'finance_director' then 4 when 'managing_director' then 5 when 'administrator' then 6 else 7 end, name") : [];
            var passkeys = await tx.Rows("select id, device_name, created_at from passkey_credential where user_id = @u order by created_at", new { u = me.Id });
            var approvals = me.Is(Person.Approvers) ? (await Approvals.Waiting(tx, me)).Count : await tx.Value<long>("select count(*) from invoice where state = 'waiting_approval'");
            await tx.Commit();
            return new { me.Id, me.Name, me.Initials, me.Role, can = Can.For(me.Role), company, me.Demo, me.DemoEnds, people, passkeys, approvals };
        }).Needs(Can.Self);
        api.MapPost("/auth/sign-out", async (HttpContext http, Sessions s) => { await s.End(http.Me().TokenHash); http.Response.Cookies.Delete(Sessions.Cookie, new() { Secure = true, Path = "/" }); return new { ok = true }; }).Needs(Can.Self);

        api.MapPost("/auth/passkey/register-options", async (HttpContext http, Db db, IConfiguration c) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var challenge = await Passkeys.Challenge(tx, me.Id, "register"); await tx.Commit();
            return new { challenge, rpId = new Uri(Site(http, c)).Host, userId = Passkeys.B64(me.Id.ToByteArray()), me.Name };
        }).Needs(Can.Self);
        api.MapPost("/auth/passkey/register", async (Passkeys.Registration r, HttpContext http, Db db, IConfiguration c) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            await Passkeys.Register(tx, me.Id, r, Site(http, c));
            await tx.Write(me.Name, "Registered a passkey", "Account", new { r.DeviceName }); await tx.Commit();
            return new { ok = true };
        }).Needs(Can.Self);
        api.MapPost("/auth/passkey/options", async (HttpContext http, Db db, IConfiguration c) =>
        {
            var me = http.Me(); await using var tx = await db.For(me.Tenant);
            var ids = (await tx.Rows("select credential_id from passkey_credential where user_id = @u", new { u = me.Id })).Select(r => Passkeys.B64(r.Get<byte[]>("credentialId"))).ToArray();
            var challenge = ids.Length == 0 ? null : await Passkeys.Challenge(tx, me.Id, "decide"); await tx.Commit();
            return new { challenge, rpId = new Uri(Site(http, c)).Host, ids };
        }).Needs(Can.Self);
    }
}
