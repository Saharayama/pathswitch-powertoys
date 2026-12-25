using System.Runtime.InteropServices;
using PathSwitch.Core;

namespace PathSwitch.Run;

// Read only Unicode text, and compare the clipboard sequence number under the
// same Win32 clipboard lock used for writing. No clipboard listener is needed.
internal sealed class NativeClipboard : IClipboard
{
    private const uint UnicodeText = 13;
    private const uint Moveable = 2;

    public ClipboardSnapshot? Read()
    {
        if (!TryOpen(0)) return null;
        try
        {
            if (!IsClipboardFormatAvailable(UnicodeText)) return null;
            var data = GetClipboardData(UnicodeText);
            if (data == 0) return null;
            var size = GlobalSize(data);
            if (size < sizeof(char)) return null;
            var pointer = GlobalLock(data);
            if (pointer == 0) return null;
            try
            {
                var text = ReadUnicodeText(pointer, size);
                return text is null ? null : new ClipboardSnapshot(text, GetClipboardSequenceNumber());
            }
            finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    internal static string? ReadUnicodeText(nint pointer, nuint sizeInBytes)
    {
        // GlobalSize includes padding. Probe only complete UTF-16 units, allowing
        // one extra unit for the NUL after a maximum-length string.
        int count = (int)nuint.Min(sizeInBytes / sizeof(char), PathConverter.MaxInputLength + 1);
        var counter = new InputLineCounter();
        for (int i = 0; i < count; i++)
        {
            char unit = unchecked((char)Marshal.ReadInt16(pointer, i * sizeof(char)));
            if (unit == '\0') return Marshal.PtrToStringUni(pointer, i);
            if (!counter.TryAdd(unit)) return null;
        }
        return null;
    }

    public CommitStatus Write(string text, uint? expectedSequence)
    {
        if (text.Contains('\0') || text.Length == 0) return CommitStatus.Unavailable;
        var data = GlobalAlloc(Moveable, checked(((nuint)text.Length + 1) * 2));
        if (data == 0) return CommitStatus.Unavailable;
        nint owner = 0;
        try
        {
            var pointer = GlobalLock(data);
            if (pointer == 0) return CommitStatus.Unavailable;
            try
            {
                // Marshal.Copy takes UTF-16 code units. The extra unit is NUL.
                Marshal.Copy(text.ToCharArray(), 0, pointer, text.Length);
                Marshal.WriteInt16(pointer, checked(text.Length * 2), 0);
            }
            finally { GlobalUnlock(data); }

            // An owner window is required for EmptyClipboard + SetClipboardData.
            // This message-only window belongs to the calling thread and never
            // appears in the UI or moves keyboard focus.
            owner = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, new nint(-3), 0, 0, 0);
            if (owner == 0 || !TryOpen(owner)) return CommitStatus.Unavailable;
            try
            {
                if (expectedSequence is uint sequence && GetClipboardSequenceNumber() != sequence)
                    return CommitStatus.ClipboardChanged;
                if (!EmptyClipboard()) return CommitStatus.Unavailable;
                if (SetClipboardData(UnicodeText, data) == 0) return CommitStatus.Unavailable;
                data = 0; // ownership has transferred to the system
                return CommitStatus.Success;
            }
            finally { CloseClipboard(); }
        }
        finally
        {
            if (owner != 0) DestroyWindow(owner);
            if (data != 0) GlobalFree(data);
        }
    }

    private static bool TryOpen(nint window)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (OpenClipboard(window)) return true;
            if (attempt < 2) Thread.Sleep(10);
        }
        return false;
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint data);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint data);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint data);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName,
        uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
}
