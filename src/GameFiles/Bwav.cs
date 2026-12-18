using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public sealed record BwavSound(int Rate, IReadOnlyList<short[]> Channels, int? LoopStart = null, int? LoopEnd = null)
{
    public int Length => Channels.Count == 0 ? 0 : Channels.Min(c => c.Length);
}

public sealed record BwavInfo(int Rate, int Channels, int Samples, int? LoopStart, int? LoopEnd);

public static class Bwav
{
    public const int HeadBytes = 0x10 + 0x4C;

    public static BwavInfo Info(ReadOnlySpan<byte> head)
    {
        if (head.Length < HeadBytes || head[0] != (byte)'B' || head[1] != (byte)'W' || head[2] != (byte)'A' || head[3] != (byte)'V')
            throw new InvalidDataException("not a BWAV file");
        if (head[4] != 0xFF || head[5] != 0xFE)
            throw new InvalidDataException("a BWAV that is not little-endian");
        var count = BinaryPrimitives.ReadUInt16LittleEndian(head[0xE..]);
        var info = head.Slice(HeaderSize, InfoSize);
        if (BinaryPrimitives.ReadUInt16LittleEndian(info) != DspAdpcm)
            throw new InvalidDataException("a BWAV that is not DSP-ADPCM");
        var rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x04..]);
        var samples = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x08..]);
        var end = BinaryPrimitives.ReadUInt32LittleEndian(info[0x3C..]);
        var start = BinaryPrimitives.ReadUInt32LittleEndian(info[0x40..]);
        var loops = end != NoLoop && start < end && end <= (uint)samples;
        return new BwavInfo(rate, count, samples, loops ? (int)start : null, loops ? (int)end : null);
    }

    const int HeaderSize = 0x10;
    const int InfoSize = 0x4C;
    const int DspAdpcm = 1;
    const int FrameBytes = 8;
    const int FrameSamples = 14;
    const uint NoLoop = 0xFFFFFFFF;

    public static BwavSound Read(byte[] data)
    {
        if (data.Length < HeaderSize || Encoding.ASCII.GetString(data, 0, 4) != "BWAV")
            throw new InvalidDataException("not a BWAV file");
        if (data[4] != 0xFF || data[5] != 0xFE)
            throw new InvalidDataException("a BWAV that is not little-endian");
        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0xE));
        if (count == 0 || HeaderSize + count * InfoSize > data.Length)
            throw new InvalidDataException($"a BWAV with {count} channel(s) that do not fit the file");
        var rate = 0;
        int? loopStart = null;
        int? loopEnd = null;
        var channels = new List<short[]>(count);
        for (var c = 0; c < count; c++)
        {
            var info = data.AsSpan(HeaderSize + c * InfoSize, InfoSize);
            var codec = BinaryPrimitives.ReadUInt16LittleEndian(info);
            if (codec != DspAdpcm)
                throw new InvalidDataException($"channel {c} is in codec {codec}, not DSP-ADPCM");
            var channelRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x04..]);
            if (rate == 0)
                rate = channelRate;
            else if (rate != channelRate)
                throw new InvalidDataException($"channel {c} runs at {channelRate} Hz, channel 0 at {rate} Hz");
            var samples = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x08..]);
            var coefficients = new short[16];
            for (var i = 0; i < 16; i++)
                coefficients[i] = BinaryPrimitives.ReadInt16LittleEndian(info[(0x10 + i * 2)..]);
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[0x30..]);
            var h1 = BinaryPrimitives.ReadInt16LittleEndian(info[0x46..]);
            var h2 = BinaryPrimitives.ReadInt16LittleEndian(info[0x48..]);
            if (c == 0)
            {
                var end = BinaryPrimitives.ReadUInt32LittleEndian(info[0x3C..]);
                var start = BinaryPrimitives.ReadUInt32LittleEndian(info[0x40..]);
                if (end != NoLoop && start < end && end <= (uint)samples)
                {
                    loopStart = (int)start;
                    loopEnd = (int)end;
                }
            }
            var rest = samples % FrameSamples;
            var bytes = samples / FrameSamples * FrameBytes + (rest > 0 ? 1 + (rest + 1) / 2 : 0);
            if (samples < 0 || offset < 0 || offset + bytes > data.Length)
                throw new InvalidDataException($"channel {c}'s {samples} samples run past the file");
            channels.Add(Decode(data.AsSpan(offset, bytes), samples, coefficients, h1, h2));
        }
        if (rate <= 0)
            throw new InvalidDataException($"a BWAV at {rate} Hz");
        return new BwavSound(rate, channels, loopStart, loopEnd);
    }

    static short[] Decode(ReadOnlySpan<byte> data, int samples, short[] coefficients, int h1, int h2)
    {
        var output = new short[samples];
        var written = 0;
        for (var frame = 0; written < samples; frame += FrameBytes)
        {
            var header = data[frame];
            var scale = 1 << (header & 0xF);
            var pair = (header >> 4) & 0x7;
            int c1 = coefficients[pair * 2];
            int c2 = coefficients[pair * 2 + 1];
            for (var i = 0; i < FrameSamples && written < samples; i++)
            {
                var b = data[frame + 1 + i / 2];
                var nibble = i % 2 == 0 ? b >> 4 : b & 0xF;
                if (nibble >= 8)
                    nibble -= 16;
                var value = (((nibble * scale) << 11) + 1024 + c1 * h1 + c2 * h2) >> 11;
                var sample = Math.Clamp(value, short.MinValue, short.MaxValue);
                output[written++] = (short)sample;
                h2 = h1;
                h1 = sample;
            }
        }
        return output;
    }
}
