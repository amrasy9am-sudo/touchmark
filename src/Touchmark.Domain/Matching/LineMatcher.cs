namespace Touchmark.Domain.Matching;

public sealed record Tolerance(decimal Quantity = 0m, decimal PricePercent = 0.01m, decimal PriceCap = 5.00m);

public sealed record LineResult(
    bool Passed, bool QuantityOk, bool PriceOk, decimal MayBill, decimal PayQuantity,
    decimal ShouldPay, decimal Over, decimal ExtraQuantity, decimal PriceGap, decimal PriceLimit);

public static class LineMatcher
{
    /// <summary>Compares one invoice line with its order line and the goods accepted so far.</summary>
    public static LineResult Compare(decimal orderPrice, decimal received, decimal billedBefore,
        decimal invoiceQuantity, decimal invoicePrice, Tolerance allow)
    {
        // What may still be billed: accepted goods, less earlier bills.
        decimal mayBill = Math.Max(0m, received - billedBefore);
        decimal payQuantity = Math.Min(invoiceQuantity, mayBill);
        decimal extra = invoiceQuantity - payQuantity;

        // Price difference on the part we would pay for.
        decimal gap = Money.Sen((invoicePrice - orderPrice) * payQuantity);
        decimal limit = Math.Min(Money.Sen(orderPrice * payQuantity * allow.PricePercent), allow.PriceCap);

        bool quantityOk = extra <= allow.Quantity;
        bool priceOk = gap <= limit;

        decimal shouldPay = Money.Sen(payQuantity * (priceOk ? invoicePrice : orderPrice));
        decimal over = Money.Sen(invoiceQuantity * invoicePrice) - shouldPay;

        return new(quantityOk && priceOk, quantityOk, priceOk, mayBill, payQuantity,
            shouldPay, over, extra, gap, limit);
    }
}
