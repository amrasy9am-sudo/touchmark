using Touchmark.Domain;
using Touchmark.Domain.Approvals;
using Touchmark.Domain.Audit;
using Touchmark.Domain.Checks;
using Touchmark.Domain.Matching;

namespace Touchmark.Tests;

public class Matching
{
    // The eight worked situations from the proposal, word for word.
    [Theory]
    [InlineData("everything agrees", 100, 0, 100, "12.00", "12.00", "1200.00", true)]
    [InlineData("short delivery", 90, 0, 100, "12.00", "12.00", "1080.00", false)]
    [InlineData("billed only for what came", 90, 0, 90, "12.00", "12.00", "1080.00", true)]
    [InlineData("second part", 100, 90, 10, "12.00", "12.00", "120.00", true)]
    [InlineData("billed again for the first part", 90, 90, 10, "12.00", "12.00", "0.00", false)]
    [InlineData("tiny price difference", 100, 0, 100, "12.00", "12.04", "1204.00", true)]
    [InlineData("price raised", 100, 0, 100, "12.00", "12.50", "1200.00", false)]
    [InlineData("cheaper than agreed", 100, 0, 100, "12.00", "11.80", "1180.00", true)]
    public void Worked_situations(string what, int received, int before, int billed, string orderPrice, string price, string shouldPay, bool passes)
    {
        var r = LineMatcher.Compare(D(orderPrice), received, before, billed, D(price), new());
        Assert.True(D(shouldPay) == r.ShouldPay, what); Assert.True(passes == r.Passed, what);
        Assert.Equal(Money.Sen(billed * D(price)) - D(shouldPay), r.Over);
    }

    [Fact]
    public void Never_pays_for_more_than_arrived()
    {
        // One statement must hold for any order, delivery and series of invoices.
        var random = new Random(20418);
        for (var run = 0; run < 20_000; run++)
        {
            decimal price = random.Next(1, 90_000) / 100m, received = random.Next(0, 500), billed = 0, paid = 0;
            for (var n = 0; n < random.Next(1, 6); n++)
            {
                var r = LineMatcher.Compare(price, received, billed, random.Next(1, 300), price * (0.9m + random.Next(0, 25) / 100m), new());
                if (!r.Passed) continue;
                billed += r.PayQuantity; paid += r.ShouldPay;
            }
            Assert.True(billed <= received); Assert.True(paid <= Money.Sen(received * price) + 5 * 5.01m);
        }
    }
    internal static decimal D(string s) => decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
}

public class SixChecks
{
    private static readonly Guid Line = Guid.NewGuid();
    private static CheckInput Input(decimal received = 100, decimal quantity = 100, decimal price = 12, decimal? total = null, string? order = "PO-1042", string account = "good", CreditFact? credit = null, decimal delivery = 0, string orderState = "sent")
    {
        var amount = Money.Sen(quantity * price);
        return new(new("SGG-20418", new(2027, 1, 4), new(2027, 2, 3), amount, 0, delivery, total ?? amount + delivery, order, "4471", account, [new(1, "Nitrile glove, medium, carton", quantity, price, 0, amount, Line)]),
            new("Seri Gading Gloves", "good", "good", "4471", 0), new("PO-1042", orderState, [new(Line, "Nitrile glove, medium, carton", "carton", 100, 12, received, 0)]), [], new(), credit);
    }
    private static SideResult Side(CheckInput i, Side s) => CheckRunner.Run(i).Sides.Single(x => x.Side == s);

    [Fact] public void Clean_invoice_strikes_four_sides() => Assert.Equal("011110", Mark.Of(CheckRunner.Run(Input()).Sides));
    [Fact] public void Short_delivery_says_so_in_a_sentence() { var m = Side(Input(received: 90), Domain.Checks.Side.Match); Assert.Equal("Billed for 100, received 90.", m.Sentence); Assert.Equal(120.00m, m.Difference); }
    [Fact] public void Credit_note_that_covers_the_difference_closes_it() => Assert.Equal(SideState.Struck, Side(Input(received: 90, credit: new("CN-1", 120)), Domain.Checks.Side.Match).State);
    [Fact] public void Credit_note_that_is_too_small_does_not() => Assert.Equal(SideState.Failed, Side(Input(received: 90, credit: new("CN-1", 100)), Domain.Checks.Side.Match).State);
    [Theory, InlineData("1200.05", SideState.Struck), InlineData("1200.06", SideState.Failed)]
    public void Five_sen_is_rounding_and_six_is_not(string total, SideState expected) => Assert.Equal(expected, Side(Input(total: Matching.D(total)), Domain.Checks.Side.Sums).State);
    [Fact] public void Another_account_fails_and_shows_both_endings() { var s = Side(Input(account: "other"), Domain.Checks.Side.Supplier); Assert.Equal(Causes.BankChanged, s.Cause); Assert.Contains("we hold 4471", s.Sentence); }
    [Fact] public void Missing_order_number() => Assert.Equal(Causes.NoOrderNumber, Side(Input(order: null), Domain.Checks.Side.Match).Cause);
    [Fact] public void Closed_order() => Assert.Contains("closed", Side(Input(orderState: "closed"), Domain.Checks.Side.Match).Sentence);
    [Fact] public void Nothing_received_yet() => Assert.Equal(Causes.GoodsNotReceived, Side(Input(received: 0), Domain.Checks.Side.Match).Cause);
    [Fact] public void Delivery_charge_that_was_never_agreed() => Assert.Equal(Causes.PriceHigh, Side(Input(delivery: 40), Domain.Checks.Side.Match).Cause);
    [Fact] public void Every_problem_is_reported_at_once() { var r = CheckRunner.Run(Input(received: 90, account: "other", total: 999)); Assert.Equal("0xx1x0", Mark.Of(r.Sides)); }
    [Fact]
    public void Two_lines_cannot_use_the_same_goods_twice()
    {
        var i = Input(received: 100, quantity: 60); var l = i.Invoice.Lines[0];
        var two = i with { Invoice = i.Invoice with { Lines = [l, l with { Number = 2 }], Subtotal = 1440, Total = 1440 } };
        Assert.Equal(1200.00m, CheckRunner.Run(two).ShouldPay);
        Assert.Equal(SideState.Failed, Side(two, Domain.Checks.Side.Match).State);
    }
}

