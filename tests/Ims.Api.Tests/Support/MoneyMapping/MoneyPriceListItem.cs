using Ims.Domain;

namespace Ims.Api.Tests.Support.MoneyMapping;

/// <summary>
/// DDD-18 spike, test code only: the shape <c>PriceListItem</c> would have once <c>ListPrice</c> is a <see cref="Money"/> (DDD-20). Same table, same columns, same keys as the real entity; the model of
/// <see cref="SpikeModelCustomizer"/> puts this type in the place of <c>PriceListItem</c>. Production code does not use it, and <c>PriceListItem</c> keeps its <c>decimal</c> until DDD-20.
/// </summary>
public sealed class MoneyPriceListItem : Entity
{
    private MoneyPriceListItem() { }

    public int PriceListId { get; private set; }
    public int ProductId { get; private set; }
    public int UomId { get; private set; }

    /// <summary>The property name and the tag are the real ones: the audit scrubber works by name.</summary>
    [VisibleWith(Permissions.PricelistManage)]
    public Money ListPrice { get; private set; }

    public PriceList PriceList { get; private set; } = null!;
    public Product Product { get; private set; } = null!;
    public Uom Uom { get; private set; } = null!;

    public static MoneyPriceListItem Create(int priceListId, int productId, int uomId, Money listPrice) =>
        new() { PriceListId = priceListId, ProductId = productId, UomId = uomId, ListPrice = listPrice };

    public void Reprice(Money listPrice) => ListPrice = listPrice;
}
