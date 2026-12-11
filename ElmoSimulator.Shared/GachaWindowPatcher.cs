using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ElmoSimulator.Setup;

/// <summary>
/// Extends the gacha windows in a client's <c>us/GachaData.bytes</c>, in place.
/// </summary>
/// <remarks>
/// <para>
/// The Procurement rail is drawn from the **client's own** table: a banner row carries <c>f7</c> start and
/// <c>f8</c> end as unix seconds, and a banner whose window does not contain the client's clock is simply not
/// drawn. <c>SC_GachaList</c> names banners, but naming one whose own window has closed does nothing
/// (`docs/gacha-and-banners.md` §1-2). Every client update therefore reverts the rail to retail's live set —
/// which is the recurring "none of our banners are live" report.
/// </para>
/// <para>
/// P147 established the fix: rewrite the timestamps **in place**. The container is
/// <c>[int32 headerSize][header index][records]</c>, and the index stores each record's (offset, length), so a
/// value may only be rewritten when its encoded **length does not change** — every later offset would shift
/// otherwise. The table pads its timestamps (all `end` fields are 6-byte varints whose minimal form is 5), so
/// this rewrites with the same width, padding by setting the continuation bit on the last minimal byte and
/// appending zero groups. Nothing else in the row is touched, and a diff shows only the timestamps that moved.
/// </para>
/// <para>
/// This is a port of `scripts/patch-gacha-window.py`, which was the only way to do it until now — and it needs
/// Python, which the machines that install the game do not have.
/// </para>
/// </remarks>
public static class GachaWindowPatcher
{
    private const long SecondsPerYear = 365L * 24 * 60 * 60;

    /// <summary>Gacha types whose drops this server models; the rest are left alone.</summary>
    private static readonly HashSet<int> Modelled = [1, 2, 3, 4, 5];

    public sealed record Report(
        bool Ok,
        int Rows,
        int Modelled,
        int LiveBefore,
        int LiveAfter,
        int Changed,
        string? Backup,
        string Message);

