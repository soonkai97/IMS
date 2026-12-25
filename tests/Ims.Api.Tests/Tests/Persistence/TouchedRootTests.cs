using System.Text.RegularExpressions;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-23, on the DbContext itself: the rule that marks an unchanged root as revised when only its children changed. The API cannot show it alone, because a handler also writes the header. Here the
/// root is tracked and <see cref="EntityState.Unchanged"/> before the save, so nothing but the rule can move its ROW_VERSION. Green on <c>main</c> with the five separate rules, before they became one.
/// </summary>
[Collection(ApiCollection.Name)]
public class TouchedRootTests(ApiFixture fixture) : IAsyncLifetime
{
    private static readonly DateTime SaveTime = new(2031, 3, 4, 5, 6, 7, DateTimeKind.Utc); // no other save has this time

    private readonly SqlStatementLog _sql = new();
    private RootsWithChildren _roots = null!;
    private int _userId;

    public async Task InitializeAsync()
    {
        _roots = await RootsWithChildren.CreateAsync(fixture);
        _userId = await fixture.Database.ScalarAsync<int>("SELECT Id FROM [User] WHERE Username = @u", ("@u", TestUsers.UsernameOf(Roles.Clerk))); // not the user who made the roots
    }

    public Task DisposeAsync() => RootsWithChildren.ResetAsync(fixture);

    public static TheoryData<RootKind> Kinds() => [.. Enum.GetValues<RootKind>()];

    public static TheoryData<RootKind, ChildEdit> Edits()
    {
        var data = new TheoryData<RootKind, ChildEdit>();
        foreach (var kind in Enum.GetValues<RootKind>())
            foreach (var edit in Enum.GetValues<ChildEdit>())
                if ((kind, edit) != (RootKind.Role, ChildEdit.Change)) data.Add(kind, edit); // the one difference between the kinds: see A_grant_changed_in_place_does_not_touch_its_role
        return data;
    }

