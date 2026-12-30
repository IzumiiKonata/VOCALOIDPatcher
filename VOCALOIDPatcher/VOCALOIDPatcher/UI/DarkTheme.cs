using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using VOCALOIDPatcher.Translation;
using VOCALOIDPatcher.Utils;

namespace VOCALOIDPatcher.UI;

internal static class DarkTheme
{
    internal static Brush Foreground => Brush("Text", 0xC8C8C8);
    internal static Brush Muted => Brush("Muted", 0xA0A0A0);
    internal static Brush Accent => Brush("Accent", 0x29ABE2);
    internal static Brush FieldBack => Brush("Field", 0x2A2A2E);
    internal static Brush Border => Brush("Border", 0x3F3F46);
    internal static Brush Navigation => Brush("Navigation", 0x2D2D30);
    internal static Brush PrimaryButton => Brush("PrimaryButton", 0x306B9B);

    private static Brush Brush(string name, int fallback) =>
        EditorTheme.Current?.Brush(name) ??
        Frozen(Color.FromRgb((byte)(fallback >> 16), (byte)(fallback >> 8), (byte)fallback));

    internal static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    internal static LinearGradientBrush WindowBackground()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop(EditorTheme.Current?.GetColor("WindowTop") ?? Color.FromRgb(0x22, 0x22, 0x26), 0));
        brush.GradientStops.Add(new GradientStop(EditorTheme.Current?.GetColor("WindowBottom") ?? Color.FromRgb(0x1A, 0x1A, 0x1C), 1));
        brush.Freeze();
        return brush;
    }

    internal static void Apply(FrameworkElement element, string file = "Controls.xaml")
    {
        try
        {
            if (EditorTheme.Current is { } profile)
                element.Resources.MergedDictionaries.Add(profile.Styles(file));
        }
        catch (Exception e)
        {
            Debug.Print(TranslationManager.Tr("VOCALOIDPatcher_Debug_LoadStyleFailed", file, e.Message));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    internal static void ApplyTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            int enabled = EditorTheme.Current?.Dark == false ? 0 : 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));

            if (EditorTheme.Current is { } profile && EditorTheme.OverridesEditor)
            {
                SetColor(35, profile.GetColor("Toolbar"));
                SetColor(36, profile.GetColor("Text"));
                SetColor(34, profile.GetColor("Border"));
            }

            void SetColor(int attribute, Color color)
            {
                int value = color.R | color.G << 8 | color.B << 16;
                DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int));
            }
        }
        catch (Exception e)
        {
            Debug.Print(TranslationManager.Tr("VOCALOIDPatcher_Debug_DarkTitleBarFailed", e.Message));
        }
    }
}
