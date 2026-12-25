using System.Linq.Expressions;
using Ardalis.Specification.EntityFrameworkCore;
using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Application.Features.Documents;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-22: <c>StockDocument.No</c> stays a <c>string</c> because SQL searches it (<c>EfDocumentTextMatcher</c> lower-cases it, collates it and asks <c>LIKE</c>), and the lines are summed and projected by the document
/// specifications. The statements of those sites are pinned here, on <c>main</c> first, so a later slice that puts a value object on one of those columns cannot change them unseen. No database is opened: the
/// statement is only built. NARROW BY DESIGN: the search match is a hand copy of the shape <c>EfDocumentTextMatcher</c> builds for a short partner list (the real matcher reads the partners from the database), and the "count"
/// pin is the CRITERIA of the count (the spec evaluated as a query), not the <c>COUNT(*)</c> wrapper; the real <c>COUNT(*)</c> statement, sent by the real handler and the real matcher, is pinned by
/// <see cref="StockDocumentCountStatementPinTests"/>.
/// </summary>
public class StockDocumentStatementPinTests
{
    private static AppDbContext Db() => SpikeContext.Production(@"Server=.;Database=NeverOpened");

    /// <summary>The shape of the match <see cref="EfDocumentTextMatcher"/> builds for a short list of partners (the list is given here, as the matcher reads it from the database).</summary>
    private static Expression<Func<StockDocument, bool>> Matches(string lowered, List<int> partnerIds) =>
        d => EF.Functions.Collate(d.No.ToLower(), EfDocumentTextMatcher.BinaryCollation).Contains(lowered)
            || (d.Remark != null && EF.Functions.Collate(d.Remark.ToLower(), EfDocumentTextMatcher.BinaryCollation).Contains(lowered))
            || (d.PartnerId != null && partnerIds.Contains(d.PartnerId.Value));

    private static readonly DocumentFilter Filter = new(DocumentType.Receipt, DocumentStatus.Posted, null, null, null, "0100", PageSize: 25);

    [Fact]
    public void The_statement_of_the_document_list_with_a_text_search_is_pinned()
    {
        using var db = Db();
        var search = new DocumentSearch("0100", Matches("0100", [3, 4]));
        var spec = new DocumentsPageSpec(Filter, warehouseId: 7, scope: null, userId: 9, search, after: null);

        var query = SpecificationEvaluator.Default.GetQuery(db.Set<StockDocument>(), spec);

        Assert.Equal(ListExpected, ModelFacts.Statement(query));
    }

    [Fact]
    public void The_criteria_of_the_count_of_the_documents_of_a_text_search_are_pinned()
    {
        using var db = Db();
        var search = new DocumentSearch("0100", Matches("0100", [3, 4]));
        var spec = new DocumentsCountSpec(Filter, warehouseId: 7, scope: null, userId: 9, search);

        var query = SpecificationEvaluator.Default.GetQuery(db.Set<StockDocument>(), spec);

        Assert.Equal(CountExpected, ModelFacts.Statement(query));
    }

    [Fact]
    public void The_statement_that_reads_one_document_with_its_lines_is_pinned()
    {
        using var db = Db();

        var query = SpecificationEvaluator.Default.GetQuery(db.Set<StockDocument>(), new DocumentDtoSpec(Guid.Empty, scope: null));

        Assert.Equal(DocumentExpected, ModelFacts.Statement(query));
    }

