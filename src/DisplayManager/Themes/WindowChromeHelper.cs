using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DisplayManager.Themes;

/// <summary>Combina a barra de título nativa do Windows 11 com o tema do app.</summary>
public static class WindowChromeHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;

        var dark = ThemeManager.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

        var round = 2; // DWMWCP_ROUND
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref round, sizeof(int));

        if (Application.Current.TryFindResource("TitleBarColor") is Color caption)
        {
            var colorRef = caption.R | (caption.G << 8) | (caption.B << 16);
            _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref colorRef, sizeof(int));
        }

        if (Application.Current.TryFindResource("TitleBarTextColor") is Color text)
        {
            var colorRef = text.R | (text.G << 8) | (text.B << 16);
            _ = DwmSetWindowAttribute(handle, DwmwaTextColor, ref colorRef, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
