namespace Ims.Domain;

/// <summary>Quantity in FromUom x Factor = quantity in ToUom (BR-04: stock itself is always held in the base unit).</summary>
public sealed class UomConversion : Entity
{
    private UomConversion() { }

    public int ProductId { get; private set; }
    public int FromUomId { get; private set; }
    public int ToUomId { get; private set; }

    // Navigation properties used by read-side projections.
    public Uom FromUom { get; private set; } = null!;
    public Uom ToUom { get; private set; } = null!;
    /// <summary>How many base units one unit holds. A value object in memory, the same decimal in the column and in the audit row (the converter keeps its value and its scale).</summary>
    public ConversionFactor Factor { get; private set; }

    public static UomConversion Create(int fromUomId, int toUomId, decimal factor)
    {
        var c = new UomConversion { FromUomId = fromUomId, ToUomId = toUomId };
        c.ChangeFactor(factor);
        return c;
    }

    internal void ChangeFactor(decimal factor)
    {
        Factor = ConversionFactor.Of(factor); // above zero, else ConversionFactorInvalid
    }
}
