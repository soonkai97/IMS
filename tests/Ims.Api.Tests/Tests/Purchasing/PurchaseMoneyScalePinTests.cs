using System.Text.Json;
using System.Text.RegularExpressions;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Application.Features.Documents;
using Ims.Application.Features.Purchasing;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Api.Tests.Tests.Purchasing;

/// <summary>
/// DDD-20 (purchasing), a characterization pinned on <c>main</c> BEFORE <c>PurchaseOrderLine.UnitPrice</c> is touched: the text of every purchase price that leaves the system, for a price entered with no decimals,
/// one decimal, two decimals and a cent. A <c>Money</c> always has two places, so the column may adopt it only if no text ever shows the scale the price was ENTERED with. The places a price could be read from
/// are: the response of a save and of a read (the database, two places), the receipt that takes the order's price (<c>CreateReceiptFromPurchaseOrderHandler</c> and a linked receipt save that types no cost,
/// <c>DocumentLineBuilder</c>), and the audit rows of the order and of the receipt. The expected texts are what <c>main</c> prints.
/// </summary>
[Collection(ApiCollection.Name)]
public class PurchaseMoneyScalePinTests(ApiFixture fixture) : IAsyncLifetime
{
    private PurchasingScenario _p = null!;

    public async Task InitializeAsync() => _p = await PurchasingScenario.CreateAsync(fixture);

    public Task DisposeAsync() => PurchasingScenario.ResetAsync(fixture);

    private static readonly decimal[] Entered = [12m, 12.5m, 12.50m, 0.01m];
    private static readonly string[] AsStored = ["12.00", "12.50", "12.50", "0.01"];

