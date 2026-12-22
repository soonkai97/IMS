using System.Linq.Expressions;
using Ims.Domain;
using Ims.Infrastructure;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ims.Api.Tests.Support.MoneyMapping;

/// <summary>
/// DDD-18 spike. <c>AppDbContext</c> is sealed and <c>PriceListItem.ListPrice</c> was a <c>decimal</c> when the spike was written (it is a <c>Money</c> behind the production <c>MoneyConverter</c> since DDD-20, and these candidates stay as the proof that the other mappings were rejected), so the model that a candidate would give is built from the real model: this customizer runs after
/// <c>AppDbContext.OnModelCreating</c>, takes <c>PriceListItem</c> out and puts <see cref="MoneyPriceListItem"/> in its place with every rule the real entity has (the same table, key, unique index with its
/// include and live-row filter, check constraint, foreign keys and audit columns). Only the mapping of <c>ListPrice</c> differs between the subclasses, so whatever the model, the migration differ and the queries
/// say about one subclass is what the choice of mapping costs. A subclass is one mapping candidate; nothing outside the tests uses any of them.
/// </summary>
public abstract class SpikeModelCustomizer(ModelCustomizerDependencies dependencies) : RelationalModelCustomizer(dependencies)
{
    public override void Customize(ModelBuilder b, DbContext context)
    {
        base.Customize(b, context);
        b.Model.RemoveEntityType(typeof(PriceListItem));

        b.Entity<MoneyPriceListItem>(e =>
        {
            // What the real entity has, line for line (AppDbContext, "Price lists"), except the mapping of ListPrice.
            MapListPrice(e);
            e.HasIndex(x => new { x.PriceListId, x.ProductId, x.UomId }).IsUnique().IncludeProperties(IncludedPriceColumns);
            e.ToTable("PriceListItem", t => t.HasCheckConstraint("CK_PriceListItem_ListPrice", "[ListPrice] > 0"));
            e.HasOne(x => x.PriceList).WithMany().HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Uom).WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);

            // What AppDbContext.ConfigureAuditColumns gives every auditable entity (it is private and runs inside OnModelCreating, before this).
            e.Property(nameof(AuditableEntity.RecDeleted)).HasColumnName("REC_DELETED").HasDefaultValue(false);
            e.Property(nameof(AuditableEntity.RecCreator)).HasColumnName("REC_CREATOR");
            e.Property(nameof(AuditableEntity.RecCreDate)).HasColumnName("REC_CREDATE").HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(nameof(AuditableEntity.RecRevisor)).HasColumnName("REC_REVISOR");
            e.Property(nameof(AuditableEntity.RecRevDate)).HasColumnName("REC_REVDATE");
            e.Property(nameof(AuditableEntity.RowVersion)).HasColumnName("ROW_VERSION").IsRowVersion();
            var row = Expression.Parameter(typeof(MoneyPriceListItem), "e");
            e.HasQueryFilter(Expression.Lambda(Expression.Not(Expression.Property(row, nameof(AuditableEntity.RecDeleted))), row));
            foreach (var index in e.Metadata.GetIndexes().Where(i => i.IsUnique)) index.SetFilter("[REC_DELETED] = 0");
        });
    }

    /// <summary>What the unique index includes (the real index includes <c>ListPrice</c>, so the price lookup reads it from the index alone).</summary>
    protected virtual string[] IncludedPriceColumns => [nameof(MoneyPriceListItem.ListPrice)];

    protected abstract void MapListPrice(EntityTypeBuilder<MoneyPriceListItem> e);
}

/// <summary>Candidate A, the one the ADR chooses: a value converter to the same <c>decimal(18,2)</c> column.</summary>
public sealed class ConverterCustomizer(ModelCustomizerDependencies dependencies) : SpikeModelCustomizer(dependencies)
{
    protected override void MapListPrice(EntityTypeBuilder<MoneyPriceListItem> e) =>
        e.Property(x => x.ListPrice).HasConversion<MoneyConverter>().HasColumnType(SqlTypes.Money);
}

/// <summary>Control: the converter, but with a column that is not the real one (decimal(18,4)). The migration differ must see it, or "no difference" proves nothing.</summary>
public sealed class WrongPrecisionCustomizer(ModelCustomizerDependencies dependencies) : SpikeModelCustomizer(dependencies)
{
    protected override void MapListPrice(EntityTypeBuilder<MoneyPriceListItem> e) =>
        e.Property(x => x.ListPrice).HasConversion<MoneyConverter>().HasColumnType("decimal(18,4)");
}

/// <summary>
/// Candidate B: an EF Core 10 complex property whose one member is the column. EF cannot name a member of a complex type in the include list of an index, so the model does not even build with the
/// real index (see <see cref="ComplexPropertyWithoutTheIncludeCustomizer"/> for the same mapping with the index as EF allows it).
/// </summary>
public sealed class ComplexPropertyCustomizer(ModelCustomizerDependencies dependencies) : SpikeModelCustomizer(dependencies)
{
    protected override string[] IncludedPriceColumns => ["ListPrice.Value"];

    protected override void MapListPrice(EntityTypeBuilder<MoneyPriceListItem> e) => MapComplex(e);

    internal static void MapComplex(EntityTypeBuilder<MoneyPriceListItem> e) =>
        e.ComplexProperty(x => x.ListPrice, c => c.Property(m => m.Value).HasColumnName("ListPrice").HasColumnType(SqlTypes.Money));
}

/// <summary>Candidate B again, with the one change EF forces: the unique index no longer includes the price.</summary>
public sealed class ComplexPropertyWithoutTheIncludeCustomizer(ModelCustomizerDependencies dependencies) : SpikeModelCustomizer(dependencies)
{
    protected override string[] IncludedPriceColumns => [];

    protected override void MapListPrice(EntityTypeBuilder<MoneyPriceListItem> e) => ComplexPropertyCustomizer.MapComplex(e);
}