public class WhoMayApprove
{
    private static Approver A(string role, bool touched = false) => new(Guid.NewGuid(), "Someone", role, touched);
    [Theory, InlineData("5000.00", "finance_manager"), InlineData("5000.01", "finance_director"), InlineData("50000.00", "finance_director"), InlineData("50000.01", "finance_director")]
    public void Value_decides_the_first_approver(string value, string role) => Assert.Equal(role, Authority.NextRole(Matching.D(value), Authority.Default, []));
    [Fact] public void Large_values_need_two_people() => Assert.Equal("managing_director", Authority.NextRole(60_000, Authority.Default, ["finance_director"]));
    [Fact] public void Own_work_is_refused() => Assert.Contains("another approver", Authority.Refusal(A("finance_director", true), "finance_manager", "11111w", 1, 1));
    [Fact] public void Lower_role_is_refused() => Assert.Contains("above your approval limit", Authority.Refusal(A("finance_manager"), "finance_director", "11111w", 1, 1));
    [Fact] public void Higher_role_may_stand_in() => Assert.Null(Authority.Refusal(A("finance_director"), "finance_manager", "11111w", 1, 1));
    [Fact] public void Old_version_is_refused() => Assert.Contains("changed", Authority.Refusal(A("finance_director"), "finance_manager", "11111w", 1, 2));
    [Fact] public void Open_side_is_refused() => Assert.Contains("five checks", Authority.Refusal(A("finance_director"), "finance_manager", "1111x0", 1, 1));
    [Fact] public void Gap_between_bands_is_refused() => Assert.NotNull(Authority.Problem([new(5000, ["finance_manager"]), new(4000, ["finance_director"]), new(decimal.MaxValue, ["finance_director"])]));
    [Fact] public void Bands_without_an_end_are_refused() => Assert.NotNull(Authority.Problem([new(5000, ["finance_manager"])]));
}

public class SealedChain
{
    private static List<(AuditFact, byte[], byte[])> Chain(int n)
    {
        var list = new List<(AuditFact, byte[], byte[])>(); var previous = Seal.First;
        for (var i = 1; i <= n; i++) { var e = new AuditFact(i, DateTimeOffset.UnixEpoch.AddMinutes(i), "Aina", "Did " + i, "X", "{}"); var s = Seal.Of(previous, e); list.Add((e, previous, s)); previous = s; }
        return list;
    }
    [Fact] public void Whole_chain_verifies() => Assert.True(Seal.Verify(Chain(50)).Whole);
    [Fact] public void Changed_entry_is_named() { var c = Chain(50); c[19] = (c[19].Item1 with { Action = "Did something else" }, c[19].Item2, c[19].Item3); Assert.Equal(20, Seal.Verify(c).FirstBad); }
    [Fact] public void Removed_entry_is_named() { var c = Chain(50); c.RemoveAt(9); Assert.Equal(10, Seal.Verify(c).FirstBad); }
    [Fact] public void Resealed_entry_breaks_the_next_one() { var c = Chain(50); var e = c[19].Item1 with { Action = "Forged" }; c[19] = (e, c[19].Item2, Seal.Of(c[19].Item2, e)); Assert.Equal(21, Seal.Verify(c).FirstBad); }
    [Fact] public void Text_cannot_slide_between_fields() => Assert.NotEqual(Seal.Of(Seal.First, new(1, DateTimeOffset.UnixEpoch, "ab", "c", "", "")), Seal.Of(Seal.First, new(1, DateTimeOffset.UnixEpoch, "a", "bc", "", "")));
}
