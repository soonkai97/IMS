using System.Globalization;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-22 pin: what the line factories build and what they refuse, written BEFORE <see cref="StockDocumentLine.Create"/> and <see cref="StockDocumentLine.CreateReturn"/> take <see cref="Quantity"/>, <see cref="Money"/> and
/// <see cref="UnitCost"/>. It goes through the <see cref="TestData"/> helpers only (<c>NewLine</c>, <c>NewReturnLine</c>), which absorb the signature, so this file compiles on both sides of the change and the text is the one of
/// <c>main</c>. The quantities and the base quantities keep their scale; the entered cost, the unit cost and the amount are printed without trailing zeros, because a <see cref="Money"/> holds its two places in memory (the
/// columns hold them anyway, and every response is read back from the database).
/// </summary>
public class StockDocumentLinePinTests
{
    private static string N(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The value without trailing zeros: 2.5, 2.50 and 2.5000000000 are the same cost.</summary>
    private static string V(decimal value) => value.ToString("0.##########", CultureInfo.InvariantCulture);

    private static string Describe(StockDocumentLine l) =>
        $"qty {N(l.Qty)} uom {l.UomId} base {N(l.BaseQty)} | cost {V(l.UnitCost)} entered {V(l.EnteredUnitCost)} amount {V(l.Amount)} | average {l.CostFromAverage} | links {l.PurchaseOrderLineNo?.ToString() ?? "-"}/{l.SalesOrderLineNo?.ToString() ?? "-"}/{l.ReturnOfLineNo?.ToString() ?? "-"}";

    private static string Refusal(Action act)
    {
        var e = Assert.ThrowsAny<DomainException>(act);
        return $"{e.GetType().Name}: {e.Message}";
    }

    [Fact]
    public void TheLinesTheFactoriesBuild_AreTheSameAsBefore()
    {
        var twelve = NewProduct(cartonFactor: 12m);
        var three = NewProduct(cartonFactor: 3m);
        var fraction = NewProduct(cartonFactor: 0.666667m);
        var half = NewProduct(cartonFactor: 0.5m);
        var trace = new List<string>
        {
            "receipt 5 pcs at 2.5: " + Describe(NewLine(twelve, DocumentType.Receipt, 5m, 2.5m)),
            "receipt 5.0 pcs at 2.50: " + Describe(NewLine(twelve, DocumentType.Receipt, 5.0m, 2.50m)),
            "receipt 3 cartons of 12 at 120: " + Describe(NewLine(twelve, DocumentType.Receipt, 3m, 120m, CartonId)),
            "receipt 1 carton of 3 at 10 (10 / 3): " + Describe(NewLine(three, DocumentType.Receipt, 1m, 10m, CartonId)),
            "receipt 0.3333 carton of 12 at 10.00: " + Describe(NewLine(twelve, DocumentType.Receipt, 0.3333m, 10.00m, CartonId)),
            "receipt 100000 cartons of 12 at 10.00 (no division in the amount): " + Describe(NewLine(twelve, DocumentType.Receipt, 100_000m, 10.00m, CartonId)),
            "receipt 3 cartons of 0.666667 at 7.77: " + Describe(NewLine(fraction, DocumentType.Receipt, 3m, 7.77m, CartonId)),
            "receipt 4 cartons of 0.5 without a cost: " + Describe(NewLine(half, DocumentType.Receipt, 4m, null, CartonId)),
            "receipt 1 pcs at 0: " + Describe(NewLine(twelve, DocumentType.Receipt, 1m, 0m)),
            "receipt 0.0001 pcs at 0.01: " + Describe(NewLine(twelve, DocumentType.Receipt, 0.0001m, 0.01m)),
            "receipt 1 pcs at the largest cost: " + Describe(NewLine(twelve, DocumentType.Receipt, 1m, Limits.MaxUnitCost)),
            "receipt 1 pcs at 1234.56: " + Describe(NewLine(twelve, DocumentType.Receipt, 1m, 1234.56m)),
            "issue 2 pcs, a cost is entered: " + Describe(NewLine(twelve, DocumentType.Issue, 2m, 99m)),
            "issue 3 cartons of 12: " + Describe(NewLine(twelve, DocumentType.Issue, 3m, null, CartonId)),
            "receipt from average, 3 pcs: " + Describe(NewLine(twelve, DocumentType.Receipt, 3m, null, costFromAverage: true)),
            "linked receipt, order line 4 at 1.25: " + Describe(NewLinkedLine(twelve, DocumentType.Receipt, 6m, 1.25m, purchaseOrderLineNo: 4)),
            "linked delivery, order line 2: " + Describe(NewLinkedLine(twelve, DocumentType.Issue, 6m, null, salesOrderLineNo: 2)),
            "customer return, 4 pcs at the original cost: " + Describe(NewReturnLine(twelve, DocumentType.Receipt, 4m, null, 3, 3.3333333333m)),
            "customer return, 2 cartons of 12 at 0.8333333333: " + Describe(NewReturnLine(twelve, DocumentType.Receipt, 2m, CartonId, 1, 0.8333333333m)),
            "supplier return, 2 pcs: " + Describe(NewReturnLine(twelve, DocumentType.Issue, 2m, null, 2, 5m)),
        };

        Assert.Equal(Expected.ReplaceLineEndings("\n"), string.Join("\n", trace));
    }

    [Fact]
    public void TheCostAnIssueOrAReceiptTakesFromTheAverage_IsTheSameAsBefore()
    {
        var twelve = NewProduct(cartonFactor: 12m);
        var trace = new List<string>();

        var issue = NewLine(twelve, DocumentType.Issue, 2m, null);
        issue.BookIssueCost(4.25m);
        trace.Add("book 4.25 on 2 pcs: " + Describe(issue));

        var cartons = NewLine(twelve, DocumentType.Issue, 3m, null, CartonId);
        cartons.BookIssueCost(1.2345678901m);
        trace.Add("book 1.2345678901 on 3 cartons: " + Describe(cartons));

        var estimated = NewLine(twelve, DocumentType.Issue, 1_000_000_000m, null);
        estimated.EstimateIssueCost(12_000_000m);
        trace.Add("estimate 12000000 on 1e9 pcs (capped at the line limit): " + Describe(estimated));

        var known = NewLine(twelve, DocumentType.Receipt, 3m, null, CartonId, costFromAverage: true);
        known.SetKnownCost(0.8333333333m);
        trace.Add("known cost 0.8333333333 on 3 cartons: " + Describe(known));

        Assert.Equal(ExpectedAverage.ReplaceLineEndings("\n"), string.Join("\n", trace));
    }

    [Fact]
    public void TheRefusals_KeepTheirTypeAndTheirSentence()
    {
        var twelve = NewProduct(cartonFactor: 12m);
        var tiny = NewProduct(cartonFactor: 0.001m);
        var huge = NewProduct(cartonFactor: 100_000m);
        var small = NewProduct(cartonFactor: 0.0001m);
        var trace = new List<string>
        {
            "inactive product: " + Refusal(() => NewLine(NewProduct(sku: "OLD-1", active: false), DocumentType.Receipt, 1m, 1m)),
            "quantity zero: " + Refusal(() => NewLine(twelve, DocumentType.Receipt, 0m, 1m)),
            "quantity negative: " + Refusal(() => NewLine(twelve, DocumentType.Receipt, -1m, 1m)),
            "cost negative: " + Refusal(() => NewLine(twelve, DocumentType.Receipt, 1m, -0.01m)),
            "cost above the limit: " + Refusal(() => NewLine(twelve, DocumentType.Receipt, 1m, Limits.MaxUnitCost + 0.01m)),
            "cost with a fraction of a cent: " + Refusal(() => NewLine(twelve, DocumentType.Receipt, 1m, 12.505m)),
            "a unit with no conversion: " + Refusal(() => NewLine(NewProduct(), DocumentType.Receipt, 1m, 1m, CartonId)),
            "a base quantity that rounds to nothing: " + Refusal(() => NewLine(tiny, DocumentType.Receipt, 0.0001m, 1m, CartonId)),
            "a base quantity above the line limit (base unit): " + Refusal(() => NewLine(twelve, DocumentType.Receipt, Limits.MaxBaseQuantity + 1m, 1m)),
            "a base quantity above the line limit (converted): " + Refusal(() => NewLine(huge, DocumentType.Receipt, 1_000_000_000m, 1m, CartonId)),
            "a cost per base unit above the column: " + Refusal(() => NewLine(small, DocumentType.Receipt, 1m, 1_000_000_000m, CartonId)),
            "an amount above the line limit: " + Refusal(() => NewLine(twelve, DocumentType.Receipt, 99_999_999_999m, 1_000_000_000m)),
        };

        Assert.Equal(ExpectedRefusals.ReplaceLineEndings("\n"), string.Join("\n", trace));
    }

    [Fact]
    public void AQuantityWithAFifthDecimalIsAcceptedByTheDomainToday()
    {
        // The request validators refuse it (PrecisionScale 4); the domain does not: a base-unit line keeps the quantity as entered, a converted one rounds the product to four places.
        var twelve = NewProduct(cartonFactor: 12m);

        var inBase = NewLine(twelve, DocumentType.Receipt, 1.23456m, 1m);
        var inCartons = NewLine(twelve, DocumentType.Receipt, 1.00005m, 1m, CartonId);

        Assert.Equal("1.23456 1.23456", $"{N(inBase.Qty)} {N(inBase.BaseQty)}");
        Assert.Equal("1.00005 12.0006", $"{N(inCartons.Qty)} {N(inCartons.BaseQty)}");
    }

    private const string Expected = """
        receipt 5 pcs at 2.5: qty 5 uom 1 base 5 | cost 2.5 entered 2.5 amount 12.5 | average False | links -/-/-
        receipt 5.0 pcs at 2.50: qty 5.0 uom 1 base 5.0 | cost 2.5 entered 2.5 amount 12.5 | average False | links -/-/-
        receipt 3 cartons of 12 at 120: qty 3 uom 2 base 36 | cost 10 entered 120 amount 360 | average False | links -/-/-
        receipt 1 carton of 3 at 10 (10 / 3): qty 1 uom 2 base 3 | cost 3.3333333333 entered 10 amount 10 | average False | links -/-/-
        receipt 0.3333 carton of 12 at 10.00: qty 0.3333 uom 2 base 3.9996 | cost 0.8333333333 entered 10 amount 3.33 | average False | links -/-/-
        receipt 100000 cartons of 12 at 10.00 (no division in the amount): qty 100000 uom 2 base 1200000 | cost 0.8333333333 entered 10 amount 1000000 | average False | links -/-/-
        receipt 3 cartons of 0.666667 at 7.77: qty 3 uom 2 base 2.0000 | cost 11.655 entered 7.77 amount 23.31 | average False | links -/-/-
        receipt 4 cartons of 0.5 without a cost: qty 4 uom 2 base 2.0 | cost 0 entered 0 amount 0 | average False | links -/-/-
        receipt 1 pcs at 0: qty 1 uom 1 base 1 | cost 0 entered 0 amount 0 | average False | links -/-/-
        receipt 0.0001 pcs at 0.01: qty 0.0001 uom 1 base 0.0001 | cost 0.01 entered 0.01 amount 0 | average False | links -/-/-
        receipt 1 pcs at the largest cost: qty 1 uom 1 base 1 | cost 1000000000 entered 1000000000 amount 1000000000 | average False | links -/-/-
        receipt 1 pcs at 1234.56: qty 1 uom 1 base 1 | cost 1234.56 entered 1234.56 amount 1234.56 | average False | links -/-/-
        issue 2 pcs, a cost is entered: qty 2 uom 1 base 2 | cost 0 entered 0 amount 0 | average True | links -/-/-
        issue 3 cartons of 12: qty 3 uom 2 base 36 | cost 0 entered 0 amount 0 | average True | links -/-/-
        receipt from average, 3 pcs: qty 3 uom 1 base 3 | cost 0 entered 0 amount 0 | average True | links -/-/-
        linked receipt, order line 4 at 1.25: qty 6 uom 1 base 6 | cost 1.25 entered 1.25 amount 7.5 | average False | links 4/-/-
        linked delivery, order line 2: qty 6 uom 1 base 6 | cost 0 entered 0 amount 0 | average True | links -/2/-
        customer return, 4 pcs at the original cost: qty 4 uom 1 base 4 | cost 3.3333333333 entered 3.33 amount 13.33 | average False | links -/-/3
        customer return, 2 cartons of 12 at 0.8333333333: qty 2 uom 2 base 24 | cost 0.8333333333 entered 10 amount 20 | average False | links -/-/1
        supplier return, 2 pcs: qty 2 uom 1 base 2 | cost 0 entered 0 amount 0 | average True | links -/-/2
        """;

    private const string ExpectedAverage = """
        book 4.25 on 2 pcs: qty 2 uom 1 base 2 | cost 4.25 entered 4.25 amount 8.5 | average True | links -/-/-
        book 1.2345678901 on 3 cartons: qty 3 uom 2 base 36 | cost 1.2345678901 entered 14.81 amount 44.44 | average True | links -/-/-
        estimate 12000000 on 1e9 pcs (capped at the line limit): qty 1000000000 uom 1 base 1000000000 | cost 12000000 entered 12000000 amount 999999999999999 | average True | links -/-/-
        known cost 0.8333333333 on 3 cartons: qty 3 uom 2 base 36 | cost 0.8333333333 entered 10 amount 30 | average True | links -/-/-
        """;

    private const string ExpectedRefusals = """
        inactive product: DomainException: Product OLD-1 is inactive and cannot be used on new documents.
        quantity zero: DomainException: Quantity must be greater than zero.
        quantity negative: DomainException: Quantity must be greater than zero.
        cost negative: DomainException: Unit cost cannot be negative.
        cost above the limit: DomainException: Unit cost cannot be more than 1,000,000,000.
        cost with a fraction of a cent: DomainException: Unit cost can have at most 2 decimal places.
        a unit with no conversion: DomainException: No unit conversion is defined for this product and unit.
        a base quantity that rounds to nothing: DomainException: That quantity is less than the smallest step of the unit of stock (0.0001). Enter a larger quantity.
        a base quantity above the line limit (base unit): DomainException: Quantity is too large or has too many decimal places.
        a base quantity above the line limit (converted): DomainException: Quantity is too large or has too many decimal places.
        a cost per base unit above the column: DomainException: Unit cost is too large for this unit of measure.
        an amount above the line limit: DomainException: The amount of a line cannot be more than 999,999,999,999,999.
        """;
}
