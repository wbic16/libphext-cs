// ===========================================================================================================
// libphext-cs: The Fourth Root - parallel loader tests (0.6.7 / 0.6.8)
// Ported from libphext-rs src/test_par.rs. Differential gate for the parallel
// loader: for every input, the parallel result (map or fault set) matches the
// sequential loader's semantics - parallel == sequential on every input where
// sequential is defined. The 0.6.8 additions pin chain framing (0x02 / 0x03 as
// ordinary content above the split) and multi-fault acceptance (every fault
// named, in byte order, survivors byte-identical).
// ===========================================================================================================

using System.Text;
using Xunit;
using Phext;

namespace Phext.Tests;

public class ParTests
{
    private static Coordinate C(string s) => Coordinate.FromString(s);

    private const byte LB = (byte)PhextConstants.LIBRARY_BREAK;
    private const byte SB = (byte)PhextConstants.SCROLL_BREAK;
    private const byte SEB = (byte)PhextConstants.SECTION_BREAK;

    private static readonly byte[] Breaks =
    {
        (byte)PhextConstants.LIBRARY_BREAK, (byte)PhextConstants.SHELF_BREAK, (byte)PhextConstants.SERIES_BREAK,
        (byte)PhextConstants.COLLECTION_BREAK, (byte)PhextConstants.VOLUME_BREAK, (byte)PhextConstants.BOOK_BREAK,
        (byte)PhextConstants.CHAPTER_BREAK, (byte)PhextConstants.SECTION_BREAK, (byte)PhextConstants.SCROLL_BREAK
    };

    // The same LCG as the Rust suite (Knuth MMIX constants), so the generated
    // corpora are the same shapes the reference tests run against.
    private sealed class Rng
    {
        private ulong _state;
        public Rng(ulong seed) => _state = seed;
        public ulong Next()
        {
            unchecked { _state = _state * 6364136223846793005UL + 1442695040888963407UL; }
            return _state >> 11;
        }
        public int Below(int n) => (int)(Next() % (ulong)n);
    }

    /// <summary>Random phext: text runs interleaved with breaks of every rank,
    /// including empty slots (consecutive breaks) and long scrolls.</summary>
    private static byte[] RandomPhext(Rng rng, int tokens)
    {
        var outp = new List<byte>();
        for (int t = 0; t < tokens; t++)
        {
            int m = rng.Below(10);
            if (m <= 5)
            {
                int len = 1 + rng.Below(40);
                for (int i = 0; i < len; i++) outp.Add((byte)('a' + rng.Below(26)));
            }
            else if (m == 6)
            {
                int len = 200 + rng.Below(2000);
                for (int i = 0; i < len; i++) outp.Add((byte)'x');
            }
            else
            {
                outp.Add(Breaks[rng.Below(9)]);
            }
        }
        return outp.ToArray();
    }

    private static Dictionary<Coordinate, string> AsPlain(FastMap<Coordinate, string> map)
        => new Dictionary<Coordinate, string>(map);

    /// <summary>FNV-1a digest over the sorted map: (hash, scroll count, total
    /// scroll bytes) - order-independent by construction.</summary>
    private static (ulong Hash, int Count, ulong Total) Digest(Dictionary<Coordinate, string> map)
    {
        var keys = map.Keys.ToList();
        keys.Sort();
        ulong h = 0xcbf29ce484222325UL;
        ulong total = 0;
        foreach (var k in keys)
        {
            var v = map[k];
            total += (ulong)Encoding.UTF8.GetByteCount(v);
            foreach (int part in new[] { k.Library, k.Shelf, k.Series, k.Collection, k.Volume, k.Book, k.Chapter, k.Section, k.Scroll })
            {
                ulong u = (ulong)part;
                for (int i = 0; i < 8; i++)
                {
                    byte b = (byte)(u >> (8 * i));
                    unchecked { h = (h ^ b) * 0x100000001b3UL; }
                }
            }
            foreach (byte b in Encoding.UTF8.GetBytes(v))
            {
                unchecked { h = (h ^ b) * 0x100000001b3UL; }
            }
        }
        return (h, map.Count, total);
    }

