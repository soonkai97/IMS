using System.Net;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Clients;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Application.Features.Catalog;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Api.Tests.Tests.MasterData;

/// <summary>
/// Two people edit one product: a save needs the token its editor opened (428 without, 409 when stale), whatever the other person changed: a field, only a barcode or only a conversion. Two saves that
/// both pass the check and then meet in the database end the same way, through the ROW_VERSION. Real SQL Server.
/// </summary>
[Collection(ApiCollection.Name)]
public class ProductConcurrencyTests(ApiFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private ApiClient _admin = null!;
    private ProductDto _product = null!;
    private string _token = "";

    private ReferenceData Ref => fixture.Reference;

    public async Task InitializeAsync()
    {
        _admin = await fixture.AsAsync(Roles.Admin);
        var created = await _admin.Products.CreateAsync(new ProductBuilder(Ref).WithBarcodes(Unique.Barcode()).WithConversion(Ref.CartonUnitId, 12m).Build());
        _product = created.Data<ProductDto>();
        _token = TokenOf(created);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public enum Edit { Name, Barcode, Conversion }

    /// <summary>Every kind of edit by the other person against every kind of mine.</summary>
    public static TheoryData<Edit, Edit> EveryPairOfEdits()
    {
        var pairs = new TheoryData<Edit, Edit>();
        foreach (var theirs in Enum.GetValues<Edit>())
            foreach (var mine in Enum.GetValues<Edit>()) pairs.Add(theirs, mine);
        return pairs;
    }

    private static string TokenOf(ApiResponse response) => response.Header("ETag")?.Trim('"') ?? "none";

    private ProductBuilder Opened => ProductBuilder.From(Ref, _product);

    /// <summary>The product as it was opened with one thing changed.</summary>
    private ProductSaveRequest Edited(Edit edit) => edit switch
    {
        Edit.Name => Opened.WithName(Unique.Name("Renamed")).Build(),
        Edit.Barcode => Opened.WithBarcodes(Unique.Barcode()).Build(),
        _ => Opened.Build() with { Conversions = [new UomConversionDto(Ref.CartonUnitId, _product.BaseUomId, 24m)] }
    };

    private async Task<string> StateAsync() => (await _admin.Products.GetAsync(_product.Id)).ShouldBeOk().Body;

    private static string? CodeOf(ApiResponse response) => response.ShouldBeProblem(HttpStatusCode.Conflict).Code;

    [Fact]
    public async Task Create_read_and_save_hand_out_the_token_in_the_body_and_as_the_etag()
    {
        var read = await _admin.Products.GetAsync(_product.Id);
        var saved = (await _admin.Products.UpdateAsync(_product.Id, Edited(Edit.Name), _token)).ShouldBeOk();
        var after = await _admin.Products.GetAsync(_product.Id);

        Assert.Equal(22, _token.Length); // 16 bytes of the keyed hash, not the 8 of the row version
        Assert.Equal(_token, TokenOf(read));
        Assert.NotEqual(_token, TokenOf(saved));
        Assert.Equal(TokenOf(saved), TokenOf(after));
        Assert.All(new[] { read, saved, after }, r => Assert.Equal(TokenOf(r), r.Json().RootElement.GetProperty("concurrencyToken").GetString()));
        Assert.DoesNotContain("rowVersion", read.Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_list_row_and_a_lookup_carry_the_token_of_the_product()
    {
        using var list = (await _admin.Products.ListAsync(search: _product.Sku)).ShouldBeOk().Json();
        using var bySku = (await _admin.Products.LookupAsync(_product.Sku)).ShouldBeOk().Json();
        using var byBarcode = (await _admin.Products.LookupAsync(_product.Barcodes[0])).ShouldBeOk().Json();

        Assert.Equal(_token, list.RootElement.GetProperty("items")[0].GetProperty("concurrencyToken").GetString());
        Assert.Equal(_token, bySku.RootElement.GetProperty("product").GetProperty("concurrencyToken").GetString());
        Assert.Equal(_token, byBarcode.RootElement.GetProperty("product").GetProperty("concurrencyToken").GetString());
    }

    [Fact]
    public async Task A_save_without_if_match_or_with_any_version_is_428_and_changes_nothing()
    {
        var before = await StateAsync();

        var missing = (await _admin.Products.UpdateWithoutIfMatchAsync(_product.Id, Edited(Edit.Name))).ShouldBeProblem(HttpStatusCode.PreconditionRequired);
        var any = (await _admin.Products.UpdateAsync(_product.Id, Edited(Edit.Name), "*")).ShouldBeProblem(HttpStatusCode.PreconditionRequired);

        Assert.Equal((ProblemCodes.IfMatchRequired, ProblemCodes.IfMatchRequired), (missing.Code, any.Code));
        Assert.Equal(before, await StateAsync());
    }

    [Theory]
    [MemberData(nameof(EveryPairOfEdits))]
    public async Task A_save_from_an_older_copy_is_409_and_keeps_what_the_other_person_saved(Edit theirs, Edit mine)
    {
        (await _admin.Products.UpdateAsync(_product.Id, Edited(theirs), _token)).ShouldBeOk();
        var saved = await StateAsync();

        var refused = await _admin.Products.UpdateAsync(_product.Id, Edited(mine), _token);

        Assert.Equal(ProblemCodes.DocumentChanged, CodeOf(refused));
        Assert.Equal(Messages.DocumentChangedByAnother(_product.Sku), refused.ShouldBeProblem(HttpStatusCode.Conflict).Detail);
        using var body = refused.Json();
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("changedBy").GetString()));
        Assert.Equal(saved, await StateAsync());
    }

    [Fact]
    public async Task A_garbled_token_and_the_token_of_another_product_are_stale_ones()
    {
        var other = await _admin.Products.CreateAsync(new ProductBuilder(Ref).Build());

        Assert.Equal(ProblemCodes.DocumentChanged, CodeOf(await _admin.Products.UpdateAsync(_product.Id, Edited(Edit.Name), "not-a-token")));
        Assert.Equal(ProblemCodes.DocumentChanged, CodeOf(await _admin.Products.UpdateAsync(_product.Id, Edited(Edit.Name), TokenOf(other))));
    }

    [Fact]
    public async Task An_identical_save_keeps_the_token_so_the_other_editor_is_not_warned()
    {
        var same = (await _admin.Products.UpdateAsync(_product.Id, Opened.Build(), _token)).ShouldBeOk();

        Assert.Equal(_token, TokenOf(same));
        (await _admin.Products.UpdateAsync(_product.Id, Edited(Edit.Barcode), _token)).ShouldBeOk();
    }

    [Fact]
    public async Task A_stale_copy_is_told_as_stale_before_a_taken_sku_is_looked_at()
    {
        var other = await new ProductBuilder(Ref).CreateAsync(_admin);
        (await _admin.Products.UpdateAsync(_product.Id, Edited(Edit.Barcode), _token)).ShouldBeOk();

        Assert.Equal(ProblemCodes.DocumentChanged, CodeOf(await _admin.Products.UpdateAsync(_product.Id, Opened.WithSku(other.Sku).Build(), _token)));
    }

    [Fact]
    public async Task An_import_needs_no_token_and_makes_an_open_editor_stale()
    {
        var file = Xlsx.Create("Products", ["SKU", "Name", "Category", "Unit", "SafetyStock", "Barcodes"], [_product.Sku, _product.Name, "General", "PCS", 0, Unique.Barcode()]);

        (await _admin.Import.ProductsAsync(file, commit: true)).ShouldBeOk();

        Assert.Equal(ProblemCodes.DocumentChanged, CodeOf(await _admin.Products.UpdateAsync(_product.Id, Edited(Edit.Conversion), _token)));
    }

    /// <summary>
    /// The race itself. The test holds an update lock on the product row: both saves read the product (readers do not wait), pass the check with the same good token and then stand in line to write. Only
    /// when both wait is the row let go, so neither can have seen the other's save. (The lock reads Name so that it is on the row itself and not on the index of the public id.)
    /// </summary>
    [Theory]
    [InlineData(Edit.Name, Edit.Name)]
    [InlineData(Edit.Barcode, Edit.Barcode)]
    [InlineData(Edit.Conversion, Edit.Conversion)]
    [InlineData(Edit.Barcode, Edit.Conversion)]
    public async Task Two_saves_that_both_passed_the_check_leave_one_winner_and_never_a_merge(Edit first, Edit second)
    {
        ProductSaveRequest[] requests = [Edited(first), Edited(second)];
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var row = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var hold = new SqlCommand("SELECT Name FROM Product WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE PublicId = @id", connection, row))
        {
            hold.Parameters.AddWithValue("@id", _product.Id);
            Assert.NotNull(await hold.ExecuteScalarAsync());
        }

        var saves = requests.Select(r => Task.Run(() => _admin.Products.UpdateAsync(_product.Id, r, _token))).ToArray();
        var bothWait = await BothWaitForTheRowAsync(saves);
        await row.CommitAsync();
        var answers = await Task.WhenAll(saves).WaitAsync(WaitLimit);

        Assert.True(bothWait, "both saves must have passed the token check and wait for the product row");
        var winner = Assert.Single(Enumerable.Range(0, 2), i => answers[i].IsSuccess);
        Assert.Equal(ProblemCodes.DocumentChanged, CodeOf(answers[1 - winner]));
        var stored = (await _admin.Products.GetAsync(_product.Id)).Data<ProductDto>();
        Assert.Equal(requests[winner].Name, stored.Name);
        Assert.Equal(requests[winner].Barcodes, stored.Barcodes);
        Assert.Equal(requests[winner].Conversions, stored.Conversions);
    }

    private async Task<bool> BothWaitForTheRowAsync(Task[] saves)
    {
        var until = DateTime.UtcNow + WaitLimit;
        while (DateTime.UtcNow < until && !saves.Any(s => s.IsCompleted))
        {
            if (await fixture.Database.ScalarAsync<int>("SELECT COUNT(DISTINCT request_session_id) FROM sys.dm_tran_locks WHERE request_status IN (N'WAIT', N'CONVERT') AND resource_database_id = DB_ID()") == saves.Length) return true;
            await Task.Delay(20);
        }
        return false;
    }
}
