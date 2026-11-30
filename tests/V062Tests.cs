// ===========================================================================================================
// libphext-cs: The Fourth Root - v0.6.2 append / integrity / commit tests
// Ported from libphext-rs src/test_v062.rs (binary field tests live in
// BinaryFieldTests.cs). These pin the store-facing semantics: append lands at the
// exact coordinate and changes only the suffix; checked scrolls detect tampering and
// torn tails; commit markers bind a batch's count, order, and contents; empty
// scrolls do not exist.
// ===========================================================================================================

using Xunit;
using Phext;

namespace Phext.Tests;

public class V062Tests
{
    private static Coordinate C(string s) => Coordinate.FromString(s);

    private const char SB = PhextConstants.SCROLL_BREAK;
    private const char LB = PhextConstants.LIBRARY_BREAK;
    private const char VM = PhextConstants.VOLUME_BREAK;

    // ---- append ------------------------------------------------------------

    [Fact]
    public void AppendLandsAtTheExactCoordinate()
    {
        string doc = PhextEngine.Append("", C("1.1.1/1.1.1/1.1.1"), "first")!;
        doc = PhextEngine.Append(doc, C("1.1.1/1.1.1/1.1.2"), "second")!;
        Assert.Equal("first", PhextEngine.Fetch(doc, C("1.1.1/1.1.1/1.1.1")));
        Assert.Equal("second", PhextEngine.Fetch(doc, C("1.1.1/1.1.1/1.1.2")));
        // the second append changed only the suffix
        Assert.StartsWith("first", doc);
    }

    [Fact]
    public void AppendRejectsOccupiedEarlierAndEmpty()
    {
        string doc = PhextEngine.Append("", C("1.1.1/1.1.1/1.1.2"), "x")!;
        Assert.Null(PhextEngine.Append(doc, C("1.1.1/1.1.1/1.1.2"), "y")); // occupied
        Assert.Null(PhextEngine.Append(doc, C("1.1.1/1.1.1/1.1.1"), "y")); // earlier
        Assert.Null(PhextEngine.Append(doc, C("1.1.1/1.1.1/1.1.3"), ""));  // empty scroll
    }

    [Fact]
    public void AppendIgnoresTrailingBreaks()
    {
        // trailing delimiters encode only empty scrolls; they must not
        // shift the appended scroll's address
        string doc = "a" + SB + SB;
        doc = PhextEngine.Append(doc, C("1.1.1/1.1.1/1.1.2"), "b")!;
        Assert.Equal("b", PhextEngine.Fetch(doc, C("1.1.1/1.1.1/1.1.2")));
        Assert.Equal(2, PhextEngine.Explode(doc).Count);
    }

    [Fact]
    public void AppendAcrossAVolumeBoundaryMintsNoEmptyScrolls()
    {
        string doc = PhextEngine.Append("root", C("1.1.1/1.2.1/1.1.1"), "next volume")!;
        Assert.Equal("root", PhextEngine.Fetch(doc, C("1.1.1/1.1.1/1.1.1")));
        Assert.Equal("next volume", PhextEngine.Fetch(doc, C("1.1.1/1.2.1/1.1.1")));
        Assert.Equal(2, PhextEngine.Explode(doc).Count);
    }

    [Fact]
    public void AppendBatchLandsAllAndValidatesOrder()
    {
        var entries = new (Coordinate, string)[]
        {
            (C("1.1.1/1.1.1/1.1.1"), "one"),
            (C("1.1.1/1.1.1/1.1.2"), "two"),
            (C("1.1.1/1.1.1/1.2.1"), "three"),
        };
        string doc = PhextEngine.AppendBatch("", entries)!;
        Assert.Equal("three", PhextEngine.Fetch(doc, entries[2].Item1));
        Assert.Equal(3, PhextEngine.Explode(doc).Count);
        var outOfOrder = new[] { entries[1], entries[0] };
        Assert.Null(PhextEngine.AppendBatch("", outOfOrder));
        Assert.Null(PhextEngine.AppendBatch(doc, new[] { (C("1.1.1/1.1.1/1.1.2"), "late") }));
    }

