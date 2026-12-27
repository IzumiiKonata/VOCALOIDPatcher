using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using VOCALOIDPatcher.Config;
using VOCALOIDPatcher.Patch.Patches;
using VOCALOIDPatcher.Translation;
using VOCALOIDPatcher.Utils;

namespace VOCALOIDPatcher.UI;

public class SettingsWindow : Window
{
    private const string GitHubUrl = "https://github.com/IzumiiKonata/VOCALOIDPatcher";
    private const string AuthorUrl = "https://space.bilibili.com/357605683";

    private static readonly int[] AutoSaveIntervals = { 1, 3, 5, 10, 15, 30 };

    private static readonly Brush NavBrush        = DarkTheme.Frozen(Color.FromRgb(0x2D, 0x2D, 0x30));
    private static readonly Brush ForegroundBrush = DarkTheme.Foreground;
    private static readonly Brush MutedBrush      = DarkTheme.Muted;
    private static readonly Brush AccentBrush     = DarkTheme.Accent;

    private static SettingsWindow? _instance;

    private readonly List<Action> _localizers = new();
    private readonly ContentControl _content = new();
    private readonly TranslateTransform _rootTransform = new(0, 14);
    private ScrollViewer? _scroller;
    private TextBlock? _about;
    private TextBlock? _artBankLabel;
    private Button? _artUploadButton;
    private Button? _artResetButton;