    private static void AssertMapsEqual(Dictionary<Coordinate, string> want, Dictionary<Coordinate, string> got, string because)
    {
        Assert.True(want.Count == got.Count, $"{because}: count {got.Count} != {want.Count}");
        foreach (var kv in want)
        {
            Assert.True(got.TryGetValue(kv.Key, out var v), $"{because}: missing {kv.Key}");
            Assert.True(v == kv.Value, $"{because}: at {kv.Key}: '{v}' != '{kv.Value}'");
        }
    }

    [Fact]
    public void ParEqualsSequentialProperty()
    {
        var rng = new Rng(0xd1ff);
        for (int c = 0; c < 60; c++)
        {
            int tokens = 40 + rng.Below(300);
            byte[] data = RandomPhext(rng, tokens);
            string text = Encoding.UTF8.GetString(data);
            var want = PhextEngine.Explode(text);
            foreach (int threshold in new[] { 1, 64, 4096, PhextEngine.DefaultLeafThreshold, int.MaxValue })
            {
                foreach (int workers in new[] { 0, 1, 2, 8 })
                {
                    var opts = new LoadOptions { Workers = workers, LeafThreshold = threshold };
                    var (got, faults) = PhextEngine.ExplodePar(data, opts);
                    Assert.True(faults.Count == 0, $"case {c} unexpected faults {faults.Count}");
                    AssertMapsEqual(want, AsPlain(got), $"case {c} threshold {threshold} workers {workers}");
                }
            }
            // ExplodeBytes and ExplodeInto agree too
            var (bytesMap, bFaults) = PhextEngine.ExplodeBytes(data);
            Assert.Empty(bFaults);
            AssertMapsEqual(want, bytesMap, $"explode_bytes case {c}");
            var into = new Dictionary<Coordinate, string>();
            PhextEngine.ExplodeInto(into, text);
            AssertMapsEqual(want, into, $"explode_into case {c}");
        }
    }

    [Fact]
    public void ParSaturationComponentsUnbounded()
    {
        // 1001 scrolls in one section: component 1001 exists and is distinct
        var data = new List<byte>();
        for (int i = 0; i < 1001; i++)
        {
            if (i > 0) data.Add(SB);
            data.AddRange(Encoding.ASCII.GetBytes($"s{i}"));
        }
        // 100001 sections: component 100001 survives (0.3.3 capped at 999)
        var big = new List<byte>();
        for (int i = 0; i < 100001; i++)
        {
            if (i > 0) big.Add(SEB);
            big.Add((byte)'x');
        }
        foreach (var (input, expectLen) in new[] { (data.ToArray(), 1001), (big.ToArray(), 100001) })
        {
            string text = Encoding.UTF8.GetString(input);
            var want = PhextEngine.Explode(text);
            Assert.Equal(expectLen, want.Count);
            var (got, faults) = PhextEngine.ExplodePar(input, new LoadOptions { Workers = 4, LeafThreshold = 64 });
            Assert.Empty(faults);
            AssertMapsEqual(want, AsPlain(got), "saturation");
        }
        var map = PhextEngine.Explode(Encoding.UTF8.GetString(data.ToArray()));
        Assert.True(map.ContainsKey(C("1.1.1/1.1.1/1.1.1001")));
        var bigMap = PhextEngine.Explode(Encoding.UTF8.GetString(big.ToArray()));
        Assert.True(bigMap.ContainsKey(C("1.1.1/1.1.1/1.100001.1")));
    }

    [Fact]
    public void ParLawOfOnesOnOutputs()
    {
        var rng = new Rng(0x1a0f);
        for (int i = 0; i < 30; i++)
        {
            byte[] data = RandomPhext(rng, 200);
            var (got, _) = PhextEngine.ExplodePar(data, new LoadOptions { Workers = 4, LeafThreshold = 16 });
            foreach (var coord in got.Keys)
            {
                Assert.True(coord.IsValid(), $"zero component in {coord}");
            }
        }
    }