    [Fact]
    public void AppendPastALibraryBreakUsesTheLastLibrary()
    {
        // the last scroll lives in the second library: coordinates in the
        // first library sort before the document's end, however large
        string doc = "a" + LB + "b";
        Assert.Equal("b", PhextEngine.Fetch(doc, C("2.1.1/1.1.1/1.1.1")));
        Assert.Null(PhextEngine.Append(doc, C("1.9.9/9.9.9/9.9.9"), "x")); // earlier library
        Assert.Null(PhextEngine.Append(doc, C("2.1.1/1.1.1/1.1.1"), "x")); // occupied
        doc = PhextEngine.Append(doc, C("2.1.1/1.1.1/1.1.2"), "c")!;
        Assert.Equal("c", PhextEngine.Fetch(doc, C("2.1.1/1.1.1/1.1.2")));
        Assert.Equal(3, PhextEngine.Explode(doc).Count);
    }

    [Fact]
    public void AppendAfterSectionBreaksComparesTheWholeCoordinate()
    {
        string doc = PhextEngine.Append("", C("1.1.1/1.1.1/1.1.1"), "a")!;
        doc = PhextEngine.Append(doc, C("1.1.1/1.1.1/1.3.7"), "deep")!;
        // a higher scroll in an earlier section still sorts before the end
        Assert.Null(PhextEngine.Append(doc, C("1.1.1/1.1.1/1.2.9"), "x")); // earlier section
        Assert.Null(PhextEngine.Append(doc, C("1.1.1/1.1.1/1.3.7"), "x")); // occupied
        doc = PhextEngine.Append(doc, C("1.1.1/1.1.1/1.3.8"), "next")!;
        Assert.Equal("next", PhextEngine.Fetch(doc, C("1.1.1/1.1.1/1.3.8")));
    }

    [Fact]
    public void AppendToALargeDocumentLandsAtTheEnd()
    {
        // 5,000 scrolls in one batch, then single appends at the end: the
        // suffix scan must find the same end the tokenizer would
        var entries = new List<(Coordinate, string)>();
        for (int i = 1; i <= 5000; i++)
        {
            entries.Add((C($"1.1.1/1.1.1/1.1.{i}"), "x"));
        }
        string doc = PhextEngine.AppendBatch("", entries)!;
        Assert.Null(PhextEngine.Append(doc, C("1.1.1/1.1.1/1.1.5000"), "x")); // occupied
        doc = PhextEngine.AppendChecked(doc, C("1.1.1/1.1.1/1.1.5001"), "tail")!;
        Assert.Equal("tail", PhextEngine.FetchChecked(doc, C("1.1.1/1.1.1/1.1.5001")));
        Assert.Equal(5001, PhextEngine.Explode(doc).Count);
    }

    [Fact]
    public void AppendKeepsNewlinesUnicodeAndMarkerShapedContent()
    {
        string doc = PhextEngine.Append("", C("1.1.1/1.1.1/1.1.1"), "one\ntwo")!;
        string payload = "héllo ⛄\nphext-check:xxh3-128:00000000000000000000000000000000";
        doc = PhextEngine.AppendChecked(doc, C("1.1.1/1.1.1/1.1.2"), payload)!;
        Assert.Equal(payload, PhextEngine.FetchChecked(doc, C("1.1.1/1.1.1/1.1.2")));
        Assert.Equal("one\ntwo", PhextEngine.Fetch(doc, C("1.1.1/1.1.1/1.1.1")));
    }

    // ---- checked scrolls ---------------------------------------------------

    [Fact]
    public void CheckedScrollRoundtripsAndDetectsTampering()
    {
        string checkedScroll = PhextEngine.CheckedScroll("line one\nline two");
        Assert.True(PhextEngine.VerifyCheckedScroll(checkedScroll));
        Assert.Equal("line one\nline two", PhextEngine.UncheckScroll(checkedScroll));
        string tampered = checkedScroll.Replace("one", "eno");
        Assert.False(PhextEngine.VerifyCheckedScroll(tampered));
        Assert.Null(PhextEngine.UncheckScroll(tampered));
        Assert.Equal("", PhextEngine.CheckedScroll(""));
        Assert.False(PhextEngine.VerifyCheckedScroll(""));
        Assert.Null(PhextEngine.UncheckScroll("no trailer here"));
    }

    [Fact]
    public void CheckedScrollDetectsATornTail()
    {
        string checkedScroll = PhextEngine.CheckedScroll("a complete entry");
        string torn = checkedScroll.Substring(0, checkedScroll.Length - 6);
        Assert.False(PhextEngine.VerifyCheckedScroll(torn));
        Assert.Null(PhextEngine.UncheckScroll(torn));
    }

