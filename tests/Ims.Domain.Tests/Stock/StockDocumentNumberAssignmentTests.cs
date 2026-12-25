using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-22: a stock document is numbered with a <see cref="DocumentNumber"/>. The text rules are pinned, unchanged, in <see cref="StockDocumentNumberPinTests"/> (written on <c>main</c> first); this file holds what the
/// value adds: a number built from its parts is what the document keeps, and a number that is not assigned (the default) assigns nothing.
/// </summary>
public class StockDocumentNumberAssignmentTests
{
    private static StockDocument Draft() => StockDocument.Create(DocumentType.Receipt, NewWarehouse(), NewSupplier(), null, null, Creator, Now);

    [Fact]
    public void ANumberBuiltFromItsParts_IsTheNumberTheDocumentKeeps()
    {
        var doc = Draft();

        doc.AssignNumber(DocumentNumber.Create("RCV", "WH1", 2601, 1));

        Assert.Equal("RCV-WH1-2601-0001", doc.No);
    }

    [Fact]
    public void ANumberIsAssignedOnce_AndTheRefusalNamesTheNumberTheDocumentHas()
    {
        var doc = Draft();
        doc.AssignNumber(DocumentNumber.Create("RCV", "WH1", 2601, 1));

        var e = Assert.Throws<DomainException>(() => doc.AssignNumber(DocumentNumber.Create("RCV", "WH1", 2601, 2)));

        Assert.Equal(Messages.NumberAlreadyAssigned("RCV-WH1-2601-0001"), e.Message);
    }

    [Fact]
    public void ANumberThatIsNotAssigned_AssignsNothing()
    {
        var doc = Draft();

        doc.AssignNumber(DocumentNumber.Unassigned);
        Assert.Equal("", doc.No);

        doc.AssignNumber(DocumentNumber.FromStored("RCV-WH1-2601-0007"));
        Assert.Equal("RCV-WH1-2601-0007", doc.No);
    }
}
