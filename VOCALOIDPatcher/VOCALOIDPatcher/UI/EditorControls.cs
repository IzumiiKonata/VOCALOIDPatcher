using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using HarmonyLib;
using Yamaha.VOCALOID;
using Yamaha.VOCALOID.Mixer;
using Yamaha.VOCALOID.WaveEditor;
using Yamaha.VOCALOID.TrackEditor;

namespace VOCALOIDPatcher.UI;

// WPF may have cached generic templates before the plugin initialized.
// Recolor only the specific editor controls when their visual parts exist.
internal static class EditorControls
{
    private static readonly System.Collections.Generic.List<Action<FrameworkElement>> handlers = new();

    internal static void Apply(FrameworkElement element)
    {
        if (element is not (Control or Viewbox))
            return;
        foreach (var handler in handlers)
            handler(element);
    }

    internal static void Install(Harmony harmony)
    {
        var profile = EditorTheme.Current!;
        void OnLoad<T>(Action<T, ThemeProfile> apply) where T : FrameworkElement
        {
            void ApplyControl(FrameworkElement element)
            {
                if (element is T control)
                    apply(control, profile);
            }
            handlers.Add(ApplyControl);
            if (typeof(T).Assembly != typeof(App).Assembly)
                return;
            var constructor = AccessTools.Constructor(typeof(T), Type.EmptyTypes);
            if (constructor != null)
                harmony.Patch(constructor, postfix: new HarmonyMethod(typeof(EditorControls), nameof(Attach)));
        }

        OnLoad<FlatComboBox>(ApplyComboBox);
        OnLoad<FlatMenuComboBox>(ApplyComboBox);
        OnLoad<PitchShiftControl>((pitch, theme) =>
        {
            if (pitch.FindName("xTextBox") is TextBox field)
                ApplyInput(field, theme);
        });
        OnLoad<EffectExpander>(ApplyEffectPanel);
        OnLoad<MixerVolumeLabelImage>((scale, theme) =>
        {
            // The scale draws both ticks and numbers with Background, except at 0 dB.
            scale.Background = theme.EditorBrush("Brush_MixerScale", "Muted");
            scale.Foreground = theme.EditorBrush("Brush_MixerVolumeLabelColor", "Accent");
            scale.InvalidateVisual();
        });
        OnLoad<MixerFaderControl>((fader, theme) =>
        {
            if (fader.FindName("xOutputTextBlock") is Border { Child: TextBlock output } field)
            {
                field.Background = theme.Brush("Field");
                output.Foreground = theme.EditorBrush("Brush_MixerOutputText", "Text");
            }
        });
        OnLoad<RenameTrackTextBox>((name, theme) =>
        {
            name.Foreground = name.CaretBrush = theme.Brush("Text");
            name.Background = theme.Brush("Field");
        });
        OnLoad<Slider>(ApplySlider);
        OnLoad<ButtonBase>((button, theme) =>
        {
            if (button is not (PushButton or PushToggleButton or PushRadioButton or PlaybackOrRecordPushRadioButton))
                return;
            button.MouseEnter -= RefreshIcon;
            button.MouseLeave -= RefreshIcon;
            button.IsEnabledChanged -= EnabledChanged;
            button.MouseEnter += RefreshIcon;
            button.MouseLeave += RefreshIcon;
            button.IsEnabledChanged += EnabledChanged;
            if (button is ToggleButton toggle)
            {
                toggle.Checked -= RefreshIcon;
                toggle.Unchecked -= RefreshIcon;
                toggle.Checked += RefreshIcon;
                toggle.Unchecked += RefreshIcon;
            }
            RefreshIcon(button, null);
        });
        OnLoad<CheckBox>((button, theme) =>
        {
            if (button.Name != "xToggleControlParameterAreaButton")
                return;
            if (theme.EditorTemplates()?["FoldButton"] is ControlTemplate template)
                button.Template = template;
        });
        OnLoad<LaneFoldCheckBox>((button, theme) =>
        {
            button.ApplyTemplate();
            foreach (var part in EditorSurfaces.Descendants(button))
            {
                if (part is not Shape shape)
                    continue;
                if (shape.Fill is SolidColorBrush fill && fill.Color.A != 0)
                    shape.Fill = theme.Brush(fill.Color == Color.FromRgb(0x3D, 0x7E, 0xA5)
                        ? "SelectedHeader" : "Button");
                if (shape.Stroke != null)
                    shape.Stroke = theme.Brush("Text");
            }
        });
        OnLoad<HeaderControlBase>((header, theme) =>
        {
            if (header.FindName("xTrackName") is TextBlock name)
                name.Foreground = theme.Brush(header.Track?.TrackOn == false ? "Muted" : "Text");
        });
        OnLoad<InspectorTrackNameTextBox>((name, theme) =>
        {
            name.Foreground = name.CaretBrush = theme.Brush("Text");
            name.Background = theme.Brush("Field");
        });
        OnLoad<PushButton>((button, theme) =>
        {
            Icon(button.NormalIcon, theme, false);
            Icon(button.PressedIcon, theme, true);
            Icon(button.DisabledIcon, theme, false, disabled: true);
        });
        OnLoad<PushToggleButton>((button, theme) =>
        {
            if (button.NormalIcon is Viewbox { Child: Border { Width: 19, Height: 16 } } &&
                theme.EditorTemplates()?["PowerButton"] is ControlTemplate template)
            {
                button.Template = template;
                return;
            }
            Icon(button.NormalIcon, theme, false);
            Icon(button.PressedIcon, theme, true);
            Icon(button.DisabledIcon, theme, false, disabled: true);
        });
        OnLoad<PushRadioButton>((button, theme) =>
        {
            Icon(button.NormalIcon, theme, false);
            Icon(button.PressedIcon, theme, true);
        });
        OnLoad<PlaybackOrRecordPushRadioButton>((button, theme) =>
        {
            Icon(button.NormalIcon, theme, false);
            Icon(button.PressedIcon, theme, true);
        });
    }