    public static void ShowSingleton()
    {
        if (_instance != null)
        {
            _instance.Activate();
            return;
        }

        var window = new SettingsWindow();
        _instance = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_instance, window))
                _instance = null;
        };

        var owner = Application.Current?.MainWindow;
        if (owner != null && !ReferenceEquals(owner, window))
            window.Owner = owner;

        window.Show();
    }

    private SettingsWindow()
    {
        Width = 680;
        Height = 460;
        MinWidth = 520;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        Background = DarkTheme.WindowBackground();
        Foreground = ForegroundBrush;
        FontSize = 13;
        Opacity = 0;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        ApplyTheme();
        BuildUi();

        WpfTranslationPatch.MarkUntranslatable(this);
        TranslationManager.LanguageChanged += OnLanguageChanged;
        UpdateChecker.UpdateAvailable += OnUpdateAvailable;
        Closed += (_, _) =>
        {
            TranslationManager.LanguageChanged -= OnLanguageChanged;
            UpdateChecker.UpdateAvailable -= OnUpdateAvailable;
        };

        SourceInitialized += (_, _) => DarkTheme.EnableDarkTitleBar(this);
        Loaded += (_, _) => PlayEntrance();

        ApplyLocalization();
    }

    private void BuildUi()
    {
        var root = new Grid { RenderTransform = _rootTransform };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var categories = BuildPanelList();

        var nav = BuildNav(categories);
        Grid.SetColumn(nav, 0);
        root.Children.Add(nav);

        _content.Margin = new Thickness(28, 26, 28, 40);
        _content.RenderTransform = new TranslateTransform();
        _content.Content = categories[0].Panel;

        _scroller = new ScrollViewer
        {
            Content = _content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0)
        };
        Grid.SetColumn(_scroller, 1);
        root.Children.Add(_scroller);

        var about = BuildAbout();
        Grid.SetColumn(about, 1);
        root.Children.Add(about);

        Content = root;
    }

    private (string Key, UIElement Panel)[] BuildPanelList()
    {
        List<(string, UIElement)> result = new() {
            ("VOCALOIDPatcher_Settings_Category_General", BuildGeneralPanel()),
            ("VOCALOIDPatcher_Settings_Category_Layout", BuildLayoutPanel()),
            ("VOCALOIDPatcher_Settings_Category_Pianoroll", BuildPianorollPanel()),
            ("VOCALOIDPatcher_Settings_Category_Widgets", BuildWidgetsPanel()),
            ("VOCALOIDPatcher_Settings_Category_Other", BuildOtherPanel())
        };

        if (Patcher.DebugMode)
        {
            result.Insert(result.Count - 1, ("VOCALOIDPatcher_Settings_Category_Performance", BuildPerformancePanel()));
        }

        return result.ToArray();
    }

    private ListBox BuildNav((string Key, UIElement Panel)[] categories)
    {
        var nav = new ListBox
        {
            Background = NavBrush,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 18, 0, 0),
            Focusable = false
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(nav, ScrollBarVisibility.Disabled);

        foreach (var category in categories)
        {
            var captured = category;
            var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
            Localize(() => label.Text = TranslationManager.Tr(captured.Key));
            nav.Items.Add(new ListBoxItem { Content = label });
        }

        nav.SelectedIndex = 0;
        nav.SelectionChanged += (_, _) =>
        {
            var index = nav.SelectedIndex;
            if (index < 0 || index >= categories.Length)
                return;

            _content.Content = categories[index].Panel;
            AnimateContentIn();
        };

        return nav;
    }

    private StackPanel BuildGeneralPanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("VOCALOIDPatcher_Settings_Category_General"));

        var languageLabel = new TextBlock
        {
            Margin = new Thickness(0, 6, 0, 8),
            Foreground = MutedBrush,
            FontSize = 12
        };
        Localize(() => languageLabel.Text = TranslationManager.Tr("VOCALOIDPatcher_Language_Header"));

        var languageCombo = new ComboBox
        {
            Width = 280,
            HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = TranslationManager.AvailableLanguages,
            SelectedItem = TranslationManager.CurrentLanguage
        };
        languageCombo.SelectionChanged += (_, _) =>
        {
            if (languageCombo.SelectedItem is not string lang || lang == TranslationManager.CurrentLanguage)
                return;

            Patcher.ConfigManager.Set("Language", lang);
            TranslationManager.LoadLanguage(lang);
            WpfTranslationPatch.ReTranslate();
        };

        panel.Children.Add(languageLabel);
        panel.Children.Add(languageCombo);

        var translateHardcoded = Toggle("VOCALOIDPatcher_TranslateHardcodedStrings_Header",
            Settings.TranslateHardcodedStrings, new Thickness(0, 26, 0, 0), checkbox =>
            {
                var enabled = checkbox.IsChecked == true;
                Settings.TranslateHardcodedStrings = enabled;
                WpfTranslationPatch.ReTranslate();

                if (!enabled)
                    Debug.ShowMessageBox(
                        TranslationManager.Tr("VOCALOIDPatcher_TranslateHardcodedStringsRestart"));
            });
        panel.Children.Add(translateHardcoded);

        return panel;
    }

    private StackPanel BuildLayoutPanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("VOCALOIDPatcher_Settings_Category_Layout"));

        var v6Toolbar = DescribedToggle("VOCALOIDPatcher_V6ToolbarStyle_Header",
            "VOCALOIDPatcher_V6ToolbarStyle_Desc",
            Settings.V6ToolbarStyle, new Thickness(0, 6, 0, 0), checkbox =>
            {
                Settings.V6ToolbarStyle = checkbox.IsChecked == true;
                LayoutPatch.ApplyV6ToolbarStyle(Settings.V6ToolbarStyle);
            });

        var inspectorOnRight = DescribedToggle("VOCALOIDPatcher_InspectorOnRight_Header",
            "VOCALOIDPatcher_InspectorOnRight_Desc",
            Settings.InspectorOnRight, new Thickness(0, 18, 0, 0), checkbox =>
            {
                Settings.InspectorOnRight = checkbox.IsChecked == true;
                LayoutPatch.ApplyInspectorOnRight(Settings.InspectorOnRight);
            });

        panel.Children.Add(v6Toolbar);
        panel.Children.Add(inspectorOnRight);

        return panel;
    }

    private StackPanel BuildPianorollPanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("VOCALOIDPatcher_Settings_Category_Pianoroll"));

        var skipMuted = Toggle("VOCALOIDPatcher_SkipMutedTracks_Header",
            Settings.ShowOtherTracksSkipMuted, new Thickness(28, 16, 0, 0), checkbox =>
            {
                Settings.ShowOtherTracksSkipMuted = checkbox.IsChecked == true;
                ShowOtherTracksNotesPatch.RefreshPianoroll();
            });
        skipMuted.IsEnabled = Settings.ShowOtherTracksNotes;

        var showOtherTracks = Toggle("VOCALOIDPatcher_ShowOtherTracksNotes_Header",
            Settings.ShowOtherTracksNotes, new Thickness(0, 6, 0, 0), checkbox =>
            {
                var enabled = checkbox.IsChecked == true;
                Settings.ShowOtherTracksNotes = enabled;
                skipMuted.IsEnabled = enabled;
                ShowOtherTracksNotesPatch.RefreshPianoroll();
            });

        var showNotePitch = Toggle("VOCALOIDPatcher_ShowNotePitch_Header",
            Settings.ShowNotePitch, new Thickness(0, 18, 0, 0), checkbox =>
            {
                Settings.ShowNotePitch = checkbox.IsChecked == true;
                ShowOtherTracksNotesPatch.RefreshPianoroll();
            });

        var roundedNotes = Toggle("VOCALOIDPatcher_RoundedNotes_Header",
            Settings.RoundedNotes, new Thickness(0, 18, 0, 0), checkbox =>
            {
                Settings.RoundedNotes = checkbox.IsChecked == true;
                RoundedNotePatch.RefreshNotes();
            });

        var centeredLyrics = Toggle("VOCALOIDPatcher_CenteredLyrics_Header",
            Settings.CenteredLyrics, new Thickness(0, 18, 0, 0), checkbox =>
            {
                Settings.CenteredLyrics = checkbox.IsChecked == true;
                CenteredLyricPatch.RefreshLyrics();
            });

        var svEditorStyle = Toggle("VOCALOIDPatcher_SvEditorStyle_Header",
            Settings.SvEditorStyle, new Thickness(0, 18, 0, 0), checkbox =>
            {
                Settings.SvEditorStyle = checkbox.IsChecked == true;
                ShowOtherTracksNotesPatch.RequestRefreshPianoroll();
            });

        var waveformOpacity = SliderRow("VOCALOIDPatcher_WaveformOpacity_Header",
            0.1, 1.0, Settings.WaveformOpacity,
            v => { Settings.WaveformOpacity = v; ShowOtherTracksNotesPatch.RequestRefreshPianoroll(); });
        waveformOpacity.Margin = new Thickness(0, 10, 0, 12);
        waveformOpacity.MinHeight = 34;

        var artOptions = new StackPanel
        {
            Margin = new Thickness(28, 12, 0, 0),
            IsEnabled = Settings.ShowCharacterArt,
            Opacity = Settings.ShowCharacterArt ? 1.0 : 0.4
        };
        artOptions.Children.Add(SliderRow("VOCALOIDPatcher_CharacterArtSize_Header",
            80, 480, Settings.CharacterArtSize,
            v => { Settings.CharacterArtSize = (int)v; CharacterArtPatch.RefreshArt(); }));
        artOptions.Children.Add(SliderRow("VOCALOIDPatcher_CharacterArtHorizontalPosition_Header",
            0, 100, Settings.CharacterArtHorizontalPosition,
            v => { Settings.CharacterArtHorizontalPosition = v; CharacterArtPatch.RefreshArt(); }));
        artOptions.Children.Add(SliderRow("VOCALOIDPatcher_CharacterArtVerticalPosition_Header",
            0, 100, Settings.CharacterArtVerticalPosition,
            v => { Settings.CharacterArtVerticalPosition = v; CharacterArtPatch.RefreshArt(); }));
        artOptions.Children.Add(SliderRow("VOCALOIDPatcher_CharacterArtOpacity_Header",
            0.1, 1.0, Settings.CharacterArtOpacity,
            v => { Settings.CharacterArtOpacity = v; CharacterArtPatch.RefreshArt(); }));
        artOptions.Children.Add(BuildCharacterArtUpload());

        var showCharacterArt = Toggle("VOCALOIDPatcher_ShowCharacterArt_Header",
            Settings.ShowCharacterArt, new Thickness(0, 18, 0, 0), checkbox =>
            {
                var enabled = checkbox.IsChecked == true;
                Settings.ShowCharacterArt = enabled;
                artOptions.IsEnabled = enabled;
                artOptions.Opacity = enabled ? 1.0 : 0.4;
                ShowOtherTracksNotesPatch.RefreshPianoroll();
            });

        panel.Children.Add(showOtherTracks);
        panel.Children.Add(skipMuted);
        panel.Children.Add(showNotePitch);
        panel.Children.Add(roundedNotes);
        panel.Children.Add(centeredLyrics);
        panel.Children.Add(svEditorStyle);
        panel.Children.Add(waveformOpacity);
        panel.Children.Add(showCharacterArt);
        panel.Children.Add(artOptions);

        HideIfUnsupported(Settings.ShowOtherTracksNotesKey, showOtherTracks, skipMuted);
        HideIfUnsupported(Settings.ShowNotePitchKey, showNotePitch);
        HideIfUnsupported(Settings.RoundedNotesKey, roundedNotes);
        HideIfUnsupported(Settings.CenteredLyricsKey, centeredLyrics);
        HideIfUnsupported(Settings.SvEditorStyleKey, svEditorStyle);
        HideIfUnsupported(Settings.ShowCharacterArtKey, showCharacterArt, artOptions);

        return panel;
    }

    private FrameworkElement BuildCharacterArtUpload()
    {
        var container = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };

        var bankLabel = new TextBlock
        {
            Foreground = MutedBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _artBankLabel = bankLabel;

        var buttonRow = new WrapPanel();

        var uploadButton = new Button { Margin = new Thickness(0, 0, 10, 0) };
        Localize(() => uploadButton.Content = TranslationManager.Tr("VOCALOIDPatcher_CharacterArtUpload_Header"));
        uploadButton.Click += (_, _) => UploadCharacterArt();
        _artUploadButton = uploadButton;

        var resetButton = new Button();
        Localize(() => resetButton.Content = TranslationManager.Tr("VOCALOIDPatcher_CharacterArtReset_Header"));
        resetButton.Click += (_, _) => ResetCharacterArt();
        _artResetButton = resetButton;

        buttonRow.Children.Add(uploadButton);
        buttonRow.Children.Add(resetButton);

        container.Children.Add(bankLabel);
        container.Children.Add(buttonRow);

        Localize(RefreshArtBankInfo);

        void OnBankChanged() => Dispatcher.Invoke(RefreshArtBankInfo);
        CharacterArtPatch.ActiveVoiceBankChanged += OnBankChanged;
        Activated += (_, _) => RefreshArtBankInfo();
        Closed += (_, _) => CharacterArtPatch.ActiveVoiceBankChanged -= OnBankChanged;

        return container;
    }

    private void RefreshArtBankInfo()
    {
        if (_artBankLabel == null)
            return;

        var info = CharacterArtPatch.GetActiveVoiceBankInfo();
        if (info == null)
        {
            _artBankLabel.Text = TranslationManager.Tr("VOCALOIDPatcher_CharacterArtNoBank");
            if (_artUploadButton != null) _artUploadButton.IsEnabled = false;
            if (_artResetButton != null) _artResetButton.IsEnabled = false;
            return;
        }

        var (compId, name) = info.Value;
        _artBankLabel.Text = TranslationManager.Tr("VOCALOIDPatcher_CharacterArtCurrentBank", name);
        if (_artUploadButton != null) _artUploadButton.IsEnabled = true;
        if (_artResetButton != null) _artResetButton.IsEnabled = CharacterArtPatch.HasCustomArt(compId);
    }

    private void UploadCharacterArt()
    {
        var info = CharacterArtPatch.GetActiveVoiceBankInfo();
        if (info == null)
        {
            Debug.ShowMessageBox(TranslationManager.Tr("VOCALOIDPatcher_CharacterArtNoBank"));
            return;
        }

        var mediaFilter = TranslationManager.Tr("VOCALOIDPatcher_CharacterArtImageFilter");
        var allFiles = TranslationManager.Tr("VOCALOIDPatcher_Format_AllFiles");
        var dialog = new OpenFileDialog
        {
            Filter = $"{mediaFilter}|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.mp4;*.m4v;*.mov;*.webm;*.avi;*.mkv|{allFiles}|*.*",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
            return;

        if (CharacterArtPatch.ImportArt(info.Value.CompId, dialog.FileName))
            RefreshArtBankInfo();
        else
            Debug.ShowMessageBox(TranslationManager.Tr("VOCALOIDPatcher_CharacterArtUploadFailed"));
    }

    private void ResetCharacterArt()
    {
        var info = CharacterArtPatch.GetActiveVoiceBankInfo();
        if (info == null)
            return;

        CharacterArtPatch.ClearArt(info.Value.CompId);
        RefreshArtBankInfo();
    }

    private StackPanel BuildWidgetsPanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("VOCALOIDPatcher_Settings_Category_Widgets"));

        var spectrum = Toggle("VOCALOIDPatcher_SpectrumVisualizer_Header",
            Settings.SpectrumVisualizer, new Thickness(0, 6, 0, 0), checkbox =>
            {
                var enabled = checkbox.IsChecked == true;
                Settings.SpectrumVisualizer = enabled;
                SpectrumWidget.SetEnabled(enabled);
            });

        var hint = new TextBlock
        {
            Margin = new Thickness(54, 6, 0, 0),
            Foreground = MutedBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        Localize(() => hint.Text = TranslationManager.Tr("VOCALOIDPatcher_SpectrumVisualizer_Hint"));

        panel.Children.Add(spectrum);
        panel.Children.Add(hint);

        return panel;
    }

    private Grid SliderRow(string key, double min, double max, double value,
        Action<double> onChanged)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Foreground = MutedBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Localize(() => label.Text = TranslationManager.Tr(key));

        var slider = new Slider
        {
            Width = 180,
            VerticalAlignment = VerticalAlignment.Center,
            Minimum = min,
            Maximum = max,
            Value = value
        };
        slider.ValueChanged += (_, _) => onChanged(slider.Value);

        Grid.SetColumn(slider, 1);
        row.Children.Add(label);
        row.Children.Add(slider);
        return row;
    }

    private StackPanel BuildOtherPanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("VOCALOIDPatcher_Settings_Category_Other"));

        var intervalRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(28, 16, 0, 0),
            IsEnabled = Settings.AutoSaveEnabled
        };

        var autoSave = DescribedToggle("VOCALOIDPatcher_AutoSave_Header", "VOCALOIDPatcher_AutoSave_Desc",
            Settings.AutoSaveEnabled, new Thickness(0, 6, 0, 0), checkbox =>
            {
                Settings.AutoSaveEnabled = checkbox.IsChecked == true;
                intervalRow.IsEnabled = Settings.AutoSaveEnabled;
                AutoSaveService.UpdateFromSettings();
            });

        var intervalLabel = new TextBlock
        {
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        Localize(() => intervalLabel.Text = TranslationManager.Tr("VOCALOIDPatcher_AutoSave_Interval_Header"));

        var intervalCombo = new ComboBox
        {
            Width = 80,
            VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = AutoSaveIntervals,
            SelectedItem = Settings.AutoSaveIntervalMinutes
        };
        intervalCombo.SelectionChanged += (_, _) =>
        {
            if (intervalCombo.SelectedItem is not int minutes)
                return;

            Settings.AutoSaveIntervalMinutes = minutes;
            AutoSaveService.UpdateFromSettings();
        };

        var minutesLabel = new TextBlock
        {
            Foreground = MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        Localize(() => minutesLabel.Text = TranslationManager.Tr("VOCALOIDPatcher_Minutes_Suffix"));

        intervalRow.Children.Add(intervalLabel);
        intervalRow.Children.Add(intervalCombo);
        intervalRow.Children.Add(minutesLabel);

        panel.Children.Add(autoSave);
        panel.Children.Add(intervalRow);

        var result = new TextBlock
        {
            Foreground = MutedBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(28, 8, 0, 0)
        };
        void RefreshResult()
        {
            result.Text = AutoSaveService.LastResultText;
            result.Visibility = result.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        Localize(RefreshResult);
        AutoSaveService.ResultChanged += RefreshResult;
        Closed += (_, _) => AutoSaveService.ResultChanged -= RefreshResult;
        panel.Children.Add(result);

        var autoPinyin = DescribedToggle("VOCALOIDPatcher_AutoPinyin_Header",
            "VOCALOIDPatcher_AutoPinyin_Desc",
            Settings.AutoConvertChineseLyricsToPinyin, new Thickness(0, 22, 0, 0),
            checkbox => Settings.AutoConvertChineseLyricsToPinyin = checkbox.IsChecked == true);
        panel.Children.Add(autoPinyin);
        HideIfUnsupported(Settings.AutoConvertChineseLyricsToPinyinKey, autoPinyin);

        return panel;
    }

    private StackPanel BuildPerformancePanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("VOCALOIDPatcher_Settings_Category_Performance"));

        void Add(string featureKey, string header, string desc, bool initial, Thickness margin, Action<CheckBox> onClick)
        {
            var toggle = DescribedToggle(header, desc, initial, margin, onClick);
            panel.Children.Add(toggle);
            HideIfUnsupported(featureKey, toggle);
        }

        Add(Settings.FastProjectLoadKey, "VOCALOIDPatcher_FastProjectLoad_Header",
            "VOCALOIDPatcher_FastProjectLoad_Desc",
            Settings.FastProjectLoad, new Thickness(0, 6, 0, 0),
            checkbox => Settings.FastProjectLoad = checkbox.IsChecked == true);

        Add(Settings.OptimizeTrackRenderingKey, "VOCALOIDPatcher_OptimizeTrackRendering_Header",
            "VOCALOIDPatcher_OptimizeTrackRendering_Desc",
            Settings.OptimizeTrackRendering, new Thickness(0, 16, 0, 0),
            checkbox => Settings.OptimizeTrackRendering = checkbox.IsChecked == true);

        Add(Settings.SkipUnchangedPartRedrawKey, "VOCALOIDPatcher_SkipUnchangedPartRedraw_Header",
            "VOCALOIDPatcher_SkipUnchangedPartRedraw_Desc",
            Settings.SkipUnchangedPartRedraw, new Thickness(0, 16, 0, 0),
            checkbox => Settings.SkipUnchangedPartRedraw = checkbox.IsChecked == true);

        Add(Settings.CacheRenderedWavesKey, "VOCALOIDPatcher_CacheRenderedWaves_Header",
            "VOCALOIDPatcher_CacheRenderedWaves_Desc",
            Settings.CacheRenderedWaves, new Thickness(0, 16, 0, 0),
            checkbox => Settings.CacheRenderedWaves = checkbox.IsChecked == true);

        Add(Settings.ThrottleRendererPreviewKey, "VOCALOIDPatcher_ThrottleRendererPreview_Header",
            "VOCALOIDPatcher_ThrottleRendererPreview_Desc",
            Settings.ThrottleRendererPreview, new Thickness(0, 16, 0, 0),
            checkbox => Settings.ThrottleRendererPreview = checkbox.IsChecked == true);

        Add(Settings.FastSelectionSweepKey, "VOCALOIDPatcher_FastSelectionSweep_Header",
            "VOCALOIDPatcher_FastSelectionSweep_Desc",
            Settings.FastSelectionSweep, new Thickness(0, 16, 0, 0),
            checkbox => Settings.FastSelectionSweep = checkbox.IsChecked == true);

        Add(Settings.DeferParameterViewUpdateKey, "VOCALOIDPatcher_DeferParameterViewUpdate_Header",
            "VOCALOIDPatcher_DeferParameterViewUpdate_Desc",
            Settings.DeferParameterViewUpdate, new Thickness(0, 16, 0, 0),
            checkbox => Settings.DeferParameterViewUpdate = checkbox.IsChecked == true);

        Add(Settings.SmoothPlayheadKey, "VOCALOIDPatcher_SmoothPlayhead_Header",
            "VOCALOIDPatcher_SmoothPlayhead_Desc",
            Settings.SmoothPlayhead, new Thickness(0, 16, 0, 0),
            checkbox => Settings.SmoothPlayhead = checkbox.IsChecked == true);

        return panel;
    }

    private StackPanel DescribedToggle(string key, string descKey,
        bool initial, Thickness margin, Action<CheckBox> onClick)
    {
        var container = new StackPanel { Margin = margin };

        var header = new TextBlock { TextWrapping = TextWrapping.Wrap };
        Localize(() => header.Text = TranslationManager.Tr(key));

        var checkbox = new CheckBox { IsChecked = initial, Content = header };
        checkbox.Click += (_, _) => onClick(checkbox);

        var desc = new TextBlock
        {
            Foreground = MutedBrush,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(22, 4, 12, 0),
            Opacity = 0.85
        };
        Localize(() => desc.Text = TranslationManager.Tr(descKey));

        container.Children.Add(checkbox);
        container.Children.Add(desc);
        return container;
    }

    private static void HideIfUnsupported(string featureKey, params UIElement[] elements)
    {
        if (!Settings.IsFeatureDisabled(featureKey))
            return;

        foreach (var element in elements)
            element.Visibility = Visibility.Collapsed;
    }

    private CheckBox Toggle(string key, bool initial, Thickness margin, Action<CheckBox> onClick)
    {
        var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
        Localize(() => label.Text = TranslationManager.Tr(key));

        var checkbox = new CheckBox
        {
            Margin = margin,
            IsChecked = initial,
            Content = label
        };
        checkbox.Click += (_, _) => onClick(checkbox);
        return checkbox;
    }

    private TextBlock SectionTitle(string key)
    {
        var title = new TextBlock
        {
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = ForegroundBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 18)
        };
        Localize(() => title.Text = TranslationManager.Tr(key));
        return title;
    }

    private TextBlock BuildAbout()
    {
        var about = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(0, 0, 24, 18),
            Opacity = 0.55,
            Foreground = MutedBrush,
            FontSize = 12,
            LineHeight = 18
        };
        Panel.SetZIndex(about, 10);

        _about = about;
        Localize(RefreshVersionText);
        RefreshVersionText();

        return about;
    }

    private void RefreshVersionText()
    {
        if (_about == null)
            return;

        var text = $"VOCALOID Patcher {Patcher.Version}" + (Patcher.VstPluginMode ? " (VSTi)" : "");

        _about.Inlines.Clear();
        _about.Inlines.Add(new Run(text));

        if (UpdateChecker.HasUpdate && UpdateChecker.LatestVersion != null)
        {
            var suffix = TranslationManager.Tr("VOCALOIDPatcher_Update_VersionSuffix");
            _about.Inlines.Add(Link(string.Format(suffix, UpdateChecker.LatestVersion), UpdateChecker.ReleasesPageUrl));
        }

        _about.Inlines.Add(new LineBreak());
        _about.Inlines.Add(Link("GitHub", GitHubUrl));
        _about.Inlines.Add(new Run("  ·  Made with ❤ by "));
        _about.Inlines.Add(Link("IzumiiKonata", AuthorUrl));
    }

    private Hyperlink Link(string text, string url)
    {
        var link = new Hyperlink(new Run(text))
        {
            NavigateUri = new Uri(url),
            Foreground = AccentBrush,
            TextDecorations = null
        };
        link.RequestNavigate += (_, e) => BrowseUtils.Browse(e.Uri.ToString());
        return link;
    }

    private void OnLanguageChanged(object? sender, string e) => Dispatcher.Invoke(ApplyLocalization);

    private void OnUpdateAvailable() => Dispatcher.Invoke(RefreshVersionText);

    private void Localize(Action setter) => _localizers.Add(setter);

    private void ApplyLocalization()
    {
        Title = TranslationManager.Tr("VOCALOIDPatcher_Settings_Title");
        foreach (var localizer in _localizers)
            localizer();
    }

    private void PlayEntrance()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(280))) { EasingFunction = ease });
        _rootTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(14, 0, new Duration(TimeSpan.FromMilliseconds(380))) { EasingFunction = ease });
    }

    private void AnimateContentIn()
    {
        _scroller?.ScrollToTop();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _content.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(220))) { EasingFunction = ease });
        if (_content.RenderTransform is TranslateTransform t)
            t.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, new Duration(TimeSpan.FromMilliseconds(260))) { EasingFunction = ease });
    }

    private void ApplyTheme()
    {
        DarkTheme.AddStyle(this, typeof(ListBoxItem), NavItemStyle);
        DarkTheme.AddStyle(this, typeof(CheckBox), ToggleSwitchStyle);
        DarkTheme.AddStyle(this, typeof(ComboBox), ComboBoxStyle);
        DarkTheme.AddStyle(this, typeof(ComboBoxItem), ComboBoxItemStyle);
        DarkTheme.AddStyle(this, typeof(Slider), SliderStyle);
        DarkTheme.AddStyle(this, typeof(Button), ButtonStyle);
        DarkTheme.AddStyle(this, typeof(System.Windows.Controls.Primitives.ScrollBar), ScrollBarStyle);
    }

    private const string Ns =
        "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
        "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

    private static readonly string NavItemStyle = $@"
