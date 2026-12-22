using System.Text.RegularExpressions;

namespace Ims.Api.Tests.Harness;

/// <summary>
/// Reads a response body for a FIGURE (a price, an amount) the way a person would: as a whole number token, not as digits that happen to sit inside another number. A bare
/// <c>body.Contains("7.77")</c> also finds the seconds and the fraction of a timestamp such as <c>"2026-12-22T08:34:37.7714613Z"</c>, so an assertion that a price is NOT in the answer
/// failed about one run in a thousand. A figure is shown when it is not glued to a digit or a point before it (<c>17.77</c>, <c>37.77</c>, <c>.7714</c> are other numbers) and no other
/// digit follows it, not even after a point (<c>7.771</c>, <c>60001</c>, <c>6000.5</c>); trailing zeros (<c>7.770</c>, <c>2.50</c>) and a zero fraction (<c>6000.00</c>) still count as the same figure.
/// </summary>
public static class BodyFigures
{
    public static bool Shows(string body, string figure) =>
        Regex.IsMatch(body, $@"(?<![\d.]){Regex.Escape(figure)}(?:\.0+|0+)?(?!\.?\d)", RegexOptions.CultureInvariant);
}
