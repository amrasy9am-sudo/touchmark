namespace Touchmark.Domain.Approvals;

public sealed record ValueBand(decimal UpTo, string[] Roles);
public sealed record Approver(Guid Id, string Name, string Role, bool TouchedInvoice);

public static class Authority
{
    public static readonly ValueBand[] Default =
    [
        new(5_000.00m, ["finance_manager"]),
        new(50_000.00m, ["finance_director"]),
        new(decimal.MaxValue, ["finance_director", "managing_director"]),
    ];

    /// <summary>A small set of rules is only usable when it covers every value once.</summary>
    public static string? Problem(IReadOnlyList<ValueBand> bands)
    {
        if (bands.Count == 0) return "At least one value band is needed.";
        for (var n = 0; n < bands.Count; n++)
        {
            if (bands[n].Roles.Length == 0) return $"Band {n + 1} has no approver.";
            if (n > 0 && bands[n].UpTo <= bands[n - 1].UpTo) return $"Band {n + 1} must end above RM {Money.Text(bands[n - 1].UpTo)}.";
        }
        return bands[^1].UpTo == decimal.MaxValue ? null : "The last band must have no upper limit.";
    }

    public static ValueBand BandFor(decimal value, IReadOnlyList<ValueBand> bands) => bands.First(b => value <= b.UpTo);

    /// <summary>The role that decides next, or null when every approval has been given.</summary>
    public static string? NextRole(decimal value, IReadOnlyList<ValueBand> bands, IReadOnlyCollection<string> rolesDone) =>
        BandFor(value, bands).Roles.FirstOrDefault(r => !rolesDone.Contains(r));

    /// <summary>Why this person may not decide, or null when they may.</summary>
    public static string? Refusal(Approver who, string? nextRole, string mark, int seenVersion, int currentVersion)
    {
        if (seenVersion != currentVersion) return "This invoice changed while you were looking at it.";
        if (!Checks.Mark.FiveStruck(mark)) return "All five checks must pass before anyone can approve.";
        if (nextRole is null) return "This invoice has already been approved.";
        if (who.TouchedInvoice) return "You entered or corrected this invoice, so another approver has to decide.";
        // A higher role may stand in for a lower one, never the other way round.
        return Rank(who.Role) >= Rank(nextRole) ? null : "This value is above your approval limit.";
    }

    public static int Rank(string role) => role switch { "finance_manager" => 1, "finance_director" => 2, "managing_director" => 3, _ => 0 };
}
