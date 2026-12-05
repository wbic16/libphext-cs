// ===========================================================================================================
// libphext-cs: The Fourth Root
// Phext.cs - Core operations for 11-dimensional plain hypertext
//
// Ported from: https://github.com/wbic16/libphext-rs
// Copyright: (c) 2024-2025 Will Bickford (Phext, Inc.)
// License: MIT
//
// Overview
// --------
// Phext is composable, relational text. It is composed of layers upon layers of plain text (scrolls).
// All text in a phext document is stored in subspace: a traditional buffer of utf8 text.
// Subspace enables you to orient yourself within petabyte volumes of text with dead reckoning.
//
// Coordinate Systems as Points
// ----------------------------
// A phext coordinate space is like a 3D coordinate system compressed fractally into a point.
// We make use of increasingly-larger dimension breaks to navigate this address space.
//
// Encoding (ASCII control codes repurposed as dimension breaks)
// -------------------------------------------------------------
//   Dimension  Designation  Description
//   ---------  -----------  ----------- 
//   1          CL           Column
//   2          LN           Line (0x0A)
//   3          SC           Scroll (0x17)
//   4          SN           Section (0x18)
//   5          CH           Chapter (0x19)
//   6          BK           Book (0x1A)
//   7          VM           Volume (0x1C)
//   8          CN           Collection (0x1D)
//   9          SR           Series (0x1E)
//   10         SF           Shelf (0x1F)
//   11         LB           Library (0x01)
// ===========================================================================================================

using System.Globalization;
using System.IO.Hashing;
using System.Text;

namespace Phext;

public static class PhextConstants
{
    // Phext dimension break characters (ASCII control codes)
    public const char LIBRARY_BREAK = '\x01';    // 11th dimension - replaces start of header
    public const char MORE_COWBELL = '\x07';     // i've got a fever...
    public const char LINE_BREAK = '\x0A';       // same as plain text
    public const char SCROLL_BREAK = '\x17';     // 3D Break - replaces End Transmission Block
    public const char SECTION_BREAK = '\x18';    // 4D Break - replaces Cancel Block
    public const char CHAPTER_BREAK = '\x19';    // 5D Break - replaces End of Tape
    public const char BOOK_BREAK = '\x1A';       // 6D Break - replaces Substitute
    public const char VOLUME_BREAK = '\x1C';     // 7D Break - replaces file separator
    public const char COLLECTION_BREAK = '\x1D'; // 8D Break - replaces group separator
    public const char SERIES_BREAK = '\x1E';     // 9D Break - replaces record separator
    public const char SHELF_BREAK = '\x1F';      // 10D Break - replaces unit separator
    public const char CHAIN_BREAK = '\x02';      // stream level - separates whole phexts within a chain; replaces start of text
    public const char CHAIN_CLOSE = '\x03';      // stream level - terminates a chain; replaces end of text

    // Address format delimiters
    public const char ADDRESS_MICRO_BREAK = '.';
    public const char ADDRESS_MACRO_BREAK = '/';
    public const char ADDRESS_MACRO_ALT = ';';

    /// <summary>
    /// Returns true if the byte is a phext dimension break (including line break)
    /// </summary>
    public static bool IsPhextBreak(byte b)
    {
        return b == LINE_BREAK ||
               b == SCROLL_BREAK ||
               b == SECTION_BREAK ||
               b == CHAPTER_BREAK ||
               b == BOOK_BREAK ||
               b == VOLUME_BREAK ||
               b == COLLECTION_BREAK ||
               b == SERIES_BREAK ||
               b == SHELF_BREAK ||
               b == LIBRARY_BREAK;
    }

    public static bool IsPhextBreak(char c) => IsPhextBreak((byte)c);
}

public class PhextEngine
{
    /// <summary>
    /// Checks if the buffer contains the MORE_COWBELL character
    /// </summary>
    public static bool CheckForCowbell(string phext)
    {
        return phext.Contains(PhextConstants.MORE_COWBELL);
    }


    /// <summary>
    /// Splits a string on a delimiter, preserving empty segments and a trailing
    /// empty tail (the semantics of Rust's str::split, which the reference
    /// implementation's split_on mirrors).
    /// </summary>
    private static List<string> SplitOn(string s, char delim)
    {
        return new List<string>(s.Split(delim));
    }

    /// <summary>
    /// Splits a stream into its chains. CHAIN_BREAK separates the member phexts
    /// of a chain; CHAIN_CLOSE terminates a chain, and whatever follows it opens
    /// the next one — so one stream may hold many chains. The stream's final
    /// chain is closed only when the stream ends with CHAIN_CLOSE.
    /// Splitting follows split semantics, so empty members and empty chains are
    /// preserved exactly: parse and serialize are byte-exact inverses for every
    /// stream.
    /// </summary>
    public static List<Chain> ParseChains(string input)
    {
        bool endsClosed = input.EndsWith(PhextConstants.CHAIN_CLOSE);
        var segments = SplitOn(input, PhextConstants.CHAIN_CLOSE);
        if (endsClosed)
        {
            // Split preserves the empty tail after a trailing delimiter; that
            // tail is the end of the stream, not the start of another chain
            segments.RemoveAt(segments.Count - 1);
        }
        int count = segments.Count;
        var chains = new List<Chain>();
        for (int i = 0; i < count; i++)
        {
            bool closed = endsClosed || i + 1 < count;
            chains.Add(new Chain(SplitOn(segments[i], PhextConstants.CHAIN_BREAK), closed));
        }
        return chains;
    }

    /// <summary>
    /// Serializes a stream of chains back into stream bytes: the inverse of
    /// <see cref="ParseChains"/>.
    /// </summary>
    public static string SerializeChains(List<Chain> chains)
    {
        var result = new StringBuilder();
        foreach (var chain in chains)
        {
            result.Append(chain.Serialize());
        }
        return result.ToString();
    }

    /// <summary>
    /// Parses a multiverse address: "$N:coord" names a scroll in universe N of a
    /// chain; a bare coordinate means universe 1. Returns null for a malformed
    /// universe prefix (missing colon, non-numeric N, or N below 1 — "$0:" is
    /// invalid), mirroring the reference's parse_universe_address.
    /// </summary>
    public static (int Universe, Coordinate Coordinate)? ParseUniverseAddress(string address)
    {
        int universe;
        string coordPart;
        if (address.StartsWith('$'))
        {
            string rest = address.Substring(1);
            int colon = rest.IndexOf(':');
            if (colon < 0) return null;
            string num = rest.Substring(0, colon);
            if (!int.TryParse(num, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out universe))
            {
                return null;
            }
            if (universe < 1) return null;
            coordPart = rest.Substring(colon + 1);
        }
        else
        {
            universe = 1;
            coordPart = address;
        }
        return (universe, Coordinate.FromString(coordPart));
    }

    /// <summary>
    /// Finds the start and end offsets for the given coordinate within subspace
    /// </summary>
    public static SubspaceBeacon GetSubspaceCoordinates(byte[] subspace, Coordinate target)
    {
        var walker = new Coordinate();
        var best = new Coordinate();
        int subspaceIndex = 0;
        int start = 0;
        int end = 0;
        int stage = 0;
        int max = subspace.Length;

        // The walker only moves on a dimension break, so compare it with the target once per
        // break instead of several times per byte.
        int order = walker.CompareTo(target);

        while (subspaceIndex < max)
        {
            byte next = subspace[subspaceIndex];

            if (stage == 0)
            {
                if (order == 0)
                {
                    stage = 1;
                    start = subspaceIndex;
                    best.CopyFrom(walker);
                }
                if (order < 0)
                {
                    best.CopyFrom(walker);
                }
            }

            if (stage < 2 && order > 0)
            {
                if (stage == 0) start = subspaceIndex - 1;
                end = subspaceIndex - 1;
                stage = 2;
            }

            if (ApplyBreak(walker, next))
            {
                order = walker.CompareTo(target);
            }

            if (stage < 2 && order > 0)
            {
                end = subspaceIndex;
                stage = 2;
            }

            subspaceIndex++;
        }

        if (stage == 1 && order == 0)
        {
            end = max;
            stage = 2;
        }

        if (stage == 0)
        {
            start = max;
            end = max;
        }

        return new SubspaceBeacon(start, end, best);
    }

