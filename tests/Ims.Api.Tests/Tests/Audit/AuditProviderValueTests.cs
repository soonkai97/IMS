using System.Text.Json;
using Ims.Api.Tests.Support;
using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using DomainMoney = Ims.Domain.Money;

namespace Ims.Api.Tests.Tests.Audit;

/// <summary>
/// DDD-19: what the row audit writes for a property that is a value object. It reads the PROVIDER value (the decimal the converter gives the column), so adopting <c>Money</c>, <c>Quantity</c>,
/// <c>UnitCost</c> or <c>ConversionFactor</c> on an audited column (DDD-20 to DDD-22) cannot change a payload; and it converts ONLY for the converters of value objects, because the model also converts every
/// <c>DateTime</c> (<see cref="UtcKindConverter"/>) and a historic payload must not change (<see cref="AuditDateTimePayloadTests"/>).
/// The probe model holds one property of each value object, the nullable <c>Money?</c> included (the ADR left that proof to this slice); the converters of the three that no production column uses yet are test code.
/// </summary>
public class AuditProviderValueTests
{
    private sealed class Probe
    {
        public int Id { get; set; }
        public DomainMoney? Amount { get; set; }
        public Quantity? Threshold { get; set; }
        public UnitCost Cost { get; set; }
        public ConversionFactor Factor { get; set; }
        public DateTime At { get; set; }
        public DocumentType Type { get; set; }
        public decimal Plain { get; set; }
    }

    private sealed class QuantityConverter() : ValueConverter<Quantity, decimal>(q => q.Value, v => Quantity.Balance(v));

    private sealed class UnitCostConverter() : ValueConverter<UnitCost, decimal>(c => c.Value, v => UnitCost.Of(v));

    private sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configuration) => configuration.Properties<DateTime>().HaveConversion<UtcKindConverter>();

        protected override void OnModelCreating(ModelBuilder b) => b.Entity<Probe>(e =>
        {
            e.Property(x => x.Amount).HasConversion<MoneyConverter>().HasColumnType("decimal(18,2)");
            e.Property(x => x.Threshold).HasConversion<QuantityConverter>().HasColumnType("decimal(18,4)");
            e.Property(x => x.Cost).HasConversion<UnitCostConverter>().HasColumnType("decimal(22,10)");
            e.Property(x => x.Factor).HasConversion<ConversionFactorConverter>().HasColumnType("decimal(18,6)");
            e.Property(x => x.Type).HasConversion<string>();
        });
    }

    private static readonly JsonSerializerOptions AuditJson = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private static IProperty Property(string name)
    {
        using var db = new ProbeContext(new DbContextOptionsBuilder<ProbeContext>().UseSqlServer("Server=.;Database=NeverOpened").Options);
        return db.Model.FindEntityType(typeof(Probe))!.FindProperty(name)!;
    }

    private static string Printed(string property, object? value) => JsonSerializer.Serialize(AuditProviderValue.Of(Property(property), value), AuditJson);

    [Fact]
    public void A_money_prints_as_the_decimal_of_its_column_with_two_places()
    {
        Assert.Equal("12.50", Printed(nameof(Probe.Amount), DomainMoney.Rounded(12.5m)));
        Assert.Equal("12.00", Printed(nameof(Probe.Amount), DomainMoney.Rounded(12m)));
    }

    [Fact]
    public void A_nullable_money_that_is_null_prints_null()
    {
        Assert.Equal("null", Printed(nameof(Probe.Amount), null));
    }

    [Fact]
    public void A_quantity_prints_at_the_scale_it_was_given_and_a_null_quantity_prints_null()
    {
        Assert.Equal("5.5", Printed(nameof(Probe.Threshold), Quantity.NonNegative(5.5m, "no")));
        Assert.Equal("5.50", Printed(nameof(Probe.Threshold), Quantity.NonNegative(5.50m, "no")));
        Assert.Equal("null", Printed(nameof(Probe.Threshold), null));
    }

    [Fact]
    public void A_unit_cost_and_a_conversion_factor_print_as_their_decimals()
    {
        Assert.Equal("2.5", Printed(nameof(Probe.Cost), UnitCost.Of(2.5m)));
        Assert.Equal("12.50", Printed(nameof(Probe.Factor), ConversionFactor.Of(12.50m)));
        Assert.Equal("12", Printed(nameof(Probe.Factor), ConversionFactor.Of(12m)));
    }

    [Fact]
    public void A_property_that_is_not_a_value_object_is_written_as_it_is_even_when_the_model_converts_it()
    {
        var local = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Local);

        Assert.Same(local.GetType(), AuditProviderValue.Of(Property(nameof(Probe.At)), local)!.GetType());
        Assert.Equal(JsonSerializer.Serialize(local, AuditJson), Printed(nameof(Probe.At), local));      // not converted to UTC
        Assert.Equal("\"Receipt\"", Printed(nameof(Probe.Type), DocumentType.Receipt));                     // an enum converted to a string by the model stays an enum name (JsonStringEnumConverter)
        Assert.Equal("1.50", Printed(nameof(Probe.Plain), 1.50m));
    }

    [Fact]
    public void The_conversion_factor_of_the_real_model_is_a_value_object_that_prints_as_it_did_when_it_was_a_decimal()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=.;Database=NeverOpened").Options, new FrozenClock());
        var factor = db.Model.FindEntityType(typeof(UomConversion))!.FindProperty(nameof(UomConversion.Factor))!;

        Assert.Equal(typeof(ConversionFactor), factor.ClrType);
        Assert.IsType<ConversionFactorConverter>(factor.GetValueConverter());
        Assert.Equal("12.50", JsonSerializer.Serialize(AuditProviderValue.Of(factor, ConversionFactor.Of(12.50m)), AuditJson));
        Assert.Equal("decimal(18,6)", factor.GetColumnType());
    }
}