    [Fact]
    public void ParOrderIndependence()
    {
        var rng = new Rng(0x0dd5);
        byte[] data = RandomPhext(rng, 3000);
        string text = Encoding.UTF8.GetString(data);
        var want = Digest(PhextEngine.Explode(text));
        for (int i = 0; i < 12; i++)
        {
            var (got, faults) = PhextEngine.ExplodePar(data, new LoadOptions { Workers = 8, LeafThreshold = 128 });
            Assert.Empty(faults);
            Assert.Equal(want, Digest(AsPlain(got)));
        }
    }

    [Fact]
    public void ParFaultIsolationNamesFrameSiblingsStand()
    {
        var data = new List<byte>();
        data.AddRange(Encoding.ASCII.GetBytes("good-one"));
        data.Add(LB);
        data.AddRange(Encoding.ASCII.GetBytes("bad-"));
        data.Add(0xFF); // invalid UTF-8 in library 2
        data.Add(LB);
        data.AddRange(Encoding.ASCII.GetBytes("good-three"));
        byte[] bytes = data.ToArray();
        var (map, faults) = PhextEngine.ExplodePar(bytes, new LoadOptions { Workers = 2, LeafThreshold = 1 });
        Assert.Single(faults);
        Assert.Equal(C("2.1.1/1.1.1/1.1.1"), faults[0].Frame);
        var inv = Assert.IsType<FaultKind.InvalidUtf8>(faults[0].Kind);
        Assert.Equal(Array.IndexOf(bytes, (byte)0xFF), inv.ValidUpTo);
        Assert.Equal("good-one", map[C("1.1.1/1.1.1/1.1.1")]);
        Assert.Equal("good-three", map[C("3.1.1/1.1.1/1.1.1")]);
        Assert.Equal(2, map.Count);
    }

    [Fact]
    public void ParIndexRangesReproduceExplode()
    {
        // two-level form: slicing the input with every index range == explode map
        var rng = new Rng(0x1d1ce);
        for (int i = 0; i < 30; i++)
        {
            int tokens = 40 + rng.Below(300);
            byte[] data = RandomPhext(rng, tokens);
            string text = Encoding.UTF8.GetString(data);
            var want = PhextEngine.Explode(text);
            var (index, faults) = PhextEngine.ExplodeParIndex(data, new LoadOptions { Workers = 4, LeafThreshold = 32 });
            Assert.Empty(faults);
            Assert.Equal(want.Count, index.Count);
            foreach (var kv in index)
            {
                string sliced = Encoding.UTF8.GetString(data, kv.Value.Start, kv.Value.End - kv.Value.Start);
                Assert.True(want.TryGetValue(kv.Key, out var w), $"index coord {kv.Key} not in explode map");
                Assert.Equal(w, sliced);
            }
        }
    }

    [Fact]
    public void ParPoolCapNeverExceedsTwoXCores()
    {
        // many-member, deep-hierarchy corpus: hundreds of leaf segments
        var data = new List<byte>();
        for (int lib = 0; lib < 24; lib++)
        {
            if (lib > 0) data.Add(LB);
            for (int shelf = 0; shelf < 4; shelf++)
            {
                if (shelf > 0) data.Add((byte)PhextConstants.SHELF_BREAK);
                for (int i = 0; i < 40; i++)
                {
                    if (i > 0) data.Add(SB);
                    data.AddRange(Encoding.ASCII.GetBytes($"payload {lib} {shelf} {i}"));
                }
            }
        }
        byte[] bytes = data.ToArray();
        int cores = Environment.ProcessorCount;
        int cap = cores * PhextEngine.MaxPoolFactor;
        var (map, faults, report) = PhextEngine.ExplodeParWithReport(bytes, new LoadOptions { Workers = 10000, LeafThreshold = 64 });
        Assert.Empty(faults);
        Assert.True(report.Segments > 24, $"expected many segments, got {report.Segments}");
        Assert.True(report.WorkersUsed <= cap, $"workers {report.WorkersUsed} exceeded cap {cap}");
        Assert.True(report.MaxInFlight <= cap, $"in-flight {report.MaxInFlight} exceeded cap {cap}");
        Assert.True(report.MaxInFlight >= 1);
        string text = Encoding.UTF8.GetString(bytes);
        AssertMapsEqual(PhextEngine.Explode(text), AsPlain(map), "pool cap corpus");
        // floor case: a 1-worker pool is still correct
        var (map1, faults1, report1) = PhextEngine.ExplodeParWithReport(bytes, new LoadOptions { Workers = 1, LeafThreshold = 64 });
        Assert.Empty(faults1);
        Assert.Equal(1, report1.WorkersUsed);
        AssertMapsEqual(PhextEngine.Explode(text), AsPlain(map1), "pool floor corpus");
    }

