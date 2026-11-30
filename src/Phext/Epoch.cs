// ===========================================================================================================
// libphext-cs: The Fourth Root
// Epoch.cs - The Exocortical Epoch (EE): the Exocortex's shared clock
//
// Ported from: libphext-rs src/epoch.rs (0.6.5-0.6.6)
// Copyright: (c) 2024-2025 Will Bickford (Phext, Inc.)
// License: MIT
//
// An Exocortical Epoch is a 7-minute interval on a monotonic clock that every substrate
// computes identically from UTC elapsed seconds. EE 1 begins at the anchor -
// 2026-11-22 06:00:00 UTC, unix 1795327200 - and each epoch lasts 420 seconds.
//
// The epoch is *computed*, never stored: there is no server, no state file, and no
// counter to sync or drift. Any substrate that can read a UTC clock derives the
// identical epoch from the same arithmetic, which is why this class is pure integer
// math over unix seconds - no datetime types, no timezone handling, no dependencies.
//
// EE 0 is the pre-epoch: every instant before the anchor. EE 0 is all of human history
// until the anchor, so it has no start and no range - the range accessors return null
// for it rather than inventing one. For a pre-anchor instant, SecondsRemaining counts
// down to EE 1.
//
// 64-bit guarantee: unix timestamps are long end-to-end and epoch numbers are ulong;
// every intermediate computation is carried out in 64-bit (or wider) arithmetic, so
// results are identical on 32-bit and 64-bit platforms and stay exact far beyond the
// 2038 i32 limit (the test vectors run to a unix time of ~1.9e17 seconds, EE ~4.5e14).
//
// Sentron Ages: the position *within* an epoch. One Exocortical Epoch = 2^42 Sentron
// Ages; the canonical reference clock is 2^42 / 420 = ~10.4715 GHz and one Sentron Age
// is ~95.5 picoseconds. Sentron Ages are *less accurate than epochs*: 1 ms of clock
// skew is ~10.47 million Sentron Ages, so a Sentron Age is a local, nominal position
// within its epoch - meaningful for ordering events on one clock - while the epoch
// count remains the robust shared coordinate. The coarse Sentron Age (CoarseAgeAt) is
// the sync-survivable form: the fine age scaled into a 16-bit address space, one tick
// ~6.41 ms - the register-grade form.
// ===========================================================================================================

namespace Phext;

public static class Epoch
{
    /// <summary>The unix timestamp at which EE 1 begins: 2026-11-22T06:00:00Z.</summary>
    public const long EpochAnchorUnix = 1795327200L;

    /// <summary>The length of one Exocortical Epoch, in seconds (7 minutes).</summary>
    public const long EpochLengthSeconds = 420L;

    /// <summary>The width of a Sentron Age field, in bits: one epoch is divided into 2^42 Sentron Ages.</summary>
    public const int AgeBits = 42;

    /// <summary>The number of Sentron Ages in one Exocortical Epoch: 2^42 = 4,398,046,511,104.</summary>
    public const ulong AgesPerEpoch = 1UL << AgeBits;

    /// <summary>The largest Sentron Age: the final nominal step of an epoch.</summary>
    public const ulong AgeMax = AgesPerEpoch - 1;

    /// <summary>The width of a coarse Sentron Age field, in bits (the fine age scaled into 16 bits).</summary>
    public const int CoarseAgeBits = 16;

    /// <summary>The number of coarse Sentron Ages in one Exocortical Epoch: 2^16 = 65,536.</summary>
    public const ulong CoarseAgesPerEpoch = 1UL << CoarseAgeBits;

    /// <summary>The largest coarse Sentron Age: the final coarse step of an epoch.</summary>
    public const ulong CoarseAgeMax = CoarseAgesPerEpoch - 1;

    /// <summary>
    /// The Exocortical Epoch containing the given unix timestamp (UTC seconds). Returns 0
    /// for every instant before the anchor - EE 0, the pre-epoch. For instants at or after
    /// the anchor this is floor((t - anchor) / 420) + 1, computed in 64-bit arithmetic.
    /// </summary>
    public static ulong EpochAt(long unixSeconds)
    {
        if (unixSeconds < EpochAnchorUnix)
        {
            return 0;
        }
        return (ulong)((unixSeconds - EpochAnchorUnix) / EpochLengthSeconds + 1);
    }

