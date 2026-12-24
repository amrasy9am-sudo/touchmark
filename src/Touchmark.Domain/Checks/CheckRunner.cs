using System.Globalization;
using Touchmark.Domain.Matching;

namespace Touchmark.Domain.Checks;

public sealed record InvoiceLineFact(int Number, string Description, decimal Quantity, decimal UnitPrice, decimal Discount, decimal Amount, Guid? OrderLineId);
public sealed record InvoiceFact(string Number, DateOnly InvoiceDate, DateOnly DueDate, decimal Subtotal, decimal Tax, decimal Delivery,
    decimal Total, string? OrderNumber, string? BankLast4, string? BankFingerprint, IReadOnlyList<InvoiceLineFact> Lines);
public sealed record SupplierFact(string Name, string State, string? VerifiedFingerprint, string? VerifiedLast4, decimal DeliveryAllowance);
public sealed record OrderLineFact(Guid Id, string Item, string Unit, decimal Quantity, decimal UnitPrice, decimal Received, decimal BilledBefore);
public sealed record OrderFact(string Number, string State, IReadOnlyList<OrderLineFact> Lines);
public sealed record CopyFact(string Number, string State, DateOnly ReceivedOn, bool Certain, string How);

public sealed record CheckInput(InvoiceFact Invoice, SupplierFact? Supplier, OrderFact? Order, IReadOnlyList<CopyFact> Copies, Tolerance Tolerance, CreditFact? Credit = null);
public sealed record CreditFact(string Number, decimal Amount);
public sealed record LineOutcome(int LineNumber, Guid? OrderLineId, LineResult? Result, string Sentence);
public sealed record CheckOutcome(IReadOnlyList<SideResult> Sides, IReadOnlyList<LineOutcome> Lines, decimal ShouldPay);

/// <summary>
/// Sums, Supplier, Single and Match. All four always run, so a person sees every problem at once.
/// Plain code decides. Nothing here reads the page or asks a model.
/// </summary>
public static class CheckRunner
{
    private const decimal LineRounding = 0.01m, TotalRounding = 0.05m;

    public static CheckOutcome Run(CheckInput input)
    {
        var match = Match(input, out var lines, out var shouldPay);
        return new([Sums(input.Invoice), Supplier(input.Invoice, input.Supplier), Single(input.Copies), match], lines, shouldPay);
    }

    public static SideResult Sums(InvoiceFact i)
    {
        foreach (var l in i.Lines)
        {
            var expected = Money.Sen(l.Quantity * l.UnitPrice - l.Discount);
            if (Math.Abs(expected - l.Amount) > LineRounding)
                return SideResult.Failed(Side.Sums, Causes.SumsWrong,
                    $"Line {l.Number} adds up to RM {Money.Text(expected)}, but the invoice says RM {Money.Text(l.Amount)}.", l.Amount - expected);
        }
        var lines = i.Lines.Sum(l => l.Amount);
        if (Math.Abs(lines - i.Subtotal) > TotalRounding)
            return SideResult.Failed(Side.Sums, Causes.SumsWrong,
                $"The lines add up to RM {Money.Text(lines)}, not RM {Money.Text(i.Subtotal)}.", i.Subtotal - lines);
        var total = i.Subtotal + i.Tax + i.Delivery;
        if (Math.Abs(total - i.Total) > TotalRounding)
            return SideResult.Failed(Side.Sums, Causes.SumsWrong,
                $"Subtotal, tax and delivery make RM {Money.Text(total)}, but the total says RM {Money.Text(i.Total)}.", i.Total - total);
        if (i.Total <= 0)
            return SideResult.Failed(Side.Sums, Causes.SumsWrong, "The total is not above zero.");
        if (i.DueDate < i.InvoiceDate)
            return SideResult.Failed(Side.Sums, Causes.SumsWrong, "The due date is before the invoice date.");
        return SideResult.Struck(Side.Sums, i.Lines.Count == 1
            ? $"{Money.Quantity(i.Lines[0].Quantity)} × {Money.Text(i.Lines[0].UnitPrice)} = {Money.Text(i.Lines[0].Amount)}"
            : $"{i.Lines.Count} lines add up to {Money.Text(i.Subtotal)}");
    }

    public static SideResult Supplier(InvoiceFact i, SupplierFact? s)
    {
        if (s is null) return SideResult.Failed(Side.Supplier, Causes.SupplierUnknown, "We have no supplier with this name.");
        if (s.State == "blocked") return SideResult.Failed(Side.Supplier, Causes.SupplierBlocked, $"{s.Name} is blocked. Nothing can be paid to them.");
        if (s.VerifiedFingerprint is null) return SideResult.Failed(Side.Supplier, Causes.BankChanged, $"{s.Name} has no verified bank account yet.", i.Total);
        if (i.BankFingerprint is null) return SideResult.Struck(Side.Supplier, "Known. No account on the page, so our record is used.");
        return i.BankFingerprint == s.VerifiedFingerprint
            ? SideResult.Struck(Side.Supplier, $"Known, account ends {s.VerifiedLast4}")
            : SideResult.Failed(Side.Supplier, Causes.BankChanged,
                $"This asks for payment to a different account. It ends {i.BankLast4}, and we hold {s.VerifiedLast4}.", i.Total);
    }

    public static SideResult Single(IReadOnlyList<CopyFact> copies)
    {
        var certain = copies.FirstOrDefault(c => c.Certain);
        if (certain is not null)
            return SideResult.Failed(Side.Single, Causes.CertainCopy, $"This is the same as {certain.Number}, received {Day(certain.ReceivedOn)}. {certain.How}.");
        if (copies.Count > 0)
            return SideResult.Waiting(Side.Single, Causes.PossibleCopy, $"This may be a copy of {copies[0].Number}. {copies[0].How}.");
        return SideResult.Struck(Side.Single, "No earlier copy");
    }

