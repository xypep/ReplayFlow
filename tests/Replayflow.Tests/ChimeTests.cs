using System.Buffers.Binary;
using System.Text;
using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class ChimeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Wav_IsValid_ShortAndQuiet(bool isSuccess)
    {
        byte[] wav = Chime.CreateWav(isSuccess);

        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(wav.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));
        short[] samples = [.. Enumerable.Range(0, (wav.Length - 44) / 2)
            .Select(i => BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 2)))];
        Assert.InRange(samples.Length / 44_100.0, 0.1, 0.3);
        Assert.InRange(samples.Max(), short.MaxValue / 20, short.MaxValue / 5);
    }
}
