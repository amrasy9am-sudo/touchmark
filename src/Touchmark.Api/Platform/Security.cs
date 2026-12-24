using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Touchmark.Api.Platform;

/// <summary>Bank account numbers: encrypted to keep, fingerprinted to compare, four digits to show.</summary>
public sealed class Vault
{
    private byte[] _encrypt = [], _fingerprint = [];
    public byte[] TokenKey { get; private set; } = [];

    public async Task Load(NpgsqlDataSource source, IConfiguration config)
    {
        byte[] root;
        if (config["TOUCHMARK_MASTER_KEY"] is { Length: 64 } hex) root = Convert.FromHexString(hex);
        else
        {
            // Without a key in the environment, one is made once and kept where the runtime role cannot read it.
            await using var c = await source.OpenConnectionAsync();
            await using var add = new NpgsqlCommand("insert into system_secret values ('master', $1) on conflict do nothing", c) { Parameters = { new() { Value = RandomNumberGenerator.GetBytes(32) } } };
            await add.ExecuteNonQueryAsync();
            await using var get = new NpgsqlCommand("select value from system_secret where name = 'master'", c);
            root = (byte[])(await get.ExecuteScalarAsync())!;
        }
        byte[] Part(string use) => HKDF.DeriveKey(HashAlgorithmName.SHA256, root, 32, null, Encoding.UTF8.GetBytes(use));
        _encrypt = Part("bank-number"); _fingerprint = Part("bank-fingerprint"); TokenKey = Part("session");
    }

    public byte[] Encrypt(string number, Guid tenant)
    {
        var nonce = RandomNumberGenerator.GetBytes(12); var text = Encoding.UTF8.GetBytes(number);
        var output = new byte[12 + 16 + text.Length];
        nonce.CopyTo(output, 0);
        using var a = new AesGcm(_encrypt, 16);
        a.Encrypt(nonce, text, output.AsSpan(28), output.AsSpan(12, 16), tenant.ToByteArray());
        return output;
    }

    public string Decrypt(byte[] kept, Guid tenant)
    {
        var text = new byte[kept.Length - 28];
        using var a = new AesGcm(_encrypt, 16);
        a.Decrypt(kept.AsSpan(0, 12), kept.AsSpan(28), kept.AsSpan(12, 16), text, tenant.ToByteArray());
        return Encoding.UTF8.GetString(text);
    }

    public static string Digits(string number) => new([.. number.Where(char.IsAsciiDigit)]);
    /// <summary>The company is part of the fingerprint, so equal accounts in two companies cannot be linked.</summary>
    public string Fingerprint(string number, Guid tenant) { byte[] text = [.. tenant.ToByteArray(), .. Encoding.UTF8.GetBytes(Digits(number))]; return Convert.ToHexString(HMACSHA256.HashData(_fingerprint, text)); }
    public byte[] TokenHash(string token) => HMACSHA256.HashData(TokenKey, Encoding.UTF8.GetBytes(token));
}

public sealed record Person(Guid Tenant, Guid Id, string Name, string Initials, string Role, bool Demo, DateTimeOffset? DemoEnds, byte[] TokenHash)
{
    public static readonly string[] Approvers = ["finance_manager", "finance_director", "managing_director"];
    public bool Is(params string[] roles) => roles.Contains(Role);
}

/// <summary>Named permissions. An endpoint without one fails a test, so there is no "everyone signed in" by accident.</summary>
public static class Can
{
    public const string SeeInvoices = "see_invoices", EditInvoices = "edit_invoices", ReceiveGoods = "receive_goods", SeeOrders = "see_orders", EditOrders = "edit_orders",
        Approve = "approve", SeeSuppliers = "see_suppliers", EditSuppliers = "edit_suppliers", VerifyBank = "verify_bank", Export = "export", SeeInsight = "see_insight",
        SeeAudit = "see_audit", SeePeople = "see_people", ManagePeople = "manage_people", SeeRules = "see_rules", ProposeRules = "propose_rules", AgreeRules = "agree_rules", SeeHealth = "see_health", Self = "self";

    private static readonly Dictionary<string, string[]> Roles = new()
    {
        ["clerk"] = [SeeInvoices, EditInvoices, SeeOrders, EditOrders, SeeSuppliers, EditSuppliers, Export, SeeInsight],
        ["storekeeper"] = [ReceiveGoods, SeeOrders],
        ["finance_manager"] = [SeeInvoices, EditInvoices, Approve, SeeOrders, EditOrders, SeeSuppliers, EditSuppliers, VerifyBank, Export, SeeInsight, SeeAudit, SeeRules, ProposeRules],
        ["finance_director"] = [SeeInvoices, Approve, SeeOrders, SeeSuppliers, VerifyBank, SeeInsight, SeeAudit, SeeRules, AgreeRules],
        ["managing_director"] = [SeeInvoices, Approve, SeeOrders, SeeSuppliers, SeeInsight, SeeAudit, SeeRules],
        ["administrator"] = [SeePeople, ManagePeople, SeeRules, ProposeRules, SeeAudit, SeeHealth],
        ["auditor"] = [SeeInvoices, SeeOrders, SeeSuppliers, SeeAudit],
    };
    public static string[] For(string role) => [Self, .. Roles.GetValueOrDefault(role, [])];
}

public sealed record Needs(string Permission);
public sealed record Open;

public sealed class Sessions(Db db, Vault vault)
{
    public const string Cookie = "__Host-touchmark";

    public async Task Start(HttpContext http, Guid tenant, Guid user, TimeSpan life)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var tx = await db.System();
        await tx.Run("insert into user_session (token_hash, tenant_id, user_id, expires_at) values (@hash, @t, @user, now() + @life)", new { hash = vault.TokenHash(token), t = tenant, user, life });
        await tx.Commit();
        http.Response.Cookies.Append(Cookie, token, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = life });
    }

    public async Task<Person?> Find(HttpContext http)
    {
        if (http.Request.Cookies[Cookie] is not { Length: 64 } token) return null;
        var hash = vault.TokenHash(token);
        await using var tx = await db.System();
        // The session names the company. Only then do that company's rows become visible.
        if (await tx.Value<Guid?>("select tenant_id from user_session where token_hash = @hash and expires_at > now()", new { hash }) is not { } company) return null;
        await tx.Run("select set_config('app.tenant_id', @company::text, true)", new { company });
        var r = await tx.One("""
            update user_session s set last_used = now() from app_user u, tenant t
            where s.token_hash = @hash and s.expires_at > now() and s.last_used > now() - interval '2 hours'
              and u.tenant_id = s.tenant_id and u.id = s.user_id and u.state = 'active' and (u.access_ends is null or u.access_ends >= current_date)
              and t.id = s.tenant_id and (t.expires_at is null or t.expires_at > now())
            returning s.tenant_id, u.id, u.name, u.initials, u.role, t.is_demo, t.expires_at
            """, new { hash });
        await tx.Commit();
        return r is null ? null : new(r.Get<Guid>("tenantId"), r.Get<Guid>("id"), r.Get<string>("name"), r.Get<string>("initials"), r.Get<string>("role"), r.Get<bool>("isDemo"), r.Maybe<DateTimeOffset?>("expiresAt"), hash);
    }

    public async Task End(byte[] hash) { await using var tx = await db.System(); await tx.Run("delete from user_session where token_hash = @hash", new { hash }); await tx.Commit(); }
}
