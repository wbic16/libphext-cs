// ===========================================================================================================
// libphext-cs: The Fourth Root - EE facade tests
// Ported from libphext-rs src/test_ee.rs. The unix/ISO vectors were computed
// independently of the crate's arithmetic (Python's datetime with explicit UTC
// offsets, proleptic Gregorian) and pinned as literals, so the parser and the
// civil-date math are checked against an outside source - never against themselves.
// ===========================================================================================================

using Xunit;
using Phext;

namespace Phext.Tests;

public class EeTests
{
    [Fact]
    public void AnchorIsEpoch1()
    {
        Assert.Equal(1L, Ee.EeAt(1795327200));
        Assert.Equal(1795327200L, Ee.EeStart(1));
        Assert.Equal(1795327620L, Ee.EeEnd(1));
        Assert.Equal((1795327200L, 1795327620L), Ee.EeRange(1));
    }

    [Fact]
    public void AnchorBoundaries()
    {
        // last instant of EE 1, first instant of EE 2
        Assert.Equal(1L, Ee.EeAt(1795327619));
        Assert.Equal(2L, Ee.EeAt(1795327620));
        Assert.Equal((1795327620L, 1795328040L), Ee.EeRange(2));
    }

    [Fact]
    public void PreAnchorIsComputedNeverClamped()
    {
        // the unix epoch sits in EE -4274588, whose range contains t = 0
        Assert.Equal(-4274588L, Ee.EeAt(0));
        Assert.Equal(-4274588L, Ee.EeAt(-1));
        Assert.Equal((-180L, 240L), Ee.EeRange(-4274588));
        // the instant just before the anchor is EE 0 by the formula
        Assert.Equal(0L, Ee.EeAt(1795327199));
        Assert.Equal((1795326780L, 1795327200L), Ee.EeRange(0));
    }

    [Fact]
    public void RangeContainsInstantRoundTrip()
    {
        foreach (long t in new[]
        {
            0L, -1L, 1795327199L, 1795327200L, 1795938811L, 951825600L,
            -2203891200L, 2147483647L, -62167219200L
        })
        {
            var (start, end) = Ee.EeRange(Ee.EeAt(t));
            Assert.True(start <= t && t < end, $"t={t} not in [{start}, {end})");
            Assert.Equal(420L, end - start);
        }
    }

    [Fact]
    public void AgreesWithEpochModuleAtAndAfterAnchor()
    {
        foreach (long t in new[] { 1795327200L, 1795327619L, 1795327620L, 1795938811L })
        {
            Assert.Equal(Epoch.EpochAt(t), (ulong)Ee.EeAt(t));
        }
        // the anchor lives in exactly one place: Ee re-exports it
        Assert.Equal(Epoch.EpochAnchorUnix, Ee.AnchorUnix);
        Assert.Equal(Epoch.EpochLengthSeconds, Ee.EpochSeconds);
    }

    [Fact]
    public void IsoAnchorEquivalence()
    {
        // 2026-11-22 00:00:00 CST is the anchor instant, three ways
        Assert.Equal(1795327200L, Ee.UnixFromIso8601("2026-11-22T00:00:00-06:00"));
        Assert.Equal(1795327200L, Ee.UnixFromIso8601("2026-11-22T06:00:00Z"));
        Assert.Equal(1795327200L, Ee.UnixFromIso8601("2026-11-22T06:00:00"));
        Assert.Equal(1L, Ee.EeFromIso8601("2026-11-22T00:00:00-06:00"));
    }

    [Fact]
    public void IsoPinnedVectors()
    {
        // (text, unix) - computed with Python datetime, pinned as literals
        var vectors = new (string Text, long Unix)[]
        {
            ("1970-01-01T00:00:00Z", 0L),
            ("1969-12-31T23:59:59Z", -1L),
            ("2000-02-29T12:00:00Z", 951825600L),
            ("1900-03-01T00:00:00Z", -2203891200L),
            ("2038-01-19T03:14:07Z", 2147483647L),
            ("2026-11-22T00:00:00Z", 1795305600L),
            ("2026-11-22", 1795305600L),
            ("2026-11-29T01:53:31-06:00", 1795938811L),
            ("2024-02-29T00:00:00+05:30", 1709145000L),
            ("2024-02-29T00:00:00+0530", 1709145000L),
            ("2026-11-22T01:00:00+01:00", 1795305600L),
            ("2026-11-22T06:00:00.999Z", 1795327200L),
            ("2026-11-22 06:00:00Z", 1795327200L),
            ("2026-11-22T06:00Z", 1795327200L),
            ("0000-01-01T00:00:00Z", -62167219200L),
        };
        foreach (var (text, want) in vectors)
        {
            Assert.Equal(want, Ee.UnixFromIso8601(text));
        }
        Assert.Equal(1457L, Ee.EeFromIso8601("2026-11-29T01:53:31-06:00"));
        Assert.Equal((1795938720L, 1795939140L), Ee.EeRange(1457));
    }

    [Fact]
    public void IsoRejectsMalformedAndOutOfRange()
    {
        foreach (string text in new[]
        {
            "",
            "hello",
            "2026/11/22",
            "2026-13-22T00:00:00Z",
            "2026-11-22T25:00:00Z",
            "2026-11-22T06:60:00Z",
            "2026-02-29T00:00:00Z", // 2026 is not a leap year
            "1900-02-29T00:00:00Z", // century rule: 1900 is not a leap year
            "2026-11-22T06:00:00+24:00",
            "2026-11-22T06:00:00ZZ",
            "2026-11-22T06:00:00.",
            "2026-11-22T",
        })
        {
            Assert.Null(Ee.UnixFromIso8601(text));
        }
        // ...while the leap days that do exist parse
        Assert.NotNull(Ee.UnixFromIso8601("2000-02-29T00:00:00Z"));
        Assert.NotNull(Ee.UnixFromIso8601("2024-02-29T00:00:00Z"));
    }

    [Fact]
    public void IsoRenderingAndRoundTrip()
    {
        Assert.Equal("2026-11-22T06:00:00Z", Ee.Iso8601FromUnix(1795327200));
        Assert.Equal("1970-01-01T00:00:00Z", Ee.Iso8601FromUnix(0));
        Assert.Equal("1969-12-31T23:59:59Z", Ee.Iso8601FromUnix(-1));
        Assert.Equal("2000-02-29T12:00:00Z", Ee.Iso8601FromUnix(951825600));
        foreach (long t in new[] { 0L, -1L, 1795327200L, 1795938811L, -2203891200L, 2147483647L, -62167219200L })
        {
            Assert.Equal(t, Ee.UnixFromIso8601(Ee.Iso8601FromUnix(t)));
        }
    }

    [Fact]
    public void FormatEeIsCanonical()
    {
        Assert.Equal("EE 1", Ee.FormatEe(1));
        Assert.Equal("EE 1457", Ee.FormatEe(1457));
        Assert.Equal("EE 0", Ee.FormatEe(0));
        Assert.Equal("EE -4274588", Ee.FormatEe(-4274588));
    }
}