<Style {Ns} TargetType='ListBoxItem'>
  <Setter Property='Foreground' Value='#A0A0A0'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ListBoxItem'>
        <Border Margin='6,1'>
          <Grid>
            <Border x:Name='selBg' CornerRadius='8' Background='#3277A0' Opacity='0'/>
            <Border x:Name='hoverBg' CornerRadius='8' Background='#35353A' Opacity='0'/>
            <ContentPresenter VerticalAlignment='Center' Margin='14,9'/>
          </Grid>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
            <Trigger.EnterActions>
              <BeginStoryboard><Storyboard>
                <DoubleAnimation Storyboard.TargetName='hoverBg' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.16'/>
              </Storyboard></BeginStoryboard>
            </Trigger.EnterActions>
            <Trigger.ExitActions>
              <BeginStoryboard><Storyboard>
                <DoubleAnimation Storyboard.TargetName='hoverBg' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.16'/>
              </Storyboard></BeginStoryboard>
            </Trigger.ExitActions>
          </Trigger>
          <Trigger Property='IsSelected' Value='True'>
            <Setter Property='Foreground' Value='#FFFFFF'/>
            <Trigger.EnterActions>
              <BeginStoryboard><Storyboard>
                <DoubleAnimation Storyboard.TargetName='selBg' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.22'/>
              </Storyboard></BeginStoryboard>
            </Trigger.EnterActions>
            <Trigger.ExitActions>
              <BeginStoryboard><Storyboard>
                <DoubleAnimation Storyboard.TargetName='selBg' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.18'/>
              </Storyboard></BeginStoryboard>
            </Trigger.ExitActions>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

    private static readonly string ToggleSwitchStyle = $@"
