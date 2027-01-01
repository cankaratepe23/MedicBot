using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace MedicBot.Harness;

/// <summary>Short sounds in other formats, and archives to put them in.</summary>
public static class SoundSamples
{
    /// <summary>Half a second of silence.</summary>
    public static readonly byte[] Mp3 = Convert.FromBase64String(
        "//MQxAAAAANIAAAAAExBTUUzLjEwMFVVVVX/8xLEDQAAA0gAAAAAVVVVVVVVVVVVVVVVVVX/8xDEGwAAA0gAAAAAVVVVVVVVVVVVVVVVVf/zEMQoAAADSAAAAABVVVVV" +
        "VVVVVVVVVVVV//MQxDUAAANIAAAAAFVVVVVVVVVVVVVVVVX/8xDEQgAAA0gAAAAAVVVVVVVVVVVVVVVVVf/zEMRPAAADSAAAAABVVVVVVVVVVVVVVVVV//MQxFwAAANI" +
        "AAAAAFVVVVVVVVVVVVVVVVX/8xDEaQAAA0gAAAAAVVVVVVVVVVVVVVVVVf/zEsR2AAADSAAAAABVVVVVVVVVVVVVVVVVVf/zEMSEAAADSAAAAABVVVVVVVVVVVVVVVVV" +
        "//MQxJEAAANIAAAAAFVVVVVVVVVVVVVVVVX/8xDEngAAA0gAAAAAVVVVVVVVVVVVVVVVVf/zEMSrAAADSAAAAABVVVVVVVVVVVVVVVVV//MQxLgAAANIAAAAAFVVVVVV" +
        "VVVVVVVVVVX/8xDExQAAA0gAAAAAVVVVVVVVVVVVVVVVVf/zEMTSAAADSAAAAABVVVVVVVVVVVVVVVVV//MSxN8AAANIAAAAAFVVVVVVVVVVVVVVVVVV");

    /// <summary>A tenth of a second of silence.</summary>
    public static readonly byte[] Flac = Convert.FromBase64String(
        "ZkxhQ4AAACIEAAQAAAALAAAMBWIg8AAACJ1Rbz+oPZd9RMBQ4p5aHzQQ//imCAAXAAAAYHH/+KYIARAAAAAMCf/4ZggCnDgAAADdqg==");

    /// <summary>A third of a second of a tone, as browsers record it: without saying how long it is.</summary>
    public static readonly byte[] WebM = Convert.FromBase64String(
        "GkXfo59ChoEBQveBAULygQRC84EIQoKEd2VibUKHgQRChYECGFOAZwH/////////EU2bdKtNu4tTq4QVSalmU6yBoU27i1OrhBZUrmtTrIHLTbuMU6uEElTDZ1OsggE9" +
        "7AEAAAAAAABoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAVSalmpSrXsYMPQkBNgIxMYXZmNjMuMS4xMDJXQYxMYXZmNjMuMS4xMDIWVK5r7a4BAAAAAAAAZNeBAXPFiExzu9oblZH/nIEAIrWcg3Vu" +
        "ZIiBAIaGQV9PUFVTVqqDYy6gVruEBMS0AIOBAiPjg4QBMS0A4ZGfgQG1iEDncAAAAAAAYmSBEGOik09wdXNIZWFkAQE4AYC7AAAAAAASVMNn13Nzn2PAgGfImUWjh0VO" +
        "Q09ERVJEh4xMYXZmNjMuMS4xMDJzc7JjwItjxYhMc7vaG5WR/2fIoUWjh0VOQ09ERVJEh5RMYXZjNjMuMS4xMDIgbGlib3B1cx9DtnVDg+eBAKPJgQAAgHiCAbdsRyTq" +
        "AkZv+rYDjIE01uheAesbsV7vyXgY8gqzIUHM0aaf4Yqbhp1rgeoEnutAiitHUCgJ0EZTAHRNtp96w/QA+aO/gQAVgHijP/esmIUDXCYKV5+K8o09bIVMwBPqQbZh53f7" +
        "dxTMWHWvNRLH9wshBXhb4UZ4svXifY+1ePppKdPLo7aBACmAeJujElFFAKzjUZtzIbzvkYf9xoYkZjRJyLfYYOyuGQ16hsiSDl+FlUmChd1GPvaUKYuju4EAPYB4m6MR" +
        "tBy/UiiBezmWuWR9rnAX1N7fcFaVORBbFQ/O0UoSEsPPQg+XUCym9WlXzffTW861RJUCo7aBAFGAeJujX3Wc/Ekzv3Gtj3Z82QDHYShC/MxZ23rlLohOwI9eHHbdhX4T" +
        "cDvZMBZ5uV3JAp2jtoEAZYB4m6MXS922lJsEyfG1embeD9hjIyR28B3VDSluShN9rUmbac9KXNuw39sZO/10mIPqpKO7gQB5gHibo191nPxF719SklfNfCAH+tehyAHR" +
        "M6CE0uYcV5bRuhVLCTimAmAEpMN4XkzuBNoGi6LrSUWju4EAjYB4m6MSUUUArOLVaBY7GCgUFXfo8QAaXlwSuButm17mUhUjCZrtUAe3LjCe62WIi5TbzAJ9cBSlo7aB" +
        "AKGAeJujElbOH+oGmE6kzUUTRBwDxigYQZyqvI27EAcIUL+fhPVSO1+LnWxxUNXatbVElUKjt4EAtYBImysfdZz8SQ7GpIIh1GvC6rrzzJNkErc1gJmq5qPxTrlO8oOT" +
        "zKIbWOelPPp/oExXI2CjroEAyYBImyrSU6pEuBs0bBftPe3EqFfqwl9A+dlpvbME93b1zbbKCUp+IxZvk4CjroEA3YBImysfdZz8SUoiOP9G5mbNOOL8d5UzfEv7cxYq" +
        "W7EFNZD1ATjgC0rtR6CjqIEA8YBImyrSU6pITnuM/2UBU6V48mUqwv4MVpBziCKESQUhJw+wMoCjtoEBBYBImyrRtBy/qJsbteM/vbFxZlJSgKA4Y7ErN7AT4og6DDiY" +
        "TicwsiVLn+wGFYCS5YTOYKO1gQEZgEibKx91nPxJM7LRvAaEbN80TjIvCv+1pUE/cqEpemMTV8QRI5DeetulPyMSvNYbWWCgqaGdgQEtAEgF0zXwEeeIYUlot0s8LYoo" +
        "1EKzcq50P/+bgQd1ooQAzf5g");