    private static readonly string ListExpected = """
        DECLARE @p int;
        DECLARE @p int;
        DECLARE @p int;
        DECLARE @p int;
        DECLARE @p nvarchar(40);
        DECLARE @p nvarchar(500);
        DECLARE @p int;
        DECLARE @p int;

        -- ims:no-sniffing

        SELECT [s0].[PublicId], [s0].[Type], [s0].[No], [s0].[Status], [w0].[Name], [p0].[Name], [s0].[CreatedAt], [s0].[PostedAt], (
            SELECT COALESCE(SUM([s1].[BaseQty]), 0.0)
            FROM [StockDocumentLine] AS [s1]
            WHERE [s1].[REC_DELETED] = CAST(0 AS bit) AND [s0].[Id] = [s1].[DocumentId]), (
            SELECT COALESCE(SUM([s2].[Amount]), 0.0)
            FROM [StockDocumentLine] AS [s2]
            WHERE [s2].[REC_DELETED] = CAST(0 AS bit) AND [s0].[Id] = [s2].[DocumentId]), [u0].[Username], [u0].[PublicId], [u0].[DisplayName], [u2].[PublicId], [u2].[Username], [u2].[DisplayName], [s0].[SubmittedAt], [s0].[RequiresApproval], [s0].[RequiresOverride], [s0].[IsLarge], CASE
            WHEN [s0].[Status] = 0 AND [s0].[RejectionReason] IS NOT NULL THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
        END, [s0].[ROW_VERSION], [s0].[CreatedBy], [s0].[SubmittedBy], [s0].[Id], CASE
            WHEN [s0].[ReturnOfDocumentId] IS NOT NULL THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
        END
        FROM (
            SELECT TOP(@p) [s].[Id], [s].[CreatedAt], [s].[CreatedBy], [s].[IsLarge], [s].[No], [s].[PartnerId], [s].[PostedAt], [s].[PublicId], [s].[RejectionReason], [s].[RequiresApproval], [s].[RequiresOverride], [s].[ReturnOfDocumentId], [s].[ROW_VERSION], [s].[Status], [s].[SubmittedAt], [s].[SubmittedBy], [s].[Type], [s].[WarehouseId]
            FROM [StockDocument] AS [s]
            WHERE [s].[REC_DELETED] = CAST(0 AS bit) AND [s].[Type] = @p AND [s].[Status] = @p AND [s].[WarehouseId] = @p AND (LOWER([s].[No]) COLLATE Latin1_General_100_BIN2 LIKE @p ESCAPE N'\' OR ([s].[Remark] IS NOT NULL AND LOWER([s].[Remark]) COLLATE Latin1_General_100_BIN2 LIKE @p ESCAPE N'\') OR ([s].[PartnerId] IS NOT NULL AND [s].[PartnerId] IN (@p, @p)))
            ORDER BY [s].[Id] DESC
        ) AS [s0]
        INNER JOIN (
            SELECT [w].[Id], [w].[Name]
            FROM [Warehouse] AS [w]
            WHERE [w].[REC_DELETED] = CAST(0 AS bit)
        ) AS [w0] ON [s0].[WarehouseId] = [w0].[Id]
        LEFT JOIN (
            SELECT [p].[Id], [p].[Name]
            FROM [Partner] AS [p]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit)
        ) AS [p0] ON [s0].[PartnerId] = [p0].[Id]
        INNER JOIN (
            SELECT [u].[Id], [u].[DisplayName], [u].[PublicId], [u].[Username]
            FROM [User] AS [u]
            WHERE [u].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u0] ON [s0].[CreatedBy] = [u0].[Id]
        LEFT JOIN (
            SELECT [u1].[Id], [u1].[DisplayName], [u1].[PublicId], [u1].[Username]
            FROM [User] AS [u1]
            WHERE [u1].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u2] ON [s0].[SubmittedBy] = [u2].[Id]
        ORDER BY [s0].[Id] DESC
        """.ReplaceLineEndings("\n");

    private static readonly string CountExpected = """
        DECLARE @p int;
        DECLARE @p int;
        DECLARE @p int;
        DECLARE @p nvarchar(40);
        DECLARE @p nvarchar(500);
        DECLARE @p int;
        DECLARE @p int;

        SELECT [s].[Id], [s].[ApprovedAt], [s].[ApprovedBy], [s].[CancelReason], [s].[CreatedAt], [s].[CreatedBy], [s].[IsLarge], [s].[NegativeStockOverrideReason], [s].[No], [s].[PartnerId], [s].[PostedAt], [s].[PostedBy], [s].[PublicId], [s].[PurchaseOrderId], [s].[Purpose], [s].[REC_CREDATE], [s].[REC_CREATOR], [s].[REC_DELETED], [s].[REC_REVDATE], [s].[REC_REVISOR], [s].[RejectedAt], [s].[RejectedBy], [s].[RejectionReason], [s].[Remark], [s].[RequiresApproval], [s].[RequiresOverride], [s].[ReturnOfDocumentId], [s].[ReversalReason], [s].[ReversedAt], [s].[ReversedBy], [s].[ReversesDocumentId], [s].[ROW_VERSION], [s].[SalesOrderId], [s].[Status], [s].[SubmittedAt], [s].[SubmittedBy], [s].[Type], [s].[WarehouseId]
        FROM [StockDocument] AS [s]
        WHERE [s].[REC_DELETED] = CAST(0 AS bit) AND [s].[Type] = @p AND [s].[Status] = @p AND [s].[WarehouseId] = @p AND (LOWER([s].[No]) COLLATE Latin1_General_100_BIN2 LIKE @p ESCAPE N'\' OR ([s].[Remark] IS NOT NULL AND LOWER([s].[Remark]) COLLATE Latin1_General_100_BIN2 LIKE @p ESCAPE N'\') OR ([s].[PartnerId] IS NOT NULL AND [s].[PartnerId] IN (@p, @p)))
        """.ReplaceLineEndings("\n");

