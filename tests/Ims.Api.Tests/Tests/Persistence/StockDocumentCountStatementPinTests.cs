using Ims.Api.Tests.Clients;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-22: the COUNT statement of the documents list with a text search, as the real host sends it (the real handler, the real <c>EfDocumentTextMatcher</c> and the real repository; the text the database receives).
/// <see cref="StockDocumentStatementPinTests"/> pins the page and the document read without a database; this one runs the count end to end because a count is a scalar and cannot be printed without running it. The search
/// text matches no partner on purpose, so the partner list is empty and the statement does not depend on the data of the run.
/// </summary>
[Collection(ApiCollection.Name)]
public class StockDocumentCountStatementPinTests(ApiFixture fixture)
{
    [Fact]
    public async Task The_statement_that_counts_the_documents_of_a_text_search_is_pinned()
    {
        var log = new CommandTextLog();
        using var host = fixture.CreateHost(b => b.ConfigureServices(services => services.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(log))));
        var admin = ApiFixture.CreateClient(host);
        admin.AccessToken = (await fixture.AsAsync(Roles.Admin)).AccessToken;

        (await admin.GetAsync("/api/documents?pageSize=1&search=" + Uri.EscapeDataString("ddd22 no partner has this name"))).ShouldBeOk();

        Assert.Equal(CountExpected.ReplaceLineEndings("\n"), Assert.Single(log.Containing("COUNT(*)")).ReplaceLineEndings("\n")); // the text the database received, whichever line ending the file has
    }

    private const string CountExpected = """
        SELECT COUNT(*)
        FROM [StockDocument] AS [s]
        WHERE [s].[REC_DELETED] = CAST(0 AS bit) AND (LOWER([s].[No]) COLLATE Latin1_General_100_BIN2 LIKE @lowered_contains ESCAPE N'\' OR ([s].[Remark] IS NOT NULL AND LOWER([s].[Remark]) COLLATE Latin1_General_100_BIN2 LIKE @lowered_contains0 ESCAPE N'\'))
        """;
}
