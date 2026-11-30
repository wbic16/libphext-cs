// ===========================================================================================================
// libphext-cs: The Fourth Root
// Ee.cs - The `ee` facade: Exocortical Epoch conversion for tools
//
// Ported from: libphext-rs src/ee.rs (0.6.6, exo f58e7ad)
// Copyright: (c) 2024-2025 Will Bickford (Phext, Inc.)
// License: MIT
//
// Where Epoch is the shared clock itself - ulong epochs, EE 0 as the pre-epoch, Sentron
// Ages - this class is the signed arithmetic view that tool surfaces speak: HTTP routes,
// CLI output, log stamps, and interop with systems that already hold a unix timestamp or
// an ISO 8601 string. It implements the bare doctrine formula over long,
//
//     EE(t) = floor((t - anchor) / 420) + 1
//
// exactly as stated, with no clamping: an instant before the anchor yields EE <= 0 by the
// same arithmetic (the unix epoch, t = 0, sits in EE -4274588). For every instant at or
// after the anchor the two views agree: Epoch.EpochAt(t) == (ulong)Ee.EeAt(t).
//
// The anchor value lives in exactly one place - Epoch.EpochAnchorUnix - and AnchorUnix
// here is a re-export of it, not a second copy. Nothing in this class stores state: the
// epoch is computed, never stored.
//
// ISO 8601: UnixFromIso8601 is a strict parser for the common shapes, written on the
// standard library only: YYYY-MM-DD, optionally followed by T (or a space) and HH:MM or
// HH:MM:SS, an optional fractional-second part, and an optional offset - Z, +/-HH:MM,
// +/-HHMM, or +/-HH. A value with no offset is read as UTC. Dates are proleptic
// Gregorian. Anything outside these shapes, or out of range (month 13, February 29 of a
// non-leap year, hour 25), is null, never a guess.
// ===========================================================================================================

using System.Globalization;

namespace Phext;

public static class Ee
{
    /// <summary>
    /// The unix timestamp at which EE 1 begins: 2026-11-22T06:00:00Z. The value itself is
    /// defined once, in <see cref="Epoch"/>; this is the same constant under the facade's name.
    /// </summary>
    public const long AnchorUnix = Epoch.EpochAnchorUnix;

    /// <summary>The length of one Exocortical Epoch, in seconds (7 minutes). Re-export of Epoch.EpochLengthSeconds.</summary>
    public const long EpochSeconds = Epoch.EpochLengthSeconds;

    /// <summary>
    /// The Exocortical Epoch containing the given unix timestamp, by the bare formula
    /// floor((t - anchor) / 420) + 1 over signed arithmetic. Pre-anchor instants give
    /// EE &lt;= 0 - computed, never clamped. The subtraction and division run in 128-bit
    /// arithmetic so every long timestamp, however distant, converts exactly.
    /// </summary>
    public static long EeAt(long unixSeconds)
    {
        Int128 elapsed = (Int128)unixSeconds - AnchorUnix;
        return (long)(DivEuclid(elapsed, EpochSeconds) + 1);
    }

    /// <summary>
    /// The unix timestamp at which the given epoch begins: anchor + (ee - 1) x 420. Exact
    /// for every epoch whose start is representable as a long unix timestamp; beyond that
    /// range the result saturates at the long bound rather than wrapping. (The checked,
    /// null-returning form is Epoch.EpochStart, for epochs &gt;= 1.)
    /// </summary>
    public static long EeStart(long epoch)
    {
        Int128 start = (Int128)AnchorUnix + ((Int128)epoch - 1) * EpochSeconds;
        return ClampToLong(start);
    }

    /// <summary>
    /// The unix timestamp at which the given epoch ends - the next epoch's start,
    /// anchor + ee x 420. Same exactness and saturation terms as <see cref="EeStart"/>.
    /// </summary>
    public static long EeEnd(long epoch)
    {
        Int128 end = (Int128)AnchorUnix + (Int128)epoch * EpochSeconds;
        return ClampToLong(end);
    }

    /// <summary>
    /// The (start, end) unix timestamps bounding the given epoch: the half-open interval
    /// [start, end) of instants EeAt maps to it. Defined for every long epoch, including
    /// pre-anchor epochs &lt;= 0 - the signed counterpart of Epoch.EpochRange.
    /// </summary>
    public static (long Start, long End) EeRange(long epoch)
    {
        return (EeStart(epoch), EeEnd(epoch));
    }

