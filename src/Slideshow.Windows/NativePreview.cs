using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Slideshow.Windows;

/// <summary>Windows-only integration; no registration or security-policy changes.</summary>
public static class NativePreview
{
    private const int GwlStyle = -16;
    private const int GwlParent = -8;
    private const long WsChild = 0x40000000L, WsPopup = 0x80000000L;
    public static void Attach(nint child, nint parent)
    {
        EnsureWindows();
        if (!IsWindow(parent)) throw new ArgumentException("The Windows screensaver preview parent no longer exists.");
        long style = GetWindowLongPtr(child, GwlStyle).ToInt64();
        SetWindowLongPtr(child, GwlStyle, (nint)((style | WsChild) & ~WsPopup));
        Marshal.SetLastPInvokeError(0);
        if (SetParent(child, parent) == 0 && Marshal.GetLastPInvokeError() != 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        Resize(child, parent);
    }
    public static bool Resize(nint child, nint parent)
    {
        EnsureWindows();
        if (!IsWindow(parent) || !GetClientRect(parent, out var rect)) return false;
        return MoveWindow(child, 0, 0, rect.Right, rect.Bottom, true);
    }
    public static void SetOwner(nint child, nint parent)
    {
        EnsureWindows();
        if (IsWindow(parent)) SetWindowLongPtr(child, GwlParent, parent);
    }
    private static void EnsureWindows() { if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Screensaver integration requires Windows."); }
    private static nint GetWindowLongPtr(nint h, int n) => IntPtr.Size == 8 ? GetWindowLongPtr64(h, n) : (nint)GetWindowLong32(h, n);
    private static void SetWindowLongPtr(nint h, int n, nint value)
    {
        Marshal.SetLastPInvokeError(0);
        nint previous = IntPtr.Size == 8 ? SetWindowLongPtr64(h, n, value) : (nint)SetWindowLong32(h, n, (int)value);
        if (previous == 0 && Marshal.GetLastPInvokeError() != 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetParent(nint child, nint parent);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool MoveWindow(nint hwnd, int x, int y, int width, int height, [MarshalAs(UnmanagedType.Bool)] bool repaint);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] private static extern nint GetWindowLongPtr64(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)] private static extern int GetWindowLong32(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern nint SetWindowLongPtr64(nint hwnd, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] private static extern int SetWindowLong32(nint hwnd, int index, int value);
}
