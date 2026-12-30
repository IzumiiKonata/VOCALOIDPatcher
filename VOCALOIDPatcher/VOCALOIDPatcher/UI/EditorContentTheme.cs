using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HarmonyLib;
using VOCALOIDPatcher.Patch.Patches;
using Yamaha.VOCALOID;
using PianorollView = Yamaha.VOCALOID.MusicalEditor.PianorollView;
using Yamaha.VOCALOID.TrackEditor;
using Yamaha.VOCALOID.VSM;

namespace VOCALOIDPatcher.UI;

// These controls set their own colors after XAML has been loaded, including
// when a track is enabled again or the voice search results are rebuilt.
internal static class EditorContentTheme
{
    internal static void Install(Harmony harmony)
    {
        void After(System.Type owner, string method, string handler)
        {
            var target = AccessTools.Method(owner, method);
            if (target != null)
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(EditorContentTheme), handler));
        }

        After(typeof(HeaderControlBase), "UpdateTrackOnDidChange", nameof(TrackChanged));
        // The editor restores its cached brushes whenever the viewport changes.
        harmony.Patch(AccessTools.Method(typeof(UITrackGridLine), "OnRender"),
            prefix: new HarmonyMethod(typeof(EditorContentTheme), nameof(TrackGrid)));
        harmony.Patch(AccessTools.Method(typeof(UIRulerGridLine), "OnRender"),
            prefix: new HarmonyMethod(typeof(EditorContentTheme), nameof(RulerGrid)));
        foreach (var view in new[] { typeof(RulerView), typeof(TrackView), typeof(TimeSigTrackView),
                     typeof(TempoTrackView), typeof(MasterTrackView) })
            After(view, "DrawSongPosition", nameof(Playhead));
        After(typeof(VoiceSelectionPopup), "CreateVoiceBankIcon", nameof(VoiceTile));
        After(typeof(VoiceSelectionPopup), "CreateVoiceBankPanel", nameof(VoicePanel));
        After(typeof(NewsPageButtonViewModel), "get_ForegroundColor", nameof(NewsPageText));
        if (EditorTheme.Current?.Dark == false)
        {
            After(typeof(PianorollView), "InitializeComponent", nameof(PlaceWaveLayer));
            After(typeof(WIVSMTrackExtension), nameof(WIVSMTrackExtension.GetSelectedFillColor), nameof(SelectedFill));
            After(typeof(WIVSMTrackExtension), nameof(WIVSMTrackExtension.GetUnselectedFillColor), nameof(UnselectedFill));
            After(typeof(WIVSMTrackExtension), nameof(WIVSMTrackExtension.GetSelectedStrokeColor), nameof(Stroke));
            After(typeof(WIVSMTrackExtension), nameof(WIVSMTrackExtension.GetUnselectedStrokeColor), nameof(Stroke));
            After(typeof(WIVSMNoteExtension), nameof(WIVSMNoteExtension.GetBackgroundFillBrush), nameof(NoteFill));
            After(typeof(WIVSMNoteExtension), nameof(WIVSMNoteExtension.GetUnselectedFillBrush), nameof(NoteFill));
            After(typeof(AudioTrackControl), "GetWaveBrush", nameof(Wave));
        }
    }

    private static void PlaceWaveLayer(PianorollView __instance)
    {
        if (__instance.FindName("xRenderedWaveCanvas") is not FastCanvas wave ||
            __instance.FindName("xNoteInsideActiveTrackCanvas") is not FastCanvas notes ||
            wave.Parent is not Panel panel || notes.Parent != panel)
            return;

        // Keep the waveform above note fills but below pitch curves and lyrics.
        // Reorder once at initialization, before any virtual tiles are attached.
        wave.IsHitTestVisible = false;
        if (panel.Children.IndexOf(wave) < panel.Children.IndexOf(notes))
        {
            panel.Children.Remove(wave);
            panel.Children.Insert(panel.Children.IndexOf(notes) + 1, wave);
        }
    }

    private static void TrackChanged(HeaderControlBase __instance, WIVSMTrack track)
    {
        if (track != null && __instance.FindName("xTrackName") is TextBlock name)
            name.Foreground = EditorTheme.Current!.Brush(track.TrackOn ? "Text" : "Muted");
    }

    private static void TrackGrid(UITrackGridLine __instance)
    {
        var theme = EditorTheme.Current!;
        __instance.BrushMeasure = theme.EditorBrush("Brush_TrackMeasure", "Measure");
        __instance.BrushBeat = theme.EditorBrush("Brush_BeatLine", "Grid");
    }

    private static void RulerGrid(UIRulerGridLine __instance)
    {
        var theme = EditorTheme.Current!;
        __instance.BrushMeasureNumber = theme.EditorBrush("Brush_MeasureNumberText", "Text");
        __instance.BrushMeasure = theme.EditorBrush("Brush_Ruler_MeasureLine", "Measure");
        __instance.BrushBeat = theme.EditorBrush("Brush_BeatLine", "Grid");
    }

    private static void Playhead(System.Windows.Shapes.Path ___pathSongPos)
    {
        var theme = EditorTheme.Current!;
        ___pathSongPos.Fill = ___pathSongPos.Stroke = theme.EditorBrush("Brush_TrackPlayhead", "Accent");
    }

    private static void VoiceTile(StackPanel __result)
    {
        if (__result.Children.Count > 0 && __result.Children[__result.Children.Count - 1] is TextBlock label)
            label.Foreground = EditorTheme.Current!.Brush("Text");
    }

    private static void VoicePanel(FrameworkElement __result)
    {
        if (__result is Grid { Children.Count: 1 } grid && grid.Children[0] is TextBlock empty)
            empty.Foreground = EditorTheme.Current!.Brush("Muted");
    }

    private static void NewsPageText(ref Brush __result)
    {
        if (__result is not SolidColorBrush brush)
            return;
        var theme = EditorTheme.Current!;
        __result = brush.Color == Colors.White ? theme.Brush("Text")
            : brush.Color == Color.FromRgb(41, 171, 226) ? theme.Brush("Accent")
            : theme.Brush("Muted");
    }

    // Lighten the existing track hue, keeping selection and the outline
    // distinguishable. The original project color index stays intact.
    internal static Color Tint(Color color, double amount, byte alpha = 255)
    {
        byte Blend(byte value) => (byte)(value + (255 - value) * amount);
        return Color.FromArgb(alpha, Blend(color.R), Blend(color.G), Blend(color.B));
    }

    private static void SelectedFill(ref Color __result) => __result = Tint(__result, .13, 150);
    private static void UnselectedFill(ref Color __result) => __result = Tint(__result, .16, 94);
    private static void Stroke(ref Color __result) => __result = Tint(__result, .09, __result.A);

    private static void NoteFill(ref Brush? __result)
    {
        if (__result is SolidColorBrush brush && brush.Color.A is 150 or 94)
            __result = TrackBrushCache.Get(Tint(brush.Color, brush.Color.A == 150 ? .24 : .42));
    }

    private static void Wave(ref Brush? __result, WIVSMAudioPart audioPart)
    {
        if (audioPart?.Mute == false && __result is SolidColorBrush brush)
            __result = TrackBrushCache.Get(Tint(brush.Color, .23));
    }
}
