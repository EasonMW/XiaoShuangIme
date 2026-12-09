using System.Runtime.InteropServices;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.Native;

internal readonly partial record struct SystemImeMode(nint InputWindow, nint ImeWindow, nint Layout, bool IsOpen, nuint Conversion)
{
    private const uint WmImeControl = 0x0283;
    private const nuint GetConversionMode = 0x0001;
    private const nuint SetConversionMode = 0x0002;
    private const nuint GetOpenStatus = 0x0005;
    private const nuint SetOpenStatus = 0x0006;
    private const nuint NativeMode = 0x0001;
    private const uint ReadMessageFlags = 0x0023; // SMTO_BLOCK | SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT
    private const uint ReadTimeoutMs = 20;

    public bool IsChinese => IsOpen && (Conversion & NativeMode) != 0;

    public static SystemImeMode? Read(nint inputWindow)
    {
        nint layout = ReadLayout(inputWindow);
        if (((nuint)layout & 0x03ff) != 0x0004 || !ImmIsIME(layout)) return null;

        nint ime = ImmGetDefaultIMEWnd(inputWindow);
        if (ime == 0 ||
            SendMessageTimeoutW(ime, WmImeControl, GetOpenStatus, 0, ReadMessageFlags, ReadTimeoutMs, out nuint open) == 0 ||
            open > 1 ||
            SendMessageTimeoutW(ime, WmImeControl, GetConversionMode, 0, ReadMessageFlags, ReadTimeoutMs, out nuint conversion) == 0 ||
            conversion >= uint.MaxValue)
        {
            return null;
        }

        return new SystemImeMode(inputWindow, ime, layout, open != 0, conversion);
    }

    public bool Matches(nint inputWindow) => inputWindow == InputWindow && ReadLayout(inputWindow) == Layout;

    public void RequestChinese(bool chinese)
    {
        if (!Matches(InputWindow) || ImmGetDefaultIMEWnd(InputWindow) != ImeWindow || chinese == IsChinese)
            return;

        // WM_IME_CONTROL requires synchronous delivery. The host calls this off the keyboard hook thread.
        if (chinese && !IsOpen && !SendModeCommand(SetOpenStatus, 1))
            return;

        nuint conversion = chinese ? Conversion | NativeMode : Conversion & ~NativeMode;
        if (conversion != Conversion)
            SendModeCommand(SetConversionMode, (nint)conversion);
    }

    private bool SendModeCommand(nuint command, nint value) =>
        SendMessageTimeoutW(ImeWindow, WmImeControl, command, value, ReadMessageFlags, ReadTimeoutMs, out _) != 0;

    private static nint ReadLayout(nint window)
    {
        uint thread = window != 0 ? GetWindowThreadProcessId(window, out _) : 0;
        return thread != 0 ? GetKeyboardLayout(thread) : 0;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetKeyboardLayout(uint threadId);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageTimeoutW(nint hwnd, uint message, nuint wParam, nint lParam,
        uint flags, uint timeoutMs, out nuint result);

    [LibraryImport("imm32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ImmIsIME(nint layout);

    [LibraryImport("imm32.dll")]
    private static partial nint ImmGetDefaultIMEWnd(nint hwnd);
}
