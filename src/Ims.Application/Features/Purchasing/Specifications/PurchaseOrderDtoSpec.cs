using Ardalis.Specification;
using Ims.Domain;
namespace Ims.Application.Features.Purchasing;

public sealed class PurchaseOrderDtoSpec : Specification<PurchaseOrder, PurchaseOrderDto>
{
    public PurchaseOrderDtoSpec(Guid publicId, IReadOnlyCollection<int>? scope)
    {
        Query.AsNoTracking().Where(o => o.PublicId == publicId);
        if (scope is not null) Query.Where(o => scope.Contains(o.WarehouseId)); // outside the caller's warehouses the order does not exist for them: 404, not 403 (SEC-11)
        Query.Select(o => new PurchaseOrderDto(
            o.PublicId, o.No, o.Status, o.Warehouse.PublicId, o.Warehouse.Name, o.Supplier.PublicId, o.Supplier.Name, o.Remark,
            o.CreatedByUser.PublicId, o.CreatedByUser.Username, o.CreatedByUser.DisplayName, o.CreatedAt,
            o.RequiresApproval, o.IsLarge, o.Status == PurchaseOrderStatus.Draft && o.RejectionReason != null, o.RejectionReason, o.CancelReason,
            o.SubmittedAt, o.ApprovedAt, o.RejectedAt, o.ClosedAt, o.CloseKind, o.CloseReason,
            o.Lines.Sum(l => l.BaseQty), o.Lines.Sum(l => l.Amount),
            o.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseOrderLineDto(l.LineNo, l.Product.PublicId, l.Product.Sku, l.Product.Name, l.Qty, l.Uom.PublicId, l.Uom.Code,
                l.BaseQty, l.UnitPrice.Value, l.Amount, l.Remark)).ToList(),
            o.RowVersion, o.Id, o.CreatedBy, o.SubmittedBy, o.ApprovedBy, o.RejectedBy));
    }
}
