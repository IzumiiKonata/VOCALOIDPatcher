using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Yamaha.VOCALOID;
using Yamaha.VOCALOID.AudioEffect;
using Yamaha.VOCALOID.TrackEditor;

namespace VOCALOIDPatcher.UI;

// StaticResource values already resolved before the patch loaded are retained
// by the controls. Update those surfaces once, without touching track colors.
internal static class EditorSurfaces
{
    internal static void Apply(Window window, ThemeProfile profile)
    {
        if (window is SplashWindow)
        {
            // The splash artwork has a permanently dark footer.
            foreach (var child in Descendants(window))
                if (child is TextBlock text)
                    text.Foreground = profile.Brush("SplashText");
                else if (child is Label version)
                    version.Foreground = profile.Brush("SplashText");
            return;
        }
        if (window is HomeWindow)
        {
            ApplyHome(window, profile);
            return;
        }
        if (window is PreferencesDlg)
        {
            ApplyPreferences(window, profile);
            return;
        }
        if (window is AudioEffectWindow)
        {
            ApplyEffects(window, profile);
            return;
        }
        if (window is DialogBase)
        {
            ApplyDialogInputs(window, profile);
            return;
        }
        if (window is not MainWindow)
            return;

        foreach (var element in Descendants(window))
        {
            EditorControls.Apply(element);
            switch (element)
            {
                case TrackToolbarView toolbar:
                    ApplyToolbar(toolbar, profile);
                    break;
                case TrackInfoView info when info.FindName("xTrackNameTextBox") is TextBox name:
                    name.Foreground = profile.Brush("Text");
                    name.Background = profile.Brush("Field");
                    break;
                case Label label when label.Foreground is SolidColorBrush { Color: var ink } && ink == Colors.White:
                    label.Foreground = profile.Brush("Text");
                    break;
                case TrackEditorDivision division:
                    ApplyTracks(division, profile);
                    break;
                case FlatScrollBar bar:
                    ApplyScrollBar(bar, profile);
                    break;
                case DockPanel dock when dock.Children.Count > 0 && dock.Children[0] is Menu:
                    dock.Background = Paint(profile, "Brush_Toolbar_Background", "Toolbar");
                    break;
            }
        }
    }

    private static void ApplyDialogInputs(Window window, ThemeProfile profile)
    {
        foreach (var child in Descendants(window))
        {
            if (child is TextBox field && field.TemplatedParent is not ComboBox)
                EditorControls.ApplyInput(field, profile);
            if (window is AudioMixdownDlg or AudioMixdownPartDlg &&
                child is TextBlock { TextAlignment: TextAlignment.Center } heading &&
                heading.Parent is Grid && Grid.GetRow(heading) == 0)
                heading.Foreground = profile.Brush("Text");
        }
    }

    private static void ApplyEffects(Window window, ThemeProfile profile)
    {
        foreach (var child in Descendants(window))
        {
            EditorControls.Apply(child);
            if (child is Label label && label.Foreground is SolidColorBrush { Color: var color }
                && color == Colors.White)
                label.Foreground = Paint(profile, "Brush_EffectListTitle", "Text");
            if (child is FlatScrollBar { Orientation: Orientation.Horizontal } bar &&
                profile.EditorTemplates()?["EffectScrollBar"] is ControlTemplate template)
                bar.Template = template;
            if (child is StackPanel { Name: "xEffectButtonListStackPanel" } list)
                foreach (var item in list.Children)
                    if (item is PushToggleButton button)
                        ApplySwatches(button, profile);
        }
    }

    private static void ApplySwatches(PushToggleButton button, ThemeProfile profile)
    {
        var color = Paint(profile, "Brush_Effect" + button.Name, "Border");
        foreach (var icon in new[] { button.NormalIcon, button.PressedIcon })
            if (icon is Viewbox { Child: Grid grid })
                foreach (var part in grid.Children)
                    if (part is Canvas swatch && Grid.GetColumn(swatch) == 1)
                        swatch.Background = color;
    }

    private static void ApplyHome(Window window, ThemeProfile profile)
    {
        if (window.Content is Panel root)
            root.Background = profile.Brush("Navigation");
        foreach (var element in Descendants(window))
        {
            EditorControls.Apply(element);
            if (element is Grid grid && grid.Background != null && grid != window.Content &&
                grid.Parent is Grid)
                grid.Background = profile.Brush("HomeCard");
            if (element is ListBox list)
            {
                list.Background = profile.Brush("HomeCard");
                list.Foreground = profile.Brush("Text");
            }
            if (element is ListboxBackgroundCanvas rows && rows.FindName("xCanvas") is Canvas canvas)
                canvas.Background = profile.Brush("HomeRow");
        }
    }

    private static Brush Paint(ThemeProfile profile, string key, string role) =>
        profile.EditorBrush(key, role);

