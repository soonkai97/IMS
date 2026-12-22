using Ims.Domain;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Ims.Infrastructure.Persistence;

/// <summary>
/// The value the row audit writes for a property. A property that is a VALUE OBJECT (<see cref="IValueObject"/>, mapped by a converter) is written as the value the converter gives the column, the same decimal
/// the audit wrote when the property was a <c>decimal</c> (12, 12.5 and 12.50 stay three texts), instead of the object (<c>{"Value":12.5,...}</c>). Every other property is written as it is.
/// <para>
/// It must not convert every property that has a converter: the model gives each <c>DateTime</c> the <see cref="UtcKindConverter"/>, which turns a Local value into UTC, so the text of a stored
/// payload would change (<c>AuditDateTimePayloadTests</c>). Hence the test is "the converter's model type is a value object", not "there is a converter".
/// </para>
/// </summary>
public static class AuditProviderValue
{
    public static object? Of(IReadOnlyProperty property, object? value)
    {
        if (value is null) return null;
        var converter = property.GetValueConverter();
        return converter is not null && IsValueObject(converter.ModelClrType) ? converter.ConvertToProvider(value) : value;
    }

    private static bool IsValueObject(Type modelType) => typeof(IValueObject).IsAssignableFrom(Nullable.GetUnderlyingType(modelType) ?? modelType);
}