    /// <summary>
    /// Extend every modelled banner's window to at least <paramref name="now"/> + <paramref name="years"/>,
    /// and pull future starts back to just before <paramref name="now"/>. Idempotent: a table already patched
    /// is reported unchanged.
    /// </summary>
    /// <param name="dryRun">Report without writing.</param>
    public static Report Patch(string path, int years, long now, bool dryRun = false)
    {
        if (!File.Exists(path))
            return new Report(false, 0, 0, 0, 0, 0, null, $"not found: {path}");

        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (IOException ex)
        {
            return new Report(false, 0, 0, 0, 0, 0, null,
                $"cannot read {path} ({ex.GetType().Name}) — close the game first, it holds the table open");
        }

        long horizon = now + years * SecondsPerYear;
        List<(int Field, int Width, long Value, int At)> writes = [];
        int rows = 0, modelled = 0, liveBefore = 0, liveAfter = 0;

        try
        {
            foreach ((int offset, int length) in Records(data))
            {
                int at = HeaderSize(data) + 4 + offset;
                if (at < 0 || at + length > data.Length || length < 2 || data[at] != 0x0A) continue;

                (long rowLength, int rowAt) = ReadVarint(data, at + 1);
                if (rowLength <= 0 || rowAt + (int)rowLength > data.Length) continue;

                rows++;
                int type = -1, startAt = -1, startWidth = 0, endAt = -1, endWidth = 0;
                long start = 0, end = 0;

                foreach (Field f in Fields(data, rowAt, (int)rowLength))
                {
                    if (f.Wire != 0) continue;
                    switch (f.Number)
                    {
                        case 4: type = (int)f.Value; break;
                        case 7:
                            start = f.Value;
                            startAt = f.ValueAt;
                            startWidth = f.Width;
                            break;
                        case 8:
                            end = f.Value;
                            endAt = f.ValueAt;
                            endWidth = f.Width;
                            break;
                    }
                }

                if (!Modelled.Contains(type) || endAt < 0 || end <= 0) continue;
                modelled++;
                if (start <= now && now <= end) liveBefore++;

                long newEnd = Math.Max(end, horizon);
                long newStart = startAt >= 0 && start > now ? now - 1 : start;
                if (newStart <= now && now <= Math.Max(end, newEnd)) liveAfter++;

                if (newEnd > end && !TryEncode(newEnd, endWidth, out byte[] endBytes))
                {
                    return new Report(false, rows, modelled, liveBefore, liveAfter, 0, null,
                        $"row {offset}: cannot encode end {newEnd} in {endWidth} bytes");
                }

                if (newEnd > end) writes.Add((8, endWidth, newEnd, endAt));
                if (newStart != start) writes.Add((7, startWidth, newStart, startAt));
            }
        }
        catch (Exception ex)
        {
            return new Report(false, rows, modelled, liveBefore, liveAfter, 0, null,
                $"table did not parse ({ex.GetType().Name}: {ex.Message})");
        }

        if (writes.Count == 0)
            return new Report(true, rows, modelled, liveBefore, liveAfter, 0, null,
                $"nothing to do — {liveBefore} live of {modelled} modelled banners");

        if (dryRun)
            return new Report(true, rows, modelled, liveBefore, liveAfter, writes.Count, null,
                $"dry run: {liveBefore} live → {liveAfter}, {writes.Count} timestamps would move");

        string backup = $"{path}.pre-window-patch-{DateTime.Now:yyyyMMddHHmmss}.bak";
        for (int n = 2; File.Exists(backup); n++)
            backup = $"{path}.pre-window-patch-{DateTime.Now:yyyyMMddHHmmss}-{n}.bak";
        File.Copy(path, backup, overwrite: false);

        byte[] patched = (byte[])data.Clone();
        foreach ((int field, int width, long value, int at) in writes)
        {
            if (at < 0 || at + width > patched.Length) continue;
            if (!TryEncode(value, width, out byte[] bytes)) continue;
            _ = field;
            Array.Copy(bytes, 0, patched, at, width);
        }

        try
        {
            File.WriteAllBytes(path, patched);
        }
        catch (IOException ex)
        {
            return new Report(false, rows, modelled, liveBefore, liveAfter, 0, backup,
                $"cannot write {path} ({ex.GetType().Name}) — close the game and try again");
        }

        // The offsets must still describe the same rows: a length change is the failure mode that corrupted
        // this table before (a minimal varint shrank a record and every later offset shifted).
        WindowCheck check = Verify(path, now, modelled);
        if (!check.Ok)
        {
            File.Copy(backup, path, overwrite: true);
            return new Report(false, rows, modelled, liveBefore, liveAfter, 0, backup,
                $"verification failed ({check.Message}); the backup was restored");
        }

        return new Report(true, rows, modelled, liveBefore, liveAfter, writes.Count, backup,
            $"{liveBefore} live → {check.Live} live, {writes.Count} timestamps moved (backup: {Path.GetFileName(backup)})");
    }

    private readonly record struct WindowCheck(bool Ok, int Live, string Message);

    private static WindowCheck Verify(string path, long now, int expectedModelled)
    {
        byte[] data = File.ReadAllBytes(path);
        int rows = 0, modelled = 0, live = 0;
        foreach ((int offset, int length) in Records(data))
        {
            int at = HeaderSize(data) + 4 + offset;
            if (at < 0 || at + length > data.Length || data[at] != 0x0A) continue;
            (long rowLength, int rowAt) = ReadVarint(data, at + 1);
            if (rowLength <= 0 || rowAt + (int)rowLength > data.Length) continue;

            rows++;
            int type = -1;
            long start = 0, end = 0;
            bool hasEnd = false;
            foreach (Field f in Fields(data, rowAt, (int)rowLength))
            {
                if (f.Wire != 0) continue;
                if (f.Number == 4) type = (int)f.Value;
                else if (f.Number == 7) start = f.Value;
                else if (f.Number == 8) { end = f.Value; hasEnd = true; }
            }

            if (!Modelled.Contains(type) || !hasEnd || end <= 0) continue;
            modelled++;
            if (start <= now && now <= end) live++;
        }

        if (modelled != expectedModelled)
            return new WindowCheck(false, live, $"{modelled} modelled rows after the write, {expectedModelled} before");

        return new WindowCheck(true, live, $"rows {rows}, live {live}");
    }

