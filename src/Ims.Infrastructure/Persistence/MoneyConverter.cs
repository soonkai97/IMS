using Ims.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Ims.Infrastructure.Persistence;

/// <summary>
/// The converter of a <see cref="Money"/> column (<c>docs/architecture/adr-value-objects-persistence.md</c>: the decision is in section 1, where a <see cref="Money"/> column is adopted and where it is not in section 11), one file each like <see cref="ConversionFactorConverter"/>: it changes nothing about the column (same name,
/// type <c>decimal(18,2)</c>, value and scale), so the model snapshot and every statement stay as they were. In: the amount, which already has exactly two places. Out: the column's decimal rounded to a cent, half away from zero, as SQL
/// Server rounds into the column, so a stored value always comes back as the same <see cref="Money"/>; a read never throws, whatever the column holds (zero and a negative value load, only a factory refuses them). Use it only
/// on a column where no text shows the scale a value was ENTERED with: a <see cref="Money"/> always has two places.
/// </summary>
public sealed class MoneyConverter() : ValueConverter<Money, decimal>(money => money.Value, column => Money.Rounded(column));
