using System.Text.Json;
using System.Text.RegularExpressions;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Application.Features.Sales;
using Ims.Domain;

namespace Ims.Api.Tests.Tests.Sales;

/// <summary>
/// DDD-20 (sales), a characterization pinned on <c>main</c> BEFORE <c>PriceListItem.ListPrice</c> and <c>SalesOrderLine.SellingPrice</c> are touched: the text of every price that leaves the system, for a
/// price entered with no decimals, one decimal, two decimals and zero. A <c>Money</c> always has two places, so the only way a price column may adopt it is if no text ever shows the scale it was ENTERED with.
/// Three places could show it: the response of a save (read back from the database, so two places), the price-changed audit row (written from the line in memory), and the price-list words. This file says which
/// do and which do not; the expected texts are what <c>main</c> prints.
/// <para>What is pinned: the raw JSON token of each price in the response of a create, an update and a read; the column as SQL Server prints it; the price-changed audit row's raw numbers; the price lookup.</para>
/// </summary>
[Collection(ApiCollection.Name)]
public class SalesMoneyScalePinTests(ApiFixture fixture) : IAsyncLifetime
{
    private SalesScenario _s = null!;

    public async Task InitializeAsync() => _s = await SalesScenario.CreateAsync(fixture);

    public Task DisposeAsync() => SalesScenario.ResetAsync(fixture);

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

    private static readonly decimal[] Entered = [12m, 12.5m, 12.50m, 0.01m];

