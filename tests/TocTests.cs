// ===========================================================================================================
// libphext-cs: The Fourth Root - Progressive TOC tests
// Ported from libphext-rs src/test_toc.rs, src/test_toc_suffix.rs, and
// tests/toc_fixtures.rs. The partition invariants asserted here - children sum to
// their parent summary at every level, and TocScrolls agrees with Explode - are
// input-independent: they must hold for any phext. The corpus conformance test runs
// the same invariants over real corpus files when PHEXT_CORPUS_DIR is set, and
// returns silently without it, exactly as the reference test skips.
// ===========================================================================================================

using Xunit;
using Phext;

namespace Phext.Tests;

public class TocTests
{
    private static Coordinate C(string s) => Coordinate.FromString(s);

    // a document with structure in several arms:
    //   1.1.1/1.1.1/1.1.1 "alpha"        1.1.1/1.1.1/1.1.2 "beta"
    //   1.1.1/1.1.1/1.2.1 "gamma"        1.1.2/1.1.1/1.1.1 "delta"
    //   1.2.1/3.1.1/1.1.1 "epsilon-long" 2.1.1/1.1.1/9.9.9 "zeta"
    private static string Fixture()
    {
        var map = new Dictionary<Coordinate, string>
        {
            [C("1.1.1/1.1.1/1.1.1")] = "alpha",
            [C("1.1.1/1.1.1/1.1.2")] = "beta",
            [C("1.1.1/1.1.1/1.2.1")] = "gamma",
            [C("1.1.2/1.1.1/1.1.1")] = "delta",
            [C("1.2.1/3.1.1/1.1.1")] = "epsilon-long",
            [C("2.1.1/1.1.1/9.9.9")] = "zeta",
        };
        return PhextEngine.Implode(map);
    }

    private static int[] ComponentsOf(Coordinate coord)
    {
        return new[]
        {
            coord.Library, coord.Shelf, coord.Series,
            coord.Collection, coord.Volume, coord.Book,
            coord.Chapter, coord.Section, coord.Scroll
        };
    }

    [Fact]
    public void ChildrenAtRootListLibraries()
    {
        string doc = Fixture();
        var root = PhextEngine.TocChildren(doc, Array.Empty<int>());
        Assert.Equal(2, root.Count);
        Assert.Equal(1, root[0].Value);
        Assert.Equal(5, root[0].Scrolls);
        Assert.Equal(5 + 4 + 5 + 5 + 12, root[0].Bytes);
        Assert.Equal(2, root[1].Value);
        Assert.Equal(1, root[1].Scrolls);
        Assert.Equal(4, root[1].Bytes);
    }

    [Fact]
    public void ChildrenWalkDownOneLevelAtATime()
    {
        string doc = Fixture();
        // library 1 -> shelves {1, 2}
        var shelves = PhextEngine.TocChildren(doc, new[] { 1 });
        Assert.Equal(new[] { 1, 2 }, shelves.Select(c => c.Value).ToArray());
        // 1.2 -> series {1}
        var series = PhextEngine.TocChildren(doc, new[] { 1, 2 });
        Assert.Equal(1, series.Count);
        Assert.Equal(1, series[0].Scrolls);
        // 1.1.1/1.1.1 -> sections {1, 2}; then scrolls {1, 2}
        var sections = PhextEngine.TocChildren(doc, new[] { 1, 1, 1, 1, 1, 1, 1 });
        Assert.Equal(new[] { 1, 2 }, sections.Select(c => c.Value).ToArray());
        var scrolls = PhextEngine.TocChildren(doc, new[] { 1, 1, 1, 1, 1, 1, 1, 1 });
        Assert.Equal(new[] { 1, 2 }, scrolls.Select(c => c.Value).ToArray());
        Assert.Equal(5, scrolls[0].Bytes); // "alpha"
        Assert.Equal(4, scrolls[1].Bytes); // "beta"
    }

