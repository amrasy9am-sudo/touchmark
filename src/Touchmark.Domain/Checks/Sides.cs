namespace Touchmark.Domain.Checks;

/// <summary>The six sides of the mark, clockwise from the top. The order never changes.</summary>
public enum Side { Read = 1, Sums = 2, Supplier = 3, Single = 4, Match = 5, Authority = 6 }

public enum SideState { Open, Struck, Waiting, Failed }

public sealed record SideResult(Side Side, SideState State, string Sentence, string? Cause = null, decimal? Difference = null)
{
    public static SideResult Struck(Side s, string sentence) => new(s, SideState.Struck, sentence);
    public static SideResult Failed(Side s, string cause, string sentence, decimal? difference = null) => new(s, SideState.Failed, sentence, cause, difference);
    public static SideResult Waiting(Side s, string cause, string sentence) => new(s, SideState.Waiting, sentence, cause);
}

public static class Causes
{
    public const string FieldsUnclear = "fields_unclear", SumsWrong = "sums_wrong", SupplierUnknown = "supplier_unknown",
        SupplierBlocked = "supplier_blocked", BankChanged = "bank_changed", CertainCopy = "certain_copy", PossibleCopy = "possible_copy",
        NoOrderNumber = "no_order_number", OrderNotFound = "order_not_found", GoodsNotReceived = "goods_not_received",
        QuantityHigh = "quantity_high", PriceHigh = "price_high", ItemNotOnOrder = "item_not_on_order";

    /// <summary>Most serious first. A held invoice shows this cause, and "and 2 more".</summary>
    public static readonly string[] Seriousness =
    [
        BankChanged, SupplierBlocked, CertainCopy, SupplierUnknown, SumsWrong, OrderNotFound, NoOrderNumber,
        ItemNotOnOrder, GoodsNotReceived, QuantityHigh, PriceHigh, PossibleCopy, FieldsUnclear
    ];
}

public static class Mark
{
    /// <summary>One character for each side: 1 struck, 0 open, x failed, w waiting for a person.</summary>
    public static string Of(IEnumerable<SideResult> results)
    {
        var c = "000000".ToCharArray();
        foreach (var r in results)
            c[(int)r.Side - 1] = r.State switch { SideState.Struck => '1', SideState.Failed => 'x', SideState.Waiting => 'w', _ => '0' };
        return new string(c);
    }

    public static bool FiveStruck(string mark) => mark.Length == 6 && mark.StartsWith("11111", StringComparison.Ordinal);
}
