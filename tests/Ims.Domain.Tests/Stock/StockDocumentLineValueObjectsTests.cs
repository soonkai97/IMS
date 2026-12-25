using System.Globalization;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-22: the line factories take <see cref="Quantity"/>, <see cref="Money"/> and <see cref="UnitCost"/>; the entity keeps its <c>decimal</c> properties (level 1). What the values build and refuse is pinned,
/// to the last digit, in <see cref="StockDocumentLinePinTests"/> (written on <c>main</c> first and unchanged here); this file holds what the signatures add: the cost is held with the two places of a
/// <see cref="Money"/>, a quantity with a fifth decimal does not get as far as a line, and the average cost goes in and out as a <see cref="UnitCost"/>.
/// </summary>
public class StockDocumentLineValueObjectsTests
{
    private static string N(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public void Create_HoldsTheEnteredCostAndTheAmountWithTheTwoPlacesOfMoney()
    {
        var line = StockDocumentLine.Create(NewProduct(), DocumentType.Receipt, Quantity.Positive(5m), null, Money.Rounded(2.5m), null);

        Assert.Equal("2.50", N(line.EnteredUnitCost));
        Assert.Equal("12.50", N(line.Amount));
        Assert.Equal(2.5m, line.UnitCost);
    }

    [Fact]
    public void Create_RefusesAMoneyBelowZeroAndAboveTheCostLimit_WithTheirOwnSentences()
    {
        var product = NewProduct();

        Assert.Equal(Messages.CostNegative, Assert.Throws<DomainException>(() =>
            StockDocumentLine.Create(product, DocumentType.Receipt, Quantity.Positive(1m), null, Money.Rounded(-0.01m), null)).Message);
        Assert.Equal(Messages.CostTooLarge, Assert.Throws<DomainException>(() =>
            StockDocumentLine.Create(product, DocumentType.Receipt, Quantity.Positive(1m), null, Money.Rounded(Limits.MaxUnitCost + 0.01m), null)).Message);
    }

    [Fact]
    public void Create_AnIssueTakesNoCost_WhateverMoneyIsGiven()
    {
        var line = StockDocumentLine.Create(NewProduct(), DocumentType.Issue, Quantity.Positive(2m), null, Money.Rounded(99m), null);

        Assert.Equal(0m, line.UnitCost);
        Assert.True(line.CostFromAverage);
    }

    [Fact]
    public void ALineNeverGetsAQuantityWithAFifthDecimal_TheQuantityRefusesItFirst()
    {
        // The request validators refuse it already (PrecisionScale 4), so the API answers as before; what changes is the domain, which used to keep a base-unit quantity as entered.
        var inBase = Assert.Throws<DomainException>(() => NewLine(NewProduct(cartonFactor: 12m), DocumentType.Receipt, 1.23456m, 1m));
        var inCartons = Assert.Throws<DomainException>(() => NewLine(NewProduct(cartonFactor: 12m), DocumentType.Receipt, 1.00005m, 1m, CartonId));

        Assert.Equal(Messages.QtyTooLarge, inBase.Message);
        Assert.Equal(Messages.QtyTooLarge, inCartons.Message);
    }

    [Fact]
    public void CreateReturn_TakesTheOriginalCostAsAUnitCost_AndTheLineKeepsIt()
    {
        var line = StockDocumentLine.CreateReturn(NewProduct(cartonFactor: 12m), DocumentType.Receipt, Quantity.Positive(2m), CartonId, null, 1, UnitCost.Of(0.8333333333m));

        Assert.Equal(UnitCost.Of(0.8333333333m), line.CostPerBaseUnit);
        Assert.False(line.CostFromAverage);
        Assert.Equal(20m, line.Amount);
    }

    [Fact]
    public void BookIssueCost_TakesTheAverageAsAUnitCost()
    {
        var line = NewLine(NewProduct(), DocumentType.Issue, 2m);

        line.BookIssueCost(UnitCost.Of(4.25m));

        Assert.Equal(UnitCost.Of(4.25m), line.CostPerBaseUnit);
        Assert.Equal(8.5m, line.Amount);
    }

    [Fact]
    public void RecordAverageChange_TakesTheTwoAveragesAsUnitCosts_AndThePostedAverageReadsThemBack()
    {
        var line = NewLine(NewProduct(), DocumentType.Receipt, 4m, 3m);

        line.RecordAverageChange(UnitCost.Of(2.5m), UnitCost.Of(2.6666666667m), 41);

        Assert.Equal(new AverageCostChange(2.5m, 2.6666666667m, 41), line.PostedAverage);
    }

    [Fact]
    public void BaseUnitCost_TakesMoneyAndTwoQuantities()
    {
        var cost = CostingPolicy.BaseUnitCost(DocumentType.Receipt, Money.Rounded(120m), Quantity.Positive(3m), Quantity.Positive(36m));

        Assert.Equal(UnitCost.Of(10m), cost);
        Assert.Equal(UnitCost.Zero, CostingPolicy.BaseUnitCost(DocumentType.Receipt, null, Quantity.Positive(3m), Quantity.Positive(36m)));
        Assert.Equal(UnitCost.Zero, CostingPolicy.BaseUnitCost(DocumentType.Receipt, Money.Rounded(10m), Quantity.Positive(1m), Quantity.Zero));
    }
}
