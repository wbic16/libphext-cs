// ===========================================================================================================
// libphext-cs: The Fourth Root
// ParallelLoader.cs - The parallel loader: types and machinery (0.6.7 / 0.6.8)
//
// Ported from: libphext-rs src/phext.rs (explode_par, explode_par_index,
// explode_bytes, FastMap, SegmentFault / LoadOptions / LoadReport)
// Copyright: (c) 2024-2025 Will Bickford (Phext, Inc.)
// License: MIT
// ===========================================================================================================

using System.Text;

namespace Phext;

/// <summary>
/// The map type of the parallel loader APIs (<see cref="PhextEngine.ExplodePar"/>,
/// <see cref="PhextEngine.ExplodeParIndex"/>). In libphext-rs this is a HashMap with a
/// hand-rolled FxHash hasher; bucket distribution is an implementation detail in both
/// implementations - the C# port uses the platform dictionary, and the materialized
/// results are identical. (Classic <see cref="PhextEngine.Explode"/> keeps its existing
/// return type, exactly as in the reference.)
/// </summary>
public class FastMap<K, V> : Dictionary<K, V> where K : notnull
{
    public FastMap() { }
    public FastMap(int capacity) : base(capacity) { }
}

/// <summary>
/// The kind of a <see cref="SegmentFault"/>: why one segment's load failed.
/// </summary>
public abstract record FaultKind
{
    /// <summary>
    /// The segment's bytes are not valid UTF-8. <paramref name="ValidUpTo"/> is the
    /// absolute byte offset in the input where validity ends (the first byte of the
    /// ill-formed sequence).
    /// </summary>
    public sealed record InvalidUtf8(int ValidUpTo) : FaultKind;
}

/// <summary>
/// One segment's load failure, named by its frame. A faulted segment is excluded from
/// the returned map; its siblings host normally (fault isolation of addressing: a
/// failing segment cannot shift any other segment's addresses).
/// </summary>
public sealed record SegmentFault(Coordinate Frame, (int Start, int End) ByteRange, FaultKind Kind);

/// <summary>
/// Loader policy for the parallel loader. <see cref="Workers"/> == 0 means host default
/// (core count). The effective worker count is always clamped to
/// <see cref="PhextEngine.MaxPoolFactor"/> x cores.
/// </summary>
public class LoadOptions
{
    public int Workers { get; set; }
    public int LeafThreshold { get; set; } = PhextEngine.DefaultLeafThreshold;

    public static LoadOptions Default => new LoadOptions();
}

/// <summary>
/// The parallel loader's run report: the pool size actually used, the maximum leaf
/// parses observed in flight at once (never exceeds the cap), the leaf segments the
/// input was expanded into, and the scrolls materialized into the returned map.
/// </summary>
public class LoadReport
{
    public int WorkersUsed { get; set; }
    public int MaxInFlight { get; set; }
    public int Segments { get; set; }
    public int Scrolls { get; set; }
}

/// <summary>
/// One leaf segment of the hierarchical expansion: a byte window of the input, the
/// rank it was expanded at, and its frame - the absolute coordinate the sequential
/// odometer carries at the segment's first byte.
/// </summary>
internal sealed class LeafSeg
{
    public int Start;
    public int End;
    public int Rank;
    public int[] Frame = new int[9];
}

