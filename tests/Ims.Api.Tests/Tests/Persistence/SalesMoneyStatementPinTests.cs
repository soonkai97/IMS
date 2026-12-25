using Ardalis.Specification.EntityFrameworkCore;
using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Application.Features.Sales;
using Ims.Domain;
using Ims.Infrastructure.Persistence;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-20 (sales): the statements that read the price columns, pinned on <c>main</c> first. <c>PriceListItem.ListPrice</c> is read by three specifications (the price lookup, the list reader and <c>PriceListForUpdateSpec</c>, the tracked load of an update or a delete) and
/// <c>SalesOrderLine.SellingPrice</c> by the order detail; <c>SellingAmount</c> is summed in SQL by the detail and the list. After the slice the text must be the same: a value object on a column changes only
/// what the client does with the value it reads, never what is sent. No database is opened: the statement is only built.
/// </summary>
public class SalesMoneyStatementPinTests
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

    private static readonly string PriceLookup = """
            DECLARE @p int;
            DECLARE @p int;
            DECLARE @p int;

            SELECT [p].[ProductId], [p].[UomId], [p].[ListPrice]
            FROM [PriceListItem] AS [p]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit) AND [p].[PriceListId] = @p AND [p].[ProductId] IN (@p, @p)
            """.ReplaceLineEndings("\n");
    private static readonly string PriceListRead = """
            DECLARE @p uniqueIdentifier;

            SELECT [p].[Id], [p].[CustomerId], [p].[IsDefault], [p].[Name], [p].[PublicId], [p].[REC_CREDATE], [p].[REC_CREATOR], [p].[REC_DELETED], [p].[REC_REVDATE], [p].[REC_REVISOR], [p].[ROW_VERSION], [p1].[Id], [p1].[Contact], [p1].[IsActive], [p1].[Name], [p1].[PublicId], [p1].[REC_CREDATE], [p1].[REC_CREATOR], [p1].[REC_DELETED], [p1].[REC_REVDATE], [p1].[REC_REVISOR], [p1].[ROW_VERSION], [p1].[Type], [s].[Id], [s].[ListPrice], [s].[PriceListId], [s].[ProductId], [s].[REC_CREDATE], [s].[REC_CREATOR], [s].[REC_DELETED], [s].[REC_REVDATE], [s].[REC_REVISOR], [s].[ROW_VERSION], [s].[UomId], [s].[Id0], [s].[BaseUomId], [s].[CategoryId], [s].[IsActive], [s].[Name], [s].[PublicId], [s].[REC_CREDATE0], [s].[REC_CREATOR0], [s].[REC_DELETED0], [s].[REC_REVDATE0], [s].[REC_REVISOR0], [s].[ROW_VERSION0], [s].[SafetyStock], [s].[Sku], [s].[Id1], [s].[Code], [s].[Name0], [s].[PublicId0], [s].[REC_CREDATE1], [s].[REC_CREATOR1], [s].[REC_DELETED1], [s].[REC_REVDATE1], [s].[REC_REVISOR1], [s].[ROW_VERSION1]
            FROM [PriceList] AS [p]
            LEFT JOIN (
                SELECT [p0].[Id], [p0].[Contact], [p0].[IsActive], [p0].[Name], [p0].[PublicId], [p0].[REC_CREDATE], [p0].[REC_CREATOR], [p0].[REC_DELETED], [p0].[REC_REVDATE], [p0].[REC_REVISOR], [p0].[ROW_VERSION], [p0].[Type]
                FROM [Partner] AS [p0]
                WHERE [p0].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p1] ON [p].[CustomerId] = [p1].[Id]
            LEFT JOIN (
                SELECT [p2].[Id], [p2].[ListPrice], [p2].[PriceListId], [p2].[ProductId], [p2].[REC_CREDATE], [p2].[REC_CREATOR], [p2].[REC_DELETED], [p2].[REC_REVDATE], [p2].[REC_REVISOR], [p2].[ROW_VERSION], [p2].[UomId], [p4].[Id] AS [Id0], [p4].[BaseUomId], [p4].[CategoryId], [p4].[IsActive], [p4].[Name], [p4].[PublicId], [p4].[REC_CREDATE] AS [REC_CREDATE0], [p4].[REC_CREATOR] AS [REC_CREATOR0], [p4].[REC_DELETED] AS [REC_DELETED0], [p4].[REC_REVDATE] AS [REC_REVDATE0], [p4].[REC_REVISOR] AS [REC_REVISOR0], [p4].[ROW_VERSION] AS [ROW_VERSION0], [p4].[SafetyStock], [p4].[Sku], [u0].[Id] AS [Id1], [u0].[Code], [u0].[Name] AS [Name0], [u0].[PublicId] AS [PublicId0], [u0].[REC_CREDATE] AS [REC_CREDATE1], [u0].[REC_CREATOR] AS [REC_CREATOR1], [u0].[REC_DELETED] AS [REC_DELETED1], [u0].[REC_REVDATE] AS [REC_REVDATE1], [u0].[REC_REVISOR] AS [REC_REVISOR1], [u0].[ROW_VERSION] AS [ROW_VERSION1]
                FROM [PriceListItem] AS [p2]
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
                WHERE [p2].[REC_DELETED] = CAST(0 AS bit)
            ) AS [s] ON [p].[Id] = [s].[PriceListId]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit) AND [p].[PublicId] = @p
            ORDER BY [p].[Id], [p1].[Id], [s].[Id], [s].[Id0]
            """.ReplaceLineEndings("\n");
    private static readonly string OrderDetail = """
            DECLARE @p uniqueIdentifier;

            SELECT [s].[PublicId], [s].[No], [s].[Status], [w0].[PublicId], [w0].[Name], [p0].[PublicId], [p0].[Name], [s].[Remark], [u0].[PublicId], [u0].[Username], [u0].[DisplayName], [s].[CreatedAt], [s].[RequiresApproval], [s].[IsLarge], CASE
                WHEN [s].[Status] = 0 AND [s].[RejectionReason] IS NOT NULL THEN CAST(1 AS bit)
                ELSE CAST(0 AS bit)
            END, [s].[RejectionReason], [s].[CancelReason], [s].[SubmittedAt], [s].[ApprovedAt], [s].[RejectedAt], [s].[ClosedAt], [s].[CloseKind], [s].[CloseReason], (
                SELECT COALESCE(SUM([s0].[BaseQty]), 0.0)
                FROM [SalesOrderLine] AS [s0]
                WHERE [s0].[REC_DELETED] = CAST(0 AS bit) AND [s].[Id] = [s0].[SalesOrderId]), (
                SELECT COALESCE(SUM([s1].[SellingAmount]), 0.0)
                FROM [SalesOrderLine] AS [s1]
                WHERE [s1].[REC_DELETED] = CAST(0 AS bit) AND [s].[Id] = [s1].[SalesOrderId]), [s].[Id], [w0].[Id], [p0].[Id], [u0].[Id], [s3].[LineNo], [s3].[PublicId], [s3].[Sku], [s3].[Name], [s3].[Qty], [s3].[PublicId0], [s3].[Code], [s3].[BaseQty], [s3].[SellingPrice], [s3].[SellingAmount], [s3].[Remark], [s3].[Id], [s3].[Id0], [s3].[Id1], [s].[ROW_VERSION], [s].[CreatedBy], [s].[SubmittedBy], [s].[ApprovedBy], [s].[RejectedBy]
            FROM [SalesOrder] AS [s]
            INNER JOIN (
                SELECT [w].[Id], [w].[Name], [w].[PublicId]
                FROM [Warehouse] AS [w]
                WHERE [w].[REC_DELETED] = CAST(0 AS bit)
            ) AS [w0] ON [s].[WarehouseId] = [w0].[Id]
            INNER JOIN (
                SELECT [p].[Id], [p].[Name], [p].[PublicId]
                FROM [Partner] AS [p]
                WHERE [p].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p0] ON [s].[CustomerId] = [p0].[Id]
            INNER JOIN (
                SELECT [u].[Id], [u].[DisplayName], [u].[PublicId], [u].[Username]
                FROM [User] AS [u]
                WHERE [u].[REC_DELETED] = CAST(0 AS bit)
            ) AS [u0] ON [s].[CreatedBy] = [u0].[Id]
            LEFT JOIN (
                SELECT [s2].[LineNo], [p2].[PublicId], [p2].[Sku], [p2].[Name], [s2].[Qty], [u2].[PublicId] AS [PublicId0], [u2].[Code], [s2].[BaseQty], [s2].[SellingPrice], [s2].[SellingAmount], [s2].[Remark], [s2].[Id], [p2].[Id] AS [Id0], [u2].[Id] AS [Id1], [s2].[SalesOrderId]
                FROM [SalesOrderLine] AS [s2]
                INNER JOIN (
                    SELECT [p1].[Id], [p1].[Name], [p1].[PublicId], [p1].[Sku]
                    FROM [Product] AS [p1]
                    WHERE [p1].[REC_DELETED] = CAST(0 AS bit)
                ) AS [p2] ON [s2].[ProductId] = [p2].[Id]
                INNER JOIN (
                    SELECT [u1].[Id], [u1].[Code], [u1].[PublicId]
                    FROM [Uom] AS [u1]
                    WHERE [u1].[REC_DELETED] = CAST(0 AS bit)
                ) AS [u2] ON [s2].[UomId] = [u2].[Id]
                WHERE [s2].[REC_DELETED] = CAST(0 AS bit)
            ) AS [s3] ON [s].[Id] = [s3].[SalesOrderId]
            WHERE [s].[REC_DELETED] = CAST(0 AS bit) AND [s].[PublicId] = @p
            ORDER BY [s].[Id], [w0].[Id], [p0].[Id], [u0].[Id], [s3].[LineNo], [s3].[Id], [s3].[Id0]
            """.ReplaceLineEndings("\n");
    private static readonly string OrderPage = """
            DECLARE @p int;

            SELECT [s0].[PublicId], [s0].[No], [s0].[Status], [w0].[Name], [p0].[Name], [s0].[CreatedAt], [u0].[Username], (
                SELECT COUNT(*)
                FROM [SalesOrderLine] AS [s1]
                WHERE [s1].[REC_DELETED] = CAST(0 AS bit) AND [s0].[Id] = [s1].[SalesOrderId]), (
                SELECT COALESCE(SUM([s2].[SellingAmount]), 0.0)
                FROM [SalesOrderLine] AS [s2]
                WHERE [s2].[REC_DELETED] = CAST(0 AS bit) AND [s0].[Id] = [s2].[SalesOrderId]), [s0].[RequiresApproval], [s0].[IsLarge], [s0].[ROW_VERSION], [s0].[CreatedBy], [s0].[SubmittedBy], [s0].[Id]
            FROM (
                SELECT TOP(@p) [s].[Id], [s].[CreatedAt], [s].[CreatedBy], [s].[CustomerId], [s].[IsLarge], [s].[No], [s].[PublicId], [s].[RequiresApproval], [s].[ROW_VERSION], [s].[Status], [s].[SubmittedBy], [s].[WarehouseId]
                FROM [SalesOrder] AS [s]
                WHERE [s].[REC_DELETED] = CAST(0 AS bit)
                ORDER BY [s].[Id] DESC
            ) AS [s0]
            INNER JOIN (
                SELECT [w].[Id], [w].[Name]
                FROM [Warehouse] AS [w]
                WHERE [w].[REC_DELETED] = CAST(0 AS bit)
            ) AS [w0] ON [s0].[WarehouseId] = [w0].[Id]
            INNER JOIN (
                SELECT [p].[Id], [p].[Name]
                FROM [Partner] AS [p]
                WHERE [p].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p0] ON [s0].[CustomerId] = [p0].[Id]
            INNER JOIN (
                SELECT [u].[Id], [u].[Username]
                FROM [User] AS [u]
                WHERE [u].[REC_DELETED] = CAST(0 AS bit)
            ) AS [u0] ON [s0].[CreatedBy] = [u0].[Id]
            ORDER BY [s0].[Id] DESC
            """.ReplaceLineEndings("\n");

    [Fact]
    public void The_price_lookup_reads_the_price_column_from_the_unique_index_alone()
    {
        Assert.Equal(PriceLookup, Of(new PriceListItemPricesSpec(1, [1, 2])));
    }

    private static readonly string PriceListForUpdate = """
            DECLARE @p uniqueIdentifier;

            SELECT [p].[Id], [p].[CustomerId], [p].[IsDefault], [p].[Name], [p].[PublicId], [p].[REC_CREDATE], [p].[REC_CREATOR], [p].[REC_DELETED], [p].[REC_REVDATE], [p].[REC_REVISOR], [p].[ROW_VERSION], [p1].[Id], [p1].[Contact], [p1].[IsActive], [p1].[Name], [p1].[PublicId], [p1].[REC_CREDATE], [p1].[REC_CREATOR], [p1].[REC_DELETED], [p1].[REC_REVDATE], [p1].[REC_REVISOR], [p1].[ROW_VERSION], [p1].[Type], [p3].[Id], [p3].[ListPrice], [p3].[PriceListId], [p3].[ProductId], [p3].[REC_CREDATE], [p3].[REC_CREATOR], [p3].[REC_DELETED], [p3].[REC_REVDATE], [p3].[REC_REVISOR], [p3].[ROW_VERSION], [p3].[UomId]
            FROM [PriceList] AS [p]
            LEFT JOIN (
                SELECT [p0].[Id], [p0].[Contact], [p0].[IsActive], [p0].[Name], [p0].[PublicId], [p0].[REC_CREDATE], [p0].[REC_CREATOR], [p0].[REC_DELETED], [p0].[REC_REVDATE], [p0].[REC_REVISOR], [p0].[ROW_VERSION], [p0].[Type]
                FROM [Partner] AS [p0]
                WHERE [p0].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p1] ON [p].[CustomerId] = [p1].[Id]
            LEFT JOIN (
                SELECT [p2].[Id], [p2].[ListPrice], [p2].[PriceListId], [p2].[ProductId], [p2].[REC_CREDATE], [p2].[REC_CREATOR], [p2].[REC_DELETED], [p2].[REC_REVDATE], [p2].[REC_REVISOR], [p2].[ROW_VERSION], [p2].[UomId]
                FROM [PriceListItem] AS [p2]
                WHERE [p2].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p3] ON [p].[Id] = [p3].[PriceListId]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit) AND [p].[PublicId] = @p
            ORDER BY [p].[Id], [p1].[Id]
            """.ReplaceLineEndings("\n");

    [Fact]
    public void The_price_list_update_load_reads_the_price_column_with_the_items_and_the_customer()
    {
        Assert.Equal(PriceListForUpdate, Of(new PriceListForUpdateSpec(Guid.Empty)));
    }

    [Fact]
    public void The_price_list_reader_reads_the_price_column_with_the_products_and_units()
    {
        Assert.Equal(PriceListRead, Of(new PriceListWithItemsSpec(Guid.Empty)));
    }

    [Fact]
    public void The_order_detail_reads_the_line_price_and_sums_the_line_amounts_in_SQL()
    {
        Assert.Equal(OrderDetail, Of(new SalesOrderDtoSpec(Guid.Empty, null)));
    }

    [Fact]
    public void The_order_list_sums_the_line_amounts_in_SQL()
    {
        Assert.Equal(OrderPage, Of(new SalesOrdersPageSpec(new SalesOrderFilter(null, null, null, null, null, null), null, null, null, null)));
    }
}
