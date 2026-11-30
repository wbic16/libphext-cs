// ===========================================================================================================
// libphext-cs: The Fourth Root - Span index tests
// Ported from libphext-rs src/test_spans.rs. Spans must agree with Explode
// (contents), Phokenize (order + non-empty tokens) and Offset (range starts) on any
// document. Not ported: the reference's saturating-address-components case - it pins
// Rust's usize address parsing (a 20-digit component saturates at u64::MAX), while
// this port's coordinate components are int, a pre-existing difference outside the
// 0.6.2-0.6.6 delta.
// ===========================================================================================================

using System.Text;
using Xunit;
using Phext;

namespace Phext.Tests;

public class SpanTests
{
    private static Coordinate C(string s) => Coordinate.FromString(s);

    private const char SB = PhextConstants.SCROLL_BREAK;
    private const char SN = PhextConstants.SECTION_BREAK;
    private const char CH = PhextConstants.CHAPTER_BREAK;
    private const char BK = PhextConstants.BOOK_BREAK;
    private const char VM = PhextConstants.VOLUME_BREAK;
    private const char CN = PhextConstants.COLLECTION_BREAK;
    private const char SR = PhextConstants.SERIES_BREAK;
    private const char SF = PhextConstants.SHELF_BREAK;
    private const char LB = PhextConstants.LIBRARY_BREAK;
    private const char CB = PhextConstants.CHAIN_BREAK;
    private const char CC = PhextConstants.CHAIN_CLOSE;
    private const char LN = PhextConstants.LINE_BREAK;

    private static void AssertAgreement(string doc)
    {
        var index = PhextEngine.Spans(doc);
        var exploded = PhextEngine.Explode(doc);
        Assert.Equal(exploded.Count, index.Count); // span count vs explode count
        var phokens = PhextEngine.Phokenize(doc).Where(p => p.Scroll.Length > 0).ToList();
        Assert.Equal(phokens.Count, index.Count); // span count vs phokenize count
        byte[] bytes = Encoding.UTF8.GetBytes(doc);
        Coordinate? previous = null;
        for (int i = 0; i < index.Count; i++)
        {
            var span = index[i];
            var phoken = phokens[i];
            Assert.Equal(phoken.Coord, span.Coord); // coordinate order vs phokenize
            string slice = Encoding.UTF8.GetString(bytes, span.Start, span.Length);
            Assert.Equal(phoken.Scroll, slice);     // slice vs phokenize
            Assert.Equal(slice, exploded[span.Coord]); // slice vs explode
            Assert.Equal(span.Start, PhextEngine.Offset(doc, span.Coord)); // range start vs offset
            Assert.Equal(slice, PhextEngine.Fetch(doc, span.Coord));       // slice vs fetch
            if (previous is not null)
            {
                Assert.True(previous.CompareTo(span.Coord) < 0, "spans are in ascending coordinate order");
            }
            previous = span.Coord;
        }
    }

    [Fact]
    public void SpansBasicTwoScrolls()
    {
        string doc = "alpha" + SB + "beta";
        var index = PhextEngine.Spans(doc);
        Assert.Equal(2, index.Count);
        Assert.Equal(C("1.1.1/1.1.1/1.1.1"), index[0].Coord);
        Assert.Equal((0, 5), (index[0].Start, index[0].End));
        Assert.Equal(C("1.1.1/1.1.1/1.1.2"), index[1].Coord);
        Assert.Equal((6, 10), (index[1].Start, index[1].End));
        byte[] bytes = Encoding.UTF8.GetBytes(doc);
        Assert.Equal("beta", Encoding.UTF8.GetString(bytes, index[1].Start, index[1].Length));
    }

    [Fact]
    public void SpansAgreeOnAMixedDimensionDocument()
    {
        // line breaks stay inside a scroll; every dimension break moves
        var doc = new StringBuilder();
        doc.Append("root\nwith lines");
        doc.Append(SB); doc.Append("second scroll");
        doc.Append(SN); doc.Append("new section");
        doc.Append(CH); doc.Append("new chapter");
        doc.Append(BK); doc.Append("new book");
        doc.Append(VM); doc.Append("new volume");
        doc.Append(CN); doc.Append("new collection");
        doc.Append(SR); doc.Append("new series");
        doc.Append(SF); doc.Append("new shelf");
        doc.Append(LB); doc.Append("new library");
        string text = doc.ToString();
        AssertAgreement(text);
        var index = PhextEngine.Spans(text);
        Assert.Equal(10, index.Count);
        Assert.Equal(C("2.1.1/1.1.1/1.1.1"), index[9].Coord);
    }

    [Fact]
    public void SpansFirstAndLastScroll()
    {
        string doc = "first" + SB + "middle" + SB + "last";
        var index = PhextEngine.Spans(doc);
        Assert.Equal(3, index.Count);
        Assert.Equal(0, index[0].Start); // first span starts at byte 0
        Assert.Equal(Encoding.UTF8.GetByteCount(doc), index[2].End); // last span ends at the document end
        byte[] bytes = Encoding.UTF8.GetBytes(doc);
        Assert.Equal("last", Encoding.UTF8.GetString(bytes, index[2].Start, index[2].Length));
    }

    // ---- the empty-scroll contract: only non-empty scrolls are reported ----

    [Fact]
    public void SpansEmptyDocumentYieldsNoSpans()
    {
        Assert.Empty(PhextEngine.Spans(""));
        // Phokenize, the tokenizer, reports one empty positioned scroll here;
        // spans follows Explode: an empty scroll does not exist
        Assert.Equal(1, PhextEngine.Phokenize("").Count);
    }