<Style {Ns} TargetType='CheckBox'>
  <Setter Property='Foreground' Value='#C8C8C8'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='CheckBox'>
        <Grid Background='Transparent'>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='Auto'/>
            <ColumnDefinition Width='*'/>
          </Grid.ColumnDefinitions>
          <Border Width='42' Height='22' CornerRadius='11' VerticalAlignment='Center'>
            <Border.Background><SolidColorBrush x:Name='trackBrush' Color='#45454D'/></Border.Background>
            <Border Width='16' Height='16' CornerRadius='8' HorizontalAlignment='Left' Margin='3,0,0,0'>
              <Border.Background><SolidColorBrush x:Name='thumbBrush' Color='#D0D0D6'/></Border.Background>
              <Border.RenderTransform><TranslateTransform x:Name='thumbT' X='0'/></Border.RenderTransform>
              <Border.Effect><DropShadowEffect BlurRadius='4' ShadowDepth='0' Opacity='0.35' Color='#000000'/></Border.Effect>
            </Border>
          </Border>
          <ContentPresenter Grid.Column='1' VerticalAlignment='Center' Margin='12,0,0,0' RecognizesAccessKey='True'/>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'>
            <Trigger.EnterActions>
              <BeginStoryboard><Storyboard>
                <DoubleAnimation Storyboard.TargetName='thumbT' Storyboard.TargetProperty='X' To='20' Duration='0:0:0.22'>
                  <DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseInOut'/></DoubleAnimation.EasingFunction>
                </DoubleAnimation>
                <ColorAnimation Storyboard.TargetName='trackBrush' Storyboard.TargetProperty='Color' To='#29ABE2' Duration='0:0:0.22'/>
                <ColorAnimation Storyboard.TargetName='thumbBrush' Storyboard.TargetProperty='Color' To='#FFFFFF' Duration='0:0:0.22'/>
              </Storyboard></BeginStoryboard>
            </Trigger.EnterActions>
            <Trigger.ExitActions>
              <BeginStoryboard><Storyboard>
                <DoubleAnimation Storyboard.TargetName='thumbT' Storyboard.TargetProperty='X' To='0' Duration='0:0:0.22'>
                  <DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseInOut'/></DoubleAnimation.EasingFunction>
                </DoubleAnimation>
                <ColorAnimation Storyboard.TargetName='trackBrush' Storyboard.TargetProperty='Color' To='#45454D' Duration='0:0:0.22'/>
                <ColorAnimation Storyboard.TargetName='thumbBrush' Storyboard.TargetProperty='Color' To='#D0D0D6' Duration='0:0:0.22'/>
              </Storyboard></BeginStoryboard>
            </Trigger.ExitActions>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter Property='Opacity' Value='0.4'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

    private static readonly string ComboBoxStyle = $@"
