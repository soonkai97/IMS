using System.Text.Json;
using Ims.Api.Tests.Support;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ims.Api.Tests.Tests.Audit;

/// <summary>
/// DDD-18 left a hazard in the ADR (<c>docs/architecture/adr-value-objects-persistence.md</c>): the row audit may NOT run every audited property through its value converter, because the model gives every
/// <c>DateTime</c> the <see cref="UtcKindConverter"/>, and that converter changes what a Local value prints. No audited entity has a DateTime in its payload today (the instants are skipped columns), so the
/// hazard is pinned on the model itself: this test is green on <c>main</c> and says why the audit converts value objects only (DDD-19). No database is needed to build the model.
/// </summary>
public class AuditDateTimePayloadTests
{
    // The options of AppDbContext's row audit (its private Json field).
    private static readonly JsonSerializerOptions AuditJson = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    [Fact]
    public void A_local_DateTime_prints_with_its_offset_but_its_provider_value_prints_in_UTC()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=.;Database=NeverOpened").Options, new FrozenClock());
        var property = db.Model.FindEntityType(typeof(RefreshToken))!.FindProperty(nameof(RefreshToken.ExpiresAt))!;
        var converter = property.GetValueConverter();
        var local = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Local);

        Assert.NotNull(converter); // ConfigureConventions: every DateTime has the UtcKindConverter
        var asIs = JsonSerializer.Serialize(local, AuditJson);
        var asProvider = JsonSerializer.Serialize(converter.ConvertToProvider(local), AuditJson);

        Assert.DoesNotContain("Z\"", asIs);          // a Local value prints with its offset, today and in every stored payload
        Assert.EndsWith("Z\"", asProvider);          // its provider value is UTC: another text for the same property
        Assert.NotEqual(asIs, asProvider);
    }
}
