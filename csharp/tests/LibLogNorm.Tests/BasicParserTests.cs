using Xunit;
using static LibLogNorm.Tests.TestHelpers;

namespace LibLogNorm.Tests;

/// <summary>
/// Cases ported from tests/field_*.sh in the C project (behavioral fixtures,
/// not source code): each motif's success and failure paths.
/// </summary>
public class BasicParserTests
{
    [Fact]
    public void Number_ExtractsDigitsAndFailsOnTrailingLetters()
    {
        const string rb = "rule=:here is a number %num:number% in dec form";
        var (r1, j1) = Normalize(rb, "here is a number 1234 in dec form");
        Assert.Equal(0, r1);
        AssertJsonEquals("""{"num": "1234"}""", j1);

        var (r2, j2) = Normalize(rb, "here is a number 1234in dec form");
        Assert.NotEqual(0, r2);
        AssertJsonEquals("""
            { "originalmsg": "here is a number 1234in dec form", "unparsed-data": "in dec form" }
            """, j2);
    }

    [Theory]
    [InlineData("here is a number %num:float% in floating pt form", "here is a number 15.9 in floating pt form", "15.9")]
    [InlineData("here is a negative number %num:float% for you", "here is a negative number -4.2 for you", "-4.2")]
    [InlineData("here is another real number %num:float%.", "here is another real number 2.71.", "2.71")]
    public void Float_ExtractsDecimalValue(string pattern, string message, string expected)
    {
        var (r, j) = Normalize($"rule=:{pattern}", message);
        Assert.Equal(0, r);
        AssertJsonEquals($$"""{"num": "{{expected}}"}""", j);
    }

    [Fact]
    public void HexNumber_RequiresWhitespaceTerminator()
    {
        const string rb = "rule=:here is a number %num:hexnumber% in hex form";
        var (r1, j1) = Normalize(rb, "here is a number 0x1234 in hex form");
        Assert.Equal(0, r1);
        AssertJsonEquals("""{"num": "0x1234"}""", j1);

        var (r2, j2) = Normalize(rb, "here is a number 0x1234in hex form");
        Assert.NotEqual(0, r2);
        AssertJsonEquals("""
            { "originalmsg": "here is a number 0x1234in hex form", "unparsed-data": "0x1234in hex form" }
            """, j2);
    }

    [Theory]
    [InlineData("ABCD:EF01:2345:6789:ABCD:EF01:2345:6789")]
    [InlineData("ABCD:EF01:2345:6789:abcd:EF01:2345:6789")]
    [InlineData("2001:DB8:0:0:8:800:200C:417A")]
    [InlineData("0:0:0:0:0:0:0:1")]
    [InlineData("2001:DB8::8:800:200C:417A")]
    [InlineData("FF01::101")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("0:0:0:0:0:0:13.1.68.3")]
    [InlineData("::13.1.68.3")]
    [InlineData("::FFFF:129.144.52.38")]
    public void IPv6_AcceptsRfc4291Examples(string addr)
    {
        var (r, j) = Normalize("rule=:%f:ipv6%", addr);
        Assert.Equal(0, r);
        AssertJsonEquals($$"""{ "f": "{{addr}}" }""", j);
    }

    [Theory]
    [InlineData("2001:DB8::8::800:200C:417A")] // two "::" sequences
    [InlineData("ABCD:EF01:2345:6789:ABCD:EF01:2345::6789")] // "::" with too many blocks
    [InlineData(":0:0:0:0:0:0:1")] // missing first digit
    [InlineData("0:0:0:0:0:0:0:")] // missing last digit
    [InlineData("13.1.68.3")] // pure IPv4 address must not match
    public void IPv6_RejectsInvalidAddresses(string addr)
    {
        var (r, _) = Normalize("rule=:%f:ipv6%", addr);
        Assert.NotEqual(0, r);
    }

    [Fact]
    public void IPv6_RejectsTooManyBlocksButReportsPartialUnparsed()
    {
        var (r, j) = Normalize("rule=:%f:ipv6%", "ABCD:EF01:2345:6789:ABCD:EF01:2345:1:6798");
        Assert.NotEqual(0, r);
        AssertJsonEquals("""
            {"originalmsg": "ABCD:EF01:2345:6789:ABCD:EF01:2345:1:6798", "unparsed-data": ":6798" }
            """, j);
    }

    [Theory]
    [InlineData("f0:f6:1c:5f:cc:a2")]
    [InlineData("f0-f6-1c-5f-cc-a2")]
    public void Mac48_AcceptsColonAndHyphenDelimited(string mac)
    {
        var (r, j) = Normalize("rule=:%field:mac48%", mac);
        Assert.Equal(0, r);
        AssertJsonEquals($$"""{"field": "{{mac}}"}""", j);
    }

    [Theory]
    [InlineData("f0-f6:1c:5f:cc-a2")] // mixed delimiters
    [InlineData("f0:f6:1c:xf:cc:a2")] // non-hex digit
    public void Mac48_RejectsMalformed(string mac)
    {
        var (r, _) = Normalize("rule=:%field:mac48%", mac);
        Assert.NotEqual(0, r);
    }

    [Theory]
    [InlineData("duration 0:00:42 bytes", "0:00:42")]
    [InlineData("duration 0:00:42", "0:00:42")]
    [InlineData("duration 9:00:42 bytes", "9:00:42")]
    [InlineData("duration 00:00:42 bytes", "00:00:42")]
    [InlineData("duration 37:59:42 bytes", "37:59:42")]
    public void Duration_AcceptsOneOrTwoDigitHours(string message, string expected)
    {
        const string rb = """
            rule=:duration %field:duration% bytes
            rule=:duration %field:duration%
            """;
        var (r, j) = Normalize(rb, message);
        Assert.Equal(0, r);
        AssertJsonEquals($$"""{"field": "{{expected}}"}""", j);
    }

    [Fact]
    public void Duration_RejectsOutOfRangeMinutes()
    {
        const string rb = """
            rule=:duration %field:duration% bytes
            rule=:duration %field:duration%
            """;
        var (r, j) = Normalize(rb, "duration 37:60:42 bytes");
        Assert.NotEqual(0, r);
        Assert.Equal("37:60:42 bytes", j["unparsed-data"]!.GetValue<string>());
    }

    [Fact]
    public void QuotedString_StripsOuterQuotes()
    {
        const string rb = "rule=:%f:quoted-string%";
        AssertJsonEquals("""{ "f": "alpha beta" }""", Normalize(rb, "\"alpha beta\"").Json);
        AssertJsonEquals("""{ "f": "" }""", Normalize(rb, "\"\"").Json);

        var (r, j) = Normalize(rb, "\"unterminated");
        Assert.NotEqual(0, r);
        AssertJsonEquals("""
            { "originalmsg": "\"unterminated", "unparsed-data": "\"unterminated" }
            """, j);
    }
}