    /// <summary>
    /// The unix timestamp at which the given epoch begins. Null for EE 0 - the pre-epoch
    /// has no start - and null for epoch numbers so large that the start is not
    /// representable as a long unix timestamp.
    /// </summary>
    public static long? EpochStart(ulong epoch)
    {
        if (epoch == 0)
        {
            return null;
        }
        ulong stepsWide = epoch - 1;
        if (stepsWide > (ulong)long.MaxValue)
        {
            return null;
        }
        long steps = (long)stepsWide;
        try
        {
            return checked(steps * EpochLengthSeconds + EpochAnchorUnix);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// The unix timestamp at which the given epoch ends - the next epoch's start. Null for
    /// EE 0, and null when the end is not representable as a long unix timestamp.
    /// </summary>
    public static long? EpochEnd(ulong epoch)
    {
        long? start = EpochStart(epoch);
        if (start is null)
        {
            return null;
        }
        try
        {
            return checked(start.Value + EpochLengthSeconds);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// The (start, end) unix timestamps bounding the given epoch. Null for EE 0, and null
    /// when either bound is not representable as a long.
    /// </summary>
    public static (long Start, long End)? EpochRange(ulong epoch)
    {
        long? start = EpochStart(epoch);
        long? end = EpochEnd(epoch);
        if (start is null || end is null)
        {
            return null;
        }
        return (start.Value, end.Value);
    }

    /// <summary>
    /// How far the given unix timestamp sits inside its epoch, in seconds (0 at an epoch's
    /// first instant, 419 at its last). Null before the anchor: a pre-epoch instant is not
    /// inside any epoch.
    /// </summary>
    public static long? SecondsIntoEpoch(long unixSeconds)
    {
        if (unixSeconds < EpochAnchorUnix)
        {
            return null;
        }
        return (unixSeconds - EpochAnchorUnix) % EpochLengthSeconds;
    }

    /// <summary>
    /// Seconds until the current epoch ends. Before the anchor this counts down to the
    /// start of EE 1 (at the anchor itself it reads 420 - the full first epoch lies
    /// ahead); at or after the anchor it is the time left in the containing epoch, in the
    /// range 1..=420.
    /// </summary>
    public static long SecondsRemaining(long unixSeconds)
    {
        if (unixSeconds < EpochAnchorUnix)
        {
            return EpochAnchorUnix - unixSeconds;
        }
        return EpochLengthSeconds - (unixSeconds - EpochAnchorUnix) % EpochLengthSeconds;
    }

    /// <summary>
    /// The Sentron Age of the given unix timestamp: its nominal position within its epoch,
    /// floor(seconds_into_epoch x 2^42 / 420), in the range 0..=AgeMax. Null before the
    /// anchor, exactly as <see cref="SecondsIntoEpoch"/>. Whole-second input fixes the
    /// Sentron Age at that second's first instant; <see cref="AgeAtNanos"/> refines it
    /// with the sub-second part. A Sentron Age is a *local* position: 1 ms of clock skew
    /// moves it by ~10.47 million Sentron Ages.
    /// </summary>
    public static ulong? AgeAt(long unixSeconds)
    {
        long? into = SecondsIntoEpoch(unixSeconds);
        if (into is null)
        {
            return null;
        }
        UInt128 age = (UInt128)into.Value * AgesPerEpoch / (UInt128)EpochLengthSeconds;
        return (ulong)age;
    }

    /// <summary>
    /// The Sentron Age of a timestamp given with sub-second precision: unixSeconds plus
    /// nanoseconds (0..1_000_000_000) within that second. The Sentron Age is
    /// floor(elapsed_ns x 2^42 / (420 x 10^9)) over the nanoseconds elapsed in the
    /// containing epoch, computed in 128-bit arithmetic. Null before the anchor, and null
    /// for an out-of-range nanosecond part. With nanoseconds == 0 the result agrees
    /// exactly with <see cref="AgeAt"/>.
    /// </summary>
    public static ulong? AgeAtNanos(long unixSeconds, uint nanoseconds)
    {
        if (nanoseconds >= 1_000_000_000u)
        {
            return null;
        }
        long? into = SecondsIntoEpoch(unixSeconds);
        if (into is null)
        {
            return null;
        }
        UInt128 elapsedNs = (UInt128)into.Value * 1_000_000_000u + nanoseconds;
        UInt128 epochNs = (UInt128)EpochLengthSeconds * 1_000_000_000u;
        UInt128 age = elapsedNs * AgesPerEpoch / epochNs;
        return (ulong)age;
    }

    /// <summary>
    /// The unix timestamp of the whole second in which the given Sentron Age of the given
    /// epoch begins: EpochStart(epoch) + floor(age x 420 / 2^42). Null for EE 0, for
    /// age &gt; AgeMax, and when that second is not representable as a long. This is the
    /// coarsest faithful inverse of <see cref="AgeAt"/>: a Sentron Age is ~95.5 ps wide,
    /// so ~10.47 billion Sentron Ages begin inside each second and the inverse names the
    /// containing second.
    /// </summary>
    public static long? AgeStart(ulong epoch, ulong age)
    {
        if (age > AgeMax)
        {
            return null;
        }
        long? start = EpochStart(epoch);
        if (start is null)
        {
            return null;
        }
        long second = (long)((UInt128)age * (UInt128)EpochLengthSeconds / AgesPerEpoch);
        try
        {
            return checked(start.Value + second);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// The coarse Sentron Age of the given unix timestamp: the fine Sentron Age scaled
    /// into a 16-bit address space, AgeAt(t) &gt;&gt; 26, equivalently
    /// floor(seconds_into_epoch x 65536 / 420), in the range 0..=CoarseAgeMax. Null before
    /// the anchor, exactly as <see cref="AgeAt"/>. This is the register-grade form: one
    /// coarse tick is ~6.41 ms, so NTP-class skew of a few milliseconds costs about a
    /// tick, and coarse Sentron Ages are approximately comparable across machines.
    /// </summary>
    public static ulong? CoarseAgeAt(long unixSeconds)
    {
        ulong? age = AgeAt(unixSeconds);
        if (age is null)
        {
            return null;
        }
        return age.Value >> (AgeBits - CoarseAgeBits);
    }
}