<Style {Ns} TargetType='ComboBox'>
  <Setter Property='Foreground' Value='#C8C8C8'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Height' Value='34'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ComboBox'>
        <Grid>
          <ToggleButton Focusable='False' ClickMode='Press'
                        IsChecked='{{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={{RelativeSource TemplatedParent}}}}'>
            <ToggleButton.Template>
              <ControlTemplate TargetType='ToggleButton'>
                <Border CornerRadius='8' BorderThickness='1'>
                  <Border.Background><SolidColorBrush Color='#2A2A2E'/></Border.Background>
                  <Border.BorderBrush><SolidColorBrush x:Name='bb' Color='#3F3F46'/></Border.BorderBrush>
                  <Path HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,12,0'
                        Data='M0,0 L8,0 L4,5 Z' Fill='#A0A0A0'/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'>
                    <Trigger.EnterActions>
                      <BeginStoryboard><Storyboard>
                        <ColorAnimation Storyboard.TargetName='bb' Storyboard.TargetProperty='Color' To='#29ABE2' Duration='0:0:0.18'/>
                      </Storyboard></BeginStoryboard>
                    </Trigger.EnterActions>
                    <Trigger.ExitActions>
                      <BeginStoryboard><Storyboard>
                        <ColorAnimation Storyboard.TargetName='bb' Storyboard.TargetProperty='Color' To='#3F3F46' Duration='0:0:0.18'/>
                      </Storyboard></BeginStoryboard>
                    </Trigger.ExitActions>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </ToggleButton.Template>
          </ToggleButton>
          <ContentPresenter IsHitTestVisible='False' Margin='12,0,30,0'
                            VerticalAlignment='Center' HorizontalAlignment='Left'
                            Content='{{TemplateBinding SelectionBoxItem}}'
                            ContentTemplate='{{TemplateBinding SelectionBoxItemTemplate}}'
                            ContentStringFormat='{{TemplateBinding SelectionBoxItemStringFormat}}'/>
          <Popup x:Name='PART_Popup' Placement='Bottom' AllowsTransparency='True' Focusable='False'
                 IsOpen='{{TemplateBinding IsDropDownOpen}}' PopupAnimation='Fade'>
            <Border MinWidth='{{TemplateBinding ActualWidth}}' MaxHeight='{{TemplateBinding MaxDropDownHeight}}'
                    CornerRadius='8' Background='#252528' BorderBrush='#3F3F46' BorderThickness='1'
                    Margin='0,4,0,6' Padding='0,5' SnapsToDevicePixels='True'>
              <Border.Effect><DropShadowEffect BlurRadius='14' ShadowDepth='2' Opacity='0.5' Color='#000000'/></Border.Effect>
              <ScrollViewer SnapsToDevicePixels='True'>
                <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
              </ScrollViewer>
            </Border>
          </Popup>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

    private static readonly string ComboBoxItemStyle = $@"
