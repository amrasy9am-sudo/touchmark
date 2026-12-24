using System.Security.Cryptography;
using System.Text;

namespace Touchmark.Domain.Audit;

public sealed record AuditFact(long Sequence, DateTimeOffset At, string Actor, string Action, string Record, string Detail);

/// <summary>Each entry holds a fingerprint of itself and of the entry before it.</summary>
public static class Seal
{
    public static readonly byte[] First = new byte[32];

    public static byte[] Of(byte[] previous, AuditFact e)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(previous);
        // Every part is written with its length first, so text cannot move between fields unnoticed.
        foreach (var part in new[] { e.Sequence.ToString(), (e.At.ToUnixTimeMilliseconds()).ToString(), e.Actor, e.Action, e.Record, e.Detail })
        {
            var b = Encoding.UTF8.GetBytes(part);
            h.AppendData(BitConverter.GetBytes(b.Length));
            h.AppendData(b);
        }
        return h.GetHashAndReset();
    }

    public sealed record Verdict(bool Whole, long Checked, long? FirstBad, string Sentence);

    public static Verdict Verify(IEnumerable<(AuditFact Entry, byte[] Previous, byte[] Seal)> chain)
    {
        var previous = First; long expected = 1, count = 0;
        foreach (var (e, prev, seal) in chain)
        {
            if (e.Sequence != expected) return new(false, count, expected, $"Entry {expected} is missing.");
            if (!prev.AsSpan().SequenceEqual(previous)) return new(false, count, e.Sequence, $"Entry {e.Sequence} does not follow the one before it.");
            if (!Of(previous, e).AsSpan().SequenceEqual(seal)) return new(false, count, e.Sequence, $"Entry {e.Sequence} was changed after it was sealed.");
            previous = seal; expected++; count++;
        }
        return new(true, count, null, $"{count:#,0} entries checked. Nothing changed, removed or out of order.");
    }
}