    [Fact]
    public void ParTruncationsAndMutationsMatchSequential()
    {
        // small corpus: truncate at every byte; valid prefixes must equal the
        // sequential map of the same prefix (faults only where UTF-8 breaks -
        // this corpus is pure ASCII, so truncations stay valid)
        var data = new List<byte>();
        data.AddRange(Encoding.ASCII.GetBytes("alpha"));
        data.Add(SB);
        data.AddRange(Encoding.ASCII.GetBytes("beta"));
        data.Add(SEB);
        data.AddRange(Encoding.ASCII.GetBytes("gamma"));
        data.Add(LB);
        data.AddRange(Encoding.ASCII.GetBytes("delta"));
        byte[] bytes = data.ToArray();
        for (int cut = 0; cut <= bytes.Length; cut++)
        {
            byte[] prefix = bytes[..cut];
            string text = Encoding.UTF8.GetString(prefix);
            var want = PhextEngine.Explode(text);
            var (got, faults) = PhextEngine.ExplodePar(prefix, new LoadOptions { Workers = 3, LeafThreshold = 4 });
            Assert.True(faults.Count == 0, $"cut {cut}");
            AssertMapsEqual(want, AsPlain(got), $"cut {cut}");
        }
        // mutations: flip bytes to other break ranks / content; still valid UTF-8
        var rng = new Rng(0xbeef);
        byte[] baseData = RandomPhext(rng, 400);
        for (int trial = 0; trial < 200; trial++)
        {
            byte[] mutated = (byte[])baseData.Clone();
            int pos = rng.Below(mutated.Length);
            mutated[pos] = trial % 3 == 0 ? Breaks[rng.Below(9)] : (byte)'z';
            string text = Encoding.UTF8.GetString(mutated);
            var want = PhextEngine.Explode(text);
            var (got, faults) = PhextEngine.ExplodePar(mutated, new LoadOptions { Workers = 4, LeafThreshold = 32 });
            Assert.True(faults.Count == 0, $"trial {trial}");
            AssertMapsEqual(want, AsPlain(got), $"trial {trial}");
        }
    }

