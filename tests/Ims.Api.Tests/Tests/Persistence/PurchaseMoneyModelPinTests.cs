using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-20 (purchasing): the shape of the table that holds the purchase prices, pinned on <c>main</c> first. <c>PurchaseOrderLine.UnitPrice</c> becomes a <c>Money</c> behind <c>MoneyConverter</c>; the columns, the
/// index and the keys must be the lines below and the text the model writes into the snapshot for the entity must be the committed text, so <c>AppDbContextModelSnapshot.cs</c> does not change (the empty migration
/// diff of the whole model is pinned in <c>SalesMoneyModelPinTests</c>). No database is opened: the model is only read.
/// </summary>
public class PurchaseMoneyModelPinTests
{
    private static AppDbContext Open() => SpikeContext.Production(@"Server=.;Database=NeverOpened");

    private static readonly string[] PurchaseOrderLineFacts = [
        "column Amount decimal(18,2) null=False default= computed= rowversion=False",
        "column BaseQty decimal(18,4) null=False default= computed= rowversion=False",
        "column Id int null=False default= computed= rowversion=False",
        "column LineNo int null=False default= computed= rowversion=False",
        "column ProductId int null=False default= computed= rowversion=False",
        "column PurchaseOrderId int null=False default= computed= rowversion=False",
        "column Qty decimal(18,4) null=False default= computed= rowversion=False",
        "column REC_CREATOR int null=True default= computed= rowversion=False",
        "column REC_CREDATE datetime2 null=False default=SYSUTCDATETIME() computed= rowversion=False",
        "column REC_DELETED bit null=False default=False computed= rowversion=False",
        "column REC_REVDATE datetime2 null=True default= computed= rowversion=False",
        "column REC_REVISOR int null=True default= computed= rowversion=False",
        "column ROW_VERSION rowversion null=False default= computed= rowversion=True",
        "column Remark nvarchar(500) null=True default= computed= rowversion=False",
        "column UnitPrice decimal(18,2) null=False default= computed= rowversion=False",
        "column UomId int null=False default= computed= rowversion=False",
        "foreign key FK_PurchaseOrderLine_Product_ProductId (ProductId) -> Product on delete Restrict",
        "foreign key FK_PurchaseOrderLine_PurchaseOrder_PurchaseOrderId (PurchaseOrderId) -> PurchaseOrder on delete Cascade",
        "foreign key FK_PurchaseOrderLine_Uom_UomId (UomId) -> Uom on delete Restrict",
        "index IX_PurchaseOrderLine_ProductId on (ProductId) unique=False filter= include=(PurchaseOrderId, BaseQty)",
        "index IX_PurchaseOrderLine_PurchaseOrderId on (PurchaseOrderId) unique=False filter= include=()",
        "index IX_PurchaseOrderLine_UomId on (UomId) unique=False filter= include=()"
    ];

    private static readonly string PurchaseOrderLineBlock = """
        modelBuilder.Entity("Ims.Domain.PurchaseOrderLine", b =>
                        {
                            b.Property<int>("Id")
                                .ValueGeneratedOnAdd()
                                .HasColumnType("int");

                            SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("Id"));

                            b.Property<decimal>("Amount")
                                .HasColumnType("decimal(18,2)");

                            b.Property<decimal>("BaseQty")
                                .HasColumnType("decimal(18,4)");

                            b.Property<int>("LineNo")
                                .HasColumnType("int");

                            b.Property<int>("ProductId")
                                .HasColumnType("int");

                            b.Property<int>("PurchaseOrderId")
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

                            b.Property<decimal>("UnitPrice")
                                .HasColumnType("decimal(18,2)");

                            b.Property<int>("UomId")
                                .HasColumnType("int");

                            b.HasKey("Id");

                            b.HasIndex("ProductId");

                            SqlServerIndexBuilderExtensions.IncludeProperties(b.HasIndex("ProductId"), new[] { "PurchaseOrderId", "BaseQty" });

                            b.HasIndex("PurchaseOrderId");

                            b.HasIndex("UomId");

                            b.ToTable("PurchaseOrderLine");
        """.ReplaceLineEndings("\n");

    [Fact]
    public void The_purchase_order_line_table_has_the_columns_indexes_and_keys_it_has_today()
    {
        using var db = Open();

        Assert.Equal(PurchaseOrderLineFacts, ModelFacts.TableFacts(db, "PurchaseOrderLine"));
    }

    [Fact]
    public void The_model_writes_the_text_of_today_into_the_snapshot_for_the_purchase_order_line()
    {
        using var db = Open();

        Assert.Equal(PurchaseOrderLineBlock, ModelFacts.SnapshotBlock(db, db.GetService<IDesignTimeModel>().Model, "Ims.Domain.PurchaseOrderLine", "Ims.Domain.PurchaseOrderLine").TrimEnd());
    }
}