    /// <summary>Silence of any length, which is large but quick to make.</summary>
    public static byte[] LongWav(TimeSpan duration, int rate = 48000)
    {
        var header = Samples.Wav()[..44];
        var length = (int)(duration.TotalSeconds * rate) * 2;
        var wav = new byte[44 + length];
        header.CopyTo(wav, 0);
        BitConverter.TryWriteBytes(wav.AsSpan(4), wav.Length - 8);
        BitConverter.TryWriteBytes(wav.AsSpan(24), rate);
        BitConverter.TryWriteBytes(wav.AsSpan(28), rate * 2);
        BitConverter.TryWriteBytes(wav.AsSpan(40), length);
        return wav;
    }

    public static byte[] Zip(params (string Name, byte[] Content)[] files) => Zip(null, files);

    public static byte[] Zip(Encoding? nameEncoding, params (string Name, byte[] Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true, nameEncoding))
        {
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        return stream.ToArray();
    }

    public static byte[] Tar(params (string Name, byte[] Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var tar = new TarWriter(stream, TarEntryFormat.Pax, true))
        {
            foreach (var (name, content) in files)
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(content) });
            }
        }

        return stream.ToArray();
    }

    /// <summary>A TAR archive that ends after saying how large its only file is.</summary>
    public static byte[] TarClaiming(string name, long size)
    {
        var header = Tar((name, []))[^1536..^1024];
        Encoding.ASCII.GetBytes(Convert.ToString(size, 8).PadLeft(11, '0')).CopyTo(header, 124);
        // The checksum is made with spaces in its own place.
        header.AsSpan(148, 8).Fill((byte)' ');
        Encoding.ASCII.GetBytes(Convert.ToString(header.Sum(b => b), 8).PadLeft(6, '0') + "\0").CopyTo(header, 148);
        return header;
    }

    public static byte[] GZip(byte[] content)
    {
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionLevel.Optimal, true))
        {
            gzip.Write(content);
        }

        return stream.ToArray();
    }

    /// <summary>A RAR 4 archive that stores its files without compression. .NET can't write RAR files.</summary>
    public static byte[] Rar(params (string Name, byte[] Content)[] files)
    {
        using var stream = new MemoryStream();
        stream.Write([0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00]);
        WriteBlock(0x73, 0, writer => writer.Write(new byte[6]), []);
        foreach (var (name, content) in files)
        {
            WriteBlock(0x74, 0x8000, writer =>
            {
                writer.Write(content.Length); // Packed and unpacked size.
                writer.Write(content.Length);
                writer.Write((byte)3); // Made on Unix.
                writer.Write(Samples.Crc(content));
                writer.Write(0x5A21_0000); // Time.
                writer.Write((byte)20); // Version needed.
                writer.Write((byte)0x30); // Stored.
                writer.Write((short)Encoding.ASCII.GetByteCount(name));
                writer.Write(0x81A4); // Attributes.
                writer.Write(Encoding.ASCII.GetBytes(name));
            }, content);
        }

        WriteBlock(0x7B, 0x4000, _ => { }, []);
        return stream.ToArray();

        void WriteBlock(byte type, ushort flags, Action<BinaryWriter> writeFields, byte[] data)
        {
            using var fields = new MemoryStream();
            writeFields(new BinaryWriter(fields));
            using var header = new MemoryStream();
            var writer = new BinaryWriter(header);
            writer.Write(type);
            writer.Write(flags);
            writer.Write((ushort)(7 + fields.Length));
            writer.Write(fields.ToArray());
            stream.Write(BitConverter.GetBytes((ushort)Samples.Crc(header.ToArray())));
            stream.Write(header.ToArray());
            stream.Write(data);
        }
    }
}
