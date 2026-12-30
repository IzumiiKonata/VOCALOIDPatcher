using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using HarmonyLib;
using VOCALOIDPatcher.Utils;

namespace VOCALOIDPatcher.UI;

internal static class EditorTheme
{
    internal const string ConfigKey = "Theme";
    internal static ThemeProfile? Current { get; private set; }
    internal static string? Error { get; private set; }
    internal static bool OverridesEditor => Current?.EditorColors.Count > 0;

    internal static void Install(Harmony harmony)
    {
        string id = Patcher.ConfigManager.Get(ConfigKey, ThemeProfile.Default);
        try
        {
            Current = ThemeProfile.Load(id);
        }
        catch (Exception e)
        {
            Error = e.Message;
            Debug.Print(e.Message, "Theme");
            if (id != ThemeProfile.Default)
                Current = ThemeProfile.Load(ThemeProfile.Default);
        }

        if (!OverridesEditor)
            return;

        // CustomStyle.xaml imports a separate CustomColor.xaml for many views.
        // Replace the values before any StaticResource lookup or brush cache.
        var setter = AccessTools.PropertySetter(typeof(ResourceDictionary), nameof(ResourceDictionary.Source));
        harmony.Patch(setter, postfix: new HarmonyMethod(typeof(EditorTheme), nameof(DictionaryLoaded)));
        EditorContentTheme.Install(harmony);
        EditorControls.Install(harmony);

        if (Application.Current is { } app && app.Dispatcher.CheckAccess())
        {
            ApplyExisting(app.Resources);
            foreach (Window window in app.Windows)
                ApplyWindow(window);
        }

        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window window)
                    ApplyWindow(window);
            }));
    }

    private static void ApplyWindow(Window window)
    {
        if (window.GetType().Assembly != typeof(Yamaha.VOCALOID.App).Assembly)
            return;
        ApplyExisting(window.Resources);
        DarkTheme.ApplyTitleBar(window);
        if (!window.IsLoaded)
            return;
        EditorSurfaces.Apply(window, Current!);
        window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (window.IsLoaded)
                EditorSurfaces.Apply(window, Current!);
        }));
    }

    private static void ApplyExisting(ResourceDictionary dictionary)
    {
        foreach (var child in dictionary.MergedDictionaries)
            ApplyExisting(child);
        DictionaryLoaded(dictionary);
    }

    private static void DictionaryLoaded(ResourceDictionary __instance)
    {
        string? source = __instance.Source?.OriginalString;
        if (source == null)
            return;
        string name = Path.GetFileName(source);
        if (name.Equals("CommonIcon.xaml", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var templates = Current!.EditorTemplates();
                if (templates == null)
                    return;
                foreach (var key in new[] { "Button_Background_Normal", "Button_Background_Pressed" })
                    if (__instance.Contains(key))
                        __instance[key] = templates[key];
            }
            catch (Exception e)
            {
                Debug.Print(e.Message, "Theme");
            }
            return;
        }
        bool dialogStyles = name.Equals("DialogStyles.xaml", StringComparison.OrdinalIgnoreCase);
        if (name.Equals("CustomStyle.xaml", StringComparison.OrdinalIgnoreCase) || dialogStyles)
        {
            // Some editor views resolve their own nested dictionary while
            // loading BAML. Revisit it before the outer style is consumed.
            foreach (var child in __instance.MergedDictionaries)
            {
                ApplyExisting(child);
                if (dialogStyles && child.Source?.OriginalString.EndsWith("CustomColor.xaml",
                        StringComparison.OrdinalIgnoreCase) == true)
                    ApplyDialogColors(child, Current!);
            }
            return;
        }
        if (!name.Equals("CustomColor.xaml", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase))
            return;
        // Nested imports use "CustomColor.xaml" relative to CustomStyle.xaml.
        string? parent = ((IUriContext)__instance).BaseUri?.OriginalString;
        if (!source.Contains("Templates/", StringComparison.OrdinalIgnoreCase) &&
            parent?.Contains("Templates/", StringComparison.OrdinalIgnoreCase) != true)
            return;

        try
        {
            var profile = Current!;
            ApplyColors(__instance, profile.EditorColors);
            if (parent?.EndsWith("SplashWindow.xaml", StringComparison.OrdinalIgnoreCase) == true)
                __instance["Brush_TextColor"] = profile.Brush("SplashText");
            if (parent?.EndsWith("DialogStyles.xaml", StringComparison.OrdinalIgnoreCase) == true ||
                parent?.EndsWith("Dlg.xaml", StringComparison.OrdinalIgnoreCase) == true)
                ApplyDialogColors(__instance, profile);
        }
        catch (Exception e)
        {
            Debug.Print(e.Message, "Theme");
        }
    }

    private static void ApplyDialogColors(ResourceDictionary dictionary, ThemeProfile profile)
    {
        // In dialog templates white is a surface and black is the text.
        // The piano roll uses these same two resource keys for other purposes.
        ApplyColors(dictionary, new Dictionary<string, Color>
        {
            ["BrushFFFFFFFF"] = profile.GetColor("Field"),
            ["ColorFFFFFF"] = profile.GetColor("Field"),
            ["BrushFF000000"] = profile.GetColor("Text"),
            ["BrushFFF0F0F0"] = profile.GetColor("Panel"),
            ["BrushFFE1E1E1"] = profile.GetColor("Button"),
            ["BrushFFADADAD"] = profile.GetColor("Border"),
            ["BrushFFE5F1FB"] = profile.GetColor("Hover"),
            ["BrushFF0078D7"] = profile.GetColor("Accent")
        });
    }

    internal static void ApplyColors(ResourceDictionary dictionary, Dictionary<string, Color> colors)
    {
        foreach (var (key, color) in colors)
        {
            if (!dictionary.Contains(key))
                continue;

            switch (dictionary[key])
            {
                case Color original when original != color:
                    dictionary[key] = color;
                    break;
                case SolidColorBrush brush when brush.Color != color:
                    var replacement = brush.CloneCurrentValue();
                    replacement.Color = color;
                    if (replacement.CanFreeze)
                        replacement.Freeze();
                    dictionary[key] = replacement;
                    break;
                case GradientBrush gradient:
                    var copy = gradient.CloneCurrentValue();
                    foreach (var stop in copy.GradientStops)
                        stop.Color = color;
                    if (copy.CanFreeze)
                        copy.Freeze();
                    dictionary[key] = copy;
                    break;
            }
        }
    }
}
