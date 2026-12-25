using Ardalis.Specification.EntityFrameworkCore;
using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Application.Features.Purchasing;
using Ims.Domain;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-20 (purchasing): the statements that read <c>PurchaseOrderLine.UnitPrice</c>, pinned on <c>main</c> first: the order detail (it also sums the line amounts in SQL), the order list (the same sum), the tracked
/// load of an update (<c>PurchaseOrderForUpdateSpec</c>) and the load for a receipt (<c>PurchaseOrderForReceiptSpec</c>, which gives the receipt its price). After the slice the text must be the same: a value object on a
/// column changes only what the client does with the value it reads, never what is sent. The reorder query reads <c>BaseQty</c> of the order lines and never the price. No database is opened: the statement is only built.
/// </summary>
public class PurchaseMoneyStatementPinTests
{
    private static string Of<T>(Ardalis.Specification.ISpecification<T> spec) where T : class
    {
        using var db = SpikeContext.Production(@"Server=.;Database=NeverOpened");
        return ModelFacts.Statement(SpecificationEvaluator.Default.GetQuery(db.Set<T>(), spec));
    }

    private static string Of<T, TResult>(Ardalis.Specification.ISpecification<T, TResult> spec) where T : class
    {
        using var db = SpikeContext.Production(@"Server=.;Database=NeverOpened");
        return ModelFacts.Statement(SpecificationEvaluator.Default.GetQuery(db.Set<T>(), spec));
    }

