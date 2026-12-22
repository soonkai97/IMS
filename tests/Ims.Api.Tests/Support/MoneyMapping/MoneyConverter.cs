using Ims.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Ims.Api.Tests.Support.MoneyMapping;

/// <summary>
/// The converter the ADR chooses for a <see cref="Money"/> column (DDD-20 moves it to <c>Infrastructure/Persistence/MoneyConverter.cs</c>, next to <c>ConversionFactorConverter</c> of DDD-19). In: the column's decimal, rounded to a cent as SQL Server
/// rounds into <c>decimal(18,2)</c>, so a stored value always comes back as the same <see cref="Money"/>. Out: the amount, which already has exactly two places.
/// </summary>
public sealed class MoneyConverter() : ValueConverter<Money, decimal>(money => money.Value, column => Money.Rounded(column));