    private static void ApplyTracks(TrackEditorDivision division, ThemeProfile profile)
    {
        var canvas = Paint(profile, "Brush_TrackViewBackground", "Canvas");
        if (division.FindName("xFoundationTrackView") is FoundationTrackView foundation)
            foundation.Background = canvas;
        if (division.FindName("xTrackViewBorder") is Border body)
            body.Background = canvas;
        if (division.FindName("xHeaderViewer") is ScrollViewer { Parent: Border footer })
            footer.Background = profile.Brush("Panel");
        if (division.FindName("xTrackHeaderSplitter") is GridSplitter splitter)
            splitter.Background = Paint(profile, "Brush_Divider", "Border");

        var beat = Paint(profile, "Brush_BeatLine", "Grid");
        var measure = Paint(profile, "Brush_TrackMeasure", "Measure");
        var divider = Paint(profile, "Brush_TrackDivider", "Border");
        var rulerLine = Paint(profile, "Brush_Ruler_MeasureLine", "Measure");
        var number = Paint(profile, "Brush_MeasureNumberText", "Text");
        foreach (var child in Descendants(division))
        {
            switch (child)
            {
                case Border edge when edge.BorderBrush is SolidColorBrush { Color: var line } &&
                    line.A > 0 && line.R <= 45 && line.G <= 45 && line.B <= 45:
                    edge.BorderBrush = divider;
                    break;
                case Canvas separator when separator.Background is SolidColorBrush { Color: var line } &&
                    line == Colors.Black:
                    separator.Background = divider;
                    break;
                case System.Windows.Shapes.Path { Name: "SongPos" } cursor:
                    cursor.Stroke = cursor.Fill = Paint(profile, "Brush_TrackPlayhead", "Accent");
                    break;
                case RulerView ruler when ruler.FindName("xCanvasGrid") is Grid grid:
                    grid.Background = Paint(profile, "Brush_Ruler_Background", "Ruler");
                    break;
                case RulerHeaderView header when header.FindName("xCanvasGrid") is Grid grid:
                    grid.Background = Paint(profile, "Brush_Toolbar_Background", "Toolbar");
                    foreach (var part in Descendants(header))
                        if (part is System.Windows.Shapes.Rectangle overlay && overlay.Name.EndsWith("DisableLayer"))
                            overlay.Fill = profile.Brush("Panel");
                    break;
                case UITrackGridLine trackGrid:
                    trackGrid.BrushBeat = beat;
                    trackGrid.BrushMeasure = measure;
                    trackGrid.InvalidateVisual();
                    break;
                case UIRulerGridLine rulerGrid:
                    rulerGrid.BrushBeat = beat;
                    rulerGrid.BrushMeasure = rulerLine;
                    rulerGrid.BrushMeasureNumber = number;
                    rulerGrid.InvalidateVisual();
                    break;
                case TimeSigHeaderView or TempoHeaderView or MasterHeaderView:
                    if (child.FindName("xHeaderPanel") is Border panel)
                        panel.Background = Paint(profile, "Brush_TrackEditorAutomationBackgroud", "Panel");
                    break;
                case Border border when border.Background is SolidColorBrush { Color: var color }
                    && color == Color.FromRgb(0x2A, 0x2C, 0x2D):
                    border.Background = Paint(profile, "BrushFF2A2C2D", "Panel");
                    break;
                case Border border when border.Background is SolidColorBrush { Color: var color }
                    && color == Color.FromRgb(0x3F, 0x3F, 0x3F):
                    border.Background = Paint(profile, "Brush_ScrollBarBackground", "Panel");
                    break;
                case Panel scroll when scroll.Background is SolidColorBrush { Color: var background }
                    && background == Color.FromRgb(0x3F, 0x3F, 0x3F):
                    scroll.Background = Paint(profile, "Brush_ScrollBarBackground", "Panel");
                    break;
            }
        }
    }

    private static void ApplyToolbar(TrackToolbarView toolbar, ThemeProfile profile)
    {
        if (toolbar.FindName("xToolbarBase") is Grid panel)
            panel.Background = Paint(profile, "Brush_Toolbar_Background", "Toolbar");
        if (toolbar.FindName("xTransportDisplay") is Grid display)
        {
            display.Background = profile.Brush("Transport");
            foreach (var child in Descendants(display))
                if (child is TextBlock text)
                    text.Foreground = profile.Brush("TransportText");
        }

        foreach (var child in Descendants(toolbar))
        {
            switch (child)
            {
                case TextBlock text when text.Foreground is SolidColorBrush brush && brush.Color == Colors.White:
                    text.Foreground = profile.Brush("Text");
                    break;
            }
        }
    }

    private static void ApplyScrollBar(FlatScrollBar bar, ThemeProfile profile)
    {
        foreach (var child in Descendants(bar))
        {
            if (child is Border border && border.Background is SolidColorBrush brush &&
                brush.Color == Color.FromRgb(0x17, 0x17, 0x17))
                border.Background = Paint(profile, "Brush_ScrollBarTrack", "Border");
            if (child is Thumb thumb &&
                thumb.Background is SolidColorBrush thumbBrush && thumbBrush.Color == Color.FromRgb(0x42, 0x43, 0x44))
                thumb.Background = Paint(profile, "BrushFF424344", "Muted");
        }
    }

    private static void ApplyPreferences(Window window, ThemeProfile profile)
    {
        ApplyDialogInputs(window, profile);
        window.Background = profile.Brush("Panel");
        window.Foreground = profile.Brush("Text");
        foreach (var child in Descendants(window))
        {
            if (child is TabControl tabs && tabs.Template?.FindName("Border", tabs) is Border content)
            {
                content.Background = profile.Brush("Field");
                content.BorderBrush = profile.Brush("Border");
            }
            if (child is Border { Name: "Border", TemplatedParent: ToggleButton } field)
            {
                field.Background = profile.Brush("Field");
                field.BorderBrush = profile.Brush("Border");
            }
            if (child is Label or CheckBox or TabItem or ComboBox)
                ((Control)child).Foreground = profile.Brush("Text");
        }
    }

    internal static IEnumerable<FrameworkElement> Descendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element)
                yield return element;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
