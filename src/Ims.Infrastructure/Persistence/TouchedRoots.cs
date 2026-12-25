using System.Collections.Frozen;
using Ims.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Ims.Infrastructure.Persistence;

/// <summary>
/// The roots whose concurrency token covers their children. A root is its row plus its children: when only children are added, changed or removed, the root's row would stay untouched and keep its
/// ROW_VERSION, so the token the API hands out (ETag) would not notice the edit. <see cref="AppDbContext"/> marks the root as revised for every pair declared here. A new aggregate with children adds
/// one line (<c>TouchedRootsTests</c> refuses a child collection that is on no list).
/// </summary>
public static class TouchedRoots
{
    public static IReadOnlyList<TouchedRoot> All { get; } =
    [
        new(typeof(StockDocument), typeof(StockDocumentLine), nameof(StockDocumentLine.DocumentId), AnyChange),
        new(typeof(PurchaseOrder), typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.PurchaseOrderId), AnyChange),
        new(typeof(SalesOrder), typeof(SalesOrderLine), nameof(SalesOrderLine.SalesOrderId), AnyChange),
        new(typeof(PriceList), typeof(PriceListItem), nameof(PriceListItem.PriceListId), AnyChange),
        new(typeof(Product), typeof(ProductBarcode), nameof(ProductBarcode.ProductId), AnyChange),
        new(typeof(Product), typeof(UomConversion), nameof(UomConversion.ProductId), AnyChange),
        new(typeof(Role), typeof(RolePermission), nameof(RolePermission.RoleId), AddedOrRemoved), // a grant is given or revoked, never edited: an update of its row is not a change of the role
    ];

    /// <summary>The declaration of each child type.</summary>
    internal static FrozenDictionary<Type, TouchedRoot> ByChild { get; } = All.ToFrozenDictionary(t => t.Child);

    private static bool AnyChange(EntityEntry child) => child.State is EntityState.Added or EntityState.Modified or EntityState.Deleted;

    private static bool AddedOrRemoved(EntityEntry child) => child.State is EntityState.Added or EntityState.Deleted || AppDbContext.IsSoftDelete(child);
}