    private AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(fixture.Database.ConnectionString).AddInterceptors(_sql).Options,
        new FrozenClock(SaveTime), new FixedUser(_userId, TestUsers.UsernameOf(Roles.Clerk)));

    private static async Task<AuditableEntity> LoadAsync(AppDbContext db, RootKind kind, Guid id) => kind switch
    {
        RootKind.StockDocument => await db.Set<StockDocument>().Include(d => d.Lines).SingleAsync(d => d.PublicId == id),
        RootKind.PurchaseOrder => await db.Set<PurchaseOrder>().Include(o => o.Lines).SingleAsync(o => o.PublicId == id),
        RootKind.SalesOrder => await db.Set<SalesOrder>().Include(o => o.Lines).SingleAsync(o => o.PublicId == id),
        RootKind.PriceList => await db.Set<PriceList>().Include(l => l.Items).SingleAsync(l => l.PublicId == id),
        RootKind.Product => await db.Set<Product>().Include(p => p.Barcodes).SingleAsync(p => p.PublicId == id),
        _ => await db.Set<Role>().Include(r => r.Grants).SingleAsync(r => r.PublicId == id)
    };

    private static List<AuditableEntity> ChildrenOf(AuditableEntity root) => root switch
    {
        StockDocument d => [.. d.Lines],
        PurchaseOrder o => [.. o.Lines],
        SalesOrder o => [.. o.Lines],
        PriceList l => [.. l.Items],
        Product p => [.. p.Barcodes],
        _ => [.. ((Role)root).Grants]
    };

    private static EntityEntry FirstChild(AppDbContext db, AuditableEntity root) => db.Entry(ChildrenOf(root)[0]);

    /// <summary>Adds a child through the aggregate, keeping the children it has.</summary>
    private async Task AddChildAsync(AppDbContext db, AuditableEntity root)
    {
        var third = _roots.Products[2].Id;
        var product = await db.Set<Product>().Include(p => p.Conversions).SingleAsync(p => p.PublicId == third);
        switch (root)
        {
            case StockDocument d: d.AddLines([StockDocumentLine.Create(product, d.Type, Quantity.Positive(3m), null, Ims.Domain.Money.Exact(1m, "cents"), null)]); break;
            case PurchaseOrder o: o.ReplaceLines([.. o.Lines, PurchaseOrderLine.Create(product, 3m, null, 1m, null)]); break;
            case SalesOrder o: o.ReplaceLines([.. o.Lines, SalesOrderLine.Create(product, 3m, null, 1m, null)]); break;
            case PriceList l: l.ReplaceItems([.. l.Items, PriceListItem.Create(product, null, 3m)]); break;
            case Product p: p.SetBarcodes([.. p.Barcodes.Select(b => b.Barcode), Unique.Barcode()]); break;
            case Role r: r.SetPermissions([.. r.Grants.Select(g => g.PermissionCode), Permissions.ReportsRead]); break;
        }
    }

    private async Task EditAsync(AppDbContext db, AuditableEntity root, ChildEdit edit)
    {
        switch (edit)
        {
            case ChildEdit.Add: await AddChildAsync(db, root); break;
            case ChildEdit.Remove: db.Remove(ChildrenOf(root)[0]); break;
            case ChildEdit.Change when root is PriceList l: l.ReplaceItems([PriceListItem.Create(await FirstProductAsync(db), null, 99m), .. l.Items.Skip(1)]); break;
            case ChildEdit.Change when root is Product: FirstChild(db, root).Property(nameof(ProductBarcode.Barcode)).CurrentValue = Unique.Barcode(); break;
            default: FirstChild(db, root).Property("Remark").CurrentValue = "changed in place"; break;
        }
    }

    private Task<Product> FirstProductAsync(AppDbContext db)
    {
        var first = _roots.Products[0].Id;
        return db.Set<Product>().Include(p => p.Conversions).SingleAsync(p => p.PublicId == first);
    }

    private Task<byte[]> RowVersionAsync(RootKind kind, Guid id) => fixture.Database.ScalarAsync<byte[]>($"SELECT ROW_VERSION FROM [{kind}] WHERE PublicId = @id", ("@id", id));

    private async Task<(int? Revisor, DateTime? RevDate)> RevisedAsync(RootKind kind, Guid id) => (
        await fixture.Database.ScalarAsync<int?>($"SELECT REC_REVISOR FROM [{kind}] WHERE PublicId = @id", ("@id", id)),
        await fixture.Database.ScalarAsync<DateTime?>($"SELECT REC_REVDATE FROM [{kind}] WHERE PublicId = @id", ("@id", id)));

    /// <summary>The updates of the root's own table that the save sent, each as the list of its columns.</summary>
    private List<string> RootUpdates(RootKind kind) =>
        [.. _sql.Texts.SelectMany(t => Regex.Matches(t, $@"UPDATE \[{kind}\] SET (?<set>.*?)\s+(OUTPUT|WHERE)", RegexOptions.Singleline)).Select(m => Regex.Replace(m.Groups["set"].Value, @"@p\d+", "@p"))];

    private Task<int> RootAuditRowsAsync() =>
        fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM AuditLogs WHERE EntityType IN (N'StockDocument', N'PurchaseOrder', N'SalesOrder', N'PriceList', N'Role', N'Product')");

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task A_change_of_the_children_alone_revises_the_unchanged_root(RootKind kind, ChildEdit edit)
    {
        var (id, _) = await _roots.NewAsync(kind);
        var (other, _) = await _roots.NewOtherAsync(kind);
        var before = await RowVersionAsync(kind, id);
        var otherBefore = await RowVersionAsync(kind, other);
        var audited = await RootAuditRowsAsync();

        await using (var db = Db())
        {
            var root = await LoadAsync(db, kind, id);
            await LoadAsync(db, kind, other); // a second root of the kind is tracked too, and its children are not changed
            await EditAsync(db, root, edit);
            Assert.Equal(EntityState.Unchanged, db.Entry(root).State);
            _sql.Clear();

            await db.SaveChangesAsync();
        }

        Assert.NotEqual(before, await RowVersionAsync(kind, id));
        Assert.Equal((_userId, SaveTime), await RevisedAsync(kind, id));
        Assert.Equal(["[REC_REVDATE] = @p, [REC_REVISOR] = @p"], RootUpdates(kind)); // one update of one root, and only its two audit columns
        Assert.DoesNotContain(_sql.Texts, t => t.TrimStart().StartsWith("SELECT", StringComparison.Ordinal)); // the rule loads nothing
        Assert.Equal(otherBefore, await RowVersionAsync(kind, other));
        Assert.Equal(audited, await RootAuditRowsAsync());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_save_that_changes_nothing_sends_nothing_and_keeps_the_row_version(RootKind kind)
    {
        var (id, _) = await _roots.NewAsync(kind);
        var before = await RowVersionAsync(kind, id);

        await using var db = Db();
        await LoadAsync(db, kind, id);
        _sql.Clear();
        await db.SaveChangesAsync();

        Assert.Empty(_sql.Texts);
        Assert.Equal(before, await RowVersionAsync(kind, id));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_root_changed_together_with_a_child_is_updated_once(RootKind kind)
    {
        var (id, _) = await _roots.NewAsync(kind);
        var before = await RowVersionAsync(kind, id);
        var column = kind switch { RootKind.PriceList or RootKind.Product => "Name", RootKind.Role => "Description", _ => "Remark" };

        await using (var db = Db())
        {
            var root = await LoadAsync(db, kind, id);
            db.Entry(root).Property(column).CurrentValue = Unique.Name("Both");
            await EditAsync(db, root, ChildEdit.Remove);
            _sql.Clear();
            await db.SaveChangesAsync();
        }

        Assert.NotEqual(before, await RowVersionAsync(kind, id));
        Assert.Equal((_userId, SaveTime), await RevisedAsync(kind, id));
        var set = Assert.Single(RootUpdates(kind));
        Assert.Equal(new[] { $"[{column}] = @p", "[REC_REVDATE] = @p", "[REC_REVISOR] = @p" }.Order(StringComparer.Ordinal), set.Split(", ").Order(StringComparer.Ordinal));
    }

    /// <summary>Only a root the context already tracks is touched: a child saved on its own neither loads its root nor updates it.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_root_that_is_not_tracked_is_neither_loaded_nor_updated(RootKind kind)
    {
        var (id, _) = await _roots.NewAsync(kind);
        var before = await RowVersionAsync(kind, id);

        await using (var db = Db())
        {
            AuditableEntity child = ChildrenOf(await LoadAsync(db, kind, id))[0];
            db.ChangeTracker.Clear();
            db.Entry(child).State = EntityState.Deleted; // not Remove, which would attach the root the line points at as well
            _sql.Clear();
            await db.SaveChangesAsync();
        }

        Assert.Empty(RootUpdates(kind));
        Assert.DoesNotContain(_sql.Texts, t => t.TrimStart().StartsWith("SELECT", StringComparison.Ordinal));
        Assert.Equal(before, await RowVersionAsync(kind, id));
    }

    /// <summary>
    /// The one difference between the kinds: a grant counts when it is added or revoked, not when its row is updated in place. No use case updates a grant in place (<see cref="RolePermission"/> has
    /// no mutator), so only a write that goes around the aggregate shows it; the difference is kept on purpose.
    /// </summary>
    [Fact]
    public async Task A_grant_changed_in_place_does_not_touch_its_role()
    {
        var (id, _) = await _roots.NewAsync(RootKind.Role);
        var before = await RowVersionAsync(RootKind.Role, id);

        await using (var db = Db())
        {
            var role = await LoadAsync(db, RootKind.Role, id);
            FirstChild(db, role).Property(nameof(RolePermission.PermissionCode)).CurrentValue = Permissions.ReportsRead;
            await db.SaveChangesAsync();
        }

        Assert.Empty(RootUpdates(RootKind.Role));
        Assert.Equal(before, await RowVersionAsync(RootKind.Role, id));
    }

    /// <summary>Roots of different kinds share key values (each table counts from 1): a changed line of one kind touches the root of that kind only. Nothing is sent; the save stops after the stamping.</summary>
    [Theory]
    [InlineData(typeof(StockDocument), typeof(StockDocumentLine), nameof(StockDocumentLine.DocumentId))]
    [InlineData(typeof(PurchaseOrder), typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.PurchaseOrderId))]
    [InlineData(typeof(SalesOrder), typeof(SalesOrderLine), nameof(SalesOrderLine.SalesOrderId))]
    [InlineData(typeof(PriceList), typeof(PriceListItem), nameof(PriceListItem.PriceListId))]
    [InlineData(typeof(Product), typeof(ProductBarcode), nameof(ProductBarcode.ProductId))]
    [InlineData(typeof(Product), typeof(UomConversion), nameof(UomConversion.ProductId))]
    public async Task Only_the_root_of_the_childs_own_kind_is_touched_when_keys_are_equal(Type rootType, Type childType, string foreignKey)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=.;Database=NeverOpened").AddInterceptors(new StopBeforeSending()).Options, new FrozenClock(SaveTime));
        EntityEntry Track(Type type, string? key = null)
        {
            var entry = db.Entry(Activator.CreateInstance(type, nonPublic: true)!);
            entry.Property(nameof(Entity.Id)).CurrentValue = 7;
            if (key is not null) entry.Property(key).CurrentValue = 7;
            entry.State = EntityState.Unchanged;
            return entry;
        }
        var roots = new[] { typeof(StockDocument), typeof(PurchaseOrder), typeof(SalesOrder), typeof(PriceList), typeof(Role), typeof(User), typeof(Product) }.Select(t => Track(t)).ToList();
        Track(childType, foreignKey).State = EntityState.Modified;

        await db.SaveChangesAsync();

        Assert.Equal([rootType], roots.Where(r => r.State == EntityState.Modified).Select(r => r.Metadata.ClrType));
    }

    private sealed class StopBeforeSending : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
    }
}