    // A class handler alone does not cause WPF to broadcast Loaded to a
    // subtree. An instance subscription also covers controls created later.
    private static void Attach(FrameworkElement __instance)
    {
        __instance.Loaded += (sender, _) => Apply((FrameworkElement)sender);
    }

    internal static void ApplyInput(TextBox field, ThemeProfile profile)
    {
        field.SetCurrentValue(Control.BackgroundProperty, profile.Brush("Field"));
        field.SetCurrentValue(Control.ForegroundProperty, profile.Brush("Text"));
        field.SetCurrentValue(TextBoxBase.CaretBrushProperty, profile.Brush("Text"));
    }

    private static void ApplyEffectPanel(EffectExpander panel, ThemeProfile profile)
    {
        if (profile.Dark || panel.Background is not GradientBrush gradient || gradient.GradientStops.Count == 0)
            return;

        // Keep the effect's identifying hue on a light surface. The title and
        // parameter names are vector artwork that shares the editor's text color.
        var surface = profile.EditorBrush("Brush_EffectPanel", "Panel");
        if (surface is not SolidColorBrush baseBrush)
            return;
        var hue = gradient.GradientStops[0].Color;
        var background = baseBrush.Color;
        byte Mix(byte foreground, byte value) => (byte)((foreground + 5 * value) / 6);
        panel.Background = new SolidColorBrush(Color.FromRgb(
            Mix(hue.R, background.R), Mix(hue.G, background.G), Mix(hue.B, background.B)));
        panel.Foreground = profile.Brush("Text");
    }

    private static void ApplyComboBox(Control combo, ThemeProfile profile)
    {
        var foreground = profile.EditorBrush("Brush_TextColor", "Text");
        var background = profile.EditorBrush("Brush_TextBoxBackground", "Field");
        combo.Foreground = combo.IsEnabled ? foreground : profile.Brush("Muted");
        combo.Background = background;
        foreach (var child in EditorSurfaces.Descendants(combo))
        {
            if (child is Border { Name: "Border", TemplatedParent: ToggleButton } border)
            {
                border.Background = background;
                border.BorderBrush = profile.Brush("Border");
                border.BorderThickness = new Thickness(1);
            }
            else if (child is Button { Name: "PART_DisplayButton" } display)
            {
                display.Foreground = combo.Foreground;
                display.Background = background;
                display.BorderBrush = profile.Brush("Border");
                display.BorderThickness = new Thickness(1);
            }
            else if (child is Shape { Name: "PART_Arrow" } arrow)
                arrow.SetCurrentValue(Shape.StrokeProperty, combo.Foreground);
            else if (child is Viewbox { Name: "PART_Arrow" } view)
                foreach (var part in EditorSurfaces.Descendants(view))
                    if (part is Shape path)
                        path.Stroke = combo.Foreground;
        }
    }

    private static void ApplySlider(Slider slider, ThemeProfile profile)
    {
        if (slider.GetType().Assembly != typeof(App).Assembly)
            return;
        foreach (var child in EditorSurfaces.Descendants(slider))
        {
            if (child is Border { Height: 8, TemplatedParent: Slider } track)
                track.Background = profile.EditorBrush("BrushPSliderTrack", "SliderTrack");
            else if (child is Rectangle { Name: "PART_Ellipse" } thumb)
                thumb.Fill = profile.EditorBrush("BrushPSliderThumb", "SliderThumb");
            else if (child is Control level &&
                     (level.Name == "PART_SliderLightImage" || level is VolumeSliderLightImage or PanpotSliderLightImage))
                level.Background = profile.EditorBrush("BrushPSliderBeam", "SliderLevel");
        }
    }