    private static readonly string OrderDetail = """
            DECLARE @p uniqueIdentifier;

            SELECT [p].[PublicId], [p].[No], [p].[Status], [w0].[PublicId], [w0].[Name], [p1].[PublicId], [p1].[Name], [p].[Remark], [u0].[PublicId], [u0].[Username], [u0].[DisplayName], [p].[CreatedAt], [p].[RequiresApproval], [p].[IsLarge], CASE
                WHEN [p].[Status] = 0 AND [p].[RejectionReason] IS NOT NULL THEN CAST(1 AS bit)
                ELSE CAST(0 AS bit)
            END, [p].[RejectionReason], [p].[CancelReason], [p].[SubmittedAt], [p].[ApprovedAt], [p].[RejectedAt], [p].[ClosedAt], [p].[CloseKind], [p].[CloseReason], (
                SELECT COALESCE(SUM([p2].[BaseQty]), 0.0)
                FROM [PurchaseOrderLine] AS [p2]
                WHERE [p2].[REC_DELETED] = CAST(0 AS bit) AND [p].[Id] = [p2].[PurchaseOrderId]), (
                SELECT COALESCE(SUM([p3].[Amount]), 0.0)
                FROM [PurchaseOrderLine] AS [p3]
                WHERE [p3].[REC_DELETED] = CAST(0 AS bit) AND [p].[Id] = [p3].[PurchaseOrderId]), [p].[Id], [w0].[Id], [p1].[Id], [u0].[Id], [s].[LineNo], [s].[PublicId], [s].[Sku], [s].[Name], [s].[Qty], [s].[PublicId0], [s].[Code], [s].[BaseQty], [s].[UnitPrice], [s].[Amount], [s].[Remark], [s].[Id], [s].[Id0], [s].[Id1], [p].[ROW_VERSION], [p].[CreatedBy], [p].[SubmittedBy], [p].[ApprovedBy], [p].[RejectedBy]
            FROM [PurchaseOrder] AS [p]
            INNER JOIN (
                SELECT [w].[Id], [w].[Name], [w].[PublicId]
                FROM [Warehouse] AS [w]
                WHERE [w].[REC_DELETED] = CAST(0 AS bit)
            ) AS [w0] ON [p].[WarehouseId] = [w0].[Id]
            INNER JOIN (
                SELECT [p0].[Id], [p0].[Name], [p0].[PublicId]
                FROM [Partner] AS [p0]
                WHERE [p0].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p1] ON [p].[SupplierId] = [p1].[Id]
            INNER JOIN (
                SELECT [u].[Id], [u].[DisplayName], [u].[PublicId], [u].[Username]
                FROM [User] AS [u]
                WHERE [u].[REC_DELETED] = CAST(0 AS bit)
            ) AS [u0] ON [p].[CreatedBy] = [u0].[Id]
            LEFT JOIN (
                SELECT [p4].[LineNo], [p6].[PublicId], [p6].[Sku], [p6].[Name], [p4].[Qty], [u2].[PublicId] AS [PublicId0], [u2].[Code], [p4].[BaseQty], [p4].[UnitPrice], [p4].[Amount], [p4].[Remark], [p4].[Id], [p6].[Id] AS [Id0], [u2].[Id] AS [Id1], [p4].[PurchaseOrderId]
                FROM [PurchaseOrderLine] AS [p4]
                INNER JOIN (
                    SELECT [p5].[Id], [p5].[Name], [p5].[PublicId], [p5].[Sku]
                    FROM [Product] AS [p5]
                    WHERE [p5].[REC_DELETED] = CAST(0 AS bit)
                ) AS [p6] ON [p4].[ProductId] = [p6].[Id]
                INNER JOIN (
                    SELECT [u1].[Id], [u1].[Code], [u1].[PublicId]
                    FROM [Uom] AS [u1]
                    WHERE [u1].[REC_DELETED] = CAST(0 AS bit)
                ) AS [u2] ON [p4].[UomId] = [u2].[Id]
                WHERE [p4].[REC_DELETED] = CAST(0 AS bit)
            ) AS [s] ON [p].[Id] = [s].[PurchaseOrderId]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit) AND [p].[PublicId] = @p
            ORDER BY [p].[Id], [w0].[Id], [p1].[Id], [u0].[Id], [s].[LineNo], [s].[Id], [s].[Id0]
            """.ReplaceLineEndings("\n");
    private static readonly string OrderPage = """
            DECLARE @p int;

            SELECT [p0].[PublicId], [p0].[No], [p0].[Status], [w0].[Name], [p2].[Name], [p0].[CreatedAt], [u0].[Username], (
                SELECT COUNT(*)
                FROM [PurchaseOrderLine] AS [p3]
                WHERE [p3].[REC_DELETED] = CAST(0 AS bit) AND [p0].[Id] = [p3].[PurchaseOrderId]), (
                SELECT COALESCE(SUM([p4].[Amount]), 0.0)
                FROM [PurchaseOrderLine] AS [p4]
                WHERE [p4].[REC_DELETED] = CAST(0 AS bit) AND [p0].[Id] = [p4].[PurchaseOrderId]), [p0].[RequiresApproval], [p0].[IsLarge], [p0].[ROW_VERSION], [p0].[CreatedBy], [p0].[SubmittedBy], [p0].[Id]
            FROM (
                SELECT TOP(@p) [p].[Id], [p].[CreatedAt], [p].[CreatedBy], [p].[IsLarge], [p].[No], [p].[PublicId], [p].[RequiresApproval], [p].[ROW_VERSION], [p].[Status], [p].[SubmittedBy], [p].[SupplierId], [p].[WarehouseId]
                FROM [PurchaseOrder] AS [p]
                WHERE [p].[REC_DELETED] = CAST(0 AS bit)
                ORDER BY [p].[Id] DESC
            ) AS [p0]
            INNER JOIN (
                SELECT [w].[Id], [w].[Name]
                FROM [Warehouse] AS [w]
                WHERE [w].[REC_DELETED] = CAST(0 AS bit)
            ) AS [w0] ON [p0].[WarehouseId] = [w0].[Id]
            INNER JOIN (
                SELECT [p1].[Id], [p1].[Name]
                FROM [Partner] AS [p1]
                WHERE [p1].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p2] ON [p0].[SupplierId] = [p2].[Id]
            INNER JOIN (
                SELECT [u].[Id], [u].[Username]
                FROM [User] AS [u]
                WHERE [u].[REC_DELETED] = CAST(0 AS bit)
            ) AS [u0] ON [p0].[CreatedBy] = [u0].[Id]
            ORDER BY [p0].[Id] DESC
            """.ReplaceLineEndings("\n");
    private static readonly string OrderForUpdate = """
            DECLARE @p uniqueIdentifier;

            SELECT [p].[Id], [p].[ApprovedAt], [p].[ApprovedBy], [p].[CancelReason], [p].[CloseKind], [p].[CloseReason], [p].[ClosedAt], [p].[ClosedBy], [p].[CreatedAt], [p].[CreatedBy], [p].[IsLarge], [p].[No], [p].[PublicId], [p].[REC_CREDATE], [p].[REC_CREATOR], [p].[REC_DELETED], [p].[REC_REVDATE], [p].[REC_REVISOR], [p].[RejectedAt], [p].[RejectedBy], [p].[RejectionReason], [p].[Remark], [p].[RequiresApproval], [p].[ROW_VERSION], [p].[Status], [p].[SubmittedAt], [p].[SubmittedBy], [p].[SupplierId], [p].[WarehouseId], [p1].[Id], [p1].[Amount], [p1].[BaseQty], [p1].[LineNo], [p1].[ProductId], [p1].[PurchaseOrderId], [p1].[Qty], [p1].[REC_CREDATE], [p1].[REC_CREATOR], [p1].[REC_DELETED], [p1].[REC_REVDATE], [p1].[REC_REVISOR], [p1].[Remark], [p1].[ROW_VERSION], [p1].[UnitPrice], [p1].[UomId]
            FROM [PurchaseOrder] AS [p]
            LEFT JOIN (
                SELECT [p0].[Id], [p0].[Amount], [p0].[BaseQty], [p0].[LineNo], [p0].[ProductId], [p0].[PurchaseOrderId], [p0].[Qty], [p0].[REC_CREDATE], [p0].[REC_CREATOR], [p0].[REC_DELETED], [p0].[REC_REVDATE], [p0].[REC_REVISOR], [p0].[Remark], [p0].[ROW_VERSION], [p0].[UnitPrice], [p0].[UomId]
                FROM [PurchaseOrderLine] AS [p0]
                WHERE [p0].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p1] ON [p].[Id] = [p1].[PurchaseOrderId]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit) AND [p].[PublicId] = @p
            ORDER BY [p].[Id]
            """.ReplaceLineEndings("\n");
    private static readonly string OrderForReceipt = """
            DECLARE @p int;

            SELECT [p].[Id], [p].[ApprovedAt], [p].[ApprovedBy], [p].[CancelReason], [p].[CloseKind], [p].[CloseReason], [p].[ClosedAt], [p].[ClosedBy], [p].[CreatedAt], [p].[CreatedBy], [p].[IsLarge], [p].[No], [p].[PublicId], [p].[REC_CREDATE], [p].[REC_CREATOR], [p].[REC_DELETED], [p].[REC_REVDATE], [p].[REC_REVISOR], [p].[RejectedAt], [p].[RejectedBy], [p].[RejectionReason], [p].[Remark], [p].[RequiresApproval], [p].[ROW_VERSION], [p].[Status], [p].[SubmittedAt], [p].[SubmittedBy], [p].[SupplierId], [p].[WarehouseId], [w0].[Id], [p1].[Id], [s].[Id], [s].[Amount], [s].[BaseQty], [s].[LineNo], [s].[ProductId], [s].[PurchaseOrderId], [s].[Qty], [s].[REC_CREDATE], [s].[REC_CREATOR], [s].[REC_DELETED], [s].[REC_REVDATE], [s].[REC_REVISOR], [s].[Remark], [s].[ROW_VERSION], [s].[UnitPrice], [s].[UomId], [s].[Id0], [s].[BaseUomId], [s].[CategoryId], [s].[IsActive], [s].[Name], [s].[PublicId], [s].[REC_CREDATE0], [s].[REC_CREATOR0], [s].[REC_DELETED0], [s].[REC_REVDATE0], [s].[REC_REVISOR0], [s].[ROW_VERSION0], [s].[SafetyStock], [s].[Sku], [s].[Id1], [s].[Id2], [s].[Factor], [s].[FromUomId], [s].[ProductId0], [s].[REC_CREDATE1], [s].[REC_CREATOR1], [s].[REC_DELETED1], [s].[REC_REVDATE1], [s].[REC_REVISOR1], [s].[ROW_VERSION1], [s].[ToUomId], [s].[Code], [s].[Name0], [s].[PublicId0], [s].[REC_CREDATE2], [s].[REC_CREATOR2], [s].[REC_DELETED2], [s].[REC_REVDATE2], [s].[REC_REVISOR2], [s].[ROW_VERSION2], [w0].[Code], [w0].[Contact], [w0].[IsActive], [w0].[Name], [w0].[Notes], [w0].[PublicId], [w0].[REC_CREDATE], [w0].[REC_CREATOR], [w0].[REC_DELETED], [w0].[REC_REVDATE], [w0].[REC_REVISOR], [w0].[ROW_VERSION], [p1].[Contact], [p1].[IsActive], [p1].[Name], [p1].[PublicId], [p1].[REC_CREDATE], [p1].[REC_CREATOR], [p1].[REC_DELETED], [p1].[REC_REVDATE], [p1].[REC_REVISOR], [p1].[ROW_VERSION], [p1].[Type]
            FROM [PurchaseOrder] AS [p]
            INNER JOIN (
                SELECT [w].[Id], [w].[Code], [w].[Contact], [w].[IsActive], [w].[Name], [w].[Notes], [w].[PublicId], [w].[REC_CREDATE], [w].[REC_CREATOR], [w].[REC_DELETED], [w].[REC_REVDATE], [w].[REC_REVISOR], [w].[ROW_VERSION]
                FROM [Warehouse] AS [w]
                WHERE [w].[REC_DELETED] = CAST(0 AS bit)
            ) AS [w0] ON [p].[WarehouseId] = [w0].[Id]
            INNER JOIN (
                SELECT [p0].[Id], [p0].[Contact], [p0].[IsActive], [p0].[Name], [p0].[PublicId], [p0].[REC_CREDATE], [p0].[REC_CREATOR], [p0].[REC_DELETED], [p0].[REC_REVDATE], [p0].[REC_REVISOR], [p0].[ROW_VERSION], [p0].[Type]
                FROM [Partner] AS [p0]
                WHERE [p0].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p1] ON [p].[SupplierId] = [p1].[Id]
            LEFT JOIN (
                SELECT [p2].[Id], [p2].[Amount], [p2].[BaseQty], [p2].[LineNo], [p2].[ProductId], [p2].[PurchaseOrderId], [p2].[Qty], [p2].[REC_CREDATE], [p2].[REC_CREATOR], [p2].[REC_DELETED], [p2].[REC_REVDATE], [p2].[REC_REVISOR], [p2].[Remark], [p2].[ROW_VERSION], [p2].[UnitPrice], [p2].[UomId], [p4].[Id] AS [Id0], [p4].[BaseUomId], [p4].[CategoryId], [p4].[IsActive], [p4].[Name], [p4].[PublicId], [p4].[REC_CREDATE] AS [REC_CREDATE0], [p4].[REC_CREATOR] AS [REC_CREATOR0], [p4].[REC_DELETED] AS [REC_DELETED0], [p4].[REC_REVDATE] AS [REC_REVDATE0], [p4].[REC_REVISOR] AS [REC_REVISOR0], [p4].[ROW_VERSION] AS [ROW_VERSION0], [p4].[SafetyStock], [p4].[Sku], [u0].[Id] AS [Id1], [u2].[Id] AS [Id2], [u2].[Factor], [u2].[FromUomId], [u2].[ProductId] AS [ProductId0], [u2].[REC_CREDATE] AS [REC_CREDATE1], [u2].[REC_CREATOR] AS [REC_CREATOR1], [u2].[REC_DELETED] AS [REC_DELETED1], [u2].[REC_REVDATE] AS [REC_REVDATE1], [u2].[REC_REVISOR] AS [REC_REVISOR1], [u2].[ROW_VERSION] AS [ROW_VERSION1], [u2].[ToUomId], [u0].[Code], [u0].[Name] AS [Name0], [u0].[PublicId] AS [PublicId0], [u0].[REC_CREDATE] AS [REC_CREDATE2], [u0].[REC_CREATOR] AS [REC_CREATOR2], [u0].[REC_DELETED] AS [REC_DELETED2], [u0].[REC_REVDATE] AS [REC_REVDATE2], [u0].[REC_REVISOR] AS [REC_REVISOR2], [u0].[ROW_VERSION] AS [ROW_VERSION2]
                FROM [PurchaseOrderLine] AS [p2]
                INNER JOIN (
                    SELECT [p3].[Id], [p3].[BaseUomId], [p3].[CategoryId], [p3].[IsActive], [p3].[Name], [p3].[PublicId], [p3].[REC_CREDATE], [p3].[REC_CREATOR], [p3].[REC_DELETED], [p3].[REC_REVDATE], [p3].[REC_REVISOR], [p3].[ROW_VERSION], [p3].[SafetyStock], [p3].[Sku]
                    FROM [Product] AS [p3]
                    WHERE [p3].[REC_DELETED] = CAST(0 AS bit)
                ) AS [p4] ON [p2].[ProductId] = [p4].[Id]
                INNER JOIN (
                    SELECT [u].[Id], [u].[Code], [u].[Name], [u].[PublicId], [u].[REC_CREDATE], [u].[REC_CREATOR], [u].[REC_DELETED], [u].[REC_REVDATE], [u].[REC_REVISOR], [u].[ROW_VERSION]
                    FROM [Uom] AS [u]
                    WHERE [u].[REC_DELETED] = CAST(0 AS bit)
                ) AS [u0] ON [p2].[UomId] = [u0].[Id]
                LEFT JOIN (
                    SELECT [u1].[Id], [u1].[Factor], [u1].[FromUomId], [u1].[ProductId], [u1].[REC_CREDATE], [u1].[REC_CREATOR], [u1].[REC_DELETED], [u1].[REC_REVDATE], [u1].[REC_REVISOR], [u1].[ROW_VERSION], [u1].[ToUomId]
                    FROM [UomConversion] AS [u1]
                    WHERE [u1].[REC_DELETED] = CAST(0 AS bit)
                ) AS [u2] ON [p4].[Id] = [u2].[ProductId]
                WHERE [p2].[REC_DELETED] = CAST(0 AS bit)
            ) AS [s] ON [p].[Id] = [s].[PurchaseOrderId]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit) AND [p].[Id] = @p
            ORDER BY [p].[Id], [w0].[Id], [p1].[Id], [s].[Id], [s].[Id0], [s].[Id1]
            """.ReplaceLineEndings("\n");

    [Fact]
    public void The_order_detail_reads_the_line_price_and_sums_the_line_amounts_in_SQL()
    {
        Assert.Equal(OrderDetail, Of(new PurchaseOrderDtoSpec(Guid.Empty, null)));
    }

    [Fact]
    public void The_order_list_sums_the_line_amounts_in_SQL()
    {
        Assert.Equal(OrderPage, Of(new PurchaseOrdersPageSpec(new PurchaseOrderFilter(null, null, null, null, null, null), null, null, null, null)));
    }

    [Fact]
    public void The_tracked_load_of_an_update_reads_every_column_of_the_lines()
    {
        Assert.Equal(OrderForUpdate, Of(new PurchaseOrderForUpdateSpec(Guid.Empty)));
    }

    [Fact]
    public void The_load_for_a_receipt_reads_every_column_of_the_lines_with_their_products_and_units()
    {
        Assert.Equal(OrderForReceipt, Of(new PurchaseOrderForReceiptSpec(1)));
    }
}
