using Ims.Api.Tests.Harness;

namespace Ims.Api.Tests.Tests.Harness;

/// <summary>
/// <see cref="BodyFigures.Shows"/> answers "does this response show the figure 7.77 (as a number or in words)?" without being fooled by the digits of a timestamp: the audit
/// reader's body carries <c>"2026-12-22T08:34:37.7714613Z"</c>, and a bare <c>Contains("7.77")</c> found the price in the seconds and the fraction (a flaky CI failure, 1 in about 1,000 runs).
/// </summary>
public class BodyFiguresTests
{
    // ---- Shown: a figure of the payload, in any form it is written ----

    [Theory]
    [InlineData("""{"price":7.77}""", "7.77")]
    [InlineData("""{"price":7.770}""", "7.77")]
    [InlineData("""{"price":2.50}""", "2.5")]
    [InlineData("""{"amount":6000}""", "6000")]
    [InlineData("""{"amount":6000.00}""", "6000")]
    [InlineData("""{"words":"SEE-ME (PCS): added at 7.77"}""", "7.77")]
    [InlineData("""{"After":"{\"SellingAmount\":6000.00}"}""", "6000")]
    [InlineData("""{"a":[1,7.77,3]}""", "7.77")]
    [InlineData("7.77", "7.77")]
    public void A_figure_written_as_a_number_or_in_words_is_shown(string body, string figure)
    {
        Assert.True(BodyFigures.Shows(body, figure));
    }

    // ---- Not shown: digits that only look like it ----

    [Theory]
    [InlineData("""{"at":"2026-12-22T08:34:37.7714613Z"}""", "7.77")]     // the failure seen in CI: seconds 37, fraction 7714613
    [InlineData("""{"at":"2026-12-22T08:34:32.5123456Z"}""", "2.5")]      // seconds 32, fraction 5123456
    [InlineData("""{"at":"2026-12-22T08:34:03.2512345Z"}""", "3.25")]
    [InlineData("""{"at":"2026-12-22T08:34:02.0034567Z"}""", "2.00")]
    [InlineData("""{"at":"2026-12-22T08:34:12.1234567Z"}""", "1234")]     // a run of digits inside a fraction
    [InlineData("""{"at":"2026-12-22T08:34:12.6000123Z"}""", "6000")]
    [InlineData("""{"price":17.77}""", "7.77")]                           // another number
    [InlineData("""{"price":7.771}""", "7.77")]
    [InlineData("""{"price":6000.5}""", "6000")]
    [InlineData("""{"amount":16000}""", "6000")]
    [InlineData("""{"amount":60001}""", "6000")]
    [InlineData("""{"price":3.0}""", "7.77")]
    public void Digits_that_only_look_like_the_figure_are_not_shown(string body, string figure)
    {
        Assert.False(BodyFigures.Shows(body, figure));
    }
}
