// ===========================================================================================================
// libphext-cs: The Fourth Root
// ScrollSpan.cs - The borrowed span index and the progressive TOC types
//
// Ported from: libphext-rs src/phext.rs (spans + TOC modes, 0.6.2-0.6.4)
// Copyright: (c) 2024-2025 Will Bickford (Phext, Inc.)
// License: MIT
// ===========================================================================================================

namespace Phext;

/// <summary>
/// The borrowed form of a <see cref="PositionedScroll"/>: a scroll's coordinate plus the
/// byte range of its text within the input document. Slicing the document's UTF-8 bytes
/// with [<see cref="Start"/>, <see cref="End"/>) yields exactly the scroll's text -
/// building the index allocates no string per scroll. Ranges are byte offsets (not char
/// offsets), exactly as in the reference implementation.
/// </summary>
public class ScrollSpan : IEquatable<ScrollSpan>
{
    public Coordinate Coord { get; set; }
    public int Start { get; set; }
    public int End { get; set; }

    /// <summary>The byte length of the scroll's text.</summary>
    public int Length => End - Start;

    public ScrollSpan(Coordinate coord, int start, int end)
    {
        Coord = new Coordinate(coord);
        Start = start;
        End = end;
    }

    public bool Equals(ScrollSpan? other)
    {
        if (other is null) return false;
        return Coord.Equals(other.Coord) && Start == other.Start && End == other.End;
    }

    public override bool Equals(object? obj) => Equals(obj as ScrollSpan);

    public override int GetHashCode() => HashCode.Combine(Coord, Start, End);

    public override string ToString() => $"{Coord}: [{Start}, {End})";
}

/// <summary>
/// One entry in a <see cref="PhextEngine.TocChildren"/> listing: a value taken by the next
/// dimension below a coordinate prefix, together with the number of scrolls and the total
/// scroll bytes in that child's subtree. Structure only - no scroll text.
/// </summary>
public class TocChild
{
    public int Value { get; set; }
    public int Scrolls { get; set; }
    public int Bytes { get; set; }

    public TocChild(int value, int scrolls, int bytes)
    {
        Value = value;
        Scrolls = scrolls;
        Bytes = bytes;
    }
}

/// <summary>
/// The aggregate shape of a coordinate prefix's subtree: how many scrolls it holds and
/// how many bytes of scroll text they carry in total.
/// </summary>
public class TocSummary
{
    public int Scrolls { get; set; }
    public int Bytes { get; set; }

    public TocSummary(int scrolls, int bytes)
    {
        Scrolls = scrolls;
        Bytes = bytes;
    }
}

/// <summary>
/// One entry in a <see cref="PhextEngine.TocScrolls"/> listing: a scroll's full coordinate
/// and the byte length of its text. Coordinates and sizes, never bodies.
/// </summary>
public class TocScroll
{
    public Coordinate Coord { get; set; }
    public int Bytes { get; set; }

    public TocScroll(Coordinate coord, int bytes)
    {
        Coord = new Coordinate(coord);
        Bytes = bytes;
    }
}