    [Fact]
    public void CheckedScrollReservesOnlyTheFinalMarkerLine()
    {
        // a payload that itself ends with a marker-shaped line still
        // round-trips: verification reads the LAST marker, and the
        // checksum binds the whole payload before it
        string payload = "data\nphext-check:xxh3-128:00000000000000000000000000000000";
        string checkedScroll = PhextEngine.CheckedScroll(payload);
        Assert.True(PhextEngine.VerifyCheckedScroll(checkedScroll));
        Assert.Equal(payload, PhextEngine.UncheckScroll(checkedScroll));
    }

    [Fact]
    public void FetchCheckedRequiresAValidTrailer()
    {
        string doc = PhextEngine.Insert("", C("1.1.1/1.1.1/1.1.1"), PhextEngine.CheckedScroll("sealed"));
        doc = PhextEngine.Insert(doc, C("1.1.1/1.1.1/1.1.2"), "plain");
        Assert.Equal("sealed", PhextEngine.FetchChecked(doc, C("1.1.1/1.1.1/1.1.1")));
        Assert.Null(PhextEngine.FetchChecked(doc, C("1.1.1/1.1.1/1.1.2"))); // unchecked scroll
        Assert.Null(PhextEngine.FetchChecked(doc, C("1.1.1/1.1.1/1.1.9"))); // missing scroll
    }

    // ---- commit ------------------------------------------------------------

    [Fact]
    public void CommitMarkerVerifiesAndDetectsTearsAndTampering()
    {
        var a = C("1.1.1/1.3.1/1.1.1");
        var b = C("1.1.1/1.3.1/1.1.2");
        var commitAt = C("1.1.1/1.3.1/1.1.3");
        string one = PhextEngine.CheckedScroll("one");
        string two = PhextEngine.CheckedScroll("two");
        string marker = PhextEngine.CommitScroll(new[] { (a, one), (b, two) });
        string doc = PhextEngine.AppendBatch("", new[] { (a, one), (b, two), (commitAt, marker) })!;
        Assert.True(PhextEngine.VerifyCommit(doc, new[] { a, b }, commitAt));
        Assert.Equal("one", PhextEngine.FetchChecked(doc, a));

        // torn: the write stopped inside the commit marker
        string torn = doc.Substring(0, doc.Length - 5);
        Assert.False(PhextEngine.VerifyCommit(torn, new[] { a, b }, commitAt));

        // tampered: an entry changed after the marker was computed
        string altered = doc.Replace("one", "eno");
        Assert.False(PhextEngine.VerifyCommit(altered, new[] { a, b }, commitAt));

        // wrong entry list: count binds the batch size
        Assert.False(PhextEngine.VerifyCommit(doc, new[] { a }, commitAt));
    }

    [Fact]
    public void VerifyCommitEmptyBatchAndMarkerOnly()
    {
        var commitAt = C("1.1.1/1.1.1/1.1.1");
        string marker = PhextEngine.CommitScroll(Array.Empty<(Coordinate, string)>());
        string doc = PhextEngine.AppendBatch("", new[] { (commitAt, marker) })!;
        Assert.True(PhextEngine.VerifyCommit(doc, Array.Empty<Coordinate>(), commitAt)); // empty batch verifies against its marker
        Assert.False(PhextEngine.VerifyCommit("", Array.Empty<Coordinate>(), commitAt)); // no marker in an empty document
        var a = C("1.1.1/1.1.1/1.1.2");
        Assert.False(PhextEngine.VerifyCommit(doc, new[] { a }, commitAt)); // marker-only doc, entry list non-empty
    }

    [Fact]
    public void VerifyCommitMissingForeignAndReorderedEntries()
    {
        var a = C("1.1.1/1.3.1/1.1.1");
        var b = C("1.1.1/1.3.1/1.1.2");
        var commitAt = C("1.1.1/1.3.1/1.1.3");
        var foreign = C("1.1.1/1.3.1/1.1.4");
        string one = PhextEngine.CheckedScroll("one");
        string two = PhextEngine.CheckedScroll("two");
        string marker = PhextEngine.CommitScroll(new[] { (a, one), (b, two) });
        string doc = PhextEngine.AppendBatch("", new[] { (a, one), (b, two), (commitAt, marker) })!;
        Assert.True(PhextEngine.VerifyCommit(doc, new[] { a, b }, commitAt));

        // an extra foreign scroll elsewhere in the document does not
        // change the verdict for the committed batch
        string withForeign = PhextEngine.Append(doc, foreign, "foreign")!;
        Assert.True(PhextEngine.VerifyCommit(withForeign, new[] { a, b }, commitAt));
        // ...but naming the foreign scroll as an entry does: its content
        // was never bound by the marker
        Assert.False(PhextEngine.VerifyCommit(withForeign, new[] { a, b, foreign }, commitAt));

        // missing entry: the batch minus one scroll no longer verifies
        string partial = PhextEngine.AppendBatch("", new[] { (a, one), (commitAt, marker) })!;
        Assert.False(PhextEngine.VerifyCommit(partial, new[] { a, b }, commitAt));

        // entry order is bound by the marker checksum; duplicates are too
        Assert.False(PhextEngine.VerifyCommit(doc, new[] { b, a }, commitAt)); // out of order
        Assert.False(PhextEngine.VerifyCommit(doc, new[] { a, a }, commitAt)); // duplicate entry
    }

