using Ims.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Ims.Infrastructure.Persistence;

/// <summary>
/// The converter of a value object that a production column stores (<c>docs/architecture/adr-value-objects-persistence.md</c>, section 1), one file each: it changes nothing about the column (same name, type, value and
/// scale), so the model snapshot and every statement stay as they were. This one maps <see cref="ConversionFactor"/> on <c>UomConversion.Factor</c> (<c>decimal(18,6)</c>). In: the factor as it is, with the scale it was given (the row audit prints it). Out: a stored value above zero is a factor; a column
/// that holds zero (a factor of 0.0000004 is above zero when it is entered and 0.000000 once SQL Server rounds it into the column) loads as the DEFAULT factor, as the decimal 0 loaded before, and a conversion
/// with it still refuses to convert (<see cref="Messages.ConversionFactorInvalid"/>): a read never throws where the decimal loaded.
/// </summary>
public sealed class ConversionFactorConverter() : ValueConverter<ConversionFactor, decimal>(factor => factor.Value, column => column > 0m ? ConversionFactor.Of(column) : default);
