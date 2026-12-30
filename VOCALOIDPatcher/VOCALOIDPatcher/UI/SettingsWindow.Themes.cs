using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VOCALOIDPatcher.Translation;
using VOCALOIDPatcher.Utils;

namespace VOCALOIDPatcher.UI;

public partial class SettingsWindow
{
    private StackPanel BuildThemePanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("VOCALOIDPatcher_Theme_Title"));
        var selector = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var preview = new Border { Margin = new Thickness(0, 14, 0, 14), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1), ClipToBounds = true };
        var buttons = new WrapPanel();
        var palette = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var roles = new ComboBox { Width = 176 };
        var hex = new TextBox
        {
            Width = 112, Height = 34, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center, Background = DarkTheme.FieldBack,
            Foreground = ForegroundBrush, BorderBrush = DarkTheme.Border, CaretBrush = ForegroundBrush,
            MaxLength = 9
        };
        var sample = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1), BorderBrush = DarkTheme.Border, Margin = new Thickness(8, 0, 0, 0) };
        palette.Children.Add(roles);
        palette.Children.Add(hex);
        palette.Children.Add(sample);
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Margin = new Thickness(0, 10, 0, 0), Foreground = MutedBrush };
        panel.Children.Add(selector);
        panel.Children.Add(preview);
        panel.Children.Add(palette);
        panel.Children.Add(buttons);
        panel.Children.Add(message);

        ThemeProfile? selected = null;
        bool edited = false, updating = false;
        string? status = null;
        string Translate(string key) => TranslationManager.Tr("VOCALOIDPatcher_Theme_" + key);

        Button ActionButton(string key)
        {
            var button = new Button { Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 0, 12, 0) };
            Localize(() => button.Content = Translate(key));
            buttons.Children.Add(button);
            return button;
        }

        void OnClick(Button button, Action action)
        {
            button.Click += (_, _) =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    message.Text = Translate("Error") + " " + e.Message;
                }
            };
        }

        var apply = ActionButton("Apply");
        var copy = ActionButton("Copy");
        OnClick(apply, () =>
        {
            var validated = edited ? selected! : ThemeProfile.Load(selected!.Id);
            validated.ValidateStyles();
            string id = edited ? validated.CreateCopy() : validated.Id;
            Patcher.ConfigManager.Set(EditorTheme.ConfigKey, id);
            Refresh(id);
            status = "Saved";
            message.Text = Translate(status);
        });
        OnClick(copy, () =>
        {
            string id = selected!.CreateCopy();
            Refresh(id);
            OpenFolder();
        });
        OnClick(ActionButton("Folder"), OpenFolder);
        OnClick(ActionButton("Reload"), () => Refresh((selector.SelectedItem as ComboBoxItem)?.Tag as string));

        void OpenFolder()
        {
            Directory.CreateDirectory(ThemeProfile.UserDirectory);
            BrowseUtils.Browse(ThemeProfile.UserDirectory);
        }

        void PaintPreview(ThemeProfile profile)
        {
            preview.BorderBrush = profile.Brush("Border");
            preview.Background = profile.Brush("Panel");
            preview.Child = ThemePreview(profile);
            status = edited ? "Edited" : "Hint";
            message.Text = Translate(status);
        }

        void SelectRole()
        {
            if (selected == null || roles.SelectedItem is not ComboBoxItem { Tag: string role })
                return;
            updating = true;
            var color = selected.GetColor(role);
            hex.Text = color.A == 255 ? color.ToString().Remove(1, 2) : color.ToString();
            updating = false;
            sample.Background = selected.Brush(role);
            apply.IsEnabled = copy.IsEnabled = true;
            status = edited ? "Edited" : "Hint";
            message.Text = Translate(status);
        }

        roles.SelectionChanged += (_, _) => SelectRole();
        hex.TextChanged += (_, _) =>
        {
            if (updating || selected == null || roles.SelectedItem is not ComboBoxItem { Tag: string role })
                return;
            if (!selected.TrySetColor(role, hex.Text))
            {
                apply.IsEnabled = copy.IsEnabled = false;
                status = "InvalidColor";
                message.Text = Translate(status);
                return;
            }
            edited = true;
            apply.IsEnabled = copy.IsEnabled = true;
            sample.Background = selected.Brush(role);
            PaintPreview(selected);
        };

        void Refresh(string? id)
        {
            selector.Items.Clear();
            foreach (string name in ThemeProfile.Available())
            {
                var item = new ComboBoxItem { Tag = name };
                item.Content = name.StartsWith(ThemeProfile.UserPrefix, StringComparison.Ordinal)
                    ? name[ThemeProfile.UserPrefix.Length..] : Translate(name);
                selector.Items.Add(item);
                if (name == id)
                    selector.SelectedItem = item;
            }
            if (selector.SelectedIndex < 0)
                selector.SelectedIndex = 0;
        }

        selector.SelectionChanged += (_, _) =>
        {
            selected = null;
            edited = false;
            palette.IsEnabled = false;
            apply.IsEnabled = copy.IsEnabled = false;
            preview.Child = null;
            if (selector.SelectedItem is not ComboBoxItem { Tag: string id })
                return;
            try
            {
                selected = ThemeProfile.Load(id);
                palette.IsEnabled = true;
                roles.Items.Clear();
                foreach (string role in new[] { "Accent", "Toolbar", "Canvas", "BlackKeyRow", "Grid", "Measure",
                    "Text", "Panel", "Menu", "MenuText", "Header", "Selection", "Button", "Border" })
                {
                    if (selected.EditorColors.Count == 0 && role is not ("Accent" or "Text" or "Selection" or "Button" or "Border"))
                        continue;
                    roles.Items.Add(new ComboBoxItem { Tag = role, Content = Translate(role) });
                }
                roles.SelectedIndex = 0;
                PaintPreview(selected);
            }
            catch (Exception e)
            {
                status = null;
                message.Text = Translate("Error") + " " + e.Message;
            }
        };
        Localize(() =>
        {
            foreach (ComboBoxItem item in selector.Items)
                if (item.Tag is ThemeProfile.Default or ThemeProfile.White)
                    item.Content = Translate((string)item.Tag);
            foreach (ComboBoxItem item in roles.Items)
                item.Content = Translate((string)item.Tag);
            if (status != null)
                message.Text = Translate(status);
        });
        try
        {
            Refresh(Patcher.ConfigManager.Get(EditorTheme.ConfigKey, ThemeProfile.Default));
            if (EditorTheme.Error != null)
            {
                status = null;
                message.Text = Translate("Error") + " " + EditorTheme.Error;
            }
        }
        catch (Exception e)
        {
            message.Text = Translate("Error") + " " + e.Message;
        }
        return panel;
    }

    private static UIElement ThemePreview(ThemeProfile profile)
    {
        Brush Paint(string key, string role) => profile.EditorColors.TryGetValue(key, out var color)
            ? DarkTheme.Frozen(color) : profile.Brush(role);
        var sample = new StackPanel();
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Height = 38,
            Background = Paint("Brush_Toolbar_Background", "Toolbar") };
        foreach (string label in new[] { "▶", "■", "●" })
            toolbar.Children.Add(new Border
            {
                Margin = new Thickness(6, 5, 0, 5), Width = 34, CornerRadius = new CornerRadius(4),
                Background = Paint("Brush_Button_NormalBackground", "Button"),
                Child = new TextBlock { Text = label, Foreground = Paint("Brush_Button_Foreground", "Text"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
        sample.Children.Add(toolbar);
        var roll = new Grid { Height = 86, Background = Paint("Brush_PianorollBackground", "Canvas") };
        for (int i = 0; i < 12; i++)
            roll.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 5; i++)
        {
            roll.RowDefinitions.Add(new RowDefinition());
            var row = new Border { BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = Paint("Brush_GridLine", "Grid"),
                Background = i is 1 or 3 ? Paint("Brush_PianorollBlackKey", "BlackKeyRow") : null };
            Grid.SetColumnSpan(row, 12);
            Grid.SetRow(row, i);
            roll.Children.Add(row);
        }
        for (int i = 0; i < 12; i++)
        {
            var line = new Border { BorderThickness = new Thickness(1, 0, 0, 0),
                BorderBrush = i % 4 == 0 ? Paint("Brush_MeasureLine", "Measure") : Paint("Brush_BeatLine", "Grid") };
            Grid.SetColumn(line, i);
            Grid.SetRowSpan(line, 5);
            roll.Children.Add(line);
        }
        foreach (var (column, row, length) in new[] { (1, 3, 2), (3, 2, 3), (6, 1, 2), (8, 2, 3) })
        {
            var note = new Border { Margin = new Thickness(1), CornerRadius = new CornerRadius(3),
                Background = profile.Brush("Accent") };
            Grid.SetColumn(note, column);
            Grid.SetColumnSpan(note, length);
            Grid.SetRow(note, row);
            roll.Children.Add(note);
        }
        sample.Children.Add(roll);
        return sample;
    }
}