    [Fact]
    public void SpansDocumentOfOnlyDelimitersYieldsNoSpans()
    {
        var doc = new StringBuilder();
        foreach (char b in new[] { SB, SN, CH, BK, VM, CN, SR, SF, LB })
        {
            doc.Append(b);
        }
        doc.Append(SB);
        doc.Append(SB);
        string text = doc.ToString();
        Assert.Empty(PhextEngine.Spans(text));
        Assert.Empty(PhextEngine.Explode(text));
    }

    [Fact]
    public void SpansTrailingDelimiterRunYieldsNoEmptySpan()
    {
        string doc = "only" + SB + SB + SN;
        var index = PhextEngine.Spans(doc);
        Assert.Equal(1, index.Count);
        Assert.Equal((0, 4), (index[0].Start, index[0].End));
        // Phokenize additionally reports the trailing empty slot; spans does not
        Assert.Equal(2, PhextEngine.Phokenize(doc).Count);
        AssertAgreement(doc);
    }

    [Fact]
    public void SpansEmptySlotsBetweenDistantScrollsAreSkipped()
    {
        // a delimiter run encodes empty scrolls at the skipped coordinates;
        // they are addressing, not content, and produce no span
        string doc = "a" + SB + SB + "b";
        var index = PhextEngine.Spans(doc);
        Assert.Equal(2, index.Count);
        Assert.Equal(C("1.1.1/1.1.1/1.1.3"), index[1].Coord);
        Assert.Equal((3, 4), (index[1].Start, index[1].End));
        AssertAgreement(doc);
    }

    [Fact]
    public void SpansLeadingBreaksAddressTheFirstScroll()
    {
        string doc = "" + SB + SB + "x";
        var index = PhextEngine.Spans(doc);
        Assert.Equal(1, index.Count);
        Assert.Equal(C("1.1.1/1.1.1/1.1.3"), index[0].Coord);
        Assert.Equal((2, 3), (index[0].Start, index[0].End));
    }

    // ---- chain bytes are content to the single-phext parser ----

    [Fact]
    public void SpansChainBytesAreScrollContent()
    {
        // 0x02 / 0x03 structure chains (ParseChains' layer); the single-phext
        // walk treats them as content, and spans must match it exactly
        string doc = "alpha" + CB + "gamma" + CC;
        var index = PhextEngine.Spans(doc);
        Assert.Equal(1, index.Count);
        byte[] bytes = Encoding.UTF8.GetBytes(doc);
        Assert.Equal(doc, Encoding.UTF8.GetString(bytes, index[0].Start, index[0].Length));
        AssertAgreement(doc);
    }

    [Fact]
    public void SpansNonBreakControlBytesAndLineBreaksAreContent()
    {
        // bytes in the break *range* of ASCII that phext does not claim as
        // dimension breaks - line break, cowbell, tab, escape, and friends -
        // are scroll data, not boundaries
        var scroll = new StringBuilder("a");
        foreach (char b in new[]
        {
            '\u0004', '\u0005', '\u0006', '\u0007', '\u0008', '\u0009',
            '\u000B', '\u000C', '\u000D', '\u000E', '\u000F', '\u0010',
            '\u0015', '\u0016', '\u001B'
        })
        {
            scroll.Append(b);
            scroll.Append('x');
        }
        scroll.Append(LN);
        scroll.Append("next line");
        string text = scroll.ToString();
        var index = PhextEngine.Spans(text);
        Assert.Equal(1, index.Count);
        Assert.Equal((0, Encoding.UTF8.GetByteCount(text)), (index[0].Start, index[0].End));
        AssertAgreement(text);
    }

    [Fact]
    public void SpansRangesAreByteRangesOverUtf8()
    {
        string doc = "héllo" + SB + "wörld";
        var index = PhextEngine.Spans(doc);
        Assert.Equal(2, index.Count);
        Assert.Equal((0, 6), (index[0].Start, index[0].End)); // é is two bytes
        byte[] bytes = Encoding.UTF8.GetBytes(doc);
        Assert.Equal("héllo", Encoding.UTF8.GetString(bytes, index[0].Start, index[0].Length));
        Assert.Equal("wörld", Encoding.UTF8.GetString(bytes, index[1].Start, index[1].Length));
        AssertAgreement(doc);
    }

    // ---- coordinate edges ----

    [Fact]
    public void SpansCoordinateComponentsBeyond999()
    {
        // components are unbounded since 0.4.0: 1005 scroll breaks land the
        // next scroll at scroll 1006
        var doc = new StringBuilder("a");
        for (int i = 0; i < 1005; i++) doc.Append(SB);
        doc.Append('b');
        string text = doc.ToString();
        var index = PhextEngine.Spans(text);
        Assert.Equal(2, index.Count);
        Assert.Equal(C("1.1.1/1.1.1/1.1.1006"), index[1].Coord);
        Assert.Equal((1006, 1007), (index[1].Start, index[1].End));
        AssertAgreement(text);
    }

    [Fact]
    public void SpansAgreeOnA1500ScrollDocument()
    {
        var doc = new StringBuilder();
        for (int i = 1; i <= 1500; i++)
        {
            if (i > 1) doc.Append(SB);
            doc.Append($"scroll {i}");
        }
        string text = doc.ToString();
        var index = PhextEngine.Spans(text);
        Assert.Equal(1500, index.Count);
        Assert.Equal(C("1.1.1/1.1.1/1.1.1500"), index[1499].Coord);
        AssertAgreement(text);
    }
}
