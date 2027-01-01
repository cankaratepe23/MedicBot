using System.Buffers.Binary;
using System.IO.Compression;

namespace MedicBot.Harness;

/// <summary>Small files to upload.</summary>
public static class Samples
{
    /// <summary>A 7z archive with "seven one.wav" and "seven two.wav".</summary>
    public static readonly byte[] SevenZip = Convert.FromBase64String(
        "N3q8ryccAATLdSJNvgAAAAAAAAAhAAAAAAAAAIVaB/DgDNcASDgAKRJbhNIGhfVdO89S3IQyAa70bOPZQbn2eBwPsfzEK+shBEs1bo14o/IJcyZ11pWPgIJs/0GvUFmO" +
        "7nHQD7Q6AkjAlA7WFlX6AAAAgTMHrg/SwW/9QLuUZBziaOwplCzFCCc+NXSVUCbLzke5HGCILi8P3WWXll8BMoD5GKF+j//QLJ0uVCjxfLrc1qkJ79c9VIJYOgbzA2fc" +
        "Cg7V/SQHhOlw7Y1dKISCyzB9uulo58LpNyanScCbFwZQAQluAAcLAQABIwMBAQVdABAAAAyAngoBp7KEQgAA");

    /// <summary>A small 7z archive with a file of 1.1 GB, which is all zeros.</summary>
    public static readonly byte[] HugeSevenZip = Convert.FromBase64String(
        "N3q8ryccAAPkQ2DoxgQAAAAAAABlAAAAAAAAAPYT8PVCWmg2MUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxwsA6l5AAMAAAAggADCATUZ" +
        "BKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxwsA6l5AAMAAAAggADCA" +
        "TUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxwsA6l5AAMAAAAggA" +
        "DCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxwsA6l5AAMAAAA" +
        "ggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxwsA6l5AAMA" +
        "AAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxwsA6l5A" +
        "AMAAAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxwsA6" +
        "l5AAMAAAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTYaxw" +
        "sA6l5AAMAAAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZTWTY" +
        "axwsA6l5AAMAAAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBWSZT" +
        "WTYaxwsA6l5AAMAAAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRzFBW" +
        "SZTWTYaxwsA6l5AAMAAAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJSRz" +
        "FBWSZTWTYaxwsA6l5AAMAAAAggADCATUZBKSNSCUkcxQVkmU1k2GscLAOpeQADAAAAIIAAwgE1GQSkjUglJHMUFZJlNZNhrHCwDqXkAAwAAACCAAMIBNRkEpI1IJ" +
        "SRzFBWSZTWcewPigAotpAAOAAAAggACClNBmMSlITYkpSE8XckU4UJCeM/phAQQGAAEJhMYABwsBAAEDBAICDPAAAMBEAAgKAcAPr+cAAAUBEREAYgBpAGcALgB3" +
        "AGEAdgAAABQKAQBNWfu7LZrdARIKAQCnw+i6LZrdARMKAQBNWfu7LZrdARUGAQAggLaBAAA=");

    /// <summary>The same with the file renamed to "._g.wav", which looks like what a Mac adds to archives.</summary>
    public static byte[] HugeJunkSevenZip()
    {
        var archive = HugeSevenZip.ToArray();
        System.Text.Encoding.Unicode.GetBytes("._g.wav").CopyTo(archive, archive.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes("big.wav")));
        // The checksum of the list of files at the end, and then the one of the start, which contains the first.
        var listStart = 32 + (int)BinaryPrimitives.ReadInt64LittleEndian(archive.AsSpan(12));
        var listLength = (int)BinaryPrimitives.ReadInt64LittleEndian(archive.AsSpan(20));
        BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(28), Crc(archive[listStart..(listStart + listLength)]));
        BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(8), Crc(archive[12..32]));
        return archive;
    }

    /// <summary>A tenth of a second of a 440 Hz tone.</summary>
    public static byte[] Wav()
    {
        const int rate = 48000, samples = rate / 10;
        var data = new byte[44 + samples * 2];
        "RIFF"u8.CopyTo(data);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), data.Length - 8);
        "WAVEfmt "u8.CopyTo(data.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(28), rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(34), 16);
        "data"u8.CopyTo(data.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(40), samples * 2);
        for (var i = 0; i < samples; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(44 + i * 2), (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / rate)));
        }

        return data;
    }

    /// <summary>A PNG with random pixels, which do not compress, so 500x500 is about 750 KB.</summary>
    public static byte[] Png(int size)
    {
        var rows = new byte[size * (size * 3 + 1)];
        new Random(1).NextBytes(rows);
        for (var y = 0; y < size; y++)
        {
            rows[y * (size * 3 + 1)] = 0; // No row filter.
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
        {
            zlib.Write(rows);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        header[8] = 8; // Bits per channel.
        header[9] = 2; // RGB.

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR"u8, header);
        WriteChunk(png, "IDAT"u8, compressed.ToArray());
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream png, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(type);
        png.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc([.. type, .. data]));
        png.Write(number);
    }

    internal static uint Crc(byte[] data)
    {
        var crc = 0xFFFFFFFF;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>A file the bot must store without opening it. Only the start looks like the real format.</summary>
    public static byte[] Opaque(string start, int length)
    {
        var data = new byte[length];
        new Random(2).NextBytes(data);
        System.Text.Encoding.ASCII.GetBytes(start).CopyTo(data, 0);
        return data;
    }
}
