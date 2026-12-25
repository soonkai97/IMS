using System.Net;
using Ims.Api.Tests.Harness;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-23, through the API: for each aggregate whose token covers its children, a save that adds, changes or removes only children hands out a new ETag, refuses the old one, stamps the root's
/// REC_REVISOR and REC_REVDATE, and writes the audit rows it always wrote (no row for the touched root). Green on <c>main</c> with the five separate rules, before they became one.
/// </summary>
[Collection(ApiCollection.Name)]
public class ChildOnlyEditMovesTheTokenTests(ApiFixture fixture) : IAsyncLifetime
{
    private RootsWithChildren _roots = null!;

    public async Task InitializeAsync() => _roots = await RootsWithChildren.CreateAsync(fixture);

    public Task DisposeAsync() => RootsWithChildren.ResetAsync(fixture);

    /// <summary>Every kind with every edit, and the audit rows of that save as "EntityType action" (one for each row, sorted).</summary>
    public static TheoryData<RootKind, ChildEdit, string> Edits() => new()
    {
        { RootKind.StockDocument, ChildEdit.Add, "" }, // a draft edit writes no audit row
        { RootKind.StockDocument, ChildEdit.Change, "" },
        { RootKind.StockDocument, ChildEdit.Remove, "" },
        { RootKind.PurchaseOrder, ChildEdit.Add, "PurchaseOrder purchase-order.updated" },
        { RootKind.PurchaseOrder, ChildEdit.Change, "PurchaseOrder purchase-order.updated" },
        { RootKind.PurchaseOrder, ChildEdit.Remove, "PurchaseOrder purchase-order.updated" },
        { RootKind.SalesOrder, ChildEdit.Add, "SalesOrder sales-order.updated" },
        { RootKind.SalesOrder, ChildEdit.Change, "SalesOrder sales-order.updated" },
        { RootKind.SalesOrder, ChildEdit.Remove, "SalesOrder sales-order.updated" },
        { RootKind.PriceList, ChildEdit.Add, "PriceList price-list.updated" },
        { RootKind.PriceList, ChildEdit.Change, "PriceList price-list.updated" },
        { RootKind.PriceList, ChildEdit.Remove, "PriceList price-list.updated" },
        { RootKind.Role, ChildEdit.Add, "Role role.permissions-changed, RolePermission created" },
        { RootKind.Role, ChildEdit.Change, "Role role.permissions-changed, RolePermission created, RolePermission deleted" },
        { RootKind.Role, ChildEdit.Remove, "Role role.permissions-changed, RolePermission deleted" },
        { RootKind.Product, ChildEdit.Add, "ProductBarcode created" },
        { RootKind.Product, ChildEdit.Change, "ProductBarcode created, ProductBarcode deleted" },
        { RootKind.Product, ChildEdit.Remove, "ProductBarcode deleted" },
    };

    private Task<int> AdminIdAsync() => fixture.Database.ScalarAsync<int>("SELECT Id FROM [User] WHERE Username = @u", ("@u", TestUsers.UsernameOf(Roles.Admin)));

    private async Task<List<string>> AuditRowsAfterAsync(long lastId)
    {
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EntityType + N' ' + Action FROM AuditLogs WHERE Id > @id";
        command.Parameters.AddWithValue("@id", lastId);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task An_edit_of_the_children_alone_moves_the_token_refuses_the_old_one_and_stamps_the_root(RootKind kind, ChildEdit edit, string auditRows)
    {
        var (id, token) = await _roots.NewAsync(kind);
        var lastAudit = await fixture.Database.ScalarAsync<long>("SELECT ISNULL(MAX(Id), 0) FROM AuditLogs");
        var start = DateTime.UtcNow;

        var saved = (await _roots.EditAsync(kind, id, edit, token)).ShouldBeOk();

        var moved = saved.Header("ETag")!.Trim('"');
        Assert.NotEqual(token, moved);
        Assert.Equal($"\"{moved}\"", (await _roots.GetAsync(kind, id)).Header("ETag"));
        Assert.Equal(auditRows, string.Join(", ", await AuditRowsAfterAsync(lastAudit)));
        Assert.Equal(await AdminIdAsync(), await fixture.Database.ScalarAsync<int?>($"SELECT REC_REVISOR FROM [{kind}] WHERE PublicId = @id", ("@id", id)));
        Assert.InRange((await fixture.Database.ScalarAsync<DateTime?>($"SELECT REC_REVDATE FROM [{kind}] WHERE PublicId = @id", ("@id", id)))!.Value, start, DateTime.UtcNow);

        (await _roots.EditAsync(kind, id, ChildEdit.Add, token)).ShouldBeProblem(HttpStatusCode.Conflict); // the token held before the edit is stale now
        Assert.Equal($"\"{moved}\"", (await _roots.GetAsync(kind, id)).Header("ETag"));                     // and the refused save changed nothing
    }

    /// <summary>
    /// The children sent again as they are. A price list keeps its rows, a role its grants and a product its barcodes, so nothing is saved. An order or a document replaces its lines with new rows whatever is sent, so the
    /// save is a change and its token moves.
    /// </summary>
    [Theory]
    [InlineData(RootKind.StockDocument, true)]
    [InlineData(RootKind.PurchaseOrder, true)]
    [InlineData(RootKind.SalesOrder, true)]
    [InlineData(RootKind.PriceList, false)]
    [InlineData(RootKind.Role, false)]
    [InlineData(RootKind.Product, false)]
    public async Task Sending_the_same_children_again_moves_the_token_only_where_the_rows_are_replaced(RootKind kind, bool moves)
    {
        var (id, token) = await _roots.NewAsync(kind);

        var saved = (await _roots.ResendAsync(kind, id, token)).ShouldBeOk();

        Assert.Equal(moves, saved.Header("ETag") != $"\"{token}\"");
    }
}