    /// <summary>
    /// Retrieves the scroll text at the given coordinate
    /// </summary>
    public static string Fetch(string phext, Coordinate target)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(phext);
        var parts = GetSubspaceCoordinates(bytes, target);

        int start = parts.Start;
        int end = parts.End;

        if (end > start)
        {
            int length = end - start;
            return Encoding.UTF8.GetString(bytes, start, length);
        }

        return "";
    }

    /// <summary>
    /// Replaces the scroll at the given coordinate with new content
    /// </summary>
    public static string Replace(string phext, Coordinate location, string scroll)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(phext);
        var parts = GetSubspaceCoordinates(bytes, location);
        int start = parts.Start;
        int end = parts.End;
        var subspaceCoordinate = new Coordinate(parts.Best);

        var fixup = new List<byte>();

        while (subspaceCoordinate.Library < location.Library)
        {
            fixup.Add((byte)PhextConstants.LIBRARY_BREAK);
            subspaceCoordinate.LibraryBreak();
        }
        while (subspaceCoordinate.Shelf < location.Shelf)
        {
            fixup.Add((byte)PhextConstants.SHELF_BREAK);
            subspaceCoordinate.ShelfBreak();
        }
        while (subspaceCoordinate.Series < location.Series)
        {
            fixup.Add((byte)PhextConstants.SERIES_BREAK);
            subspaceCoordinate.SeriesBreak();
        }
        while (subspaceCoordinate.Collection < location.Collection)
        {
            fixup.Add((byte)PhextConstants.COLLECTION_BREAK);
            subspaceCoordinate.CollectionBreak();
        }
        while (subspaceCoordinate.Volume < location.Volume)
        {
            fixup.Add((byte)PhextConstants.VOLUME_BREAK);
            subspaceCoordinate.VolumeBreak();
        }
        while (subspaceCoordinate.Book < location.Book)
        {
            fixup.Add((byte)PhextConstants.BOOK_BREAK);
            subspaceCoordinate.BookBreak();
        }
        while (subspaceCoordinate.Chapter < location.Chapter)
        {
            fixup.Add((byte)PhextConstants.CHAPTER_BREAK);
            subspaceCoordinate.ChapterBreak();
        }
        while (subspaceCoordinate.Section < location.Section)
        {
            fixup.Add((byte)PhextConstants.SECTION_BREAK);
            subspaceCoordinate.SectionBreak();
        }
        while (subspaceCoordinate.Scroll < location.Scroll)
        {
            fixup.Add((byte)PhextConstants.SCROLL_BREAK);
            subspaceCoordinate.ScrollBreak();
        }

        byte[] scrollBytes = Encoding.UTF8.GetBytes(scroll);
        int max = bytes.Length;
        if (end > max) end = max;

        var result = new List<byte>();
        result.AddRange(bytes.Take(start));
        result.AddRange(fixup);
        result.AddRange(scrollBytes);
        result.AddRange(bytes.Skip(end));

        return Encoding.UTF8.GetString(result.ToArray());
    }

    /// <summary>
    /// Inserts content at the end of the scroll at the given coordinate
    /// </summary>
    public static string Insert(string phext, Coordinate location, string scroll)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(phext);
        var parts = GetSubspaceCoordinates(bytes, location);
        int end = parts.End;
        var subspaceCoordinate = new Coordinate(parts.Best);

        var fixup = new List<byte>();

        while (subspaceCoordinate.Library < location.Library)
        {
            fixup.Add((byte)PhextConstants.LIBRARY_BREAK);
            subspaceCoordinate.LibraryBreak();
        }
        while (subspaceCoordinate.Shelf < location.Shelf)
        {
            fixup.Add((byte)PhextConstants.SHELF_BREAK);
            subspaceCoordinate.ShelfBreak();
        }
        while (subspaceCoordinate.Series < location.Series)
        {
            fixup.Add((byte)PhextConstants.SERIES_BREAK);
            subspaceCoordinate.SeriesBreak();
        }
        while (subspaceCoordinate.Collection < location.Collection)
        {
            fixup.Add((byte)PhextConstants.COLLECTION_BREAK);
            subspaceCoordinate.CollectionBreak();
        }
        while (subspaceCoordinate.Volume < location.Volume)
        {
            fixup.Add((byte)PhextConstants.VOLUME_BREAK);
            subspaceCoordinate.VolumeBreak();
        }
        while (subspaceCoordinate.Book < location.Book)
        {
            fixup.Add((byte)PhextConstants.BOOK_BREAK);
            subspaceCoordinate.BookBreak();
        }
        while (subspaceCoordinate.Chapter < location.Chapter)
        {
            fixup.Add((byte)PhextConstants.CHAPTER_BREAK);
            subspaceCoordinate.ChapterBreak();
        }
        while (subspaceCoordinate.Section < location.Section)
        {
            fixup.Add((byte)PhextConstants.SECTION_BREAK);
            subspaceCoordinate.SectionBreak();
        }
        while (subspaceCoordinate.Scroll < location.Scroll)
        {
            fixup.Add((byte)PhextConstants.SCROLL_BREAK);
            subspaceCoordinate.ScrollBreak();
        }

        byte[] scrollBytes = Encoding.UTF8.GetBytes(scroll);

        var result = new List<byte>();
        result.AddRange(bytes.Take(end));
        result.AddRange(fixup);
        result.AddRange(scrollBytes);
        result.AddRange(bytes.Skip(end));

        return Encoding.UTF8.GetString(result.ToArray());
    }

    /// <summary>
    /// Removes the scroll at the given coordinate
    /// </summary>
    public static string Remove(string phext, Coordinate location)
    {
        string phase1 = Replace(phext, location, "");
        return Normalize(phase1);
    }

    /// <summary>
    /// Replaces content within a range of coordinates
    /// </summary>
    public static string RangeReplace(string phext, Range location, string scroll)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(phext);
        var partsStart = GetSubspaceCoordinates(bytes, location.Start);
        var partsEnd = GetSubspaceCoordinates(bytes, location.End);

        int start = partsStart.Start;
        int end = partsEnd.End;
        int max = bytes.Length;
        if (end > max) end = max;

        byte[] scrollBytes = Encoding.UTF8.GetBytes(scroll);

        var result = new List<byte>();
        result.AddRange(bytes.Take(start));
        result.AddRange(scrollBytes);
        result.AddRange(bytes.Skip(end));

        return Encoding.UTF8.GetString(result.ToArray());
    }

    /// <summary>
    /// Retrieves the next scroll from the given string, starting from the specified coordinate
    /// </summary>
    public static (PositionedScroll scroll, Coordinate nextStart, string remaining) NextScroll(string phext, Coordinate start)
    {
        var location = new Coordinate(start);
        byte[] p = Encoding.UTF8.GetBytes(phext);
        var output = new List<byte>();
        var remaining = new List<byte>();
        int pi = 0;
        var begin = new Coordinate(start);
        int pmax = p.Length;

        while (pi < pmax)
        {
            char test = (char)p[pi];
            bool dimensionBreak = false;

            if (test == PhextConstants.SCROLL_BREAK) { location.ScrollBreak(); dimensionBreak = true; }
            if (test == PhextConstants.SECTION_BREAK) { location.SectionBreak(); dimensionBreak = true; }
            if (test == PhextConstants.CHAPTER_BREAK) { location.ChapterBreak(); dimensionBreak = true; }
            if (test == PhextConstants.BOOK_BREAK) { location.BookBreak(); dimensionBreak = true; }
            if (test == PhextConstants.VOLUME_BREAK) { location.VolumeBreak(); dimensionBreak = true; }
            if (test == PhextConstants.COLLECTION_BREAK) { location.CollectionBreak(); dimensionBreak = true; }
            if (test == PhextConstants.SERIES_BREAK) { location.SeriesBreak(); dimensionBreak = true; }
            if (test == PhextConstants.SHELF_BREAK) { location.ShelfBreak(); dimensionBreak = true; }
            if (test == PhextConstants.LIBRARY_BREAK) { location.LibraryBreak(); dimensionBreak = true; }

            if (dimensionBreak)
            {
                if (output.Count > 0)
                {
                    pi++;
                    break;
                }
            }
            else
            {
                begin.CopyFrom(location);
                output.Add(p[pi]);
            }
            pi++;
        }

        while (pi < p.Length)
        {
            remaining.Add(p[pi]);
            pi++;
        }

        var outScroll = new PositionedScroll(begin, Encoding.UTF8.GetString(output.ToArray()));
        return (outScroll, location, Encoding.UTF8.GetString(remaining.ToArray()));
    }

    /// <summary>
    /// Transforms a packed phext buffer into a list of positioned scrolls (phokens)
    /// </summary>
    /// <remarks>
    /// Single pass over the UTF-8 encoding of the buffer. This produces exactly what calling
    /// <see cref="NextScroll"/> in a loop produces, without re-encoding and copying the rest of
    /// the document for every scroll (which made large documents quadratic). Dimension breaks
    /// are ASCII, so they never occur inside a multibyte UTF-8 sequence and every scroll is a
    /// whole run of characters.
    /// </remarks>
    public static List<PositionedScroll> Phokenize(string phext)
    {
        byte[] p = Encoding.UTF8.GetBytes(phext);
        var result = new List<PositionedScroll>();
        var location = new Coordinate();
        int pi = 0;
        int pmax = p.Length;

        while (true)
        {
            // One NextScroll step: skip leading breaks, take the run of text, consume the break after it.
            var begin = new Coordinate(location);
            int textStart = -1;
            int textEnd = pmax;

            while (pi < pmax)
            {
                byte test = p[pi];
                if (ApplyBreak(location, test))
                {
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
                    begin.CopyFrom(location);
                }
                pi++;
            }

            string scroll = textStart >= 0 ? Encoding.UTF8.GetString(p, textStart, textEnd - textStart) : "";
            result.Add(new PositionedScroll(begin, scroll));
            if (pi >= pmax) break;
        }

        return result;
    }

    /// <summary>
    /// Advances the coordinate if the byte is a dimension break (line breaks excluded)
    /// </summary>
    private static bool ApplyBreak(Coordinate location, byte test)
    {
        switch ((char)test)
        {
            case PhextConstants.SCROLL_BREAK: location.ScrollBreak(); return true;
            case PhextConstants.SECTION_BREAK: location.SectionBreak(); return true;
            case PhextConstants.CHAPTER_BREAK: location.ChapterBreak(); return true;
            case PhextConstants.BOOK_BREAK: location.BookBreak(); return true;
            case PhextConstants.VOLUME_BREAK: location.VolumeBreak(); return true;
            case PhextConstants.COLLECTION_BREAK: location.CollectionBreak(); return true;
            case PhextConstants.SERIES_BREAK: location.SeriesBreak(); return true;
            case PhextConstants.SHELF_BREAK: location.ShelfBreak(); return true;
            case PhextConstants.LIBRARY_BREAK: location.LibraryBreak(); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Serializes a list of positioned scrolls back into a phext buffer
    /// </summary>
    public static string Dephokenize(List<PositionedScroll> tokens)
    {
        var result = new StringBuilder();
        var coord = new Coordinate();

        foreach (var ps in tokens)
        {
            if (!string.IsNullOrEmpty(ps.Scroll))
            {
                result.Append(AppendScroll(ps, coord));
                // The tracked coordinate advances only when bytes were emitted.
                // Advancing it for a skipped empty scroll undercounts the breaks
                // the next scroll needs and misplaces every scroll after it -
                // the mirror image of the Explode defect (empty scrolls do not
                // exist, so they cannot move the write position). (0.6.2)
                coord = new Coordinate(ps.Coord);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Emits the delimiters and text required to append a positioned scroll
    /// </summary>
    public static string AppendScroll(PositionedScroll token, Coordinate coord)
    {
        var output = new StringBuilder();
        var current = new Coordinate(coord);

        while (current < token.Coord)
        {
            if (current.Library < token.Coord.Library) { output.Append(PhextConstants.LIBRARY_BREAK); current.LibraryBreak(); continue; }
            if (current.Shelf < token.Coord.Shelf) { output.Append(PhextConstants.SHELF_BREAK); current.ShelfBreak(); continue; }
            if (current.Series < token.Coord.Series) { output.Append(PhextConstants.SERIES_BREAK); current.SeriesBreak(); continue; }
            if (current.Collection < token.Coord.Collection) { output.Append(PhextConstants.COLLECTION_BREAK); current.CollectionBreak(); continue; }
            if (current.Volume < token.Coord.Volume) { output.Append(PhextConstants.VOLUME_BREAK); current.VolumeBreak(); continue; }
            if (current.Book < token.Coord.Book) { output.Append(PhextConstants.BOOK_BREAK); current.BookBreak(); continue; }
            if (current.Chapter < token.Coord.Chapter) { output.Append(PhextConstants.CHAPTER_BREAK); current.ChapterBreak(); continue; }
            if (current.Section < token.Coord.Section) { output.Append(PhextConstants.SECTION_BREAK); current.SectionBreak(); continue; }
            if (current.Scroll < token.Coord.Scroll) { output.Append(PhextConstants.SCROLL_BREAK); current.ScrollBreak(); continue; }
        }

        output.Append(token.Scroll);
        return output.ToString();
    }

    /// <summary>
    /// Explodes a phext into a dictionary of coordinates to scroll content
    /// </summary>
    public static Dictionary<Coordinate, string> Explode(string phext)
    {
        var hash = new Dictionary<Coordinate, string>();
        ExplodeInto(hash, phext);
        return hash;
    }

    /// <summary>
    /// Explodes <paramref name="phext"/> into a caller-owned map (fusion lands in the
    /// caller's map; with a scroll-count hint the caller can size the map once and fuse
    /// with a single pass). Built on <see cref="Spans"/>: no per-scroll Phokenize
    /// intermediate. A scroll exists iff it holds at least one byte - that is the phext
    /// definition (0.6.2). Delimiter runs between distant scrolls tokenize as empty
    /// positioned slots in Phokenize; they are addressing, not content, and never
    /// materialize here, because Spans reports only non-empty scrolls.
    /// </summary>
    public static void ExplodeInto(Dictionary<Coordinate, string> map, string phext)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(phext);
        foreach (var span in Spans(phext))
        {
            map[new Coordinate(span.Coord)] = Encoding.UTF8.GetString(bytes, span.Start, span.End - span.Start);
        }
    }

    /// <summary>
    /// Implodes a dictionary of coordinates back into a phext buffer
    /// </summary>
    public static string Implode(Dictionary<Coordinate, string> map)
    {
        var vec = map.Select(kv => new PositionedScroll(kv.Key, kv.Value)).ToList();
        vec.Sort();
        return Dephokenize(vec);
    }

    /// <summary>
    /// Zipper-merges two phext documents
    /// </summary>
    public static string Merge(string left, string right)
    {
        var tl = Phokenize(left);
        var tr = Phokenize(right);
        int tli = 0, tri = 0;
        int maxtl = tl.Count, maxtr = tr.Count;
        var result = new StringBuilder();
        var coord = new Coordinate();

        while (true)
        {
            bool haveLeft = tli < maxtl;
            bool haveRight = tri < maxtr;

            bool pickLeft = haveLeft && (!haveRight || tl[tli].Coord <= tr[tri].Coord);
            bool pickRight = haveRight && (!haveLeft || tr[tri].Coord <= tl[tli].Coord);

            if (pickLeft)
            {
                result.Append(AppendScroll(new PositionedScroll(tl[tli]), coord));
                coord = new Coordinate(tl[tli].Coord);
                tli++;
            }
            if (pickRight)
            {
                result.Append(AppendScroll(new PositionedScroll(tr[tri]), coord));
                coord = new Coordinate(tr[tri].Coord);
                tri++;
            }

            if (!pickLeft && !pickRight) break;
        }

        return result.ToString();
    }

    /// <summary>
    /// Subtracts scrolls from left where there is also content at those coordinates in right
    /// </summary>
    public static string Subtract(string left, string right)
    {
        var pl = Phokenize(left);
        var pr = Phokenize(right);
        var result = new StringBuilder();
        int pri = 0;
        int max = pr.Count;
        var coord = new Coordinate();

        foreach (var token in pl)
        {
            bool doAppend = pri == max;

            if (pri < max)
            {
                var compare = pr[pri];
                if (token.Coord < compare.Coord)
                {
                    doAppend = true;
                }
                else if (token.Coord == compare.Coord)
                {
                    pri++;
                }
            }

            if (doAppend)
            {
                result.Append(AppendScroll(new PositionedScroll(token), coord));
                coord = new Coordinate(token.Coord);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Normalizes a phext by removing empty scrolls
    /// </summary>
    public static string Normalize(string phext)
    {
        var arr = Phokenize(phext);
        return Dephokenize(arr);
    }

    /// <summary>
    /// Expands all dimension breaks by one level (line->scroll, scroll->section, etc.)
    /// </summary>
    public static string Expand(string phext)
    {
        var buffer = Encoding.UTF8.GetBytes(phext);
        for (int p = 0; p < buffer.Length; p++)
        {
            if (buffer[p] == PhextConstants.LINE_BREAK) buffer[p] = (byte)PhextConstants.SCROLL_BREAK;
            else if (buffer[p] == PhextConstants.SCROLL_BREAK) buffer[p] = (byte)PhextConstants.SECTION_BREAK;
            else if (buffer[p] == PhextConstants.SECTION_BREAK) buffer[p] = (byte)PhextConstants.CHAPTER_BREAK;
            else if (buffer[p] == PhextConstants.CHAPTER_BREAK) buffer[p] = (byte)PhextConstants.BOOK_BREAK;
            else if (buffer[p] == PhextConstants.BOOK_BREAK) buffer[p] = (byte)PhextConstants.VOLUME_BREAK;
            else if (buffer[p] == PhextConstants.VOLUME_BREAK) buffer[p] = (byte)PhextConstants.COLLECTION_BREAK;
            else if (buffer[p] == PhextConstants.COLLECTION_BREAK) buffer[p] = (byte)PhextConstants.SERIES_BREAK;
            else if (buffer[p] == PhextConstants.SERIES_BREAK) buffer[p] = (byte)PhextConstants.SHELF_BREAK;
            else if (buffer[p] == PhextConstants.SHELF_BREAK) buffer[p] = (byte)PhextConstants.LIBRARY_BREAK;
        }
        return Encoding.UTF8.GetString(buffer);
    }

    /// <summary>
    /// Contracts all dimension breaks by one level (library->shelf, shelf->series, etc.)
    /// </summary>
    public static string Contract(string phext)
    {
        var buffer = Encoding.UTF8.GetBytes(phext);
        for (int p = 0; p < buffer.Length; p++)
        {
            if (buffer[p] == PhextConstants.LIBRARY_BREAK) buffer[p] = (byte)PhextConstants.SHELF_BREAK;
            else if (buffer[p] == PhextConstants.SHELF_BREAK) buffer[p] = (byte)PhextConstants.SERIES_BREAK;
            else if (buffer[p] == PhextConstants.SERIES_BREAK) buffer[p] = (byte)PhextConstants.COLLECTION_BREAK;
            else if (buffer[p] == PhextConstants.COLLECTION_BREAK) buffer[p] = (byte)PhextConstants.VOLUME_BREAK;
            else if (buffer[p] == PhextConstants.VOLUME_BREAK) buffer[p] = (byte)PhextConstants.BOOK_BREAK;
            else if (buffer[p] == PhextConstants.BOOK_BREAK) buffer[p] = (byte)PhextConstants.CHAPTER_BREAK;
            else if (buffer[p] == PhextConstants.CHAPTER_BREAK) buffer[p] = (byte)PhextConstants.SECTION_BREAK;
            else if (buffer[p] == PhextConstants.SECTION_BREAK) buffer[p] = (byte)PhextConstants.SCROLL_BREAK;
            else if (buffer[p] == PhextConstants.SCROLL_BREAK) buffer[p] = (byte)PhextConstants.LINE_BREAK;
        }
        return Encoding.UTF8.GetString(buffer);
    }

    /// <summary>
    /// Creates a one-line summary of a scroll (max 32 chars)
    /// </summary>
    public static string CreateSummary(string phext)
    {
        byte[] buffer = Encoding.UTF8.GetBytes(phext);
        int limit = Math.Min(32, buffer.Length);
        var summary = new List<byte>();

        for (int i = 0; i < limit; i++)
        {
            if (PhextConstants.IsPhextBreak(buffer[i])) break;
            summary.Add(buffer[i]);
        }

        if (summary.Count < buffer.Length)
        {
            summary.Add((byte)'.');
            summary.Add((byte)'.');
            summary.Add((byte)'.');
        }

        return Encoding.UTF8.GetString(summary.ToArray());
    }

    /// <summary>
    /// Creates an HTML navigation map of the phext
    /// </summary>
    public static string Navmap(string urlbase, string phext)
    {
        var phokens = Phokenize(phext);
        var result = new StringBuilder();

        if (phokens.Count > 0)
        {
            result.AppendLine("<ul>");
        }

        foreach (var phoken in phokens)
        {
            result.AppendLine($"<li><a href=\"{urlbase}{phoken.Coord.ToUrlEncoded()}\">{phoken.Coord} {CreateSummary(phoken.Scroll)}</a></li>");
        }

        if (phokens.Count > 0)
        {
            result.AppendLine("</ul>");
        }

        return result.ToString();
    }

    /// <summary>
    /// Creates a text-based navigation map of the phext
    /// </summary>
    public static string Textmap(string phext)
    {
        var phokens = Phokenize(phext);
        var result = new StringBuilder();

        foreach (var phoken in phokens)
        {
            result.AppendLine($"* {phoken.Coord}: {CreateSummary(phoken.Scroll)}");
        }

        return result.ToString();
    }

    /// <summary>
    /// Computes the XXH3-128 checksum of a scroll, as 32 lowercase hex digits.
    /// Byte-identical to libphext-rs `checksum` (xxhash-rust xxh3_128, formatted as the
    /// u128 value in hex, zero-padded to 32): the digest bytes System.IO.Hashing returns
    /// are exactly that hex string. Verified against the reference implementation's
    /// pinned vectors in tests/ChecksumTests.cs. (Through 0.6.1 this was an MD5 stand-in;
    /// 0.6.2's checked scrolls and commit markers bind cross-implementation
    /// verification to the real checksum, so the stand-in had to go.)
    /// </summary>
    public static string Checksum(string phext)
    {
        byte[] buffer = Encoding.UTF8.GetBytes(phext);
        byte[] hash = XxHash128.Hash(buffer);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// Computes a hierarchical manifest of checksums for each scroll
    /// </summary>
    public static string Manifest(string phext)
    {
        var phokens = Phokenize(phext);
        for (int i = 0; i < phokens.Count; i++)
        {
            phokens[i].Scroll = Checksum(phokens[i].Scroll);
        }
        return Dephokenize(phokens);
    }

    /// <summary>
    /// Computes a soundex-style phonetic encoding for a scroll
    /// </summary>
    private static string SoundexInternal(string text)
    {
        const string letter1 = "bpfv";
        const string letter2 = "cskgjqxz";
        const string letter3 = "dt";
        const string letter4 = "l";
        const string letter5 = "mn";
        const string letter6 = "r";

        int value = 1;
        foreach (char c in text.ToLowerInvariant())
        {
            if (letter1.Contains(c)) { value += 1; continue; }
            if (letter2.Contains(c)) { value += 2; continue; }
            if (letter3.Contains(c)) { value += 3; continue; }
            if (letter4.Contains(c)) { value += 4; continue; }
            if (letter5.Contains(c)) { value += 5; continue; }
            if (letter6.Contains(c)) { value += 6; continue; }
        }

        return (value % 99).ToString();
    }

    /// <summary>
    /// Computes a hierarchical soundex of the phext
    /// </summary>
    public static string SoundexV1(string phext)
    {
        var phokens = Phokenize(phext);
        for (int i = 0; i < phokens.Count; i++)
        {
            phokens[i].Scroll = SoundexInternal(phokens[i].Scroll);
        }
        return Dephokenize(phokens);
    }

    /// <summary>
    /// Computes the offsets of each scroll in the phext
    /// </summary>
    private static List<PositionedScroll> IndexPhokens(string phext)
    {
        var phokens = Phokenize(phext);
        int offset = 0;
        var coord = new Coordinate();
        var output = new List<PositionedScroll>();

        for (int i = 0; i < phokens.Count; i++)
        {
            var reference = phokens[i].Coord;
            while (coord.Library < reference.Library) { coord.LibraryBreak(); offset++; }
            while (coord.Shelf < reference.Shelf) { coord.ShelfBreak(); offset++; }
            while (coord.Series < reference.Series) { coord.SeriesBreak(); offset++; }
            while (coord.Collection < reference.Collection) { coord.CollectionBreak(); offset++; }
            while (coord.Volume < reference.Volume) { coord.VolumeBreak(); offset++; }
            while (coord.Book < reference.Book) { coord.BookBreak(); offset++; }
            while (coord.Chapter < reference.Chapter) { coord.ChapterBreak(); offset++; }
            while (coord.Section < reference.Section) { coord.SectionBreak(); offset++; }
            while (coord.Scroll < reference.Scroll) { coord.ScrollBreak(); offset++; }

            output.Add(new PositionedScroll(new Coordinate(coord), offset.ToString()));
            // byte length, matching libphext-rs (scroll.len() is bytes there)
            offset += Encoding.UTF8.GetByteCount(phokens[i].Scroll);
        }

        return output;
    }

    /// <summary>
    /// Computes a hierarchical map of scroll offsets in phext format
    /// </summary>
    public static string Index(string phext)
    {
        var output = IndexPhokens(phext);
        return Dephokenize(output);
    }

    /// <summary>
    /// Computes the byte offset of a specific scroll coordinate
    /// </summary>
    public static int Offset(string phext, Coordinate coord)
    {
        var output = IndexPhokens(phext);

        var best = new Coordinate();
        bool matched = false;
        var fetchCoord = new Coordinate(coord);

        foreach (var phoken in output)
        {
            if (phoken.Coord <= coord)
            {
                best.CopyFrom(phoken.Coord);
            }
            if (phoken.Coord == coord)
            {
                matched = true;
            }
        }

        if (!matched)
        {
            fetchCoord.CopyFrom(best);
        }

        string index = Dephokenize(output);
        string offsetStr = Fetch(index, fetchCoord);
        return int.TryParse(offsetStr, out int result) ? result : 0;
    }

    // -------------------------------------------------------------------------------------------------------
    // Span index and progressive TOC (0.6.2-0.6.4, ported from libphext-rs src/phext.rs).
    //
    // Spans is the borrowed form of Phokenize: the same dimension-break walk, recording
    // UTF-8 byte ranges instead of allocating a string per scroll. The TOC modes are
    // built on it in a single pass; scroll bodies are never copied. Empty-scroll
    // contract, as in Explode: a scroll exists iff it holds at least one byte, so spans
    // reports only non-empty scrolls.
    // -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Builds a borrowed span index over <paramref name="phext"/>: one
    /// <see cref="ScrollSpan"/> per scroll, in document order, giving each scroll's
    /// coordinate and the byte range of its text in the document's UTF-8 encoding. For
    /// every returned span, the UTF-8 bytes at [Start, End) are exactly the scroll
    /// <see cref="Explode"/> returns at that coordinate, and Start is the offset
    /// <see cref="Offset"/> reports for it. Delimiter runs that encode empty scrolls
    /// produce no span; an empty document, or a document of only delimiters, produces
    /// no spans. Chain bytes (0x02 / 0x03) are not dimension breaks, so - exactly as in
    /// Phokenize and Explode - they are scroll content here.
    /// </summary>
    public static List<ScrollSpan> Spans(string phext)
    {
        byte[] p = Encoding.UTF8.GetBytes(phext);
        var result = new List<ScrollSpan>();
        var coord = new Coordinate();
        int pi = 0;
        int max = p.Length;

        while (true)
        {
            var begin = new Coordinate(coord);
            int textStart = -1;
            int textEnd = max;

            while (pi < max)
            {
                byte b = p[pi];
                if (ApplyBreak(coord, b))
                {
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
                    begin.CopyFrom(coord);
                }
                pi++;
            }

            if (textStart >= 0)
            {
                result.Add(new ScrollSpan(begin, textStart, textEnd));
            }
            if (pi >= max) break;
        }

        return result;
    }

    /// <summary>
    /// The nine components of a coordinate in address order - library, shelf, series,
    /// collection, volume, book, chapter, section, scroll - the order TOC prefixes
    /// match against.
    /// </summary>
    private static int[] CoordinateComponents(Coordinate coord)
    {
        return new[]
        {
            coord.Library, coord.Shelf, coord.Series,
            coord.Collection, coord.Volume, coord.Book,
            coord.Chapter, coord.Section, coord.Scroll
        };
    }

    private static bool PrefixMatches(int[] components, int[] prefix)
    {
        for (int i = 0; i < prefix.Length; i++)
        {
            if (components[i] != prefix[i]) return false;
        }
        return true;
    }

    /// <summary>
    /// The progressive table of contents: given a coordinate prefix - the leading
    /// prefix.Length address components, 0 to 8 of them - returns one
    /// <see cref="TocChild"/> per distinct value the next dimension takes under that
    /// prefix, sorted ascending, each with the scroll count and total scroll bytes of
    /// its subtree. A prefix of 9 or more components has no next dimension and yields
    /// an empty listing, as does a prefix no scroll matches. The children partition
    /// their parent: their scrolls and bytes sum to <see cref="TocSummary"/> of the
    /// same prefix.
    /// </summary>
    public static List<TocChild> TocChildren(string phext, int[] prefix)
    {
        var result = new List<TocChild>();
        int depth = prefix.Length;
        if (depth >= 9) return result;
        var groups = new SortedDictionary<int, (int Scrolls, int Bytes)>();
        foreach (var span in Spans(phext))
        {
            int[] components = CoordinateComponents(span.Coord);
            if (PrefixMatches(components, prefix))
            {
                int value = components[depth];
                (int Scrolls, int Bytes) entry = groups.TryGetValue(value, out var found) ? found : (0, 0);
                groups[value] = (entry.Scrolls + 1, entry.Bytes + span.Length);
            }
        }
        foreach (var kv in groups)
        {
            result.Add(new TocChild(kv.Key, kv.Value.Scrolls, kv.Value.Bytes));
        }
        return result;
    }

    /// <summary>
    /// The size of a subtree: the number of scrolls under <paramref name="prefix"/> (0
    /// to 9 leading address components) and their total byte length. A full
    /// 9-component prefix summarizes a single scroll - 1 scroll if it is populated, 0
    /// if it is not.
    /// </summary>
    public static TocSummary TocSummary(string phext, int[] prefix)
    {
        var result = new TocSummary(0, 0);
        if (prefix.Length > 9) return result;
        foreach (var span in Spans(phext))
        {
            int[] components = CoordinateComponents(span.Coord);
            if (PrefixMatches(components, prefix))
            {
                result.Scrolls += 1;
                result.Bytes += span.Length;
            }
        }
        return result;
    }

    /// <summary>
    /// Every scroll under <paramref name="prefix"/> (0 to 9 leading address
    /// components), in document order, as a <see cref="TocScroll"/>: full coordinate
    /// plus byte length, no bodies. A full 9-component prefix yields the single scroll
    /// at that coordinate, if populated.
    /// </summary>
    public static List<TocScroll> TocScrolls(string phext, int[] prefix)
    {
        var result = new List<TocScroll>();
        if (prefix.Length > 9) return result;
        foreach (var span in Spans(phext))
        {
            int[] components = CoordinateComponents(span.Coord);
            if (PrefixMatches(components, prefix))
            {
                result.Add(new TocScroll(span.Coord, span.Length));
            }
        }
        return result;
    }

    /// <summary>
    /// Every scroll whose coordinate ENDS with <paramref name="suffix"/> - the trailing
    /// 1 to 9 address components - in document order, as <see cref="TocScroll"/>
    /// entries. The relationship primitive: scrolls that share a chapter.section.scroll
    /// suffix are related wherever their library-through-book parents live. A
    /// 9-component suffix is a full coordinate and yields at most one scroll; an empty
    /// suffix yields every scroll, as TocScrolls with an empty prefix does.
    /// </summary>
    public static List<TocScroll> TocScrollsBySuffix(string phext, int[] suffix)
    {
        var result = new List<TocScroll>();
        if (suffix.Length > 9) return result;
        int offset = 9 - suffix.Length;
        foreach (var span in Spans(phext))
        {
            int[] components = CoordinateComponents(span.Coord);
            bool matches = true;
            for (int i = 0; i < suffix.Length; i++)
            {
                if (components[offset + i] != suffix[i]) { matches = false; break; }
            }
            if (matches)
            {
                result.Add(new TocScroll(span.Coord, span.Length));
            }
        }
        return result;
    }

    // -------------------------------------------------------------------------------------------------------
    // v0.6.2 - append, integrity, and commit primitives (ported from libphext-rs
    // src/phext.rs). These exist because a phext *store* needs three things the document
    // API did not say: how to extend a document at its end without rebuilding it, how
    // to tell a complete scroll from a torn one, and how to tell a complete batch from
    // a torn one. Hosts persist results following the durability profile in the readme.
    // -------------------------------------------------------------------------------------------------------

    /// <summary>The trailer line of a checked scroll: a newline, this marker, and the xxh3-128 checksum of everything before it.</summary>
    private const string CheckMarker = "\nphext-check:xxh3-128:";

    /// <summary>
    /// Returns <paramref name="scroll"/> with an integrity trailer appended: one final
    /// line "phext-check:xxh3-128:&lt;checksum of the payload&gt;". In a checked scroll
    /// the final line is reserved - verification always reads the LAST marker line, and
    /// the checksum binds the entire payload before it, so a marker line inside the
    /// payload cannot forge a trailer. The checksum detects accidental corruption and
    /// torn writes; xxh3 is not a cryptographic hash - this is integrity, not
    /// authentication. An empty scroll stays empty (a scroll with no bytes does not
    /// exist, so there is nothing to check).
    /// </summary>
    public static string CheckedScroll(string scroll)
    {
        if (scroll.Length == 0)
        {
            return "";
        }
        return scroll + CheckMarker + Checksum(scroll);
    }

    /// <summary>
    /// True when <paramref name="scroll"/> ends with a well-formed integrity trailer
    /// whose checksum matches the payload before it.
    /// </summary>
    public static bool VerifyCheckedScroll(string scroll)
    {
        int at = scroll.LastIndexOf(CheckMarker, StringComparison.Ordinal);
        if (at < 0) return false;
        string payload = scroll.Substring(0, at);
        string hex = scroll.Substring(at + CheckMarker.Length);
        if (hex.Length != 32) return false;
        foreach (char c in hex)
        {
            bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex) return false;
        }
        return Checksum(payload) == hex;
    }

    /// <summary>
    /// Returns the payload of a checked scroll when its trailer verifies; null for
    /// unchecked, malformed, or corrupted scrolls.
    /// </summary>
    public static string? UncheckScroll(string scroll)
    {
        if (!VerifyCheckedScroll(scroll)) return null;
        int at = scroll.LastIndexOf(CheckMarker, StringComparison.Ordinal);
        return scroll.Substring(0, at);
    }

    /// <summary>
    /// Fetches the scroll at <paramref name="target"/> and returns its payload, but only
    /// when the scroll is checked and verifies. A missing, unchecked, or torn scroll
    /// yields null - recovery code can treat null as "not committed".
    /// </summary>
    public static string? FetchChecked(string phext, Coordinate target)
    {
        return UncheckScroll(Fetch(phext, target));
    }

    /// <summary>
    /// The dimension index of a dimension-break byte, lowest (scroll) first: scroll 0,
    /// section 1, chapter 2, book 3, volume 4, collection 5, series 6, shelf 7,
    /// library 8. Null for any other byte.
    /// </summary>
    private static int? BreakDimension(byte b)
    {
        if (b == (byte)PhextConstants.SCROLL_BREAK) return 0;
        if (b == (byte)PhextConstants.SECTION_BREAK) return 1;
        if (b == (byte)PhextConstants.CHAPTER_BREAK) return 2;
        if (b == (byte)PhextConstants.BOOK_BREAK) return 3;
        if (b == (byte)PhextConstants.VOLUME_BREAK) return 4;
        if (b == (byte)PhextConstants.COLLECTION_BREAK) return 5;
        if (b == (byte)PhextConstants.SERIES_BREAK) return 6;
        if (b == (byte)PhextConstants.SHELF_BREAK) return 7;
        if (b == (byte)PhextConstants.LIBRARY_BREAK) return 8;
        return null;
    }

    /// <summary>True for the nine dimension-break bytes (line breaks stay inside a scroll).
    /// (Public since 0.6.7, matching libphext-rs, where is_dimension_break became pub.)</summary>
    public static bool IsDimensionBreak(byte b) => BreakDimension(b) is not null;

    /// <summary>
    /// The coordinate of the last non-empty scroll in <paramref name="bytes"/> (a
    /// document prefix with no trailing delimiter bytes: the last byte is content).
    /// A scroll's coordinate is the fold of every dimension break before it, and a
    /// break increments its own dimension while resetting every lower dimension to 1 -
    /// so, read backwards, each component is 1 plus the count of its own breaks after
    /// the last higher break. This scan walks the bytes backwards and stops as soon as
    /// every component is settled: a library break settles all lower dimensions at
    /// once, leaving only a plain count of library breaks over the head. Nothing is
    /// tokenized and nothing is allocated beyond the result: the cost is the delimiter
    /// scan itself, not a parse of the document. (The reference implementation scans
    /// 64 bytes at a time with a SWAR candidate filter; this port visits the same
    /// bytes in the same order without the filter - identical results.)
    /// </summary>
    private static Coordinate LastScrollCoordinate(byte[] bytes)
    {
        // count[d]: breaks of dimension d in the suffix scanned so far
        var count = new int[9];
        // resolved[d]: component value of dimension d, once a higher break
        // (or the start of the document) fixes it
        var resolved = new int?[9];
        int end = bytes.Length;
        bool done = false;
        while (end > 0 && !done)
        {
            int start = Math.Max(0, end - 64);
            for (int j = end - 1; j >= start; j--)
            {
                int? d = BreakDimension(bytes[j]);
                if (d is null) continue;
                int dim = d.Value;
                for (int e = 0; e < dim; e++)
                {
                    if (resolved[e] is null)
                    {
                        resolved[e] = 1 + count[e];
                    }
                }
                count[dim] += 1;
                if (dim == 8)
                {
                    // every lower dimension is settled; the library component is
                    // 1 plus the library breaks in the unscanned head - a plain
                    // byte count, with no coordinate state left to track
                    int head = 0;
                    for (int k = 0; k < j; k++)
                    {
                        if (bytes[k] == (byte)PhextConstants.LIBRARY_BREAK) head++;
                    }
                    count[8] += head;
                    resolved[8] = 1 + count[8];
                    done = true;
                    break;
                }
            }
            end = start;
        }
        int Value(int d) => resolved[d] ?? (1 + count[d]);
        return new Coordinate(Value(8), Value(7), Value(6), Value(5), Value(4), Value(3), Value(2), Value(1), Value(0));
    }

    /// <summary>
    /// Appends <paramref name="scroll"/> at <paramref name="location"/>, which must sort
    /// strictly after the document's last non-empty scroll. The result is the input
    /// with only a delimiter run and the new content added at its end - a host can
    /// write just that suffix to a file opened in append mode and sync once. Returns
    /// null when the scroll is empty (empty scrolls do not exist) or the location does
    /// not sort after the document's end. Trailing delimiter bytes in the input encode
    /// only empty scrolls, so they are dropped first and never shift the appended
    /// scroll's address. The document's end is located with a backward delimiter scan
    /// over the bytes - existing text is never re-tokenized.
    /// </summary>
    public static string? Append(string phext, Coordinate location, string scroll)
    {
        if (scroll.Length == 0)
        {
            return null;
        }
        byte[] bytes = Encoding.UTF8.GetBytes(phext);
        int keep = 0;
        for (int i = bytes.Length - 1; i >= 0; i--)
        {
            if (!IsDimensionBreak(bytes[i]))
            {
                keep = i + 1;
                break;
            }
        }
        var token = new PositionedScroll(location, scroll);
        if (keep == 0)
        {
            return AppendScroll(token, new Coordinate());
        }
        var lastBytes = new byte[keep];
        Array.Copy(bytes, lastBytes, keep);
        Coordinate last = LastScrollCoordinate(lastBytes);
        if (location.CompareTo(last) <= 0)
        {
            return null;
        }
        string prefix = Encoding.UTF8.GetString(bytes, 0, keep);
        return prefix + AppendScroll(token, last);
    }

    /// <summary>
    /// <see cref="Append"/> with an integrity trailer: the stored scroll is
    /// CheckedScroll(scroll), verifiable later with <see cref="FetchChecked"/>.
    /// </summary>
    public static string? AppendChecked(string phext, Coordinate location, string scroll)
    {
        return Append(phext, location, CheckedScroll(scroll));
    }

    /// <summary>
    /// Appends several scrolls in one call. Entries must be non-empty and in strictly
    /// ascending coordinate order, the first sorting after the document's end. The
    /// whole batch is a single suffix of the result, so a host persists it with one
    /// write and one sync. This is construction atomicity, not storage atomicity: pair
    /// the batch with a <see cref="CommitScroll"/> as its final entry to make a torn
    /// batch *detectable* at recovery.
    /// </summary>
    public static string? AppendBatch(string phext, IReadOnlyList<(Coordinate Location, string Scroll)> entries)
    {
        if (entries.Count == 0)
        {
            return null;
        }
        for (int i = 1; i < entries.Count; i++)
        {
            if (entries[i].Location.CompareTo(entries[i - 1].Location) <= 0)
            {
                return null;
            }
        }
        string? outDoc = Append(phext, entries[0].Location, entries[0].Scroll);
        if (outDoc is null)
        {
            return null;
        }
        Coordinate coord = entries[0].Location;
        for (int i = 1; i < entries.Count; i++)
        {
            if (entries[i].Scroll.Length == 0)
            {
                return null;
            }
            outDoc += AppendScroll(new PositionedScroll(entries[i].Location, entries[i].Scroll), coord);
            coord = entries[i].Location;
        }
        return outDoc;
    }

    /// <summary>
    /// Builds the commit marker for a batch: a small scroll binding the batch's entry
    /// count and a checksum over each entry's coordinate and content, in order. Append
    /// it (via <see cref="AppendBatch"/>) as the batch's final scroll, at a coordinate
    /// after every entry. The entries here are the (coordinate, content) pairs exactly
    /// as appended - checked contents included, when the batch uses checked scrolls.
    /// </summary>
    public static string CommitScroll(IReadOnlyList<(Coordinate Location, string Content)> entries)
    {
        var material = new StringBuilder();
        foreach (var (coord, content) in entries)
        {
            material.Append(coord.ToString());
            material.Append('\n');
            material.Append(content);
            material.Append('\n');
        }
        return $"phext-commit:1\ncount={entries.Count}\ncheck={Checksum(material.ToString())}";
    }

    /// <summary>
    /// True when the scroll at <paramref name="commit"/> is a commit marker whose count
    /// matches <paramref name="entries"/> and whose checksum matches the entries'
    /// current contents, in order. Any missing, altered, or torn entry - or a missing
    /// marker - yields false: the batch did not commit. The document is indexed with a
    /// single <see cref="Explode"/> pass and the marker and every entry are read from
    /// that map (a missing or empty scroll looks up as "" - the same value Fetch
    /// returns for it).
    /// </summary>
    public static bool VerifyCommit(string phext, IReadOnlyList<Coordinate> entries, Coordinate commit)
    {
        var map = Explode(phext);
        string text = map.TryGetValue(commit, out var found) ? found : "";
        string[] lines = SplitCommitLines(text);
        if (lines.Length == 0 || lines[0] != "phext-commit:1")
        {
            return false;
        }
        ulong? count = null;
        string? check = null;
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith("count=", StringComparison.Ordinal))
            {
                count = ParseCommitUsize(line.Substring(6));
            }
            if (line.StartsWith("check=", StringComparison.Ordinal))
            {
                check = line.Substring(6);
            }
        }
        if (count is null || count.Value != (ulong)entries.Count)
        {
            return false;
        }
        var material = new StringBuilder();
        foreach (var coord in entries)
        {
            string content = map.TryGetValue(coord, out var c) ? c : "";
            if (content.Length == 0)
            {
                return false;
            }
            material.Append(coord.ToString());
            material.Append('\n');
            material.Append(content);
            material.Append('\n');
        }
        return check is not null && check == Checksum(material.ToString());
    }

    /// <summary>
    /// Splits a scroll into lines with Rust str::lines semantics: split on '\n', a
    /// trailing '\r' stripped from each line, and no phantom final line after a
    /// trailing newline.
    /// </summary>
    private static string[] SplitCommitLines(string text)
    {
        if (text.Length == 0)
        {
            return Array.Empty<string>();
        }
        string[] parts = text.Split('\n');
        int count = parts.Length;
        if (text.EndsWith('\n'))
        {
            count -= 1;
        }
        var lines = new string[count];
        for (int i = 0; i < count; i++)
        {
            string line = parts[i];
            if (line.EndsWith('\r'))
            {
                line = line.Substring(0, line.Length - 1);
            }
            lines[i] = line;
        }
        return lines;
    }

    /// <summary>
    /// Parses a non-negative integer with Rust usize::from_str semantics (an optional
    /// leading '+' is accepted; overflow or any non-digit fails). Null on failure -
    /// callers assign the result unconditionally, so a later malformed line overwrites
    /// an earlier good value with null, exactly as the reference parser does.
    /// </summary>
    private static ulong? ParseCommitUsize(string text)
    {
        string v = text.StartsWith('+') ? text.Substring(1) : text;
        if (v.Length == 0) return null;
        foreach (char c in v)
        {
            if (c < '0' || c > '9') return null;
        }
        if (!ulong.TryParse(v, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out ulong n))
        {
            return null;
        }
        return n;
    }

    // -------------------------------------------------------------------------------------------------------
    // Line/column addressing (v0.6.1, Will 2026-11-15; range syntax ratified 2026-11-15).
    //
    // A point address is "[$N:]<9D coordinate>@<line>,<column>": the multiverse prefix and
    // the coordinate exactly as in ParseUniverseAddress, plus a within-scroll caret position.
    // Line and column are 1-based; a position names a caret boundary (column 1 is the boundary
    // before the line's first character; a line of n characters has valid columns 1..n+1), and
    // columns count Unicode scalar values. A point may carry "+<offsetChars>": select forward
    // that many characters (scalars) from the point, counted within the scroll, terminating at
    // the scroll boundary.
    //
    // A range address is two point addresses joined by one hyphen: "<point>-<point>". The
    // endpoints may span scrolls and universes; an endpoint without "@" names its whole scroll
    // (as start: its first boundary; as end: its last). Canonical form: endpoints in ascending
    // (universe, coordinate, line, column) order — direction is discarded — "$1:" never written,
    // integers in minimal decimal form. Out-of-range endpoints fail at resolution, never clamp.
    // -------------------------------------------------------------------------------------------------------

    private static int? ParseAddressUInt(string text)
    {
        if (text.Length == 0) return null;
        long value = 0;
        foreach (char c in text)
        {
            if (c < '0' || c > '9') return null;
            value = value * 10 + (c - '0');
            if (value > int.MaxValue) return null;
        }
        return (int)value;
    }

    private static Coordinate? ParseAddressCoordinate(string text)
    {
        string[] arms = text.Split('/');
        if (arms.Length != 3) return null;
        var values = new int[9];
        int vi = 0;
        foreach (string arm in arms)
        {
            string[] parts = arm.Split('.');
            if (parts.Length != 3) return null;
            foreach (string part in parts)
            {
                int? value = ParseAddressUInt(part);
                if (value is null || value.Value < 1) return null;
                values[vi++] = value.Value;
            }
        }
        return new Coordinate(values[0], values[1], values[2], values[3], values[4],
                              values[5], values[6], values[7], values[8]);
    }

    /// <summary>
    /// Parses a v0.6.1 point address: "[$N:]&lt;coordinate&gt;[@&lt;line&gt;,&lt;column&gt;[+&lt;offsetChars&gt;]]".
    /// Returns null on any malformed input: universe 0, a coordinate component below 1, a line
    /// or column below 1, a sign anywhere, or trailing structure. "$1:" is accepted on input;
    /// the canonical <see cref="PointAddress.ToString"/> form never emits it.
    /// </summary>
    public static PointAddress? ParsePointAddress(string address)
    {
        int universe;
        string rest;
        if (address.StartsWith('$'))
        {
            string stripped = address.Substring(1);
            int colon = stripped.IndexOf(':');
            if (colon < 0) return null;
            int? n = ParseAddressUInt(stripped.Substring(0, colon));
            if (n is null || n.Value < 1) return null;
            universe = n.Value;
            rest = stripped.Substring(colon + 1);
        }
        else
        {
            universe = 1;
            rest = address;
        }

        string coordPart;
        string? posPart;
        int at = rest.IndexOf('@');
        if (at >= 0)
        {
            coordPart = rest.Substring(0, at);
            posPart = rest.Substring(at + 1);
            if (posPart.Contains('@')) return null;
        }
        else
        {
            coordPart = rest;
            posPart = null;
        }

        Coordinate? coordinate = ParseAddressCoordinate(coordPart);
        if (coordinate is null) return null;

        ScrollPosition? position = null;
        int? offset = null;
        if (posPart is not null)
        {
            int comma = posPart.IndexOf(',');
            if (comma < 0) return null;
            string linePart = posPart.Substring(0, comma);
            string colPart = posPart.Substring(comma + 1);
            int? line = ParseAddressUInt(linePart);
            if (line is null) return null;

            string colText;
            int? offsetValue = null;
            int plus = colPart.IndexOf('+');
            if (plus >= 0)
            {
                colText = colPart.Substring(0, plus);
                offsetValue = ParseAddressUInt(colPart.Substring(plus + 1));
                if (offsetValue is null) return null;
            }
            else
            {
                colText = colPart;
            }
            int? column = ParseAddressUInt(colText);
            if (column is null) return null;
            if (line.Value < 1 || column.Value < 1) return null;
            position = new ScrollPosition(line.Value, column.Value);
            offset = offsetValue;
        }
        return new PointAddress(universe, coordinate, position, offset);
    }

    private static (int Line, int Column) EndpointPositionKey(PointAddress point, bool isStart)
    {
        if (point.Position is ScrollPosition pos) return (pos.Line, pos.Column);
        return isStart ? (1, 1) : (int.MaxValue, int.MaxValue);
    }

    private static int EndpointCmp(PointAddress a, bool aIsStart, PointAddress b, bool bIsStart)
    {
        if (a.Universe != b.Universe) return a.Universe.CompareTo(b.Universe);
        int coord = a.Coordinate.CompareTo(b.Coordinate);
        if (coord != 0) return coord;
        return EndpointPositionKey(a, aIsStart).CompareTo(EndpointPositionKey(b, bIsStart));
    }

    /// <summary>
    /// Parses a v0.6.1 range address: exactly two point addresses joined by one hyphen. The
    /// endpoints are normalized to ascending order (direction is discarded, per the ratified
    /// spec). Range endpoints may not carry a "+offset" — the offset form never takes a second
    /// endpoint. Returns null on malformed input.
    /// </summary>
    public static RangeAddress? ParseRangeAddress(string address)
    {
        int hyphen = address.IndexOf('-');
        if (hyphen < 0) return null;
        string first = address.Substring(0, hyphen);
        string second = address.Substring(hyphen + 1);
        if (second.Contains('-')) return null;
        PointAddress? a = ParsePointAddress(first);
        PointAddress? b = ParsePointAddress(second);
        if (a is null || b is null) return null;
        if (a.Offset is not null || b.Offset is not null) return null;
        if (EndpointCmp(a, true, b, false) > 0)
        {
            return new RangeAddress(b, a);
        }
        return new RangeAddress(a, b);
    }

    // -------------------------------------------------------------------------------------------------------
    // Parallel loading (0.6.7 / 0.6.8) - ExplodePar, ExplodeParIndex, ExplodeBytes,
    // and the segment fault contract. The machinery lives in ParLoader
    // (ParallelLoader.cs); these are the public entry points, mirroring
    // libphext-rs src/phext.rs. Threading policy (Will, 2026-12-03): ONE
    // host-matched pool serves the loader; the pool is sized to the host's core
    // count by default, and the number of tasks in flight is hard-capped at
    // MaxPoolFactor x cores - dispatch is a worker-pull cursor over a
    // largest-first work list, so in-flight work can never exceed the worker
    // count, and the worker count can never exceed the cap.
    // -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Default leaf threshold for the parallel loader: segments at or below this
    /// many bytes are parsed whole ("once the content is small enough, you can
    /// just parse what remains").
    /// </summary>
    public const int DefaultLeafThreshold = 256 * 1024;

    /// <summary>
    /// Threading policy cap for the parallel loader (Will, 2026-12-03): never
    /// dispatch more than 2x core count tasks in flight at once.
    /// </summary>
    public const int MaxPoolFactor = 2;

    /// <summary>
    /// The parallel loader: hierarchical scan, per-segment parse across one
    /// host-matched pool (cap: <see cref="MaxPoolFactor"/> x cores in flight),
    /// odometer fusion, merge in segment order into a pre-sized map. On every
    /// input where the sequential loader is defined (valid UTF-8), the returned
    /// map is identical to <see cref="Explode"/>'s; where a segment's bytes are
    /// invalid UTF-8, that segment is excluded and named in the returned faults -
    /// its siblings stand.
    /// </summary>
    public static (FastMap<Coordinate, string> Map, List<SegmentFault> Faults) ExplodePar(byte[] bytes, LoadOptions opts)
        => ParLoader.ExplodePar(bytes, opts);

    /// <summary>
    /// <see cref="ExplodePar"/> with the run's <see cref="LoadReport"/> (pool size
    /// actually used, maximum tasks observed in flight, segment and scroll counts).
    /// </summary>
    public static (FastMap<Coordinate, string> Map, List<SegmentFault> Faults, LoadReport Report) ExplodeParWithReport(byte[] bytes, LoadOptions opts)
        => ParLoader.ExplodeParWithReport(bytes, opts);

    /// <summary>
    /// The two-level indirect form of the parallel loader: level 1 maps
    /// coordinate -> byte range into the resident buffer the caller holds; level 2
    /// is the buffer itself. Scroll bytes are never copied at load - the input
    /// moves into RAM exactly once (the read the caller already made), the index
    /// holds only ranges, and a select materializes just the requested scroll on
    /// the way out. Same segments, same pool, same faults as
    /// <see cref="ExplodePar"/>; slicing the input with every returned range
    /// reproduces the <see cref="Explode"/> map exactly (the string-map form
    /// remains the differential oracle, not the hosted form).
    /// </summary>
    public static (FastMap<Coordinate, (int Start, int End)> Index, List<SegmentFault> Faults) ExplodeParIndex(byte[] bytes, LoadOptions opts)
        => ParLoader.ExplodeParIndex(bytes, opts);

    /// <summary>
    /// <see cref="ExplodeParIndex"/> with the run's <see cref="LoadReport"/>.
    /// </summary>
    public static (FastMap<Coordinate, (int Start, int End)> Index, List<SegmentFault> Faults, LoadReport Report) ExplodeParIndexWithReport(byte[] bytes, LoadOptions opts)
        => ParLoader.ExplodeParIndexWithReport(bytes, opts);

    /// <summary>
    /// The sequential byte-level entry point: same segment fault contract as
    /// <see cref="ExplodePar"/>, one worker. On valid UTF-8 the map is identical
    /// to <see cref="Explode"/>'s (in the classic map type).
    /// </summary>
    public static (Dictionary<Coordinate, string> Map, List<SegmentFault> Faults) ExplodeBytes(byte[] bytes)
        => ParLoader.ExplodeBytes(bytes);
}