    /// <summary>The raw JSON text of each property of that name, in document order (a number keeps the scale it is written with).</summary>
    private static List<string> Raw(string body, string property)
    {
        var found = new List<string>();
        using var document = JsonDocument.Parse(body);
        Walk(document.RootElement);
        return found;

        void Walk(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                    {
                        if (p.Name == property) found.Add(p.Value.GetRawText());
                        Walk(p.Value);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in e.EnumerateArray()) Walk(item);
                    break;
            }
        }
    }

    private async Task<List<Guid>> ProductsAsync(int count)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++) ids.Add((await _p.NewProductAsync()).Id);
        return ids;
    }

    private PurchaseOrderBuilder Order(IReadOnlyList<Guid> products, IReadOnlyList<decimal> prices)
    {
        var order = new PurchaseOrderBuilder(_p.Warehouse, _p.Reference.SupplierId);
        for (var i = 0; i < prices.Count; i++) order.WithLine(products[i], 1m, prices[i]);
        return order;
    }

    // ----- purchase order lines: UnitPrice -----

    [Fact]
    public async Task An_order_prints_every_line_price_and_amount_as_the_column_holds_it_in_the_create_the_read_the_update_and_the_list_and_the_columns_hold_two_places()
    {
        var products = await ProductsAsync(Entered.Length);

        var created = await _p.Admin.PurchaseOrders.CreateAsync(Order(products, Entered).Build());
        var order = created.Data<PurchaseOrderDto>();

        Assert.Equal(AsStored, Raw(created.Body, "unitPrice"));
        Assert.Equal(AsStored, Raw(created.Body, "amount"));
        Assert.Equal(AsStored, Raw((await _p.Admin.PurchaseOrders.GetAsync(order.Id)).Body, "unitPrice"));
        Assert.Equal(AsStored, await LineColumnsAsync("UnitPrice", order.No));
        Assert.Equal(AsStored, await LineColumnsAsync("Amount", order.No));
        Assert.Contains("37.01", Raw((await _p.Admin.PurchaseOrders.ListAsync(supplierId: _p.Reference.SupplierId)).ShouldBeOk().Body, "totalAmount")); // other tests may leave orders of the supplier

        var saved = await _p.Admin.PurchaseOrders.UpdateAsync(order.Id, Order(products, [3m, 4.5m, 5.25m, 0m]).Build());
        Assert.Equal(["3.00", "4.50", "5.25", "0.00"], Raw(saved.ShouldBeOk().Body, "unitPrice"));
        Assert.Equal(["3.00", "4.50", "5.25", "0.00"], await LineColumnsAsync("UnitPrice", order.No));
    }

    // ----- the receipt that takes the order's price -----

    [Fact]
    public async Task The_receipt_made_from_an_order_takes_the_order_price_with_two_places_whatever_scale_it_was_entered_with_in_the_response_the_column_and_the_audit_row()
    {
        var products = await ProductsAsync(3);
        var order = await _p.ApprovedAsync((products[0], 1m, 12m, null), (products[1], 1m, 12.5m, null), (products[2], 1m, 12.50m, null));

        var made = await _p.Clerk.PurchaseOrders.CreateReceiptAsync(order.Id);
        var receipt = made.Data<DocumentDto>();

        Assert.Equal(["12.00", "12.50", "12.50"], Raw(made.Body, "unitCost"));
        Assert.Equal(["12.00", "12.50", "12.50"], await DocumentColumnsAsync("EnteredUnitCost", receipt.No));
        Assert.Equal(["12.00", "12.50", "12.50"], await DocumentColumnsAsync("Amount", receipt.No));
        await _p.Stock.SubmitAsync(_p.Clerk, receipt);
        // The Submitted row prints the sum of the lines as they were read back: 12.00 + 12.50 + 12.50.
        Assert.Equal("""{"Status":"Submitted","RequiresApproval":false,"IsLarge":false,"RequiresOverride":false,"Amount":37.00}""", await AfterAsync(AuditActions.DocumentSubmitted, receipt.No));
    }

    [Fact]
    public async Task A_linked_receipt_saved_without_a_typed_cost_takes_the_order_price_with_two_places()
    {
        var products = await ProductsAsync(3);
        var order = await _p.ApprovedAsync((products[0], 1m, 12m, null), (products[1], 1m, 12.5m, null), (products[2], 1m, 12.50m, null));
        var receipt = await _p.ReceiptFromAsync(order);

        var saved = await _p.Clerk.Documents.UpdateAsync(receipt.Id, PurchasingScenario.Save(receipt,
            PurchasingScenario.LineFor(products[0], 1m, 1), PurchasingScenario.LineFor(products[1], 1m, 2), PurchasingScenario.LineFor(products[2], 1m, 3)),
            (await _p.Stock.GetAsync(receipt.Id)).ConcurrencyToken);

        Assert.Equal(["12.00", "12.50", "12.50"], Raw(saved.ShouldBeOk().Body, "unitCost"));
        Assert.Equal(["12.00", "12.50", "12.50"], await DocumentColumnsAsync("EnteredUnitCost", receipt.No));
    }

    // ----- helpers -----

    private async Task<string> AfterAsync(string action, string entityId)
    {
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TOP (1) [After] FROM AuditLogs WHERE Action = @a AND EntityId = @id ORDER BY Id";
        command.Parameters.AddWithValue("@a", action);
        command.Parameters.AddWithValue("@id", entityId);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task<List<string>> ColumnAsync(string sql, string no)
    {
        var values = new List<string>();
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@no", no);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }

    /// <summary>The column of the lines of one order in line order, as SQL Server prints it.</summary>
    private Task<List<string>> LineColumnsAsync(string column, string orderNo) =>
        ColumnAsync($"SELECT CONVERT(varchar(40), l.[{column}]) FROM PurchaseOrderLine l JOIN PurchaseOrder o ON o.Id = l.PurchaseOrderId WHERE o.No = @no AND l.REC_DELETED = 0 ORDER BY l.[LineNo]", orderNo);

    /// <summary>The column of the lines of one document in line order, as SQL Server prints it.</summary>
    private Task<List<string>> DocumentColumnsAsync(string column, string documentNo) =>
        ColumnAsync($"SELECT CONVERT(varchar(40), l.[{column}]) FROM StockDocumentLine l JOIN StockDocument d ON d.Id = l.DocumentId WHERE d.No = @no AND l.REC_DELETED = 0 ORDER BY l.Id", documentNo);
}
