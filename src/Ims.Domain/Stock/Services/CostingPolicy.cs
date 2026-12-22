namespace Ims.Domain;

/// <summary>BR-05: how document costs are expressed. Costs are entered per entered unit and stored per base unit.</summary>
public static class CostingPolicy
{
    /// <summary>
    /// Receipts take the entered cost, converted to a cost per base unit. Issues start at zero: they are booked at the
    /// average cost in force when they post.
    /// </summary>
    /// <remarks>The quantities stay plain numbers: an entered quantity has any scale, and a line in the base unit keeps its base quantity as it was entered.</remarks>
    public static UnitCost BaseUnitCost(DocumentType type, decimal? enteredCostPerUnit, decimal enteredQty, decimal baseQty)
    {
        if (type != DocumentType.Receipt || enteredCostPerUnit is not { } cost || baseQty <= 0) return UnitCost.Zero;
        return UnitCost.PerBaseUnit(cost, enteredQty, baseQty);
    }
}