    private static void EnabledChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        RefreshIcon(sender, null);

    private static void RefreshIcon(object sender, RoutedEventArgs? e)
    {
        var button = (ButtonBase)sender;
        // The native template swaps the presenter content after the state changes.
        button.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (!button.IsLoaded)
                return;
            bool selected = button.IsPressed || button is ToggleButton { IsChecked: true };
            foreach (var child in EditorSurfaces.Descendants(button))
                if (child is Viewbox view)
                    Icon(view, EditorTheme.Current!, selected, !button.IsEnabled, button.IsMouseOver);
        }));
    }

    private static void Icon(object? icon, ThemeProfile profile, bool pressed, bool disabled = false, bool hover = false)
    {
        if (icon is not Viewbox { Child: FrameworkElement root })
            return;
        var surface = pressed ? profile.EditorBrush("Brush_Button_PressedBackground", "SelectedHeader")
            : profile.EditorBrush("Brush_Button_NormalBackground", "Button");
        var ink = disabled ? profile.EditorBrush("Brush_Button_DisabledIcon", "Muted")
            : pressed ? profile.EditorBrush("Brush_Button_SelectedIcon", "Text")
            : hover ? profile.EditorBrush("Brush_Button_HoverIcon", "Text")
            : profile.EditorBrush("Brush_Button_Foreground", "Text");
        // Some of the transport and track buttons are literal vector paths.
        // Their normal and pressed icons are separate visual trees.
        if (root is Canvas canvasRoot && canvasRoot.Background != null)
            canvasRoot.Background = surface;
        if (root is Grid gridRoot && gridRoot.Background != null)
            gridRoot.Background = surface;
        foreach (var child in EditorSurfaces.Descendants(root))
        {
            if (child is Border { Width: 19, Height: 19 } trackButton)
            {
                trackButton.Background = surface;
                trackButton.BorderBrush = profile.Brush("Border");
            }
            if (child is Grid grid && grid.Background is SolidColorBrush background &&
                (background.Color == Color.FromRgb(0x39, 0x3A, 0x3B) ||
                 background.Color == Color.FromRgb(0x3D, 0x7E, 0xA5) ||
                 background.Color == Color.FromRgb(0x4F, 0x4F, 0x4F)))
                grid.Background = surface;
            if (child is ContentControl { Content: "." } content &&
                profile.EditorTemplates()?[pressed ? "Button_Background_Pressed" : "Button_Background_Normal"]
                    is DataTemplate template)
                content.ContentTemplate = template;
            if (child is Canvas canvas && (canvas.Background is GradientBrush ||
                canvas.Background is SolidColorBrush fillBrush &&
                (fillBrush.Color == Color.FromRgb(0x39, 0x3A, 0x3B) ||
                 fillBrush.Color == Color.FromRgb(0x3D, 0x7E, 0xA5))))
                canvas.Background = surface;
            if (child is TextBlock text)
                text.Foreground = ink;
            if (child is not Shape shape)
                continue;
            if (shape.Fill is SolidColorBrush fill)
            {
                var color = fill.Color;
                if (color == Color.FromRgb(0x23, 0x18, 0x15))
                    shape.Fill = profile.Brush("Border");
                else if (color == Color.FromRgb(0x39, 0x3A, 0x3B) ||
                         color == Color.FromRgb(0x3D, 0x7E, 0xA5) ||
                         color == Color.FromRgb(0x50, 0x50, 0x50) ||
                         color == Color.FromRgb(0x82, 0x82, 0x82) ||
                         color == Color.FromRgb(0x3C, 0x3C, 0x3C) ||
                         color == Color.FromRgb(0x00, 0x6E, 0x93) ||
                         color == Color.FromRgb(0xAA, 0x28, 0x3C))
                    shape.Fill = surface;
                else if (color.A > 0 && (color.R == color.G && color.G == color.B ||
                         fill == profile.EditorBrush("Brush_Button_SelectedIcon", "Text") ||
                         fill == profile.EditorBrush("Brush_Button_HoverIcon", "Text") ||
                         fill == profile.EditorBrush("Brush_Button_DisabledIcon", "Muted")))
                    shape.Fill = ink;
            }
            if (shape.Stroke is SolidColorBrush stroke && stroke.Color.A > 0)
                shape.Stroke = ink;
        }
    }
}
