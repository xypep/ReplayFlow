using System.Reflection;
using System.Runtime.InteropServices;

namespace Replayflow;

/// <summary>
/// Shows tray messages without the Windows notification sound. WinForms has no option for that, so this
/// sends the same request to Windows with one more flag.
/// </summary>
internal static unsafe partial class SilentBalloon
{
    private const uint ModifyIcon = 1;
    private const uint HasInfo = 0x10;
    private const uint NoSound = 0x10;

    public static void Show(NotifyIcon tray, string title, string text, ToolTipIcon icon)
    {
        // Windows identifies the icon by these two values, which WinForms keeps to itself.
        if (ReadField(tray, "_window") is not NativeWindow { Handle: not 0 } window || ReadField(tray, "_id") is not uint id)
        {
            tray.ShowBalloonTip(5000, title, text, icon); // Better with sound than not at all.
            return;
        }

        var data = new NotifyIconData
        {
            Size = (uint)sizeof(NotifyIconData),
            Window = window.Handle,
            Id = id,
            Flags = HasInfo,
            InfoFlags = (uint)icon | NoSound,
        };
        Copy(title, new Span<char>(data.InfoTitle, NotifyIconData.InfoTitleLength));
        Copy(text, new Span<char>(data.Info, NotifyIconData.InfoLength));
        Shell_NotifyIcon(ModifyIcon, in data);
    }

    private static object? ReadField(NotifyIcon tray, string name) =>
        typeof(NotifyIcon).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(tray);

    /// <summary>Cuts off what does not fit. The rest of the buffer is zero and ends the text.</summary>
    private static void Copy(string text, Span<char> target) =>
        text.AsSpan(0, Math.Min(text.Length, target.Length - 1)).CopyTo(target);

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconData
    {
        public const int InfoLength = 256;
        public const int InfoTitleLength = 64;

        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        public fixed char Tip[128];
        public uint State;
        public uint StateMask;
        public fixed char Info[InfoLength];
        public uint Version;
        public fixed char InfoTitle[InfoTitleLength];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Shell_NotifyIcon(uint message, in NotifyIconData data);
}
