using System;
using System.Collections.Generic;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VOCALOIDPatcher.Patch.Patches;
using VOCALOIDPatcher.Translation;
using VOCALOIDPatcher.UI;

namespace VOCALOIDPatcher.Jobs;

internal sealed class HarmonyWindow : Window
{
    private static readonly object cacheGate = new();
    private static readonly Dictionary<string, Analysis> analysisCache = new();
    private static readonly Queue<string> cacheOrder = new();
    private readonly HarmonyProject project;
    private readonly HarmonyEngine engine;
    private readonly ComboBox style = new() { Width = 190 };
    private readonly ComboBox profile = new() { Width = 190 };
    private readonly TextBlock styleEstimate = new() { Foreground = DarkTheme.Muted };
    private readonly TextBox voiceCount = new() { Width = 52, Text = "2" };
    private readonly TextBox minPitch = new() { Width = 52, Text = "0" };
    private readonly TextBox maxPitch = new() { Width = 52, Text = "127" };
    private readonly ComboBox rhythm = new() { Width = 170 };
    private readonly Button play;
    private readonly DispatcherTimer timer = new();
    private SoundPlayer? player;
    private readonly ComboBox key = new() { ItemsSource = HarmonyEngine.Keys, Width = 85 };
    private readonly StackPanel alternatives = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
    private readonly ComboBox backing = new() { Width = 210 };
    private readonly TextBox chords = new() { TextWrapping = TextWrapping.Wrap, MaxHeight = 85,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox tempo = new() { Width = 72 };
    private readonly TextBox beat = new() { Width = 72 };
    private readonly CheckBox above = new();
    private readonly ListBox bars = new() { SelectionMode = SelectionMode.Extended, Height = 145 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Foreground = DarkTheme.Muted };
    private readonly TextBlock summary = new() { TextWrapping = TextWrapping.Wrap,
        Foreground = DarkTheme.Muted, Margin = new Thickness(0, 10, 0, 12) };
    private readonly Slider width = new() { Minimum = 0, Maximum = 100, Value = 55, Width = 180 };
    private readonly CancellationTokenSource cancel = new();
    private readonly bool[] locked;
    private readonly string[] names = { T("Close"), T("Counter") };
    private int[][]? versions;
    private Chord[][] progression = Array.Empty<Chord[]>();
    private Dictionary<long, int> continuations = new();
    private bool busy;
    private double analysisTempo;

    private static string T(string key) => TranslationManager.Tr("VOCALOIDPatcher_Adaptive_" + key);

    private static Button Button(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(10, 5, 10, 5) };
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception e) { Error(e); }
        };
        return button;
    }

    private static void Error(Exception e)
    {
        Utils.Debug.Print(e.ToString(), "ERROR");
        MessageBox.Show(T("Failed") + "\n" + e.Message, T("Header"));
    }

    internal static void ShowStudio()
    {
        try
        {
            var project = HarmonyProject.Current();
            if (project == null)
            {
                MessageBox.Show(T("NoNotes"));
                return;
            }
            var window = new HarmonyWindow(project);
            window.ShowDialog();
            if (project.HasHarmonyAlternatives)
                window.ShowAudition();
        }
        catch (Exception e) { Error(e); }
    }

    private static StackPanel Row(params object[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        foreach (var item in items)
        {
            var element = item as FrameworkElement ?? new TextBlock { Text = item.ToString() };
            element.VerticalAlignment = VerticalAlignment.Center;
            element.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(element);
        }
        return row;
    }

    private static Window Setup(Window window, string title, StackPanel content)
    {
        DarkTheme.Apply(window);
        DarkTheme.Apply(window, "Harmony.xaml");
        foreach (var type in new[] { typeof(TextBox), typeof(ListBox) })
        {
            var field = new Style(type);
            field.Setters.Add(new Setter(Control.BackgroundProperty, DarkTheme.FieldBack));
            field.Setters.Add(new Setter(Control.ForegroundProperty, DarkTheme.Foreground));
            field.Setters.Add(new Setter(Control.BorderBrushProperty, DarkTheme.Border));
            field.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6)));
            window.Resources[type] = field;
        }
        window.Background = DarkTheme.WindowBackground();
        window.Foreground = DarkTheme.Foreground;
        window.Owner = Application.Current?.MainWindow;
        window.Title = title;
        window.FontSize = 13;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.MaxHeight = SystemParameters.WorkArea.Height;
        window.ShowInTaskbar = false;
        window.Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        WpfTranslationPatch.MarkUntranslatable(window);
        window.SourceInitialized += (_, _) => DarkTheme.ApplyTitleBar(window);
        return window;
    }

    private HarmonyWindow(HarmonyProject project)
    {
        this.project = project;
        engine = project.Engine;
        analysisTempo = project.Tempo;
        locked = new bool[engine.Notes.Length];
        var panel = new StackPanel { Margin = new Thickness(22), Width = 410 };
        Setup(this, T("Header"), panel);
        style.ItemsSource = names;
        style.SelectedIndex = 0;
        profile.ItemsSource = new[] { T("Adaptive") }.Concat(HarmonyStyle.Profiles.Select(p => p.Name)).ToArray();
        profile.SelectedIndex = 0;
        rhythm.ItemsSource = new[] { T("FollowLead"), T("Hybrid"), T("Independent") };
        rhythm.SelectedIndex = 1;
        play = Button(T("Listen"), Listen);
        var generate = Button(T("Generate"), GenerateMany);
        generate.Background = DarkTheme.PrimaryButton;
        generate.Foreground = EditorTheme.Current?.Brush("OnAccent") ?? Brushes.White;
        generate.Padding = play.Padding = new Thickness(12, 9, 12, 9);
        var actions = new Grid();
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(generate, 2);
        actions.Children.Add(play);
        actions.Children.Add(generate);
        panel.Children.Add(Row(T("Style"), profile));
        panel.Children.Add(styleEstimate);
        panel.Children.Add(Row(T("Voices"), voiceCount, T("Rhythm"), rhythm));
        panel.Children.Add(summary);
        panel.Children.Add(alternatives);
        panel.Children.Add(actions);
        panel.Children.Add(new TextBlock { Text = T(project.Backings.Length > 0 ? "SoundWithBacking" : "SoundHint"), Foreground = DarkTheme.Muted,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) });
        panel.Children.Add(status);

        var details = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var advanced = new Expander { Header = T("Details"), Content = details, Foreground = DarkTheme.Foreground,
            Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(advanced);
        backing.ItemsSource = project.Backings.Select(b => b.Name + " · " + System.IO.Path.GetFileName(b.Path));
        backing.SelectedIndex = project.Backings.Length > 0 ? 0 : -1;
        tempo.Text = project.Tempo.ToString("0.##");
        beat.Text = "0";
        if (backing.SelectedIndex >= 0)
        {
            details.Children.Add(Row(backing, Button(T("Analyze"), Analyze)));
            details.Children.Add(Row("BPM", tempo, T("Beat"), beat, Button(T("Align"), Align)));
        }
        above.Content = T("Above");
        details.Children.Add(Row(T("Key"), key, Button(T("Infer"), Infer), above));
        details.Children.Add(Row(T("Role"), style));
        details.Children.Add(Row(T("Range"), minPitch, "–", maxPitch));
        details.Children.Add(new TextBlock { Text = T("Hint"), Foreground = DarkTheme.Muted,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
        details.Children.Add(chords);
        details.Children.Add(Row(Button(T("Preview"), Preview), Button(T("Lock"), ToggleLock)));
        details.Children.Add(bars);
        details.Children.Add(Row(Button(T("All"), () => Generate(0, 1))));
        details.Children.Add(Row(T("Width"), width, Button(T("Double"), Double)));
        style.SelectionChanged += (_, _) =>
        {
            bool playing = player != null;
            Stop();
            Render();
            if (playing)
                play.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        };
        profile.SelectionChanged += (_, _) =>
        {
            if (versions != null)
                Preview();
        };
        chords.TextChanged += (_, _) => Stop();
        above.Click += (_, _) =>
        {
            try { Preview(); }
            catch (Exception e) { Error(e); }
        };
        key.SelectionChanged += (_, _) => Stop();
        timer.Tick += (_, _) => Stop();
        Closed += (_, _) =>
        {
            Stop();
            cancel.Cancel();
        };
        DetectKey();
        if (backing.SelectedIndex >= 0)
        {
            Loaded += (_, _) => Analyze();
            backing.SelectionChanged += (_, _) => Analyze();
        }
    }

    private async void Analyze()
    {
        if (busy || backing.SelectedIndex < 0)
            return;
        busy = true;
        Stop();
        IsEnabled = false;
        status.Text = T("Working");
        var audio = project.Backings[backing.SelectedIndex];
        try
        {
            var result = await AnalyzeAudio(audio, cancel.Token);
            if (cancel.IsCancellationRequested)
                return;
            engine.UseAudio(result);
            analysisTempo = result.Bpm > 0 ? result.Bpm : project.Tempo;
            tempo.Text = (result.Bpm > 0 ? result.Bpm : project.Tempo).ToString("0.##");
            beat.Text = result.FirstBeat.ToString("0.###");
            DetectKey();
            status.Text = result.Bpm > 0 ? $"{result.Bpm:0.##} BPM" : T("NoBeat");
            if (result.Chordino != null)
                status.Text += "  ·  Chordino";
            else
                status.Text += "  ·  FFT";
            int uncertain = Enumerable.Range(0, engine.Bars.Length).Count(i => engine.EvidenceAt(i) < .45);
            if (uncertain > 0)
                status.Text += $"  ·  {T("LowEvidence")}: {uncertain}";
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            engine.UseAudio(null);
            DetectKey();
            status.Text = T("Failed") + " " + e.Message;
        }
        finally
        {
            busy = false;
            IsEnabled = true;
        }
    }

    private async Task<Analysis> AnalyzeAudio(Backing audio, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file = new System.IO.FileInfo(audio.Path);
        string cacheKey = System.Text.Json.JsonSerializer.Serialize(new
        {
            Path = file.FullName, file.Length, file.LastWriteTimeUtc,
            audio.Origin, audio.Begin, audio.End, engine.Bars
        });
        lock (cacheGate)
            if (analysisCache.TryGetValue(cacheKey, out var cached))
                return cached;
        Analysis analysis;
        try
        {
            analysis = await AnalyzeWithChordino(audio, token);
            if (analysis.Beats.Length != engine.Bars.Sum(b => b.Slots))
                throw new InvalidOperationException("ChordAnalysis beat grid");
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            analysis = await Task.Run(() => BackingAnalysis.Read(audio, engine.Bars, token), token);
        }
        token.ThrowIfCancellationRequested();
        lock (cacheGate)
        {
            analysisCache[cacheKey] = analysis;
            cacheOrder.Enqueue(cacheKey);
            while (cacheOrder.Count > 2)
                analysisCache.Remove(cacheOrder.Dequeue());
        }
        return analysis;
    }

    private async Task<Analysis> AnalyzeWithChordino(Backing audio, CancellationToken token)
    {
        var executable = System.IO.Path.Combine(Patcher.DataDir, "ChordAnalysis", "ChordAnalysis.exe");

        // Development deployments link the patch DLL into the editor. Older
        // deployments may not have linked the companion directory as well.
        if (!System.IO.File.Exists(executable) &&
            System.IO.File.ResolveLinkTarget(typeof(HarmonyWindow).Assembly.Location, true) is { } target)
            executable = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target.FullName)!, "VOCALOIDPatcher", "ChordAnalysis", "ChordAnalysis.exe");

        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.Start();
        using var registration = token.Register(() =>
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        });
        var error = process.StandardError.ReadToEndAsync(token);
        var output = process.StandardOutput.ReadToEndAsync(token);
        await process.StandardInput.WriteAsync(System.Text.Json.JsonSerializer.Serialize(new AnalysisRequest(audio, engine.Bars)));
        process.StandardInput.Close();
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0)
            throw new InvalidOperationException(await error);
        return System.Text.Json.JsonSerializer.Deserialize<Analysis>(await output) ?? throw new InvalidOperationException();
    }

    private void Align()
    {
        if (!double.TryParse(tempo.Text, out var bpm) || bpm is < 20 or > 300 || !double.IsFinite(bpm) ||
            !double.TryParse(beat.Text, out var time) || !double.IsFinite(time))
            throw new FormatException();
        if (MessageBox.Show(this, T("Confirm"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;
        project.Align(backing.SelectedIndex, bpm, time);
        Close();
    }

    private void DetectKey()
    {
        var (best, alternative) = engine.DetectKey();
        alternatives.Children.Clear();
        key.SelectedIndex = best;
        Infer();
        if (alternative is not int other)
            return;
        alternatives.Children.Add(new TextBlock { Text = T("ChooseKey"), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0) });
        foreach (int candidate in new[] { best, other })
        {
            var button = Button(HarmonyEngine.Keys[candidate], () =>
            {
                key.SelectedIndex = candidate;
                Infer();
            });
            button.Margin = new Thickness(0, 0, 8, 0);
            alternatives.Children.Add(button);
        }
    }

    private void Infer()
    {
        chords.Text = engine.Infer(key.SelectedIndex);
        Preview();
    }

    private void Preview()
    {
        Stop();
        progression = engine.Parse(chords.Text);
        var predicted = HarmonyStyle.Classify(progression, engine.Notes, engine.Bars, analysisTempo);
        styleEstimate.Text = $"{T("Suggested")}: {predicted.Profile.Name} ({predicted.Confidence:P0})";
        var selectedProfile = SelectedProfile(predicted);
        versions = Enumerable.Range(0, names.Length).Select(i => engine.Arrange(key.SelectedIndex, progression, i,
            above.IsChecked == true, versions?[i], locked, profile: selectedProfile)).ToArray();
        var next = engine.Counterline(progression, versions[1], above.IsChecked == true, key.SelectedIndex);
        foreach (var note in engine.Notes.Where((_, index) => locked[index]))
        {
            foreach (var tick in next.Keys.Where(t => t > note.Start && t < note.End).ToArray())
                next.Remove(tick);
            foreach (var (tick, pitch) in continuations)
                if (tick > note.Start && tick < note.End)
                    next[tick] = pitch;
        }
        continuations = next.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value);
        Render();
    }

    private HarmonyStyle SelectedProfile((HarmonyStyle Profile, double Confidence) predicted) =>
        profile.SelectedIndex > 0 ? HarmonyStyle.Profiles[profile.SelectedIndex - 1] :
        predicted.Confidence >= .2 ? predicted.Profile : HarmonyStyle.Profiles[0];

    private static string Pitch(int value) => value < 0 ? "–" : Chord.Names[value % 12] + (value / 12 - 2);

    private void Listen()
    {
        if (player != null)
        {
            Stop();
            return;
        }
        var (lines, _, splits) = BuildMany();
        var stream = HarmonyPreview.Render(engine.Notes, lines, splits, project.Time,
            backing.SelectedIndex >= 0 ? project.Backings[backing.SelectedIndex] : null);
        try
        {
            player = new SoundPlayer(stream);
            player.Load();
            player.Play();
            play.Content = T("Stop");
            timer.Interval = TimeSpan.FromSeconds((stream.Length - 44) / 48000.0 + .1);
            timer.Start();
        }
        catch
        {
            Stop();
            throw;
        }
    }

    private void Stop()
    {
        timer.Stop();
        if (player == null)
            return;
        player.Stop();
        player.Stream?.Dispose();
        player.Dispose();
        player = null;
        play.Content = T("Listen");
    }

    private void Render()
    {
        foreach (var button in alternatives.Children.OfType<Button>())
            button.IsEnabled = !Equals(button.Content, key.SelectedItem);
        summary.Text = TranslationManager.Tr("VOCALOIDPatcher_Adaptive_Summary",
            versions![style.SelectedIndex].Count(p => p >= 0));
        bars.Items.Clear();
        for (int i = 0; i < engine.Bars.Length; i++)
        {
            var bar = engine.Bars[i];
            var indices = Enumerable.Range(0, engine.Notes.Length)
                .Where(n => engine.Notes[n].Start >= bar.Start && engine.Notes[n].Start < bar.End).ToArray();
            var title = $"{(indices.Any(n => locked[n]) ? "🔒 " : "")}{project.FirstBar + i + 1}";
            if (engine.EvidenceAt(i) < .45)
                title += "  ?";
            int localKey = engine.KeyAt(key.SelectedIndex, i);
            if (localKey != key.SelectedIndex)
                title += "  " + HarmonyEngine.Keys[localKey];
            var pitches = indices.Select(n => (Tick: engine.Notes[n].Start, Pitch: versions![style.SelectedIndex][n]));
            if (style.SelectedIndex == 1)
                pitches = pitches.Concat(continuations.Where(p => p.Key >= bar.Start && p.Key < bar.End)
                    .Select(p => (p.Key, p.Value)));
            var line = string.Join("  ", pitches.OrderBy(e => e.Tick).Select(e => Pitch(e.Pitch)));
            bars.Items.Add(new TextBlock { Text = title + "     " + line, TextWrapping = TextWrapping.Wrap,
                MaxWidth = 360, Padding = new Thickness(4) });
        }
    }

    private void ToggleLock()
    {
        Stop();
        var rows = bars.SelectedItems.Cast<object>().Select(bars.Items.IndexOf).ToArray();
        foreach (var index in rows)
        {
            var bar = engine.Bars[index];
            var indices = Enumerable.Range(0, engine.Notes.Length)
                .Where(n => engine.Notes[n].Start >= bar.Start && engine.Notes[n].Start < bar.End).ToArray();
            bool value = !indices.Any(n => locked[n]);
            foreach (int n in indices)
                locked[n] = value;
        }
        Render();
    }

    private void Generate(params int[] styles)
    {
        Preview();
        project.Generate(styles.Select(i => versions![i]).ToArray(), styles, styles.Select(i => names[i]).ToArray(),
            0, styles.Select(i => i == 1 ? continuations : new Dictionary<long, int>()).ToArray());
        Close();
    }

    private void GenerateMany()
    {
        var (lines, styles, splits) = BuildMany();
        var titles = Enumerable.Range(0, lines.Length).Select(v => $"Harmony {v + 1}").ToArray();
        project.Generate(lines, styles, titles, 0, splits, simultaneous: true);
        Close();
    }

    private (int[][] Lines, int[] Styles, Dictionary<long, int>[] Splits) BuildMany()
    {
        if (!int.TryParse(voiceCount.Text, out int count) || count is < 1 or > 16)
            throw new FormatException(T("Voices") + ": 1–16");
        if (!int.TryParse(minPitch.Text, out int minimum) || !int.TryParse(maxPitch.Text, out int maximum) ||
            minimum < 0 || maximum > 127 || minimum > maximum)
            throw new FormatException(T("Range") + ": 0–127");
        Preview();
        int mode = rhythm.SelectedIndex;
        var lines = engine.ArrangeVoices(key.SelectedIndex, progression, count, style.SelectedIndex,
            mode, above.IsChecked == true, minimum, maximum,
            previous: versions![style.SelectedIndex], locked: locked,
            profile: SelectedProfile(HarmonyStyle.Classify(progression, engine.Notes, engine.Bars, analysisTempo)));
        var styles = Enumerable.Range(0, count).Select(v => mode switch
        {
            0 => 0, 2 => 1, _ => v % 2 == 0 ? style.SelectedIndex : 1 - style.SelectedIndex
        }).ToArray();
        var splits = Enumerable.Range(0, count).Select(v => styles[v] == 1 && mode != 0
            ? engine.Counterline(progression, lines[v], v % 2 == 0 ? above.IsChecked == true : above.IsChecked != true,
                key.SelectedIndex) : new Dictionary<long, int>()).ToArray();
        if (styles[0] == 1)
            foreach (var note in engine.Notes.Where((_, i) => locked[i]))
            {
                foreach (var tick in splits[0].Keys.Where(t => t > note.Start && t < note.End).ToArray())
                    splits[0].Remove(tick);
                foreach (var (tick, pitch) in continuations)
                    if (tick > note.Start && tick < note.End)
                        splits[0][tick] = pitch;
            }
        return (lines, styles, splits);
    }

    private void Double()
    {
        var notes = engine.Notes.Select(n => n.Pitch).ToArray();
        project.Generate(new[] { notes, notes }, new[] { -1, -1 }, new[] { "Double L", "Double R" },
            width.Value / 100);
        Close();
    }

    private void ShowAudition()
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        var window = Setup(new Window(), T("Audition"), panel);
        var label = new TextBlock { Text = names[0], Foreground = DarkTheme.Accent };
        panel.Children.Add(new TextBlock { Text = T("Play") });
        panel.Children.Add(label);
        var controls = new StackPanel();
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            controls.Children.Add(Row(Button(names[i], () =>
            {
                project.Audition(index);
                label.Text = names[index];
            }), Button(T("Keep"), () =>
            {
                if (MessageBox.Show(window, T("Remove"), window.Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    project.Keep(index);
                    window.Close();
                }
            })));
        }
        panel.Children.Add(controls);
        window.Show();
    }

    internal static void Sync()
    {
        try
        {
            var project = HarmonyProject.Linked();
            if (project == null)
            {
                MessageBox.Show(T("Missing"));
                return;
            }
            var choice = MessageBox.Show(T("SyncHint"), T("Sync"), MessageBoxButton.YesNoCancel);
            if (choice != MessageBoxResult.Cancel)
                project.Sync(choice == MessageBoxResult.No);
        }
        catch (Exception e) { Error(e); }
    }
}
