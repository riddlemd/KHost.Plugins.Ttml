using System.Xml.Linq;

namespace KHost.Plugins.Ttml.Tests;

public sealed class TtmlTimeTests
{
    private static double Seconds(string expression, TtmlClock? clock = null)
    {
        Assert.True(TtmlTime.TryParse(expression, clock ?? TtmlClock.Default, out var seconds), $"'{expression}' should parse");
        return seconds;
    }

    [Theory]
    [InlineData("00:00:12", 12)]
    [InlineData("00:01:02", 62)]
    [InlineData("01:00:00", 3600)]
    [InlineData("100:00:00", 360000)]
    [InlineData("00:00:12.5", 12.5)]
    [InlineData("00:00:12.345", 12.345)]
    [InlineData("01:02:03.250", 3723.25)]
    [InlineData("  00:00:01.000  ", 1)]
    public void ClockTime_IsHoursMinutesSeconds(string expression, double expected)
        => Assert.Equal(expected, Seconds(expression), 6);

    [Fact]
    public void ClockTime_Frames_UseTheFrameRate()
    {
        // 30 fps by default; 15 frames is half a second.
        Assert.Equal(12.5, Seconds("00:00:12:15"), 6);

        var pal = new TtmlClock(25, 1, 1);
        Assert.Equal(12.4, Seconds("00:00:12:10", pal), 6);
    }

    [Fact]
    public void ClockTime_SubFrames_AreAFractionOfAFrame()
    {
        // 1 frame is 1/30 s; half of one is 1/60 s.
        Assert.Equal(1 + 1 / 30.0 + 0.5 / 30.0, Seconds("00:00:01:01.5"), 6);
    }

    [Theory]
    [InlineData("12s", 12)]
    [InlineData("12.3s", 12.3)]
    [InlineData("0.5s", 0.5)]
    [InlineData(".5s", 0.5)]
    [InlineData("450ms", 0.45)]
    [InlineData("1500ms", 1.5)]
    [InlineData("1.5m", 90)]
    [InlineData("2m", 120)]
    [InlineData("1h", 3600)]
    [InlineData("0.25h", 900)]
    [InlineData("12.3S", 12.3)]
    public void OffsetTime_IsACountAndAMetric(string expression, double expected)
        => Assert.Equal(expected, Seconds(expression), 6);

    [Fact]
    public void OffsetTime_Frames_UseTheFrameRate()
    {
        Assert.Equal(1.0, Seconds("30f"), 6);
        Assert.Equal(2.0, Seconds("50f", new TtmlClock(25, 1, 1)), 6);
    }

    [Fact]
    public void OffsetTime_Ticks_UseTheTickRate()
    {
        Assert.Equal(0.9, Seconds("9000t", new TtmlClock(30, 1, 10000)), 6);
        Assert.Equal(5, Seconds("5t"), 6); // a tick a second until the document says
    }

    // Apple Music's files write times the specification does not allow.
    [Theory]
    [InlineData("1:12.350", 72.35)]
    [InlineData("0:05.5", 5.5)]
    [InlineData("12:03", 723)]
    [InlineData("12.350", 12.35)]
    [InlineData("7", 7)]
    [InlineData("0", 0)]
    public void AppleStyleTimes_AreTakenAsTheyPlainlyMean(string expression, double expected)
        => Assert.Equal(expected, Seconds(expression), 6);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("soon")]
    [InlineData("-5s")]
    [InlineData("12x")]
    [InlineData("1s2")]
    [InlineData("00:61:00")]
    [InlineData("00:00:75")]
    [InlineData("1:99.0")]
    [InlineData("wallclock(2024-01-01T00:00:00Z)")]
    [InlineData("1e3s")]
    [InlineData("99999999999s")]
    [InlineData("::")]
    public void Garbage_IsRefused(string? expression)
        => Assert.False(TtmlTime.TryParse(expression, TtmlClock.Default, out _));

    private static TtmlClock ClockOf(string attributes)
        => TtmlTime.ClockOf(XElement.Parse($"<tt {Ttml.Namespaces} {attributes}/>"));

    [Fact]
    public void Clock_DefaultsAreThirtyFramesAndOneTickASecond()
        => Assert.Equal(TtmlClock.Default, ClockOf(""));

    [Fact]
    public void Clock_FrameRateMultiplier_ScalesTheRate()
    {
        var clock = ClockOf("ttp:frameRate=\"30\" ttp:frameRateMultiplier=\"1000 1001\"");

        Assert.Equal(30 * 1000.0 / 1001, clock.FrameRate, 9);
    }

    [Fact]
    public void Clock_TickRate_DefaultsToFrameRateTimesSubFrameRate_WhenAFrameRateIsGiven()
    {
        var clock = ClockOf("ttp:frameRate=\"25\" ttp:subFrameRate=\"4\"");

        Assert.Equal(100, clock.TickRate);
        Assert.Equal(4, clock.SubFrameRate);
    }

    [Fact]
    public void Clock_TickRate_CanBeSetOutright()
        => Assert.Equal(10_000_000, ClockOf("ttp:tickRate=\"10000000\"").TickRate);

    [Fact]
    public void Clock_NonsenseRates_FallBackToDefaults()
    {
        var clock = ClockOf("ttp:frameRate=\"0\" ttp:tickRate=\"-3\" ttp:frameRateMultiplier=\"1 0\"");

        Assert.Equal(30, clock.FrameRate);
        Assert.Equal(1, clock.TickRate);
    }

    [Fact]
    public void ADocumentsFrameRate_ReachesItsTimes()
    {
        var document = Ttml.Parse(Ttml.Doc("<div><p begin=\"00:00:01:12\" end=\"00:00:03:00\">Hi</p></div>", "ttp:frameRate=\"24\""));

        Assert.Equal(1.5, document.Lines[0].StartSeconds, 6);
        Assert.Equal(3.0, document.Lines[0].EndSeconds, 6);
    }
}