    [Fact]
    public void ParChainFramedBytesMatchSequential()
    {
        // Chain framing (0x02 joins universes, 0x03 closes the chain) is the
        // layer above explode - a Friday-style chain file is exactly this shape
        // (239 universes). To libphext the chain bytes inside one universe are
        // ordinary content, and after an SQ-style split each universe is an
        // ordinary phext. The differential must hold both ways.
        var u1 = new List<byte>();
        u1.AddRange(Encoding.ASCII.GetBytes("seed scroll"));
        u1.Add(SB);
        u1.AddRange(Encoding.ASCII.GetBytes("phext-binary:1:base64\naGVsbG8="));
        u1.Add(LB);
        u1.AddRange(Encoding.ASCII.GetBytes("second library"));
        var u2 = new List<byte>();
        u2.AddRange(Encoding.ASCII.GetBytes("hop two"));
        u2.Add(SEB);
        u2.AddRange(Encoding.ASCII.GetBytes("hop two tail"));
        var u3 = new List<byte>();
        u3.AddRange(Encoding.ASCII.GetBytes("map scroll"));
        var universes = new[] { u1.ToArray(), u2.ToArray(), u3.ToArray() };
        var chain = new List<byte>();
        for (int i = 0; i < universes.Length; i++)
        {
            if (i > 0) chain.Add(0x02);
            chain.AddRange(universes[i]);
        }
        chain.Add(0x03);
        byte[] chainBytes = chain.ToArray();
        // whole chain bytes: 0x02 / 0x03 are content to the loaders
        string text = Encoding.UTF8.GetString(chainBytes);
        var want = PhextEngine.Explode(text);
        foreach (var (workers, threshold) in new[] { (1, 1), (4, 64), (8, 4096), (0, PhextEngine.DefaultLeafThreshold) })
        {
            var (got, faults) = PhextEngine.ExplodePar(chainBytes, new LoadOptions { Workers = workers, LeafThreshold = threshold });
            Assert.True(faults.Count == 0, $"chain whole faults {faults.Count}");
            AssertMapsEqual(want, AsPlain(got), $"chain whole workers {workers} threshold {threshold}");
        }
        // per universe, after the SQ-style split on 0x02 (0x03 stripped)
        for (int i = 0; i < universes.Length; i++)
        {
            byte[] u = universes[i];
            string utext = Encoding.UTF8.GetString(u);
            var uwant = PhextEngine.Explode(utext);
            foreach (var (workers, threshold) in new[] { (1, 1), (4, 64), (2, PhextEngine.DefaultLeafThreshold) })
            {
                var (got, faults) = PhextEngine.ExplodePar(u, new LoadOptions { Workers = workers, LeafThreshold = threshold });
                Assert.True(faults.Count == 0, $"universe {i} faults {faults.Count}");
                AssertMapsEqual(uwant, AsPlain(got), $"universe {i} workers {workers} threshold {threshold}");
            }
            var (bytesMap, bFaults) = PhextEngine.ExplodeBytes(u);
            Assert.Empty(bFaults);
            AssertMapsEqual(uwant, bytesMap, $"universe {i} explode_bytes");
        }
    }

    [Fact]
    public void ParMultipleFaultsAllNamedSiblingsByteIdentical()
    {
        // Two corrupted segments in one input: both faults are named, in byte
        // order, and every surviving scroll is byte-identical to the clean
        // parse - a fault poisons only its own segment.
        static byte[] Build(byte bad2, byte bad4)
        {
            var d = new List<byte>();
            d.AddRange(Encoding.ASCII.GetBytes("lib-one"));
            d.Add(LB);
            d.AddRange(Encoding.ASCII.GetBytes("bad-"));
            d.Add(bad2);
            d.Add(LB);
            d.AddRange(Encoding.ASCII.GetBytes("lib-three"));
            d.Add(LB);
            d.AddRange(Encoding.ASCII.GetBytes("bad-"));
            d.Add(bad4);
            return d.ToArray();
        }
        byte[] clean = Build((byte)'x', (byte)'y');
        var cleanMap = PhextEngine.Explode(Encoding.UTF8.GetString(clean));
        byte[] data = Build(0xFF, 0xFE);
        var (map, faults) = PhextEngine.ExplodePar(data, new LoadOptions { Workers = 4, LeafThreshold = 1 });
        Assert.Equal(2, faults.Count);
        Assert.Equal(C("2.1.1/1.1.1/1.1.1"), faults[0].Frame);
        Assert.Equal(C("4.1.1/1.1.1/1.1.1"), faults[1].Frame);
        Assert.True(faults[0].ByteRange.Start < faults[1].ByteRange.Start, "faults in byte order");
        foreach (var fault in faults)
        {
            var inv = Assert.IsType<FaultKind.InvalidUtf8>(fault.Kind);
            Assert.True(data[inv.ValidUpTo] == 0xFF || data[inv.ValidUpTo] == 0xFE);
        }
        // survivors: exactly libraries 1 and 3, byte-identical to the clean parse
        Assert.Equal(2, map.Count);
        foreach (var kv in map)
        {
            Assert.True(cleanMap.TryGetValue(kv.Key, out var cv), $"survivor at {kv.Key} not in clean parse");
            Assert.Equal(cv, kv.Value);
        }
        Assert.Equal("lib-one", map[C("1.1.1/1.1.1/1.1.1")]);
        Assert.Equal("lib-three", map[C("3.1.1/1.1.1/1.1.1")]);
    }
}