/// <summary>
/// The parallel loader machinery, a faithful port of the libphext-rs 0.6.7 loader
/// internals. Coordinates are handled as int[9] arrays, slowest -> fastest:
/// [library, shelf, series, collection, volume, book, chapter, section, scroll].
///
/// The algorithm (Will, 2026-12-03): a simple top-level scanner collects libraries
/// and dispatches them for processing; the same again for shelves, and so on down
/// the ranks; once a segment is small enough, parse what remains. Chunks are parsed
/// with provisional coordinates, then fused into absolute coordinates - re-patching
/// is odometer fusion, never offset addition (a break resets every faster
/// dimension). The ground it stands on is segment independence: a segment's
/// addresses depend only on its own ordinal among its parent's breaks and its own
/// interior.
/// </summary>
internal static class ParLoader
{
    private static int[] Ones() => new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1 };

    internal static int[] CoordToArr(Coordinate coord) => new[]
    {
        coord.Library, coord.Shelf, coord.Series,
        coord.Collection, coord.Volume, coord.Book,
        coord.Chapter, coord.Section, coord.Scroll
    };

    internal static Coordinate ArrToCoord(int[] arr) => new Coordinate(
        arr[0], arr[1], arr[2],
        arr[3], arr[4], arr[5],
        arr[6], arr[7], arr[8]);

    /// <summary>
    /// Dimension index (0 = slowest = library, 8 = fastest = scroll) for a
    /// dimension-break byte, or null for a content byte. Chain bytes (0x02/0x03)
    /// are stream framing, handled above this layer.
    /// </summary>
    internal static int? DimOfByte(byte b)
    {
        if (b == (byte)PhextConstants.LIBRARY_BREAK) return 0;
        if (b == (byte)PhextConstants.SHELF_BREAK) return 1;
        if (b == (byte)PhextConstants.SERIES_BREAK) return 2;
        if (b == (byte)PhextConstants.COLLECTION_BREAK) return 3;
        if (b == (byte)PhextConstants.VOLUME_BREAK) return 4;
        if (b == (byte)PhextConstants.BOOK_BREAK) return 5;
        if (b == (byte)PhextConstants.CHAPTER_BREAK) return 6;
        if (b == (byte)PhextConstants.SECTION_BREAK) return 7;
        if (b == (byte)PhextConstants.SCROLL_BREAK) return 8;
        return null;
    }

    /// <summary>
    /// The odometer step on an array coordinate: increment dimension
    /// <paramref name="dim"/>, reset every faster dimension to 1.
    /// </summary>
    internal static void ApplyDimArr(int[] coord, int dim)
    {
        coord[dim] += 1;
        for (int f = dim + 1; f < 9; f++)
        {
            coord[f] = 1;
        }
    }

    /// <summary>
    /// Odometer fusion: re-patch a provisional coordinate (parsed from all-ones
    /// inside a segment) against the segment's absolute base. NOT componentwise
    /// addition: let m* be the slowest dimension whose local component is > 1 -
    /// dimensions slower than m* inherit the base, dimension m* is offset from the
    /// base, dimensions faster than m* take the local components as-is. Equivalent
    /// to replaying the segment's break sequence from the base.
    /// </summary>
    internal static int[] FuseArr(int[] baseArr, int[] local)
    {
        int mstar = -1;
        for (int i = 0; i < 9; i++)
        {
            if (local[i] > 1)
            {
                mstar = i;
                break;
            }
        }
        if (mstar < 0) return (int[])baseArr.Clone();
        var outArr = (int[])baseArr.Clone();
        outArr[mstar] = baseArr[mstar] + local[mstar] - 1;
        for (int f = mstar + 1; f < 9; f++)
        {
            outArr[f] = local[f];
        }
        return outArr;
    }

    /// <summary>
    /// The phokenize walk over the byte window [offset, offset + length):
    /// (provisional coordinate, text range) per positioned scroll, including empty
    /// positioned slots. Mirrors <see cref="PhextEngine.Phokenize"/> exactly; ranges
    /// are byte ranges relative to the window start.
    /// </summary>
    internal static List<(int[] Coord, int Start, int End)> TokenizeRanges(byte[] bytes, int offset, int length)
    {
        var result = new List<(int[] Coord, int Start, int End)>();
        int max = length;
        var coord = Ones();
        int pi = 0;
        while (true)
        {
            var begin = (int[])coord.Clone();
            int textStart = -1;
            int textEnd = max;
            while (pi < max)
            {
                byte b = bytes[offset + pi];
                int? dim = DimOfByte(b);
                if (dim.HasValue)
                {
                    ApplyDimArr(coord, dim.Value);
                    if (textStart >= 0)
                    {
                        textEnd = pi;
                        pi++;
                        break;
                    }
                }
                else if (textStart < 0)
                {
                    textStart = pi;
                    begin = (int[])coord.Clone();
                }
                pi++;
            }
            var range = textStart >= 0 ? (textStart, textEnd) : (textEnd, textEnd);
            result.Add((begin, range.Item1, range.Item2));
            if (pi >= max) break;
        }
        return result;
    }

    /// <summary>
    /// Expand the buffer into leaf segments under the recursive hierarchical
    /// scanner: one collection pass records every break position by rank; a
    /// max-heap (split-largest-first) subdivides from those lists - no byte is ever
    /// rescanned. A child's frame is free: its ordinal among the parent's breaks at
    /// that rank, faster components reset to 1.
    /// </summary>
    internal static List<LeafSeg> ExpandLeaves(byte[] bytes, int threshold)
    {
        var byRank = new List<int>[9];
        for (int i = 0; i < 9; i++) byRank[i] = new List<int>();
        for (int i = 0; i < bytes.Length; i++)
        {
            int? d = DimOfByte(bytes[i]);
            if (d.HasValue) byRank[d.Value].Add(i);
        }

        // The break positions of `rank` inside [start, end), as a slice of byRank.
        static (int Lo, int Hi) BreaksIn(List<int> v, int start, int end)
        {
            int lo = v.BinarySearch(start);
            if (lo < 0) lo = ~lo;
            int hi = v.BinarySearch(end);
            if (hi < 0) hi = ~hi;
            return (lo, hi);
        }

        var leaves = new List<LeafSeg>();
        // PriorityQueue dequeues the smallest priority: (-size, start) pops the
        // largest segment first, ties broken by the smallest start - the Rust
        // BinaryHeap's order.
        var heap = new PriorityQueue<LeafSeg, (int NegSize, int Start)>();
        void Push(LeafSeg seg) => heap.Enqueue(seg, (-(seg.End - seg.Start), seg.Start));
        Push(new LeafSeg { Start = 0, End = bytes.Length, Rank = 0, Frame = Ones() });
        while (heap.Count > 0)
        {
            var seg = heap.Dequeue();
            int size = seg.End - seg.Start;
            int r = seg.Rank;
            if (size <= threshold || r > 8)
            {
                leaves.Add(new LeafSeg { Start = seg.Start, End = seg.End, Rank = 9, Frame = seg.Frame });
                continue;
            }
            var v = byRank[r];
            var (lo, hi) = BreaksIn(v, seg.Start, seg.End);
            if (lo == hi)
            {
                Push(new LeafSeg { Start = seg.Start, End = seg.End, Rank = r + 1, Frame = seg.Frame });
                continue;
            }
            if (r == 8)
            {
                // Lowest rank: group consecutive scroll ranges into leaves of at
                // least the threshold. A group's frame is free the same way.
                int groupStart = seg.Start;
                int scrollsBefore = 0;
                int groupScrolls = 0;
                for (int bi = lo; bi < hi; bi++)
                {
                    int p = v[bi];
                    if (p + 1 - groupStart >= threshold && p + 1 < seg.End)
                    {
                        var frame = (int[])seg.Frame.Clone();
                        frame[8] += scrollsBefore;
                        leaves.Add(new LeafSeg { Start = groupStart, End = p + 1, Rank = 9, Frame = frame });
                        groupStart = p + 1;
                        scrollsBefore += groupScrolls + 1;
                        groupScrolls = 0;
                    }
                    else
                    {
                        groupScrolls += 1;
                    }
                }
                var lastFrame = (int[])seg.Frame.Clone();
                lastFrame[8] += scrollsBefore;
                leaves.Add(new LeafSeg { Start = groupStart, End = seg.End, Rank = 9, Frame = lastFrame });
                continue;
            }
            // Split into child segments at this rank's breaks. Child 0 keeps the
            // parent frame; child i starts just after the i-th break of this rank.
            int childStart = seg.Start;
            int idx = 0;
            for (int bi = lo; bi < hi; bi++)
            {
                int p = v[bi];
                var frame = (int[])seg.Frame.Clone();
                if (idx >= 1)
                {
                    frame[r] += idx;
                    for (int f = r + 1; f < 9; f++) frame[f] = 1;
                }
                Push(new LeafSeg { Start = childStart, End = p + 1, Rank = r + 1, Frame = frame });
                childStart = p + 1;
                idx += 1;
            }
            if (childStart < seg.End)
            {
                var frame = (int[])seg.Frame.Clone();
                if (idx >= 1)
                {
                    frame[r] += idx;
                    for (int f = r + 1; f < 9; f++) frame[f] = 1;
                }
                Push(new LeafSeg { Start = childStart, End = seg.End, Rank = r + 1, Frame = frame });
            }
        }
        leaves.Sort((a, b) => a.Start.CompareTo(b.Start));
        return leaves;
    }

    /// <summary>
    /// The length of the valid UTF-8 prefix of bytes[start..start+length): `length`
    /// itself when the window is valid UTF-8, otherwise the offset (relative to
    /// start) of the first byte of the ill-formed sequence - the same value
    /// libphext-rs reports from Rust's from_utf8 error (valid_up_to). Well-formed
    /// byte sequences per Unicode Table 3-7.
    /// </summary>
    internal static int Utf8ValidLength(byte[] bytes, int start, int length)
    {
        int end = start + length;
        int i = start;
        while (i < end)
        {
            byte b = bytes[i];
            if (b < 0x80)
            {
                i++;
                continue;
            }
            int extra;
            int min2, max2;
            if (b >= 0xC2 && b <= 0xDF) { extra = 1; min2 = 0x80; max2 = 0xBF; }
            else if (b == 0xE0) { extra = 2; min2 = 0xA0; max2 = 0xBF; }
            else if (b >= 0xE1 && b <= 0xEC) { extra = 2; min2 = 0x80; max2 = 0xBF; }
            else if (b == 0xED) { extra = 2; min2 = 0x80; max2 = 0x9F; }
            else if (b >= 0xEE && b <= 0xEF) { extra = 2; min2 = 0x80; max2 = 0xBF; }
            else if (b == 0xF0) { extra = 3; min2 = 0x90; max2 = 0xBF; }
            else if (b >= 0xF1 && b <= 0xF3) { extra = 3; min2 = 0x80; max2 = 0xBF; }
            else if (b == 0xF4) { extra = 3; min2 = 0x80; max2 = 0x8F; }
            else return i - start; // 0x80..0xC1 and 0xF5..0xFF never lead a sequence
            if (i + extra >= end) return i - start; // truncated at the window's end
            byte b2 = bytes[i + 1];
            if (b2 < min2 || b2 > max2) return i - start;
            for (int k = 2; k <= extra; k++)
            {
                byte bk = bytes[i + k];
                if (bk < 0x80 || bk > 0xBF) return i - start;
            }
            i += extra + 1;
        }
        return length;
    }

    /// <summary>
    /// Parse one leaf segment into the indirect form: coordinate -> byte range in
    /// the WHOLE input. No scroll bytes are copied - this is the two-level map,
    /// level 1 (keep scrolls in an indirect two-level map so they only move into
    /// RAM once). Exactly one of the returned Map / Fault is non-null.
    /// </summary>
    internal static (FastMap<Coordinate, (int Start, int End)>? Map, SegmentFault? Fault) ParseLeafIndex(byte[] bytes, LeafSeg leaf)
    {
        int len = leaf.End - leaf.Start;
        int valid = Utf8ValidLength(bytes, leaf.Start, len);
        if (valid < len)
        {
            return (null, new SegmentFault(
                ArrToCoord(leaf.Frame),
                (leaf.Start, leaf.End),
                new FaultKind.InvalidUtf8(leaf.Start + valid)));
        }
        var map = new FastMap<Coordinate, (int Start, int End)>();
        foreach (var (local, rangeStart, rangeEnd) in TokenizeRanges(bytes, leaf.Start, len))
        {
            if (rangeEnd > rangeStart)
            {
                var abs = ArrToCoord(FuseArr(leaf.Frame, local));
                map[abs] = (leaf.Start + rangeStart, leaf.Start + rangeEnd);
            }
        }
        return (map, null);
    }

    /// <summary>
    /// Parse one leaf segment, materializing its scrolls.
    /// </summary>
    internal static (FastMap<Coordinate, string>? Map, SegmentFault? Fault) ParseLeaf(byte[] bytes, LeafSeg leaf)
    {
        var (index, fault) = ParseLeafIndex(bytes, leaf);
        if (fault is not null) return (null, fault);
        var map = new FastMap<Coordinate, string>(index!.Count);
        foreach (var kv in index)
        {
            // the segment validated as UTF-8 in ParseLeafIndex and every range
            // boundary is a char boundary (break bytes are ASCII), so this never fails
            map[kv.Key] = Encoding.UTF8.GetString(bytes, kv.Value.Start, kv.Value.End - kv.Value.Start);
        }
        return (map, null);
    }

    private static int HostCores() => Environment.ProcessorCount;

    internal static int EffectiveWorkers(int requested)
    {
        int cores = HostCores();
        int cap = Math.Max(cores * PhextEngine.MaxPoolFactor, 1);
        int want = requested == 0 ? cores : requested;
        return Math.Max(Math.Min(want, cap), 1);
    }

    internal static (FastMap<Coordinate, string> Map, List<SegmentFault> Faults) ExplodePar(byte[] bytes, LoadOptions opts)
    {
        var (map, faults, _) = ExplodeParWithReport(bytes, opts);
        return (map, faults);
    }

    internal static (FastMap<Coordinate, string> Map, List<SegmentFault> Faults, LoadReport Report) ExplodeParWithReport(byte[] bytes, LoadOptions opts)
    {
        var (index, faults, report) = ExplodeParIndexWithReport(bytes, opts);
        var map = new FastMap<Coordinate, string>(index.Count);
        foreach (var kv in index)
        {
            map[kv.Key] = Encoding.UTF8.GetString(bytes, kv.Value.Start, kv.Value.End - kv.Value.Start);
        }
        return (map, faults, report);
    }

    internal static (FastMap<Coordinate, (int Start, int End)> Index, List<SegmentFault> Faults) ExplodeParIndex(byte[] bytes, LoadOptions opts)
    {
        var (index, faults, _) = ExplodeParIndexWithReport(bytes, opts);
        return (index, faults);
    }

    internal static (FastMap<Coordinate, (int Start, int End)> Index, List<SegmentFault> Faults, LoadReport Report) ExplodeParIndexWithReport(byte[] bytes, LoadOptions opts)
    {
        int threshold = opts.LeafThreshold == 0 ? PhextEngine.DefaultLeafThreshold : opts.LeafThreshold;
        var leaves = ExpandLeaves(bytes, threshold);
        if (leaves.Count <= 1)
        {
            var leaf = leaves.Count == 0
                ? new LeafSeg { Start = 0, End = bytes.Length, Rank = 9, Frame = Ones() }
                : leaves[0];
            var (single, fault) = ParseLeafIndex(bytes, leaf);
            if (fault is not null)
            {
                return (new FastMap<Coordinate, (int Start, int End)>(),
                        new List<SegmentFault> { fault },
                        new LoadReport { WorkersUsed = 1, MaxInFlight = 1, Segments = 1, Scrolls = 0 });
            }
            return (single!,
                    new List<SegmentFault>(),
                    new LoadReport { WorkersUsed = 1, MaxInFlight = 1, Segments = 1, Scrolls = single!.Count });
        }

        int workers = Math.Min(EffectiveWorkers(opts.Workers), leaves.Count);
        // Largest-first dispatch order; merge still happens in segment order.
        // (OrderByDescending is a stable sort, like Rust's sort_by_key.)
        var order = Enumerable.Range(0, leaves.Count)
            .OrderByDescending(i => leaves[i].End - leaves[i].Start)
            .ToArray();
        var results = new (FastMap<Coordinate, (int Start, int End)>? Map, SegmentFault? Fault)[leaves.Count];
        int cursor = -1;
        int inFlight = 0;
        int maxInFlight = 0;
        var tasks = new Task[workers];
        for (int w = 0; w < workers; w++)
        {
            tasks[w] = Task.Run(() =>
            {
                while (true)
                {
                    int k = Interlocked.Increment(ref cursor);
                    if (k >= order.Length) return;
                    int idx = order[k];
                    int now = Interlocked.Increment(ref inFlight);
                    int observed;
                    while ((observed = Volatile.Read(ref maxInFlight)) < now)
                    {
                        if (Interlocked.CompareExchange(ref maxInFlight, now, observed) == observed) break;
                    }
                    results[idx] = ParseLeafIndex(bytes, leaves[idx]);
                    Interlocked.Decrement(ref inFlight);
                }
            });
        }
        Task.WaitAll(tasks);

        var faults = new List<SegmentFault>();
        int total = 0;
        foreach (var r in results)
        {
            if (r.Map is not null) total += r.Map.Count;
        }
        var merged = new FastMap<Coordinate, (int Start, int End)>(total);
        foreach (var r in results)
        {
            if (r.Map is not null)
            {
                foreach (var kv in r.Map) merged[kv.Key] = kv.Value;
            }
            else
            {
                faults.Add(r.Fault!);
            }
        }
        faults.Sort((a, b) => a.ByteRange.Start.CompareTo(b.ByteRange.Start));
        var report = new LoadReport
        {
            WorkersUsed = workers,
            MaxInFlight = Volatile.Read(ref maxInFlight),
            Segments = leaves.Count,
            Scrolls = merged.Count
        };
        return (merged, faults, report);
    }

    internal static (Dictionary<Coordinate, string> Map, List<SegmentFault> Faults) ExplodeBytes(byte[] bytes)
    {
        var opts = new LoadOptions { Workers = 1 };
        var (fast, faults) = ExplodePar(bytes, opts);
        var map = new Dictionary<Coordinate, string>(fast.Count);
        foreach (var kv in fast)
        {
            map[kv.Key] = kv.Value;
        }
        return (map, faults);
    }
}
