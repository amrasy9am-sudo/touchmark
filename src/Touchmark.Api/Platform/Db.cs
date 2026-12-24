using System.Collections.Concurrent;
using System.Data;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Touchmark.Api.Platform;

public sealed class Row : Dictionary<string, object?>
{
    public T Get<T>(string k) => TryGetValue(k, out var v) && v is not null ? (T)v : throw new InvalidOperationException($"{k} is missing");
    public T? Maybe<T>(string k) => TryGetValue(k, out var v) && v is not null ? (T)v : default;
}

/// <summary>One transaction, for one company, as the restricted database role.</summary>
public sealed class Tx(NpgsqlConnection c, NpgsqlTransaction t, Guid tenant) : IAsyncDisposable
{
    public Guid Tenant => tenant;
    private TouchmarkContext? _ef;
    /// <summary>EF Core on the same connection and transaction. Save before running SQL that needs the change.</summary>
    public TouchmarkContext Ef
    {
        get
        {
            if (_ef is not null) return _ef;
            _ef = new(new DbContextOptionsBuilder<TouchmarkContext>().UseNpgsql(c).Options, tenant);
            _ef.Database.UseTransaction(t);
            return _ef;
        }
    }
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Props = new();

    public NpgsqlCommand Command(string sql, object? args = null)
    {
        var cmd = new NpgsqlCommand(sql, c, t);
        cmd.Parameters.Add(new NpgsqlParameter("tenant", tenant));
        if (args is null) return cmd;
        foreach (var p in Props.GetOrAdd(args.GetType(), x => x.GetProperties()))
        {
            var v = p.GetValue(args);
            var q = new NpgsqlParameter { ParameterName = p.Name, Value = v ?? DBNull.Value };
            if (v is null) q.NpgsqlDbType = TypeOf(Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType);
            cmd.Parameters.Add(q);
        }
        return cmd;
    }

    private static NpgsqlDbType TypeOf(Type t) => t == typeof(string) ? NpgsqlDbType.Text : t == typeof(Guid) ? NpgsqlDbType.Uuid : t == typeof(decimal) ? NpgsqlDbType.Numeric
        : t == typeof(int) ? NpgsqlDbType.Integer : t == typeof(long) ? NpgsqlDbType.Bigint : t == typeof(DateOnly) ? NpgsqlDbType.Date : t == typeof(DateTimeOffset) || t == typeof(DateTime) ? NpgsqlDbType.TimestampTz
        : t == typeof(byte[]) ? NpgsqlDbType.Bytea : t == typeof(bool) ? NpgsqlDbType.Boolean : t == typeof(float[]) ? NpgsqlDbType.Array | NpgsqlDbType.Real : NpgsqlDbType.Unknown;

    public async Task<int> Run(string sql, object? args = null) { await using var cmd = Command(sql, args); return await cmd.ExecuteNonQueryAsync(); }

    public async Task<T?> Value<T>(string sql, object? args = null)
    {
        await using var cmd = Command(sql, args);
        var v = await cmd.ExecuteScalarAsync();
        return v is null or DBNull ? default : (T)v;
    }

    public async Task<List<Row>> Rows(string sql, object? args = null)
    {
        await using var cmd = Command(sql, args);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<Row>();
        var names = Enumerable.Range(0, r.FieldCount).Select(i => Camel(r.GetName(i))).ToArray();
        while (await r.ReadAsync())
        {
            var row = new Row();
            for (var i = 0; i < names.Length; i++)
                row[names[i]] = r.IsDBNull(i) ? null : r.GetDataTypeName(i) switch { "date" => r.GetFieldValue<DateOnly>(i), "timestamp with time zone" => r.GetFieldValue<DateTimeOffset>(i), _ => r.GetValue(i) };
            list.Add(row);
        }
        return list;
    }

