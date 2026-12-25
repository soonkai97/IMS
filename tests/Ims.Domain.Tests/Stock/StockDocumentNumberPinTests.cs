using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-22 pin: what <see cref="StockDocument.AssignNumber"/> does, written BEFORE it takes a <see cref="DocumentNumber"/>. It goes through <see cref="TestData.Numbered"/>, which absorbs the signature, so this file
/// compiles on both sides of the change. The column is still a string (<c>No</c> is searched with a collation and <c>ToLower</c> in SQL), so the property reads back exactly the text that went in.
/// </summary>
public class StockDocumentNumberPinTests
{
    private static StockDocument Draft() => StockDocument.Create(DocumentType.Receipt, NewWarehouse(), NewSupplier(), null, null, Creator, Now);

    [Fact]
    public void ADraftHasNoNumberUntilOneIsAssigned_AndTheNumberReadsBackAsItWasGiven()
    {
        var doc = Draft();
        Assert.Equal("", doc.No);

        doc.Numbered("RCV-WH1-2601-0001");

        Assert.Equal("RCV-WH1-2601-0001", doc.No);
    }

    [Fact]
    public void ANumberIsAssignedOnce_AndTheRefusalNamesTheNumberTheDocumentHas()
    {
        var doc = Draft().Numbered("RCV-WH1-2601-0001");

        var e = Assert.Throws<DomainException>(() => doc.Numbered("RCV-WH1-2601-0002"));

        Assert.Equal(Messages.NumberAlreadyAssigned("RCV-WH1-2601-0001"), e.Message);
        Assert.Equal("RCV-WH1-2601-0001", doc.No);
    }

    [Fact]
    public void AnEmptyNumberAssignsNothing_AndTheDocumentCanStillBeNumbered()
    {
        var doc = Draft().Numbered("");

        Assert.Equal("", doc.No);

        doc.Numbered("RCV-WH1-2601-0007");
        Assert.Equal("RCV-WH1-2601-0007", doc.No);
    }

    [Theory]
    [InlineData("R-1")]                                            // not the shape of a number: a stored value always loads, and the domain does not judge the text
    [InlineData("RCV-WH-A-B-2601-0001")]                           // a warehouse code with a separator
    [InlineData("RCV-WH1-2601-12345")]                             // a running number above 9999
    public void TheTextIsKeptAsGiven(string no)
    {
        Assert.Equal(no, Draft().Numbered(no).No);
    }
}
