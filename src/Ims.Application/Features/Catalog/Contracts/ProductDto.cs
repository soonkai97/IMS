using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
namespace Ims.Application.Features.Catalog;

/// <param name="RowVersion">Source of <see cref="ConcurrencyToken"/>; not part of the JSON.</param>
public sealed record ProductDto(Guid Id, string Sku, string Name, Guid? CategoryId, string? CategoryName, Guid BaseUomId, string BaseUomCode,
    decimal SafetyStock, bool IsActive, IReadOnlyList<string> Barcodes, IReadOnlyList<UomConversionDto> Conversions, [property: JsonIgnore] byte[] RowVersion)
{
    /// <summary>Changes whenever the product (a field, a barcode or a conversion) changes; opaque: compare it only for equality. Also sent as the ETag header; send it back as If-Match, which a save requires.</summary>
    [Required]
    public string ConcurrencyToken { get; init; } = "";
}