    private readonly record struct Field(int Number, int Wire, long Value, int ValueAt, int Width);

    /// <summary>Every field of a message: wire-0 value, or a length-delimited span. Skips other wires correctly.</summary>
    private readonly record struct RawField(int Number, int Wire, long Value, int ValueAt, int ValueLength, int After);

    private static IEnumerable<RawField> Walk(byte[] data, int start, int end)
    {
        int pos = start;
        while (pos < end)
        {
            (long tag, int afterTag) = ReadVarint(data, pos);
            int number = (int)(tag >> 3), wire = (int)(tag & 7);
            pos = afterTag;
            switch (wire)
            {
                case 0:
                {
                    int at = pos;
                    (long value, int next) = ReadVarint(data, pos);
                    yield return new RawField(number, wire, value, at, next - at, next);
                    pos = next;
                    break;
                }
                case 1:
                    yield return new RawField(number, wire, 0, pos, 8, pos + 8);
                    pos += 8;
                    break;
                case 2:
                {
                    (long len, int next) = ReadVarint(data, pos);
                    yield return new RawField(number, wire, 0, next, (int)len, next + (int)len);
                    pos = next + (int)len;
                    break;
                }
                case 5:
                    yield return new RawField(number, wire, 0, pos, 4, pos + 4);
                    pos += 4;
                    break;
                default:
                    yield break;
            }
        }
    }

    private static IEnumerable<Field> Fields(byte[] data, int start, int length)
    {
        foreach (RawField f in Walk(data, start, start + length))
        {
            if (f.Wire == 0) yield return new Field(f.Number, f.Wire, f.Value, f.ValueAt, f.ValueLength);
        }
    }

    private static (long Value, int Next) ReadVarint(byte[] data, int pos)
    {
        long value = 0;
        int shift = 0;
        while (true)
        {
            byte b = data[pos++];
            value |= (long)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return (value, pos);
            shift += 7;
            if (shift > 63) throw new InvalidDataException("varint too long");
        }
    }

    /// <summary>Encode in exactly <paramref name="width"/> bytes: minimal form, continuation bit set, zero blocks appended.</summary>
    private static bool TryEncode(long value, int width, out byte[] bytes)
    {
        List<byte> body = [];
        long rest = value;
        do
        {
            byte b = (byte)(rest & 0x7F);
            rest >>= 7;
            if (rest != 0) b |= 0x80;
            body.Add(b);
        }
        while (rest != 0);

        if (body.Count > width)
        {
            bytes = [];
            return false;
        }

        while (body.Count < width)
        {
            body[^1] |= 0x80;
            body.Add(0x00);
        }

        bytes = [.. body];
        return true;
    }

    private static int HeaderSize(byte[] data) =>
        data.Length < 4 ? 0 : BitConverter.ToInt32(data, 0);

    /// <summary>Every record's (offset, length), read from the header index — the same walk `GachaBannerTable` does.</summary>
    private static IEnumerable<(int Offset, int Length)> Records(byte[] data)
    {
        if (data.Length < 8) yield break;
        int headerSize = BitConverter.ToInt32(data, 0);
        if (headerSize <= 0 || 4 + headerSize > data.Length) yield break;

        foreach (RawField entry in Walk(data, 4, 4 + headerSize))
        {
            if (entry.Number != 3 || entry.Wire != 2) continue;

            foreach (RawField inner in Walk(data, entry.ValueAt, entry.ValueAt + entry.ValueLength))
            {
                if (inner.Number != 2 || inner.Wire != 2) continue;

                int offset = 0, length = 0;
                foreach (RawField v in Walk(data, inner.ValueAt, inner.ValueAt + inner.ValueLength))
                {
                    if (v.Wire != 0) continue;
                    if (v.Number == 1) offset = (int)v.Value;
                    else if (v.Number == 2) length = (int)v.Value;
                }

                if (length > 0) yield return (offset, length);
            }
        }
    }
}
