using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-21: the posting path takes <see cref="Quantity"/> and <see cref="UnitCost"/> (level 1: the entity properties keep their <c>decimal</c>). The numbers it writes are pinned by <see cref="PostingPathPinTests"/>, the
/// stock oracle and <c>ReferenceParityTests</c>; these tests name the new shape: what a refusal says now that the caller builds the value, what comes back as a value, and what the context and the entry store.
/// </summary>
public class PostingPathValueObjectsTests
{
    private readonly Product _product = NewProduct(id: 5);

    // ----- StockBalance -----
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Receive_AQuantityThatIsNotAboveZero_IsRefusedWithTheReceiptSentence_AndTheBalanceIsUntouched(int qty)
    {
        var balance = NewBalance(5, 5m, 2m);

        var ex = Assert.Throws<DomainException>(() => balance.Receive(Quantity.Signed(qty), UnitCost.Of(9m), sourceLineId: 7));

        Assert.Equal(Messages.ReceiveQtyPositive, ex.Message);
        Assert.Equal((5m, 2m, (int?)null), (balance.QtyOnHand, balance.AvgCost, balance.LastReceiptLineId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Issue_AQuantityThatIsNotAboveZero_IsRefusedWithTheIssueSentence(int qty)
    {
        var balance = NewBalance(5, 5m, 2m);

        var ex = Assert.Throws<DomainException>(() => balance.Issue(Quantity.Signed(qty), allowNegative: true));

        Assert.Equal(Messages.IssueQtyPositive, ex.Message);
        Assert.Equal(5m, balance.QtyOnHand);
    }

    [Fact]
    public void Unreceive_AQuantityThatIsNotAboveZero_IsRefusedWithTheReceiptSentence()
    {
        var balance = NewBalance(5, 5m, 2m);

        var ex = Assert.Throws<DomainException>(() => balance.Unreceive(Quantity.Zero, UnitCost.Of(2m), lineId: 1, posted: null, allowNegative: true));

        Assert.Equal(Messages.ReceiveQtyPositive, ex.Message);
        Assert.Equal(5m, balance.QtyOnHand);
    }

    [Fact]
    public void Issue_ReturnsTheAverageAsAUnitCost()
    {
        var balance = NewBalance(5, 10m, 3.9189189189m);

        UnitCost cost = balance.Issue(Quantity.Signed(4m), allowNegative: false);

        Assert.Equal(UnitCost.Of(3.9189189189m), cost);
        Assert.Equal(6m, balance.QtyOnHand);
    }

    [Fact]
    public void Issue_MoreThanIsOnHand_NamesTheStockInTheRefusal()
    {
        var balance = NewBalance(5, 3m, 2m);

        var ex = Assert.Throws<InsufficientStockException>(() => balance.Issue(Quantity.Signed(3.5m), allowNegative: false));

        Assert.Equal((5, 1, 3m, 3.5m), (ex.ProductId, ex.WarehouseId, ex.Available, ex.Requested));
    }

    [Fact]
    public void Receive_TakesTheAverageFromTheBlendOfTheValueObjects()
    {
        var balance = NewBalance(5, 3m, 10m);

        balance.Receive(Quantity.Positive(4m), UnitCost.Of(11m), sourceLineId: 31);

        Assert.Equal(UnitCost.Blend(Quantity.Balance(3m), UnitCost.Of(10m), Quantity.Positive(4m), UnitCost.Of(11m)).Value, balance.AvgCost);
        Assert.Equal((7m, 31), (balance.QtyOnHand, balance.LastReceiptLineId));
    }

    // ----- strategies, context, ledger entry -----
    [Fact]
    public void TheStockChangeOnReverse_IsAQuantity_NegativeWhenStockLeavesAndPositiveWhenItComesBack()
    {
        var receipt = NewReceipt(1, (_product, 4.5m, 2m)).Lines[0];
        var issue = NewIssue(2, (_product, 4.5m)).Lines[0];

        Assert.Equal(Quantity.Signed(-4.5m), new ReceiptPostingStrategy().StockChangeOnReverse(receipt));
        Assert.Equal(Quantity.Signed(4.5m), new IssuePostingStrategy().StockChangeOnReverse(issue));
    }

    [Fact]
    public void TheContextAddsALedgerEntryFromValueObjects_AndTheEntryKeepsTheirDecimals()
    {
        var doc = NewReceipt(9, (_product, 2m, 3m));
        var ctx = NewContext(doc);

        ctx.AddEntry(doc.Lines[0], Quantity.Signed(-2m), Quantity.Balance(99_999_999_999_999.5m), UnitCost.Of(3.1234567891m), LedgerReason.Reversal);

        var entry = Assert.Single(ctx.Entries);
        Assert.Equal((-2m, 99_999_999_999_999.5m, 3.1234567891m), (entry.QtyDelta, entry.BalanceAfter, entry.UnitCost));
        Assert.Equal((LedgerReason.Reversal, Approver, Now), (entry.Reason, entry.CreatedBy, entry.OccurredAt));
    }

    [Fact]
    public void TheLedgerEntryCreatedFromValueObjects_KeepsTheScaleTheyCarry()
    {
        var doc = NewReceipt(9, (_product, 1m, 1m));

        var entry = StockLedgerEntry.Create(doc, 5, Quantity.Signed(2.50m), Quantity.Balance(8.5000m), UnitCost.Of(3.00m), LedgerReason.Receipt, Approver, Now);

        Assert.Equal(("2.50", "8.5000", "3.00"), (entry.QtyDelta.ToString(System.Globalization.CultureInfo.InvariantCulture), entry.BalanceAfter.ToString(System.Globalization.CultureInfo.InvariantCulture), entry.UnitCost.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    // ----- the line, as a value -----
    [Fact]
    public void ALineOffersItsBaseQuantityAndItsCostAsValueObjects()
    {
        var line = NewReceipt(1, (_product, 3m, 2.5m)).Lines[0];

        Assert.Equal(Quantity.Signed(3m), line.BaseQuantity);
        Assert.Equal(Quantity.Signed(-3m), line.NegatedBaseQuantity);
        Assert.Equal(UnitCost.Of(2.5m), line.CostPerBaseUnit);
    }

    // ----- the three states that now answer with an existing sentence (each guard is a value object's: removing it turns its test red) -----
    [Fact]
    public void AnIssueLineWithAFifthDecimalInItsBaseQuantity_IsRefusedAtPostingWithTheQuantitySentence()
    {
        // A line can no longer be BUILT with a fifth decimal (the Quantity refuses it, StockDocumentLineValueObjectsTests), so this is a row the domain did not write: a stored base quantity that was edited by hand. A receipt already refused it.
        var doc = NewIssue(2, (_product, 1m));
        doc.Lines[0].WithPrivate(nameof(StockDocumentLine.BaseQty), 1.00001m).WithPrivate(nameof(StockDocumentLine.Qty), 1.00001m);
        doc.Submitted();
        var balance = NewBalance(5, 10m, 2m);
        var ctx = NewContext(doc);

        var ex = Assert.Throws<DomainException>(() => NewEngine().Post(doc, Balances(balance), ctx));

        Assert.Equal(Messages.QtyTooLarge, ex.Message);
        Assert.Empty(ctx.Entries);
    }

    [Fact]
    public void AReceiptThatTakesTheBalancePastTheColumn_IsRefusedAtPostingWithTheQuantitySentence_AndWritesNoEntry()
    {
        // Two lines of 99,999,999,999,999 pass the line limit one by one; together they pass decimal(18,4). SQL Server used to overflow here (a 500).
        var balance = NewBalance(5, Limits.MaxBaseQuantity, 1m);
        var doc = NewReceipt(1, (_product, Limits.MaxBaseQuantity, 0m)).Submitted();
        var ctx = NewContext(doc);

        var ex = Assert.Throws<DomainException>(() => NewEngine().Post(doc, Balances(balance), ctx));

        Assert.Equal(Messages.QtyTooLarge, ex.Message);
        Assert.Empty(ctx.Entries);
    }

    [Fact]
    public void AStoredAverageAboveTheCostCeiling_IsRefusedWhenAnIssueBooksIt()
    {
        // Rows the code cannot write (hand-edited, legacy): the column holds 999,999,999,999.5, the ceiling is 999,999,999,999.
        var balance = NewBalance(5, 10m, 1m).WithPrivate("AvgCost", 999_999_999_999.5m);
        var doc = NewIssue(2, (_product, 1m)).Submitted();
        var ctx = NewContext(doc);

        var ex = Assert.Throws<DomainException>(() => NewEngine().Post(doc, Balances(balance), ctx));

        Assert.Equal(Messages.CostTooLargeForUnit, ex.Message);
        Assert.Empty(ctx.Entries);
    }

    // ----- costing -----
    [Fact]
    public void BaseUnitCost_ReturnsAUnitCost_WhoseValueIsTheStoredDecimal()
    {
        UnitCost cost = CostingPolicy.BaseUnitCost(DocumentType.Receipt, Entered(10m), Q(1m), Q(3m));

        Assert.Equal(UnitCost.Of(3.3333333333m), cost);
        Assert.Equal(3.3333333333m, cost.Value);
    }
}