    [Fact]
    public void VerifyCommitMarkerLinePrecedenceMatchesTheScanningVersion()
    {
        // The marker parser reads every line and later count=/check=
        // lines win over earlier ones. The indexed implementation keeps
        // that exact precedence; these cases pin it.
        var a = C("1.1.1/1.3.1/1.1.1");
        var commitAt = C("1.1.1/1.3.1/1.1.2");
        string one = PhextEngine.CheckedScroll("one");
        string good = PhextEngine.CommitScroll(new[] { (a, one) });

        string wrongCountLast = good + "\ncount=99";
        string doc = PhextEngine.AppendBatch("", new[] { (a, one), (commitAt, wrongCountLast) })!;
        Assert.False(PhextEngine.VerifyCommit(doc, new[] { a }, commitAt)); // later count= line wins

        string[] goodLines = good.Split('\n');
        string wrongThenRight = "phext-commit:1\ncount=99\ncheck=00000000000000000000000000000000\n"
            + goodLines[1] + "\n" + goodLines[2];
        doc = PhextEngine.AppendBatch("", new[] { (a, one), (commitAt, wrongThenRight) })!;
        Assert.True(PhextEngine.VerifyCommit(doc, new[] { a }, commitAt)); // later count=/check= lines win

        string badFirstLine = "phext-commit:2" + good.Substring("phext-commit:1".Length);
        doc = PhextEngine.AppendBatch("", new[] { (a, one), (commitAt, badFirstLine) })!;
        Assert.False(PhextEngine.VerifyCommit(doc, new[] { a }, commitAt)); // first line must be the version line
    }

    [Fact]
    public void VerifyCommitSparseAndPlainContents()
    {
        // entries at distant coordinates (the map must find them across
        // dimension breaks) with plain, unchecked contents
        var a = C("1.1.1/1.1.1/1.1.1");
        var b = C("1.1.1/1.2.1/1.1.1");
        var commitAt = C("2.1.1/1.1.1/1.1.1");
        string marker = PhextEngine.CommitScroll(new[] { (a, "alpha"), (b, "beta\nsecond line") });
        string doc = PhextEngine.AppendBatch("", new[] { (a, "alpha"), (b, "beta\nsecond line"), (commitAt, marker) })!;
        Assert.True(PhextEngine.VerifyCommit(doc, new[] { a, b }, commitAt));
        Assert.False(PhextEngine.VerifyCommit(doc, new[] { a, b }, a)); // entry coordinate is not a marker
    }

    // ---- empty-scroll semantics --------------------------------------------

    [Fact]
    public void ExplodeOmitsEmptyScrolls()
    {
        string doc = "a" + VM + VM + "b";
        var map = PhextEngine.Explode(doc);
        Assert.Equal(2, map.Count); // delimiter runs are addressing, not content
        Assert.Equal("b", PhextEngine.Fetch(doc, C("1.1.1/1.3.1/1.1.1")));

        string sparse = PhextEngine.Insert("", C("1.1.1/1.3.1/1.1.1"), "deep");
        Assert.Equal(1, PhextEngine.Explode(sparse).Count);
    }

    [Fact]
    public void ImplodeSkipsEmptyValuesAndRoundtripsSparseDocuments()
    {
        var map = new Dictionary<Coordinate, string>
        {
            [C("1.1.1/1.1.1/1.1.1")] = "home",
            [C("1.1.1/1.2.1/1.1.1")] = "",
            [C("1.1.1/1.3.1/1.1.1")] = "deep",
        };
        string doc = PhextEngine.Implode(map);
        var back = PhextEngine.Explode(doc);
        Assert.Equal(2, back.Count);
        Assert.Equal("deep", back[C("1.1.1/1.3.1/1.1.1")]);
    }
}
