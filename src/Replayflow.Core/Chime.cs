using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Replayflow.Core;

/// <summary>What is heard when a hotkey saves a clip.</summary>
public enum NotificationSound
{
    Off,

    /// <summary>Two short, quiet tones of our own.</summary>
    Soft,

    /// <summary>The sound Windows uses for messages.</summary>
    Windows,
}

/// <summary>Plays the notification sounds. The soft tones are generated, so that no sound files are needed.</summary>
public static partial class Chime
{
    private const int SampleRate = 44_100;
    private const int HeaderBytes = 44;
    private const double ToneSeconds = 0.09;
    private const double Volume = 0.12;

    [SupportedOSPlatform("windows")]
    public static void Play(NotificationSound sound, bool isSuccess)
    {
        const uint information = 0x40, error = 0x10; // Kinds of MessageBeep
        const uint fromMemory = 4, noDefault = 2; // Flags of PlaySound
        switch (sound)
        {
            case NotificationSound.Soft:
                // Waits for the end on a worker thread, because the data must stay in place until then.
                Task.Run(() => PlaySound(CreateWav(isSuccess), 0, fromMemory | noDefault));
                break;
            case NotificationSound.Windows:
                MessageBeep(isSuccess ? information : error);
                break;
        }
    }

    /// <returns>A WAV file: rising tones for success, falling ones for a failure.</returns>
    public static byte[] CreateWav(bool isSuccess)
    {
        double[] tones = isSuccess ? [659.26, 987.77] : [493.88, 329.63]; // E5 B5, B4 E4
        int samplesPerTone = (int)(SampleRate * ToneSeconds);
        int dataBytes = tones.Length * samplesPerTone * sizeof(short);
        var wav = new byte[HeaderBytes + dataBytes];
        WriteHeader(wav, dataBytes);

        for (int i = 0; i < tones.Length * samplesPerTone; i++)
        {
            double position = (double)(i % samplesPerTone) / samplesPerTone;
            double envelope = Math.Sin(Math.PI * position); // Fades in and out, a hard edge would click.
            double wave = Math.Sin(2 * Math.PI * tones[i / samplesPerTone] * i / SampleRate);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(HeaderBytes + i * sizeof(short)),
                (short)(short.MaxValue * Volume * envelope * wave));
        }
        return wav;
    }

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(byte[] wav, nint module, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint kind);

    private static void WriteHeader(Span<byte> wav, int dataBytes)
    {
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav[4..], HeaderBytes - 8 + dataBytes);
        "WAVEfmt "u8.CopyTo(wav[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(wav[16..], 16); // Size of the format block
        BinaryPrimitives.WriteInt16LittleEndian(wav[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav[22..], 1); // Mono
        BinaryPrimitives.WriteInt32LittleEndian(wav[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav[28..], SampleRate * sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(wav[32..], sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(wav[34..], 16); // Bits per sample
        "data"u8.CopyTo(wav[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(wav[40..], dataBytes);
    }
}
