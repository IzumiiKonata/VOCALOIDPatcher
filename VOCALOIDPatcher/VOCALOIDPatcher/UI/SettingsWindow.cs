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

public partial class SettingsWindow : Window
{
    private const string GitHubUrl = "https://github.com/IzumiiKonata/VOCALOIDPatcher";
    private const string AuthorUrl = "https://space.bilibili.com/357605683";

    private static readonly int[] AutoSaveIntervals = { 1, 3, 5, 10, 15, 30 };

    private static readonly Brush NavBrush        = DarkTheme.Navigation;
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

        DarkTheme.Apply(this);
        DarkTheme.Apply(this, "Settings.xaml");
        BuildUi();

        WpfTranslationPatch.MarkUntranslatable(this);
        TranslationManager.LanguageChanged += OnLanguageChanged;
        UpdateChecker.UpdateAvailable += OnUpdateAvailable;
        Closed += (_, _) =>
        {
            TranslationManager.LanguageChanged -= OnLanguageChanged;
            UpdateChecker.UpdateAvailable -= OnUpdateAvailable;
        };

        SourceInitialized += (_, _) => DarkTheme.ApplyTitleBar(this);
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
            ("VOCALOIDPatcher_Theme_Title", BuildThemePanel()),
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

        if (EditorTheme.OverridesEditor)
            v6Toolbar.IsEnabled = false;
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

        var chineseInput = DescribedToggle("VOCALOIDPatcher_ChineseLyricInput_Header",
            "VOCALOIDPatcher_ChineseLyricInput_Desc",
            Settings.ChineseLyricInput, new Thickness(0, 18, 0, 0),
            checkbox => Settings.ChineseLyricInput = checkbox.IsChecked == true);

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
        panel.Children.Add(chineseInput);
        panel.Children.Add(svEditorStyle);
        panel.Children.Add(waveformOpacity);
        panel.Children.Add(showCharacterArt);
        panel.Children.Add(artOptions);

        HideIfUnsupported(Settings.ShowOtherTracksNotesKey, showOtherTracks, skipMuted);
        HideIfUnsupported(Settings.ShowNotePitchKey, showNotePitch);
        HideIfUnsupported(Settings.RoundedNotesKey, roundedNotes);
        HideIfUnsupported(Settings.CenteredLyricsKey, centeredLyrics);
        HideIfUnsupported(Settings.ChineseLyricInputKey, chineseInput);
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
}
