using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-20 (sales): the shape of the tables that hold the prices, pinned on <c>main</c> first. <c>PriceListItem.ListPrice</c> becomes a <c>Money</c> behind a converter; the column, its unique index with its
/// include, the check constraints and the keys must be the lines below, the model must need no migration, and the text the model writes into the snapshot must be the committed text (so
/// <c>AppDbContextModelSnapshot.cs</c> does not change). <c>SalesOrderLine</c> keeps its decimals (the slice does not adopt them) and is pinned for the same reason. No database is opened: the model is only read.
/// </summary>
public class SalesMoneyModelPinTests
{
    private static AppDbContext Open() => SpikeContext.Production(@"Server=.;Database=NeverOpened");

    private static readonly string[] PriceListItemFacts = [
        "check CK_PriceListItem_ListPrice: [ListPrice] > 0",
        "column Id int null=False default= computed= rowversion=False",
        "column ListPrice decimal(18,2) null=False default= computed= rowversion=False",
        "column PriceListId int null=False default= computed= rowversion=False",
        "column ProductId int null=False default= computed= rowversion=False",
        "column REC_CREATOR int null=True default= computed= rowversion=False",
        "column REC_CREDATE datetime2 null=False default=SYSUTCDATETIME() computed= rowversion=False",
        "column REC_DELETED bit null=False default=False computed= rowversion=False",
        "column REC_REVDATE datetime2 null=True default= computed= rowversion=False",
        "column REC_REVISOR int null=True default= computed= rowversion=False",
        "column ROW_VERSION rowversion null=False default= computed= rowversion=True",
        "column UomId int null=False default= computed= rowversion=False",
        "foreign key FK_PriceListItem_PriceList_PriceListId (PriceListId) -> PriceList on delete Cascade",
        "foreign key FK_PriceListItem_Product_ProductId (ProductId) -> Product on delete Restrict",
        "foreign key FK_PriceListItem_Uom_UomId (UomId) -> Uom on delete Restrict",
        "index IX_PriceListItem_PriceListId_ProductId_UomId on (PriceListId, ProductId, UomId) unique=True filter=[REC_DELETED] = 0 include=(ListPrice)",
        "index IX_PriceListItem_ProductId on (ProductId) unique=False filter= include=()",
        "index IX_PriceListItem_UomId on (UomId) unique=False filter= include=()"
    ];

    private static readonly string[] SalesOrderLineFacts = [
        "check CK_SalesOrderLine_BaseQty: [BaseQty] > 0",
        "check CK_SalesOrderLine_Qty: [Qty] > 0",
        "check CK_SalesOrderLine_SellingPrice: [SellingPrice] >= 0",
        "column BaseQty decimal(18,4) null=False default= computed= rowversion=False",
        "column Id int null=False default= computed= rowversion=False",
        "column LineNo int null=False default= computed= rowversion=False",
        "column ProductId int null=False default= computed= rowversion=False",
        "column Qty decimal(18,4) null=False default= computed= rowversion=False",
        "column REC_CREATOR int null=True default= computed= rowversion=False",
        "column REC_CREDATE datetime2 null=False default=SYSUTCDATETIME() computed= rowversion=False",
        "column REC_DELETED bit null=False default=False computed= rowversion=False",
        "column REC_REVDATE datetime2 null=True default= computed= rowversion=False",
        "column REC_REVISOR int null=True default= computed= rowversion=False",
        "column ROW_VERSION rowversion null=False default= computed= rowversion=True",
        "column Remark nvarchar(500) null=True default= computed= rowversion=False",
        "column SalesOrderId int null=False default= computed= rowversion=False",
        "column SellingAmount decimal(18,2) null=False default= computed= rowversion=False",
        "column SellingPrice decimal(18,2) null=False default= computed= rowversion=False",
        "column UomId int null=False default= computed= rowversion=False",
        "foreign key FK_SalesOrderLine_Product_ProductId (ProductId) -> Product on delete Restrict",
        "foreign key FK_SalesOrderLine_SalesOrder_SalesOrderId (SalesOrderId) -> SalesOrder on delete Cascade",
        "foreign key FK_SalesOrderLine_Uom_UomId (UomId) -> Uom on delete Restrict",
        "index IX_SalesOrderLine_ProductId on (ProductId) unique=False filter= include=(SalesOrderId, BaseQty)",
        "index IX_SalesOrderLine_SalesOrderId on (SalesOrderId) unique=False filter= include=(BaseQty, SellingAmount)",
        "index IX_SalesOrderLine_SalesOrderId_LineNo on (SalesOrderId, LineNo) unique=True filter=[REC_DELETED] = 0 include=()",
        "index IX_SalesOrderLine_UomId on (UomId) unique=False filter= include=()"
    ];

    [Fact]
    public void The_price_list_item_table_has_the_columns_index_checks_and_keys_it_has_today()
    {
        using var db = Open();

        Assert.Equal(PriceListItemFacts, ModelFacts.TableFacts(db, "PriceListItem"));
    }

    [Fact]
    public void The_sales_order_line_table_has_the_columns_indexes_checks_and_keys_it_has_today()
    {
        using var db = Open();

        Assert.Equal(SalesOrderLineFacts, ModelFacts.TableFacts(db, "SalesOrderLine"));
    }

    [Fact]
    public void The_model_needs_no_migration()
    {
        using var db = Open();

        Assert.Empty(ModelFacts.MigrationOperations(db));
    }