    private static readonly string DocumentExpected = """
        DECLARE @p uniqueIdentifier;

        SELECT [s].[PublicId], [s].[Type], [s].[No], [s].[Status], [w0].[PublicId], [w0].[Name], [p0].[PublicId], [p0].[Name], [s].[Purpose], [s].[Remark], [s].[RequiresApproval], [s].[RequiresOverride], [s].[IsLarge], CASE
            WHEN [s].[Status] = 0 AND [s].[RejectionReason] IS NOT NULL THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
        END, [s].[RejectionReason], [s].[CancelReason], [s].[ReversalReason], [s].[NegativeStockOverrideReason], [u0].[PublicId], [u0].[Username], [u0].[DisplayName], [s].[CreatedAt], [u2].[PublicId], [u2].[Username], [u2].[DisplayName], [s].[SubmittedAt], [u4].[Username], [u4].[DisplayName], [s].[ApprovedAt], [u6].[Username], [u6].[DisplayName], [s].[PostedAt], [u8].[Username], [u8].[DisplayName], [s].[ReversedAt], [u10].[PublicId], [u10].[Username], [u10].[DisplayName], [s].[RejectedAt], (
            SELECT COALESCE(SUM([s4].[BaseQty]), 0.0)
            FROM [StockDocumentLine] AS [s4]
            WHERE [s4].[REC_DELETED] = CAST(0 AS bit) AND [s].[Id] = [s4].[DocumentId]), (
            SELECT COALESCE(SUM([s5].[Amount]), 0.0)
            FROM [StockDocumentLine] AS [s5]
            WHERE [s5].[REC_DELETED] = CAST(0 AS bit) AND [s].[Id] = [s5].[DocumentId]), [s].[Id], [w0].[Id], [p0].[Id], [u0].[Id], [u2].[Id], [u4].[Id], [u6].[Id], [u8].[Id], [u10].[Id], [p2].[Id], [s1].[Id], [s3].[Id], [s8].[PublicId], [s8].[Sku], [s8].[Name], [s8].[Qty], [s8].[PublicId0], [s8].[Code], [s8].[BaseQty], [s8].[c], [s8].[c0], [s8].[Amount], [s8].[CostFromAverage], [s8].[Remark], [s8].[ProductId], [s8].[PurchaseOrderLineNo], [s8].[SalesOrderLineNo], [s8].[ReturnOfLineNo], [s8].[Id], [s8].[Id0], [s8].[Id1], [s].[ROW_VERSION], [s].[WarehouseId], [s].[CreatedBy], [s].[SubmittedBy], CASE
            WHEN [p2].[Id] IS NOT NULL THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
        END, [p2].[PublicId], [p2].[No], CASE
            WHEN [s1].[Id] IS NOT NULL THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
        END, [s1].[PublicId], [s1].[No], CASE
            WHEN [s3].[Id] IS NOT NULL THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
        END, [s3].[PublicId], [s3].[No], CASE
            WHEN [s].[Status] = 3 AND EXISTS (
                SELECT 1
                FROM [StockDocument] AS [s7]
                WHERE [s7].[REC_DELETED] = CAST(0 AS bit) AND [s].[Id] = [s7].[ReturnOfDocumentId] AND [s7].[Status] = 3) THEN CAST(1 AS bit)
            ELSE CAST(0 AS bit)
        END
        FROM [StockDocument] AS [s]
        INNER JOIN (
            SELECT [w].[Id], [w].[Name], [w].[PublicId]
            FROM [Warehouse] AS [w]
            WHERE [w].[REC_DELETED] = CAST(0 AS bit)
        ) AS [w0] ON [s].[WarehouseId] = [w0].[Id]
        LEFT JOIN (
            SELECT [p].[Id], [p].[Name], [p].[PublicId]
            FROM [Partner] AS [p]
            WHERE [p].[REC_DELETED] = CAST(0 AS bit)
        ) AS [p0] ON [s].[PartnerId] = [p0].[Id]
        INNER JOIN (
            SELECT [u].[Id], [u].[DisplayName], [u].[PublicId], [u].[Username]
            FROM [User] AS [u]
            WHERE [u].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u0] ON [s].[CreatedBy] = [u0].[Id]
        LEFT JOIN (
            SELECT [u1].[Id], [u1].[DisplayName], [u1].[PublicId], [u1].[Username]
            FROM [User] AS [u1]
            WHERE [u1].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u2] ON [s].[SubmittedBy] = [u2].[Id]
        LEFT JOIN (
            SELECT [u3].[Id], [u3].[DisplayName], [u3].[Username]
            FROM [User] AS [u3]
            WHERE [u3].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u4] ON [s].[ApprovedBy] = [u4].[Id]
        LEFT JOIN (
            SELECT [u5].[Id], [u5].[DisplayName], [u5].[Username]
            FROM [User] AS [u5]
            WHERE [u5].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u6] ON [s].[PostedBy] = [u6].[Id]
        LEFT JOIN (
            SELECT [u7].[Id], [u7].[DisplayName], [u7].[Username]
            FROM [User] AS [u7]
            WHERE [u7].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u8] ON [s].[ReversedBy] = [u8].[Id]
        LEFT JOIN (
            SELECT [u9].[Id], [u9].[DisplayName], [u9].[PublicId], [u9].[Username]
            FROM [User] AS [u9]
            WHERE [u9].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u10] ON [s].[RejectedBy] = [u10].[Id]
        LEFT JOIN (
            SELECT [p1].[Id], [p1].[No], [p1].[PublicId]
            FROM [PurchaseOrder] AS [p1]
            WHERE [p1].[REC_DELETED] = CAST(0 AS bit)
        ) AS [p2] ON [s].[PurchaseOrderId] = [p2].[Id]
        LEFT JOIN (
            SELECT [s0].[Id], [s0].[No], [s0].[PublicId]
            FROM [SalesOrder] AS [s0]
            WHERE [s0].[REC_DELETED] = CAST(0 AS bit)
        ) AS [s1] ON [s].[SalesOrderId] = [s1].[Id]
        LEFT JOIN (
            SELECT [s2].[Id], [s2].[No], [s2].[PublicId]
            FROM [StockDocument] AS [s2]
            WHERE [s2].[REC_DELETED] = CAST(0 AS bit)
        ) AS [s3] ON [s].[ReturnOfDocumentId] = [s3].[Id]
        LEFT JOIN (
            SELECT [p4].[PublicId], [p4].[Sku], [p4].[Name], [s6].[Qty], [u12].[PublicId] AS [PublicId0], [u12].[Code], [s6].[BaseQty], CASE
                WHEN [s6].[CostFromAverage] = CAST(1 AS bit) THEN NULL
                ELSE [s6].[EnteredUnitCost]
            END AS [c], ROUND([s6].[UnitCost], 4) AS [c0], [s6].[Amount], [s6].[CostFromAverage], [s6].[Remark], [s6].[ProductId], [s6].[PurchaseOrderLineNo], [s6].[SalesOrderLineNo], [s6].[ReturnOfLineNo], [s6].[Id], [p4].[Id] AS [Id0], [u12].[Id] AS [Id1], [s6].[DocumentId]
            FROM [StockDocumentLine] AS [s6]
            INNER JOIN (
                SELECT [p3].[Id], [p3].[Name], [p3].[PublicId], [p3].[Sku]
                FROM [Product] AS [p3]
                WHERE [p3].[REC_DELETED] = CAST(0 AS bit)
            ) AS [p4] ON [s6].[ProductId] = [p4].[Id]
            INNER JOIN (
                SELECT [u11].[Id], [u11].[Code], [u11].[PublicId]
                FROM [Uom] AS [u11]
                WHERE [u11].[REC_DELETED] = CAST(0 AS bit)
            ) AS [u12] ON [s6].[UomId] = [u12].[Id]
            WHERE [s6].[REC_DELETED] = CAST(0 AS bit)
        ) AS [s8] ON [s].[Id] = [s8].[DocumentId]
        WHERE [s].[REC_DELETED] = CAST(0 AS bit) AND [s].[PublicId] = @p
        ORDER BY [s].[Id], [w0].[Id], [p0].[Id], [u0].[Id], [u2].[Id], [u4].[Id], [u6].[Id], [u8].[Id], [u10].[Id], [p2].[Id], [s1].[Id], [s3].[Id], [s8].[Id], [s8].[Id0]
        """.ReplaceLineEndings("\n");
}