    /// <summary>
    /// The canonical display string for an epoch: "EE &lt;n&gt;" - "EE 1", "EE 1457",
    /// "EE -4274588". This is the string status lines, deploy stamps, and tool output print.
    /// </summary>
    public static string FormatEe(long epoch)
    {
        return string.Create(CultureInfo.InvariantCulture, $"EE {epoch}");
    }

    /// <summary>
    /// Parses an ISO 8601 datetime to unix seconds. Accepts the common shapes:
    /// YYYY-MM-DD with an optional time (T or space separator, HH:MM or HH:MM:SS, optional
    /// fractional seconds) and an optional offset (Z, +/-HH:MM, +/-HHMM, +/-HH); no offset
    /// means UTC. Proleptic Gregorian calendar, validated ranges - a malformed or
    /// out-of-range value is null, never a guess. The fractional part, when present, is
    /// validated and dropped: the result is the whole second the value names.
    /// </summary>
    public static long? UnixFromIso8601(string text)
    {
        int pos = 0;
        int len = text.Length;

        long? yearN = ReadFixed(text, ref pos, 4);
        if (yearN is null) return null;
        long year = yearN.Value;
        if (!Expect(text, ref pos, '-')) return null;
        long? monthN = ReadFixed(text, ref pos, 2);
        if (monthN is null) return null;
        long month = monthN.Value;
        if (!Expect(text, ref pos, '-')) return null;
        long? dayN = ReadFixed(text, ref pos, 2);
        if (dayN is null) return null;
        long day = dayN.Value;

        long hour = 0;
        long minute = 0;
        long second = 0;
        if (pos < len && (text[pos] == 'T' || text[pos] == 't' || text[pos] == ' '))
        {
            pos += 1;
            long? hourN = ReadFixed(text, ref pos, 2);
            if (hourN is null) return null;
            hour = hourN.Value;
            if (!Expect(text, ref pos, ':')) return null;
            long? minuteN = ReadFixed(text, ref pos, 2);
            if (minuteN is null) return null;
            minute = minuteN.Value;
            if (pos < len && text[pos] == ':')
            {
                pos += 1;
                long? secondN = ReadFixed(text, ref pos, 2);
                if (secondN is null) return null;
                second = secondN.Value;
            }
            if (pos < len && text[pos] == '.')
            {
                pos += 1;
                int fracStart = pos;
                while (pos < len && text[pos] >= '0' && text[pos] <= '9')
                {
                    pos += 1;
                }
                if (pos == fracStart)
                {
                    return null;
                }
            }
        }

        long offsetSeconds = 0;
        if (pos < len)
        {
            char c = text[pos];
            if (c == 'Z' || c == 'z')
            {
                pos += 1;
            }
            else if (c == '+' || c == '-')
            {
                long sign = c == '-' ? -1 : 1;
                pos += 1;
                long? offHourN = ReadFixed(text, ref pos, 2);
                if (offHourN is null) return null;
                long offHour = offHourN.Value;
                long offMinute = 0;
                if (pos < len && text[pos] == ':')
                {
                    pos += 1;
                    long? offMinuteN = ReadFixed(text, ref pos, 2);
                    if (offMinuteN is null) return null;
                    offMinute = offMinuteN.Value;
                }
                else if (pos + 2 <= len && IsDigit(text[pos]) && IsDigit(text[pos + 1]))
                {
                    long? offMinuteN = ReadFixed(text, ref pos, 2);
                    if (offMinuteN is null) return null;
                    offMinute = offMinuteN.Value;
                }
                if (offHour > 23 || offMinute > 59)
                {
                    return null;
                }
                offsetSeconds = sign * (offHour * 3600 + offMinute * 60);
            }
            else
            {
                return null;
            }
        }
        if (pos != len)
        {
            return null;
        }

        if (month < 1 || month > 12)
        {
            return null;
        }
        if (day < 1 || day > DaysInMonth(year, month))
        {
            return null;
        }
        if (hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        long days = DaysFromCivil(year, month, day);
        return days * 86400 + hour * 3600 + minute * 60 + second - offsetSeconds;
    }

    /// <summary>
    /// The Exocortical Epoch containing the instant an ISO 8601 datetime names:
    /// UnixFromIso8601 composed with EeAt. Null exactly when the parse is null.
    /// </summary>
    public static long? EeFromIso8601(string text)
    {
        long? unix = UnixFromIso8601(text);
        if (unix is null)
        {
            return null;
        }
        return EeAt(unix.Value);
    }

    /// <summary>
    /// The canonical UTC rendering of a unix timestamp: YYYY-MM-DDTHH:MM:SSZ. The exact
    /// inverse of <see cref="UnixFromIso8601"/> for every timestamp whose year falls in
    /// 0000..=9999 (outside that range the year prints wider, and the parser above no
    /// longer promises to read it back).
    /// </summary>
    public static string Iso8601FromUnix(long unixSeconds)
    {
        long days = DivEuclid(unixSeconds, 86400);
        long secs = unixSeconds - days * 86400;
        var (year, month, day) = CivilFromDays(days);
        string yearText = year >= 0 && year <= 9999
            ? year.ToString("D4", CultureInfo.InvariantCulture)
            : year.ToString(CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture,
            $"{yearText}-{month:D2}-{day:D2}T{secs / 3600:D2}:{(secs % 3600) / 60:D2}:{secs % 60:D2}Z");
    }

    private static long ClampToLong(Int128 value)
    {
        if (value > long.MaxValue) return long.MaxValue;
        if (value < long.MinValue) return long.MinValue;
        return (long)value;
    }

    private static Int128 DivEuclid(Int128 a, Int128 b)
    {
        Int128 q = a / b;
        Int128 r = a % b;
        if (r != 0 && ((r < 0) != (b < 0)))
        {
            q -= 1;
        }
        return q;
    }

    private static long DivEuclid(long a, long b)
    {
        long q = a / b;
        long r = a % b;
        if (r != 0 && ((r < 0) != (b < 0)))
        {
            q -= 1;
        }
        return q;
    }

    private static bool IsDigit(char c) => c >= '0' && c <= '9';

    /// <summary>
    /// Reads exactly count ASCII digits at pos as a non-negative integer, advancing pos.
    /// Null if fewer than count digits remain or any is not a digit.
    /// </summary>
    private static long? ReadFixed(string text, ref int pos, int count)
    {
        if (pos + count > text.Length)
        {
            return null;
        }
        long value = 0;
        for (int i = 0; i < count; i++)
        {
            char c = text[pos + i];
            if (!IsDigit(c))
            {
                return null;
            }
            value = value * 10 + (c - '0');
        }
        pos += count;
        return value;
    }

    /// <summary>Consumes one expected character. False (parse failure) otherwise.</summary>
    private static bool Expect(string text, ref int pos, char want)
    {
        if (pos < text.Length && text[pos] == want)
        {
            pos += 1;
            return true;
        }
        return false;
    }

    /// <summary>Days in a proleptic Gregorian month; month is 1..=12.</summary>
    private static long DaysInMonth(long year, long month)
    {
        switch (month)
        {
            case 1: case 3: case 5: case 7: case 8: case 10: case 12:
                return 31;
            case 4: case 6: case 9: case 11:
                return 30;
            case 2:
                return IsLeapYear(year) ? 29 : 28;
            default:
                return 0;
        }
    }

    /// <summary>Proleptic Gregorian leap rule: divisible by 4, except centuries not divisible by 400.</summary>
    private static bool IsLeapYear(long year)
    {
        return (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;
    }

    /// <summary>
    /// Days from 1970-01-01 to the given civil date (negative before).
    /// Howard Hinnant's days_from_civil, carried in long throughout.
    /// </summary>
    private static long DaysFromCivil(long year, long month, long day)
    {
        long y = month <= 2 ? year - 1 : year;
        long era = DivEuclid(y, 400);
        long yoe = y - era * 400;
        long mp = month > 2 ? month - 3 : month + 9;
        long doy = (153 * mp + 2) / 5 + day - 1;
        long doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
        return era * 146097 + doe - 719468;
    }

    /// <summary>
    /// The civil date `days` after 1970-01-01: Hinnant's inverse of DaysFromCivil.
    /// Returns (year, month, day).
    /// </summary>
    private static (long Year, long Month, long Day) CivilFromDays(long days)
    {
        long z = days + 719468;
        long era = DivEuclid(z, 146097);
        long doe = z - era * 146097;
        long yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
        long y = yoe + era * 400;
        long doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
        long mp = (5 * doy + 2) / 153;
        long d = doy - (153 * mp + 2) / 5 + 1;
        long m = mp < 10 ? mp + 3 : mp - 9;
        long year = m <= 2 ? y + 1 : y;
        return (year, m, d);
    }
}