    private async Task<List<Guid>> ProductsAsync(int count)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++) ids.Add((await _s.NewProductAsync()).Id);
        return ids;
    }

    // ----- price list items: ListPrice -----

    [Fact]
    public async Task A_price_list_prints_every_price_with_two_places_whatever_scale_it_was_entered_with_in_the_create_the_read_and_the_update_and_the_column_holds_two_places()
    {
        var products = await ProductsAsync(Entered.Length);
        var list = _s.List().Default();
        for (var i = 0; i < Entered.Length; i++) list.WithItem(products[i], Entered[i]);

        var created = await _s.Admin.PriceLists.CreateAsync(list.Build());
        var id = created.Data<PriceListDto>().Id;

        // The order of the items is by product name, which the test does not control: compare as a set.
        Assert.Equal(["0.01", "12.00", "12.50", "12.50"], Raw(created.Body, "price").Order().ToList());
        Assert.Equal(["0.01", "12.00", "12.50", "12.50"], Raw((await _s.Admin.PriceLists.GetAsync(id)).Body, "price").Order().ToList());
        Assert.Equal(["0.01", "12.00", "12.50", "12.50"], await ColumnsAsync("PriceListItem", "ListPrice", "ProductId", products));

        // A save that reprices two items and keeps two: 12 becomes 7.5, 0.01 becomes 3, the others are kept.
        var update = _s.List().Default();
        update.WithItem(products[0], 7.5m).WithItem(products[1], 12.5m).WithItem(products[2], 12.50m).WithItem(products[3], 3m);
        var updated = await _s.Admin.PriceLists.UpdateAsync(id, update.Build());

        Assert.Equal(["12.50", "12.50", "3.00", "7.50"], Raw(updated.ShouldBeOk().Body, "price").Order().ToList());
        Assert.Equal(["12.50", "12.50", "3.00", "7.50"], await ColumnsAsync("PriceListItem", "ListPrice", "ProductId", products));
    }

    [Fact]
    public async Task The_price_lookup_answers_with_the_price_as_the_column_holds_it()
    {
        var customer = await _s.NewPartnerAsync();
        var product = await _s.NewProductAsync();
        await _s.NewListAsync(_s.List().Default().WithItem(product.Id, 12.5m));

        var body = (await _s.Admin.PriceLists.LookupAsync(customer.Id, product.Id)).ShouldBeOk().Body;

        Assert.Equal(["12.50"], Raw(body, "price"));
    }

    // ----- sales order lines: SellingPrice -----

    private SalesOrderBuilder Order(Guid customer, IReadOnlyList<Guid> products, IReadOnlyList<decimal> prices)
    {
        var order = new SalesOrderBuilder(_s.Warehouse, customer);
        for (var i = 0; i < prices.Count; i++) order.WithLine(products[i], 1m, prices[i]);
        return order;
    }

    [Fact]
    public async Task An_order_prints_every_line_price_and_amount_as_the_column_holds_it_in_the_create_the_read_the_update_and_the_list_and_the_columns_hold_two_places()
    {
        var customer = await _s.NewPartnerAsync();
        var products = await ProductsAsync(Entered.Length);

        var created = await _s.Admin.SalesOrders.CreateAsync(Order(customer.Id, products, Entered).Build());
        var order = created.Data<SalesOrderDto>();

        // The lines come back in the order they were entered.
        Assert.Equal(["12.00", "12.50", "12.50", "0.01"], Raw(created.Body, "unitPrice"));
        Assert.Equal(["12.00", "12.50", "12.50", "0.01"], Raw(created.Body, "amount"));
        Assert.Equal(["12.00", "12.50", "12.50", "0.01"], Raw((await _s.Admin.SalesOrders.GetAsync(order.Id)).Body, "unitPrice"));
        Assert.Equal(["12.00", "12.50", "12.50", "0.01"], await LineColumnsAsync("SellingPrice", order.No));
        Assert.Equal(["12.00", "12.50", "12.50", "0.01"], await LineColumnsAsync("SellingAmount", order.No));

        var listed = (await _s.Admin.SalesOrders.ListAsync(customerId: customer.Id)).ShouldBeOk().Body;
        Assert.Equal(["37.01"], Raw(listed, "totalAmount"));

        var saved = await _s.Admin.SalesOrders.UpdateAsync(order.Id, Order(customer.Id, products, [3m, 4.5m, 5.25m, 0m]).Build());
        Assert.Equal(["3.00", "4.50", "5.25", "0.00"], Raw(saved.ShouldBeOk().Body, "unitPrice"));
        Assert.Equal(["3.00", "4.50", "5.25", "0.00"], await LineColumnsAsync("SellingPrice", order.No));
    }

    [Fact]
    public async Task The_price_changed_row_prints_the_listed_price_with_two_places_and_the_entered_price_in_the_scale_it_was_entered_with()
    {
        var customer = await _s.NewPartnerAsync();
        var products = await ProductsAsync(Entered.Length);
        var list = _s.List().Default();
        foreach (var product in products) list.WithItem(product, 99m);
        await _s.NewListAsync(list);

        var order = (await _s.Admin.SalesOrders.CreateAsync(Order(customer.Id, products, Entered).Build())).Data<SalesOrderDto>();

        var rows = await fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM AuditLogs WHERE Action = @a AND EntityId = @no", ("@a", AuditActions.SalesOrderPriceChanged), ("@no", order.No));
        Assert.Equal(Entered.Length, rows);
        var after = await AfterTextsAsync(order.No);
        Assert.Equal(["12", "12.5", "12.50", "0.01"], after.Select(a => Number(a, "EnteredPrice")).ToList());
        Assert.All(after, a => Assert.Equal("99.00", Number(a, "ListedPrice")));
    }

    // ----- helpers -----

    private static string Number(string json, string key) => Regex.Match(json, $@"""{key}"":(-?[0-9.]+)").Groups[1].Value;

    private async Task<List<string>> AfterTextsAsync(string orderNo)
    {
        var texts = new List<string>();
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT [After] FROM AuditLogs WHERE Action = @a AND EntityId = @no ORDER BY Id";
        command.Parameters.AddWithValue("@a", AuditActions.SalesOrderPriceChanged);
        command.Parameters.AddWithValue("@no", orderNo);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) texts.Add(reader.GetString(0));
        return texts;
    }

    /// <summary>The column of the items of the given products, as SQL Server prints it, sorted.</summary>
    private async Task<List<string>> ColumnsAsync(string table, string column, string keyColumn, IReadOnlyList<Guid> products)
    {
        var values = new List<string>();
        foreach (var product in products)
            values.Add(await fixture.Database.ScalarAsync<string>($"SELECT CONVERT(varchar(40), t.[{column}]) FROM [{table}] t JOIN Product p ON p.Id = t.[{keyColumn}] WHERE p.PublicId = @p", ("@p", product)));
        return values.Order().ToList();
    }

    /// <summary>The column of the lines of one order in line order, as SQL Server prints it.</summary>
    private async Task<List<string>> LineColumnsAsync(string column, string orderNo)
    {
        var values = new List<string>();
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT CONVERT(varchar(40), l.[{column}]) FROM SalesOrderLine l JOIN SalesOrder o ON o.Id = l.SalesOrderId WHERE o.No = @no AND l.REC_DELETED = 0 ORDER BY l.[LineNo]";
        command.Parameters.AddWithValue("@no", orderNo);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }
}