<Style {Ns} TargetType='ComboBoxItem'>
  <Setter Property='Foreground' Value='#C8C8C8'/>
  <Setter Property='Padding' Value='12,8'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ComboBoxItem'>
        <Border CornerRadius='6' Margin='5,2' Padding='{{TemplateBinding Padding}}'>
          <Border.Background><SolidColorBrush x:Name='bg' Color='#003277A0'/></Border.Background>
          <ContentPresenter/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsHighlighted' Value='True'>
            <Setter Property='Foreground' Value='#FFFFFF'/>
            <Trigger.EnterActions>
              <BeginStoryboard><Storyboard>
                <ColorAnimation Storyboard.TargetName='bg' Storyboard.TargetProperty='Color' To='#FF3277A0' Duration='0:0:0.12'/>
              </Storyboard></BeginStoryboard>
            </Trigger.EnterActions>
            <Trigger.ExitActions>
              <BeginStoryboard><Storyboard>
                <ColorAnimation Storyboard.TargetName='bg' Storyboard.TargetProperty='Color' To='#003277A0' Duration='0:0:0.12'/>
              </Storyboard></BeginStoryboard>
            </Trigger.ExitActions>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

    private static readonly string SliderStyle = $@"
<Style {Ns} TargetType='Slider'>
  <Setter Property='Height' Value='24'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Slider'>
        <Grid VerticalAlignment='Center'>
          <Border Height='4' CornerRadius='2' Background='#3F3F46' VerticalAlignment='Center'/>
          <Track x:Name='PART_Track'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Focusable='False' Command='{{x:Static Slider.DecreaseLarge}}'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Height='4' CornerRadius='2' Background='#29ABE2' VerticalAlignment='Center'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.IncreaseRepeatButton>
              <RepeatButton Focusable='False' Command='{{x:Static Slider.IncreaseLarge}}'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Background='#00000000'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
            <Track.Thumb>
              <Thumb Focusable='False'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Ellipse Width='14' Height='14' Fill='#FFFFFF'>
                      <Ellipse.Effect><DropShadowEffect BlurRadius='4' ShadowDepth='0' Opacity='0.4' Color='#000000'/></Ellipse.Effect>
                    </Ellipse>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

    private static readonly string ButtonStyle = $@"
