using Ardalis.Specification.EntityFrameworkCore;
using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Application.Features.Catalog;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-19: <c>UomConversion.Factor</c> becomes a <c>ConversionFactor</c> behind a value converter. The product read (<see cref="ProductDtoSpec"/>) projects the factor inside a nested collection, so the
/// statement EF sends is pinned here, on <c>main</c> first: it must stay the same text with the converter (the SQL does not change, only the client reads a value object and takes its member).
/// The concurrency token added one column to it, <c>ROW_VERSION</c>, and nothing else.
/// No database is opened: the statement is only built.
/// </summary>
public class ProductReadStatementPinTests
{
    private static readonly string Expected = """
        DECLARE @p uniqueIdentifier;

        SELECT [p].[PublicId], [p].[Sku], [p].[Name], [c0].[PublicId], [c0].[Name], [u0].[PublicId], [u0].[Code], [p].[SafetyStock], [p].[IsActive], [p].[Id], [c0].[Id], [u0].[Id], [p1].[Barcode], [p1].[Id], [s].[PublicId], [s].[PublicId0], [s].[Factor], [s].[Id], [s].[Id0], [s].[Id1], [p].[ROW_VERSION]
        FROM [Product] AS [p]
        LEFT JOIN (
            SELECT [c].[Id], [c].[Name], [c].[PublicId]
            FROM [Category] AS [c]
            WHERE [c].[REC_DELETED] = CAST(0 AS bit)
        ) AS [c0] ON [p].[CategoryId] = [c0].[Id]
        INNER JOIN (
            SELECT [u].[Id], [u].[Code], [u].[PublicId]
            FROM [Uom] AS [u]
            WHERE [u].[REC_DELETED] = CAST(0 AS bit)
        ) AS [u0] ON [p].[BaseUomId] = [u0].[Id]
        LEFT JOIN (
            SELECT [p0].[Barcode], [p0].[Id], [p0].[ProductId]
            FROM [ProductBarcode] AS [p0]
            WHERE [p0].[REC_DELETED] = CAST(0 AS bit)
        ) AS [p1] ON [p].[Id] = [p1].[ProductId]
        LEFT JOIN (
            SELECT [u3].[PublicId], [u5].[PublicId] AS [PublicId0], [u1].[Factor], [u1].[Id], [u3].[Id] AS [Id0], [u5].[Id] AS [Id1], [u1].[ProductId]
            FROM [UomConversion] AS [u1]
            INNER JOIN (
                SELECT [u2].[Id], [u2].[PublicId]
                FROM [Uom] AS [u2]
                WHERE [u2].[REC_DELETED] = CAST(0 AS bit)
            ) AS [u3] ON [u1].[FromUomId] = [u3].[Id]
            INNER JOIN (
                SELECT [u4].[Id], [u4].[PublicId]
                FROM [Uom] AS [u4]
                WHERE [u4].[REC_DELETED] = CAST(0 AS bit)
            ) AS [u5] ON [u1].[ToUomId] = [u5].[Id]
            WHERE [u1].[REC_DELETED] = CAST(0 AS bit)
        ) AS [s] ON [p].[Id] = [s].[ProductId]
        WHERE [p].[REC_DELETED] = CAST(0 AS bit) AND [p].[PublicId] = @p
        ORDER BY [p].[Id], [c0].[Id], [u0].[Id], [p1].[Id], [s].[Id], [s].[Id0]
        """.ReplaceLineEndings("\n");

    [Fact]
    public void The_statement_that_reads_a_product_with_its_conversions_is_pinned()
    {
        using var db = SpikeContext.Production(@"Server=.;Database=NeverOpened");
        var query = SpecificationEvaluator.Default.GetQuery(db.Set<Ims.Domain.Product>(), new ProductDtoSpec(Guid.Empty));

        Assert.Equal(Expected, ModelFacts.Statement(query));
    }
}