    [Fact]
    public void ChildrenOfFullOrMissingPrefixIsEmpty()
    {
        string doc = Fixture();
        Assert.Empty(PhextEngine.TocChildren(doc, new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1 }));
        Assert.Empty(PhextEngine.TocChildren(doc, new[] { 7 }));
        Assert.Empty(PhextEngine.TocChildren(doc, new[] { 1, 9, 9 }));
    }

    [Fact]
    public void SummaryCountsTheSubtree()
    {
        string doc = Fixture();
        var whole = PhextEngine.TocSummary(doc, Array.Empty<int>());
        Assert.Equal(6, whole.Scrolls);
        Assert.Equal(35, whole.Bytes);
        Assert.Equal(1, PhextEngine.TocSummary(doc, new[] { 2 }).Scrolls);
        var single = PhextEngine.TocSummary(doc, new[] { 1, 2, 1, 3, 1, 1, 1, 1, 1 });
        Assert.Equal(1, single.Scrolls);
        Assert.Equal(12, single.Bytes);
        Assert.Equal(0, PhextEngine.TocSummary(doc, new[] { 4, 4, 4 }).Scrolls);
    }

    [Fact]
    public void ScrollsListsPlanetsWithSizes()
    {
        string doc = Fixture();
        var all = PhextEngine.TocScrolls(doc, Array.Empty<int>());
        Assert.Equal(6, all.Count);
        var system = PhextEngine.TocScrolls(doc, new[] { 1, 1, 1 });
        Assert.Equal(3, system.Count);
        Assert.Contains("1.1.1/1.1.1/1.2.1", system.Select(s => s.Coord.ToString()).ToArray());
        // bytes agree with explode, coordinate by coordinate
        var map = PhextEngine.Explode(doc);
        foreach (var entry in all)
        {
            Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(map[entry.Coord]), entry.Bytes);
        }
        var one = PhextEngine.TocScrolls(doc, new[] { 2, 1, 1, 1, 1, 1, 9, 9, 9 });
        Assert.Equal(1, one.Count);
        Assert.Equal(4, one[0].Bytes);
        Assert.Empty(PhextEngine.TocScrolls(doc, new[] { 8 }));
    }

    // The partition invariant, recursively over every populated prefix of the
    // fixture: children counts sum to the parent summary, and the leaves of the
    // recursion are exactly the TocScrolls listing.
    [Fact]
    public void ChildrenPartitionEveryPrefix()
    {
        string doc = Fixture();
        int leaves = 0;
        void Walk(List<int> prefix)
        {
            var summary = PhextEngine.TocSummary(doc, prefix.ToArray());
            if (prefix.Count == 9)
            {
                Assert.True(summary.Scrolls <= 1);
                leaves += summary.Scrolls;
                return;
            }
            var children = PhextEngine.TocChildren(doc, prefix.ToArray());
            Assert.Equal(summary.Scrolls, children.Sum(c => c.Scrolls));
            Assert.Equal(summary.Bytes, children.Sum(c => c.Bytes));
            foreach (var child in children)
            {
                prefix.Add(child.Value);
                Walk(prefix);
                prefix.RemoveAt(prefix.Count - 1);
            }
        }
        Walk(new List<int>());
        Assert.Equal(PhextEngine.TocScrolls(doc, Array.Empty<int>()).Count, leaves);
        Assert.Equal(PhextEngine.Explode(doc).Count, leaves);
    }

    [Fact]
    public void EmptyAndDelimiterOnlyDocumentsHaveNoStructure()
    {
        Assert.Empty(PhextEngine.TocChildren("", Array.Empty<int>()));
        Assert.Equal(0, PhextEngine.TocSummary("", Array.Empty<int>()).Scrolls);
        Assert.Empty(PhextEngine.TocScrolls("", Array.Empty<int>()));
        string breaks = "\u0017\u0018\u0019";
        Assert.Empty(PhextEngine.TocChildren(breaks, Array.Empty<int>()));
        Assert.Equal(0, PhextEngine.TocSummary(breaks, Array.Empty<int>()).Scrolls);
    }

    [Fact]
    public void ModesAgreeWithSpansAndExplode()
    {
        string doc = Fixture();
        Assert.Equal(PhextEngine.Spans(doc).Count, PhextEngine.TocSummary(doc, Array.Empty<int>()).Scrolls);
        foreach (var entry in PhextEngine.TocScrolls(doc, Array.Empty<int>()))
        {
            int[] components = ComponentsOf(entry.Coord);
            // every listed scroll is reachable by walking children from the root
            var prefix = new List<int>();
            for (int depth = 0; depth < 9; depth++)
            {
                var children = PhextEngine.TocChildren(doc, prefix.ToArray());
                Assert.Contains(children, c => c.Value == components[depth]);
                prefix.Add(components[depth]);
            }
        }
    }

    // ---- toc_scrolls_by_suffix: the relationship primitive ----

    // scrolls at 1.1.1/1.1.1/1.2.3, 2.3.4/5.6.7/1.2.3, 1.1.1/9.9.9/4.5.6, 3.3.3/3.3.3/1.2.3
    private static string SuffixFixture()
    {
        var map = new Dictionary<Coordinate, string>
        {
            [C("1.1.1/1.1.1/1.2.3")] = "one",
            [C("2.3.4/5.6.7/1.2.3")] = "two-two",
            [C("1.1.1/9.9.9/4.5.6")] = "three",
            [C("3.3.3/3.3.3/1.2.3")] = "four",
        };
        return PhextEngine.Implode(map);
    }

    [Fact]
    public void SuffixFindsRelativesAcrossParents()
    {
        string doc = SuffixFixture();
        var kin = PhextEngine.TocScrollsBySuffix(doc, new[] { 1, 2, 3 });
        Assert.Equal(3, kin.Count);
        var coords = kin.Select(s => s.Coord.ToString()).ToArray();
        Assert.Contains("2.3.4/5.6.7/1.2.3", coords);
        Assert.Contains("3.3.3/3.3.3/1.2.3", coords);
        // bytes travel with the listing
        var two = kin.Single(s => s.Coord.ToString() == "2.3.4/5.6.7/1.2.3");
        Assert.Equal(7, two.Bytes);
    }

    [Fact]
    public void SuffixLengthsBehave()
    {
        string doc = SuffixFixture();
        // trailing 1 component: scroll == 3
        Assert.Equal(3, PhextEngine.TocScrollsBySuffix(doc, new[] { 3 }).Count);
        // trailing 6 components
        var six = PhextEngine.TocScrollsBySuffix(doc, new[] { 1, 1, 1, 1, 2, 3 });
        Assert.Equal(1, six.Count);
        Assert.Equal("1.1.1/1.1.1/1.2.3", six[0].Coord.ToString());
        // full coordinate as suffix: at most one
        Assert.Equal(1, PhextEngine.TocScrollsBySuffix(doc, new[] { 2, 3, 4, 5, 6, 7, 1, 2, 3 }).Count);
        Assert.Equal(0, PhextEngine.TocScrollsBySuffix(doc, new[] { 9, 9, 9, 9, 9, 9, 9, 9, 9 }).Count);
        // empty suffix = everything; overlong suffix = nothing
        Assert.Equal(4, PhextEngine.TocScrollsBySuffix(doc, Array.Empty<int>()).Count);
        Assert.Empty(PhextEngine.TocScrollsBySuffix(doc, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }));
        // no match
        Assert.Empty(PhextEngine.TocScrollsBySuffix(doc, new[] { 7, 7, 7 }));
    }

    // ---- corpus conformance (tests/toc_fixtures.rs) ----

    [Fact]
    public void TocModesConformOnCorpusFiles()
    {
        string? dir = Environment.GetEnvironmentVariable("PHEXT_CORPUS_DIR");
        if (dir is null)
        {
            // PHEXT_CORPUS_DIR unset - corpus conformance skipped, as in the
            // reference: the invariants are covered synthetically above.
            return;
        }
        var paths = Directory.GetFiles(dir, "*.phext").OrderBy(p => p).ToList();
        Assert.NotEmpty(paths);
        foreach (string path in paths)
        {
            CheckDocument(path, File.ReadAllText(path));
        }
    }

    private static void CheckDocument(string name, string doc)
    {
        var index = PhextEngine.Spans(doc);
        var summary = PhextEngine.TocSummary(doc, Array.Empty<int>());
        Assert.Equal(index.Count, summary.Scrolls);
        int totalBytes = index.Sum(s => s.Length);
        Assert.Equal(totalBytes, summary.Bytes);

        var root = PhextEngine.TocChildren(doc, Array.Empty<int>());
        Assert.Equal(index.Count, root.Sum(c => c.Scrolls));
        Assert.Equal(totalBytes, root.Sum(c => c.Bytes));

        var listed = PhextEngine.TocScrolls(doc, Array.Empty<int>());
        Assert.Equal(index.Count, listed.Count);
        foreach (var span in index)
        {
            var found = listed.Single(e => e.Coord.Equals(span.Coord));
            Assert.Equal(span.Length, found.Bytes);
        }
        foreach (var child in root)
        {
            var sub = PhextEngine.TocChildren(doc, new[] { child.Value });
            var parent = PhextEngine.TocSummary(doc, new[] { child.Value });
            Assert.Equal(parent.Scrolls, sub.Sum(c => c.Scrolls));
            if (sub.Count > 0)
            {
                int[] prefix = { child.Value, sub[0].Value };
                int manual = index.Count(s =>
                {
                    int[] c = ComponentsOf(s.Coord);
                    return c[0] == prefix[0] && c[1] == prefix[1];
                });
                Assert.Equal(manual, PhextEngine.TocScrolls(doc, prefix).Count);
            }
        }
    }
}