    private static SideResult Match(CheckInput input, out List<LineOutcome> outcomes, out decimal shouldPay)
    {
        outcomes = []; shouldPay = 0;
        var i = input.Invoice;
        if (string.IsNullOrWhiteSpace(i.OrderNumber))
            return SideResult.Failed(Side.Match, Causes.NoOrderNumber, "There is no order number on this invoice.", i.Total);
        if (input.Order is null)
            return SideResult.Failed(Side.Match, Causes.OrderNotFound, $"{i.OrderNumber} does not exist for this supplier.", i.Total);
        if (input.Order.State == "closed")
            return SideResult.Failed(Side.Match, Causes.OrderNotFound, $"{i.OrderNumber} is closed.", i.Total);

        // Two invoice lines may use the same order line, so the balance is reduced as we go.
        var used = new Dictionary<Guid, decimal>();
        SideResult? problem = null;
        foreach (var l in i.Lines)
        {
            var o = input.Order.Lines.FirstOrDefault(x => x.Id == l.OrderLineId);
            if (o is null)
            {
                outcomes.Add(new(l.Number, null, null, $"“{l.Description}” is not on {input.Order.Number}."));
                problem = Worse(problem, SideResult.Failed(Side.Match, Causes.ItemNotOnOrder, $"Line {l.Number} is not on {input.Order.Number}.", l.Amount));
                continue;
            }
            var price = l.Quantity == 0 ? l.UnitPrice : (l.Quantity * l.UnitPrice - l.Discount) / l.Quantity;
            var r = LineMatcher.Compare(o.UnitPrice, o.Received, o.BilledBefore + used.GetValueOrDefault(o.Id), l.Quantity, price, input.Tolerance);
            used[o.Id] = used.GetValueOrDefault(o.Id) + r.PayQuantity;
            shouldPay += r.ShouldPay;
            outcomes.Add(new(l.Number, o.Id, r, Explain(o, l, r)));
            if (r.Passed) continue;
            if (o.Received == 0)
                problem = Worse(problem, SideResult.Failed(Side.Match, Causes.GoodsNotReceived, "Nothing has been received on this order yet.", r.Over));
            else if (!r.QuantityOk && o.BilledBefore >= o.Received)
                problem = Worse(problem, SideResult.Failed(Side.Match, Causes.QuantityHigh, $"Everything received on {input.Order.Number} has already been billed.", r.Over));
            else if (!r.QuantityOk)
                problem = Worse(problem, SideResult.Failed(Side.Match, Causes.QuantityHigh,
                    $"Billed for {Money.Quantity(l.Quantity)}, {(o.BilledBefore > 0 ? "only " + Money.Quantity(r.MayBill) + " left to bill" : "received " + Money.Quantity(o.Received))}.", r.Over));
            else
                problem = Worse(problem, SideResult.Failed(Side.Match, Causes.PriceHigh,
                    $"RM {Money.Text(price - o.UnitPrice)} a {o.Unit} more than the order.", r.Over));
        }

        shouldPay += i.Tax + i.Delivery;
        if (problem is null && i.Delivery > (input.Supplier?.DeliveryAllowance ?? 0))
            problem = SideResult.Failed(Side.Match, Causes.PriceHigh, $"Delivery of RM {Money.Text(i.Delivery)} is not on the order.", i.Delivery);
        // A credit note closes a difference only when it covers exactly what is over, and nothing else is wrong.
        if (problem is { Cause: Causes.QuantityHigh or Causes.PriceHigh } && input.Credit is { } credit && Math.Abs(credit.Amount - (problem.Difference ?? 0)) <= TotalRounding)
            return SideResult.Struck(Side.Match, $"Credit note {credit.Number} covers the RM {Money.Text(credit.Amount)} over");
        return problem ?? SideResult.Struck(Side.Match, "Order and goods agree");
    }

    private static string Explain(OrderLineFact o, InvoiceLineFact l, LineResult r)
    {
        var pay = $"{Money.Quantity(r.PayQuantity)} × RM {Money.Text(r.PriceOk ? l.UnitPrice : o.UnitPrice)} = RM {Money.Text(r.ShouldPay)}.";
        if (r.Passed) return r.PriceGap > 0 ? $"{pay} The price is RM {Money.Text(r.PriceGap)} higher, inside the RM {Money.Text(r.PriceLimit)} allowed." : pay;
        var before = o.BilledBefore > 0 ? $"{Money.Quantity(o.Received)} received, {Money.Quantity(o.BilledBefore)} already billed. " : $"{Money.Quantity(o.Received)} received. ";
        var why = !r.QuantityOk ? "No difference is allowed on quantity, so it stops here." : $"Only RM {Money.Text(r.PriceLimit)} is allowed, so it stops here.";
        return $"{before}{pay} The invoice is RM {Money.Text(r.Over)} over. {why}";
    }

    private static SideResult Worse(SideResult? a, SideResult b)
    {
        if (a is null) return b;
        int R(SideResult x) => Array.IndexOf(Causes.Seriousness, x.Cause);
        var first = R(b) < R(a) ? b : a;
        return first with { Difference = (a.Difference ?? 0) + (b.Difference ?? 0) };
    }

    private static string Day(DateOnly d) => d.ToString("d MMMM", CultureInfo.InvariantCulture);
}