    public async Task<Row?> One(string sql, object? args = null) => (await Rows(sql, args)).FirstOrDefault();
    public async Task<Row> Must(string sql, object? args, string notFound) => await One(sql, args) ?? throw Problem.NotFound(notFound);
    public Task Commit() => t.CommitAsync();
    public async ValueTask DisposeAsync() { if (_ef is not null) await _ef.DisposeAsync(); await t.DisposeAsync(); await c.DisposeAsync(); }

    private static string Camel(string s)
    {
        var parts = s.Split('_');
        return parts[0] + string.Concat(parts.Skip(1).Select(p => p.Length == 0 ? "" : char.ToUpperInvariant(p[0]) + p[1..]));
    }
}

public sealed class Db(NpgsqlDataSource source)
{
    /// <summary>
    /// Opens a transaction as tm_app for one company. If the company is not set, PostgreSQL answers
    /// with an error and not with everybody's rows. The account we connect with is never used as it
    /// is, because a host may have given it the right to bypass row-level security.
    /// </summary>
    public async Task<Tx> For(Guid tenant, bool asSystem = false)
    {
        var c = await source.OpenConnectionAsync();
        try
        {
            var t = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await using var cmd = new NpgsqlCommand($"set local role {(asSystem ? "tm_system" : "tm_app")}; select set_config('app.tenant_id', '{tenant:D}', true)", c, t);
            await cmd.ExecuteNonQueryAsync();
            return new Tx(c, t, tenant);
        }
        catch { await c.DisposeAsync(); throw; }
    }

    /// <summary>For the few tasks above companies: migrations, sessions, the job queue and demo clean-up.</summary>
    public Task<Tx> System() => For(Guid.Empty, asSystem: true);

    public static string Normalise(string url)
    {
        if (!url.StartsWith("postgres", StringComparison.Ordinal)) return url;
        var u = new Uri(url);
        var user = u.UserInfo.Split(':', 2);
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = u.Host, Port = u.Port > 0 ? u.Port : 5432, Database = u.AbsolutePath.Trim('/'),
            Username = Uri.UnescapeDataString(user[0]), Password = user.Length > 1 ? Uri.UnescapeDataString(user[1]) : null,
            SslMode = u.Host is "localhost" or "127.0.0.1" ? SslMode.Disable : SslMode.VerifyFull,
            MaxPoolSize = 12, Timeout = 30, CommandTimeout = 60, ConnectionIdleLifetime = 60,
        };
        return b.ConnectionString;
    }
}

public static class Migrator
{
    public static async Task Run(NpgsqlDataSource source, ILogger log)
    {
        await using var c = await source.OpenConnectionAsync();
        await using var t = await c.BeginTransactionAsync();
        async Task Go(string sql) { await using var cmd = new NpgsqlCommand(sql, c, t); await cmd.ExecuteNonQueryAsync(); }
        await Go("select pg_advisory_xact_lock(7463829); create table if not exists schema_migration (name text primary key, at timestamptz not null default now())");
        var assembly = typeof(Migrator).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".sql", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            await using (var done = new NpgsqlCommand("select 1 from schema_migration where name = $1", c, t) { Parameters = { new() { Value = name } } })
                if (await done.ExecuteScalarAsync() is not null) continue;
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            await Go(await reader.ReadToEndAsync());
            await using var add = new NpgsqlCommand("insert into schema_migration (name) values ($1)", c, t) { Parameters = { new() { Value = name } } };
            await add.ExecuteNonQueryAsync();
            log.LogInformation("Migration {Name} applied", name);
        }
        await t.CommitAsync();
    }
}

/// <summary>An answer a person can act on. Becomes Problem Details with a code for software.</summary>
public sealed class Problem(int status, string code, string title, string? detail = null) : Exception(title)
{
    public int Status => status; public string Code => code; public string Title => Message; public string? Detail => detail;
    public static Problem NotFound(string what) => new(404, "NOT_FOUND", $"{what} was not found.");
    public static Problem Refused(string why) => new(403, "NOT_ALLOWED", why);
    public static Problem Conflict(string code, string why, string? detail = null) => new(409, code, why, detail);
    public static Problem Invalid(string why, string? detail = null) => new(422, "NOT_VALID", why, detail);
}