<Style {Ns} TargetType='Button'>
  <Setter Property='Foreground' Value='#C8C8C8'/>
  <Setter Property='FontSize' Value='13'/>
  <Setter Property='Height' Value='34'/>
  <Setter Property='Padding' Value='18,0'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='bd' CornerRadius='8' BorderThickness='1' Padding='{{TemplateBinding Padding}}'>
          <Border.Background><SolidColorBrush x:Name='bg' Color='#2A2A2E'/></Border.Background>
          <Border.BorderBrush><SolidColorBrush x:Name='bb' Color='#3F3F46'/></Border.BorderBrush>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='True'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter Property='Foreground' Value='#FFFFFF'/>
            <Trigger.EnterActions>
              <BeginStoryboard><Storyboard>
                <ColorAnimation Storyboard.TargetName='bb' Storyboard.TargetProperty='Color' To='#29ABE2' Duration='0:0:0.18'/>
              </Storyboard></BeginStoryboard>
            </Trigger.EnterActions>
            <Trigger.ExitActions>
              <BeginStoryboard><Storyboard>
                <ColorAnimation Storyboard.TargetName='bb' Storyboard.TargetProperty='Color' To='#3F3F46' Duration='0:0:0.18'/>
              </Storyboard></BeginStoryboard>
            </Trigger.ExitActions>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'>
            <Setter TargetName='bd' Property='Background' Value='#232327'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter Property='Opacity' Value='0.4'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

    private static readonly string ScrollBarStyle = $@"
<Style {Ns} TargetType='ScrollBar'>
  <Setter Property='Width' Value='10'/>
  <Setter Property='MinWidth' Value='10'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Focusable='False' Command='{{x:Static ScrollBar.PageUpCommand}}'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.IncreaseRepeatButton>
              <RepeatButton Focusable='False' Command='{{x:Static ScrollBar.PageDownCommand}}'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
            <Track.Thumb>
              <Thumb Focusable='False'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='tb' CornerRadius='5' Margin='2,2' MinHeight='28' Background='#48FFFFFF'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='tb' Property='Background' Value='#80FFFFFF'/>
                      </Trigger>
                      <Trigger Property='IsDragging' Value='True'>
                        <Setter TargetName='tb' Property='Background' Value='#A0FFFFFF'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
}
