using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace RetainerPricer;

/// <summary>One sale as the server sends it for a retainer's Sale History: net gil after fees, time to the second.</summary>
public sealed record ExactSale(uint ItemId, bool IsHq, uint Quantity, uint NetGil, DateTimeOffset SoldAt, string Buyer);

internal static class RetainerHistoryPacket
{
    // An 8-byte header, then up to 20 entries of 52 bytes. Layout as read by the MIT-licensed Restocky plugin.
    public const int Header = 8, Entry = 52, Entries = 20;
    public const int Size = Header + Entry * Entries;

    public static List<ExactSale> Parse(ReadOnlySpan<byte> packet, DateTimeOffset now)
    {
        var sales = new List<ExactSale>();
        for (var index = 0; index < Entries; index++)
        {
            var offset = Header + index * Entry;
            if (offset + Entry > packet.Length) break;
            var row = packet.Slice(offset, Entry);
            var item = BinaryPrimitives.ReadUInt32LittleEndian(row);
            if (item == 0) break;
            var gil = BinaryPrimitives.ReadUInt32LittleEndian(row[4..]);
            var time = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadUInt32LittleEndian(row[8..]));
            var quantity = BinaryPrimitives.ReadUInt32LittleEndian(row[12..]);
            var hq = row[16] != 0;
            if (item is > 1_000_000 and < 2_000_000) { item -= 1_000_000; hq = true; }
            // A changed layout after a game patch must not be recorded: reject the whole packet.
            if (item > 100_000 || quantity is 0 or > 9_999 || gil == 0 ||
                time > now.AddDays(1) || time < now.AddYears(-3)) return [];
            var name = row.Slice(19, 32);
            var end = name.IndexOf((byte)0);
            sales.Add(new ExactSale(item, hq, quantity, gil, time, Encoding.UTF8.GetString(end < 0 ? name : name[..end])));
        }
        return sales;
    }
}
