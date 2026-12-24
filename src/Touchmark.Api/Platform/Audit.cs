using System.Text.Json;
using Touchmark.Domain.Audit;

namespace Touchmark.Api.Platform;

public static class AuditTrail
{
    /// <summary>Joins the chain inside the caller's transaction, so an action and its record succeed or fail together.</summary>
    public static async Task Write(this Tx tx, string actor, string action, string record, object? detail = null, DateTimeOffset? when = null)
    {
        await tx.Run("select pg_advisory_xact_lock(hashtextextended(@tenant::text, 42))");
        var last = await tx.One("select sequence, seal from audit_entry where tenant_id = @tenant order by sequence desc limit 1");
        var previous = last?.Get<byte[]>("seal") ?? Seal.First;
        var at = DateTimeOffset.FromUnixTimeMilliseconds((when ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds());
        var e = new AuditFact((last?.Get<long>("sequence") ?? 0) + 1, at, actor, action, record, detail is null ? "{}" : JsonSerializer.Serialize(detail, Json.Options));
        await tx.Run("insert into audit_entry values (@tenant, @Sequence, @At, @Actor, @Action, @Record, @Detail, @previous, @seal)",
            new { e.Sequence, e.At, e.Actor, e.Action, e.Record, e.Detail, previous, seal = Seal.Of(previous, e) });
    }

    public static async Task<Seal.Verdict> Verify(this Tx tx)
    {
        var rows = await tx.Rows("select sequence, at, actor, action, record, detail, prev_seal, seal from audit_entry order by sequence");
        return Seal.Verify(rows.Select(r => (new AuditFact(r.Get<long>("sequence"), r.Get<DateTimeOffset>("at"), r.Get<string>("actor"), r.Get<string>("action"), r.Get<string>("record"), r.Get<string>("detail")),
            r.Get<byte[]>("prevSeal"), r.Get<byte[]>("seal"))));
    }
}
