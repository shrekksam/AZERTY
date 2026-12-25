using System.Runtime.InteropServices;

namespace OkScript.Infrastructure.LdPlayer;

public sealed class LdPlayerWindowService
{
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const int SwShow = 5;

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);

    public string? GetBounds(long handle)
    {
        if (!OperatingSystem.IsWindows() || handle == 0) return null;
        return GetWindowRect(new IntPtr(handle), out var r) ? $"{r.Left},{r.Top} {r.Right-r.Left}x{r.Bottom-r.Top}" : null;
    }

    public bool Arrange(LdPlayerInstance instance, int x, int y, int width, int height)
    {
        if (!OperatingSystem.IsWindows() || instance.WindowHandle == 0) return false;
        var hwnd = new IntPtr(instance.WindowHandle);
        ShowWindow(hwnd, SwShow);
        return SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, SwpNoZOrder | SwpNoActivate);
    }
}
