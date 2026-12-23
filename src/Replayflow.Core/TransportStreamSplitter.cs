namespace Replayflow.Core;

/// <param name="Start">Seconds on the time line of the stream.</param>
/// <param name="Data">Playable on its own. Only valid until the next one is requested.</param>
public readonly record struct StreamSegment(double Start, double End, ReadOnlyMemory<byte> Data);

/// <summary>
/// Cuts a continuous MPEG transport stream with one video track at every keyframe. FFmpeg can only do that
/// into files, and the point of the buffer in memory is to have none.
/// </summary>
public sealed class TransportStreamSplitter(Stream input)
{
    private const int PacketSize = 188;
    private const double TicksPerSecond = 90_000;

    /// <summary>Time stamps have 33 bits and start again after 26.5 hours.</summary>
    public const double WrapSeconds = (1L << 33) / TicksPerSecond;

    private readonly MemoryStream _segment = new();
    private byte[] _header = []; // Everything before the first frame: describes the tracks.
    private int _videoTrack = -1;
    private double _start;
    private double _lastFrame;
    private double _frameLength;

    public async IAsyncEnumerable<StreamSegment> ReadAsync()
    {
        var buffer = new byte[PacketSize * 512];
        int filled = 0;
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(filled))) > 0)
        {
            filled += read;
            int position = 0;
            for (; filled - position >= PacketSize; position += PacketSize)
            {
                ReadOnlyMemory<byte> packet = buffer.AsMemory(position, PacketSize);
                if (TryReadFrameStart(packet.Span, out int track, out bool isKeyframe, out double time))
                {
                    if (_videoTrack < 0)
                    {
                        _videoTrack = track;
                        _header = _segment.ToArray();
                        Begin(time);
                    }
                    else if (track == _videoTrack)
                    {
                        _frameLength = Math.Max(0, time - _lastFrame); // Negative only when the time stamps start again.
                        if (isKeyframe)
                        {
                            yield return new(_start, _lastFrame + _frameLength, _segment.GetBuffer().AsMemory(0, (int)_segment.Length));
                            Begin(time);
                        }
                    }
                    _lastFrame = time;
                }
                _segment.Write(packet.Span);
            }
            buffer.AsSpan(position, filled - position).CopyTo(buffer);
            filled -= position;
        }

        if (_videoTrack >= 0)
            yield return new(_start, _lastFrame + _frameLength, _segment.GetBuffer().AsMemory(0, (int)_segment.Length));
    }

    private void Begin(double time)
    {
        _segment.SetLength(0);
        _segment.Write(_header);
        _start = time;
    }

    private static bool TryReadFrameStart(ReadOnlySpan<byte> packet, out int track, out bool isKeyframe, out double time)
    {
        track = (packet[1] & 0x1F) << 8 | packet[2];
        isKeyframe = false;
        time = 0;
        if (packet[0] != 0x47) throw new InvalidDataException("The video stream is damaged.");
        if ((packet[1] & 0x40) == 0) return false; // Continues a frame.

        int payload = 4;
        if ((packet[3] & 0x20) != 0) // Has an adaptation field
        {
            isKeyframe = packet[4] > 0 && (packet[5] & 0x40) != 0;
            payload += 1 + packet[4];
        }
        if (payload > PacketSize - 14) return false;

        ReadOnlySpan<byte> frame = packet[payload..];
        bool isVideo = frame[0] == 0 && frame[1] == 0 && frame[2] == 1 && (frame[3] & 0xF0) == 0xE0;
        if (!isVideo) return false;
        long ticks = (long)(frame[9] >> 1 & 7) << 30 | (long)frame[10] << 22 | (long)(frame[11] >> 1) << 15 |
                     (long)frame[12] << 7 | (long)(frame[13] >> 1);
        time = ticks / TicksPerSecond;
        return true;
    }
}