    private static readonly string PriceListItemBlock = """
        modelBuilder.Entity("Ims.Domain.PriceListItem", b =>
                        {
                            b.Property<int>("Id")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("int");

                            SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("Id"));

                            b.Property<decimal>("ListPrice")
                                .HasColumnType("decimal(18,2)");

                            b.Property<int>("PriceListId")
                                .HasColumnType("int");

                            b.Property<int>("ProductId")
                                .HasColumnType("int");

                            b.Property<DateTime>("RecCreDate")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("datetime2")
                                .HasColumnName("REC_CREDATE")
                                .HasDefaultValueSql("SYSUTCDATETIME()");

                            b.Property<int?>("RecCreator")
                                .HasColumnType("int")
                                .HasColumnName("REC_CREATOR");

                            b.Property<bool>("RecDeleted")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("bit")
                                .HasDefaultValue(false)
                                .HasColumnName("REC_DELETED");

                            b.Property<DateTime?>("RecRevDate")
                                .HasColumnType("datetime2")
                                .HasColumnName("REC_REVDATE");

                            b.Property<int?>("RecRevisor")
                                .HasColumnType("int")
                                .HasColumnName("REC_REVISOR");

                            b.Property<byte[]>("RowVersion")
                                .IsConcurrencyToken()
                                .IsRequired()
                                .ValueGeneratedOnAddOrUpdate()
                                .HasColumnType("rowversion")
                                .HasColumnName("ROW_VERSION");

                            b.Property<int>("UomId")
                                .HasColumnType("int");

                            b.HasKey("Id");

                            b.HasIndex("ProductId");

                            b.HasIndex("UomId");

                            b.HasIndex("PriceListId", "ProductId", "UomId")
                                .IsUnique()
                                .HasFilter("[REC_DELETED] = 0");

                            SqlServerIndexBuilderExtensions.IncludeProperties(b.HasIndex("PriceListId", "ProductId", "UomId"), new[] { "ListPrice" });

                            b.ToTable("PriceListItem", t =>
                                {
                                    t.HasCheckConstraint("CK_PriceListItem_ListPrice", "[ListPrice] > 0");
                                });
        """.ReplaceLineEndings("\n");

    private static readonly string SalesOrderLineBlock = """
        modelBuilder.Entity("Ims.Domain.SalesOrderLine", b =>
                        {
                            b.Property<int>("Id")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("int");

                            SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("Id"));

                            b.Property<decimal>("BaseQty")
                                .HasColumnType("decimal(18,4)");

                            b.Property<int>("LineNo")
                                .HasColumnType("int");

                            b.Property<int>("ProductId")
                                .HasColumnType("int");

                            b.Property<decimal>("Qty")
                                .HasColumnType("decimal(18,4)");

                            b.Property<DateTime>("RecCreDate")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("datetime2")
                                .HasColumnName("REC_CREDATE")
                                .HasDefaultValueSql("SYSUTCDATETIME()");

                            b.Property<int?>("RecCreator")
                                .HasColumnType("int")
                                .HasColumnName("REC_CREATOR");

                            b.Property<bool>("RecDeleted")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("bit")
                                .HasDefaultValue(false)
                                .HasColumnName("REC_DELETED");

                            b.Property<DateTime?>("RecRevDate")
                                .HasColumnType("datetime2")
                                .HasColumnName("REC_REVDATE");

                            b.Property<int?>("RecRevisor")
                                .HasColumnType("int")
                                .HasColumnName("REC_REVISOR");

                            b.Property<string>("Remark")
                                .HasMaxLength(500)
                                .HasColumnType("nvarchar(500)");

                            b.Property<byte[]>("RowVersion")
                                .IsConcurrencyToken()
                                .IsRequired()
                                .ValueGeneratedOnAddOrUpdate()
                                .HasColumnType("rowversion")
                                .HasColumnName("ROW_VERSION");

                            b.Property<int>("SalesOrderId")
                                .HasColumnType("int");

                            b.Property<decimal>("SellingAmount")
                                .HasColumnType("decimal(18,2)");

                            b.Property<decimal>("SellingPrice")
                                .HasColumnType("decimal(18,2)");

                            b.Property<int>("UomId")
                                .HasColumnType("int");

                            b.HasKey("Id");

                            b.HasIndex("ProductId");

                            SqlServerIndexBuilderExtensions.IncludeProperties(b.HasIndex("ProductId"), new[] { "SalesOrderId", "BaseQty" });

                            b.HasIndex("SalesOrderId");

                            SqlServerIndexBuilderExtensions.IncludeProperties(b.HasIndex("SalesOrderId"), new[] { "BaseQty", "SellingAmount" });

                            b.HasIndex("UomId");

                            b.HasIndex("SalesOrderId", "LineNo")
                                .IsUnique()
                                .HasFilter("[REC_DELETED] = 0");

                            b.ToTable("SalesOrderLine", t =>
                                {
                                    t.HasCheckConstraint("CK_SalesOrderLine_BaseQty", "[BaseQty] > 0");

                                    t.HasCheckConstraint("CK_SalesOrderLine_Qty", "[Qty] > 0");

                                    t.HasCheckConstraint("CK_SalesOrderLine_SellingPrice", "[SellingPrice] >= 0");
                                });
        """.ReplaceLineEndings("\n");

    [Fact]
    public void The_model_writes_the_text_of_today_into_the_snapshot_for_the_price_list_item_and_the_sales_order_line()
    {
        using var db = Open();
        var model = db.GetService<IDesignTimeModel>().Model;

        // The text of the blocks in AppDbContextModelSnapshot.cs: the snapshot file does not change, and the model writes the same text, so a migration would be empty.
        Assert.Equal(PriceListItemBlock, ModelFacts.SnapshotBlock(db, model, "Ims.Domain.PriceListItem", "Ims.Domain.PriceListItem").TrimEnd());
        Assert.Equal(SalesOrderLineBlock, ModelFacts.SnapshotBlock(db, model, "Ims.Domain.SalesOrderLine", "Ims.Domain.SalesOrderLine").TrimEnd());
    }
}
