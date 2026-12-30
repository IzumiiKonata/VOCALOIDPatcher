using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;

namespace VOCALOIDPatcher.UI;

internal sealed class ThemeProfile
{
    internal const string Default = "Default";
    internal const string White = "White";
    internal const string UserPrefix = "user/";
    private static readonly string Bundled = BundledDirectory();
    internal static readonly string UserDirectory = Path.Combine(Patcher.ConfigDir, "themes");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private sealed class Definition
    {
        public string? Base { get; set; }
        public bool? Dark { get; set; }
        public double? FontSize { get; set; }
        public double? CornerRadius { get; set; }
        public Dictionary<string, string> Colors { get; set; } = new();
        public Dictionary<string, string> Editor { get; set; } = new();
    }

    private readonly Dictionary<string, Color> colors = new();
    private readonly Dictionary<string, string> editor = new();
    private readonly Dictionary<string, ResourceDictionary> styles = new();
    private readonly Dictionary<string, SolidColorBrush> brushes = new();
    private readonly Dictionary<string, SolidColorBrush> editorBrushes = new();
    internal bool Dark { get; private set; } = true;
    private double? fontSize;
    private double? cornerRadius;
    internal Dictionary<string, Color> EditorColors { get; } = new();
    internal string Id { get; }

    private ThemeProfile(string id) => Id = id;

    private static string BundledDirectory()
    {
        var directory = Path.Combine(Patcher.DataDir, "themes");
        if (!Directory.Exists(directory) &&
            File.ResolveLinkTarget(typeof(ThemeProfile).Assembly.Location, true) is { } target)
            return Path.Combine(Path.GetDirectoryName(target.FullName)!, "VOCALOIDPatcher", "themes");
        return directory;
    }

    internal static IEnumerable<string> Available()
    {
        yield return Default;
        yield return White;
        if (!Directory.Exists(UserDirectory))
            yield break;
        foreach (string folder in Directory.EnumerateDirectories(UserDirectory).OrderBy(Path.GetFileName))
            if (File.Exists(Path.Combine(folder, "theme.json")))
                yield return UserPrefix + Path.GetFileName(folder);
    }

    private static string Folder(string id)
    {
        if (id is Default or White)
            return Path.Combine(Bundled, id);
        if (id.StartsWith(UserPrefix, StringComparison.Ordinal))
        {
            string name = id[UserPrefix.Length..];
            if (name.Length > 0 && name != "." && name != ".." &&
                name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                return Path.Combine(UserDirectory, name);
        }
        throw new InvalidDataException(id);
    }

    private static Definition Read(string id)
    {
        string path = Path.Combine(Folder(id), "theme.json");
        var definition = JsonSerializer.Deserialize<Definition>(File.ReadAllText(path), JsonOptions);
        if (definition?.Colors == null || definition.Editor == null)
            throw new InvalidDataException(path);
        return definition;
    }

    internal static ThemeProfile Load(string id)
    {
        var result = new ThemeProfile(id);
        result.Merge(Read(Default));
        foreach (string name in RequiredColors)
            if (!result.colors.ContainsKey(name))
                throw new InvalidDataException(name);
        if (id != Default)
        {
            var definition = Read(id);
            if (definition.Base == White && id != White)
                result.Merge(Read(White));
            else if (definition.Base is not (null or Default))
                throw new InvalidDataException(definition.Base);
            result.Merge(definition);
        }

        result.ResolvePalette();
        return result;
    }

    private void ResolvePalette()
    {
        var clear = colors["Selection"];
        clear.A = 0;
        colors["ClearSelection"] = clear;
        foreach (var (key, value) in editor)
            EditorColors[key] = value != null && colors.TryGetValue(value, out var color)
                ? color : ParseColor(key, value);
        foreach (var (key, color) in colors)
            brushes[key] = DarkTheme.Frozen(color);
        foreach (var (key, color) in EditorColors)
            editorBrushes[key] = DarkTheme.Frozen(color);
        styles.Clear();
    }

    private static readonly string[] RequiredColors =
    {
        "Text", "Muted", "Accent", "WindowTop", "WindowBottom", "Navigation", "Field", "Border", "PrimaryButton",
        "OnAccent", "SpectrumLine", "NotePitch", "Toolbar", "Panel", "Canvas", "Grid", "Measure", "BlackKeyRow",
        "Button", "ButtonText", "Selection"
    };

    private void Merge(Definition definition)
    {
        Dark = definition.Dark ?? Dark;
        if (definition.FontSize is < 9 or > 18 || definition.CornerRadius is < 0 or > 12)
            throw new InvalidDataException("fontSize (9–18), cornerRadius (0–12)");
        fontSize = definition.FontSize ?? fontSize;
        cornerRadius = definition.CornerRadius ?? cornerRadius;
        bool initial = colors.Count == 0;
        foreach (var (key, value) in definition.Colors)
        {
            if (!initial && !colors.ContainsKey(key))
                throw new InvalidDataException(key);
            colors[key] = ParseColor(key, value);
        }
        foreach (var (key, value) in definition.Editor)
            editor[key] = value;
    }

    private static Color ParseColor(string key, string? value)
    {
        if (!IsColor(value))
            throw new InvalidDataException(key + " = " + value);
        return (Color)ColorConverter.ConvertFromString(value!);
    }

    private static bool IsColor(string? value) =>
        value is { Length: 7 or 9 } && value[0] == '#' && value[1..].All(Uri.IsHexDigit);

    internal Color GetColor(string key) => colors[key];
    internal SolidColorBrush Brush(string key) => brushes[key];
    internal Brush EditorBrush(string key, string fallback) =>
        editorBrushes.TryGetValue(key, out var brush) ? brush : Brush(fallback);

    internal bool TrySetColor(string key, string value)
    {
        if (!IsColor(value))
            return false;
        colors[key] = ParseColor(key, value);
        ResolvePalette();
        return true;
    }

    internal string CreateCopy()
    {
        string name = Id.StartsWith(UserPrefix, StringComparison.Ordinal) ? Id[UserPrefix.Length..] : Id;
        string copy = name;
        int i = 1;
        while (Directory.Exists(Path.Combine(UserDirectory, copy)))
            copy = name + " " + ++i;
        string id = UserPrefix + copy;
        string folder = Folder(id);
        Directory.CreateDirectory(folder);
        var definition = new Definition
        {
            Dark = Dark,
            FontSize = fontSize,
            CornerRadius = cornerRadius,
            Colors = colors.Where(pair => pair.Key != "ClearSelection")
                .ToDictionary(pair => pair.Key, pair => pair.Value.ToString()),
            Editor = new Dictionary<string, string>(editor)
        };
        string path = Path.Combine(folder, "theme.json");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            JsonSerializer.Serialize(file, definition, JsonOptions);
        return id;
    }

    private static readonly string[] StyleFiles = { "Controls.xaml", "Settings.xaml", "Harmony.xaml", "Editor.xaml" };

    internal void ValidateStyles()
    {
        foreach (string file in StyleFiles)
            Styles(file);
    }

    internal ResourceDictionary? EditorTemplates()
    {
        try
        {
            return Styles("Editor.xaml");
        }
        catch (Exception e)
        {
            Utils.Debug.Print(e.Message, "Theme");
            return null;
        }
    }

    internal ResourceDictionary Styles(string file)
    {
        if (styles.TryGetValue(file, out var cached))
            return cached;

        // Keep the distributed XAML independent of a particular palette. The
        // dictionary's own resources resolve even inside ControlTemplates.
        // Only load executable WPF markup from the installed plugin. User
        // profiles supply data, never markup or a path to a resource.
        var root = XDocument.Load(Path.Combine(Bundled, file)).Root!;
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        if (root.Name != wpf + "ResourceDictionary")
            throw new InvalidDataException(file);
        if (fontSize.HasValue)
            foreach (var setter in root.Descendants(wpf + "Setter").Where(e => (string?)e.Attribute("Property") == "FontSize"))
                setter.SetAttributeValue("Value", fontSize.Value.ToString(CultureInfo.InvariantCulture));
        if (cornerRadius.HasValue)
            foreach (var radius in root.Descendants(wpf + "Border").Attributes("CornerRadius"))
                if (radius.Value is "5" or "6" or "8")
                    radius.Value = cornerRadius.Value.ToString(CultureInfo.InvariantCulture);
        var palette = new List<XElement>();
        foreach (var (name, color) in colors)
        {
            palette.Add(new XElement(wpf + "Color", new XAttribute(x + "Key", name + "Color"), color.ToString()));
            palette.Add(new XElement(wpf + "SolidColorBrush", new XAttribute(x + "Key", name + "Brush"),
                new XAttribute("Color", color.ToString())));
        }
        root.AddFirst(palette);
        using var reader = root.CreateReader();
        var dictionary = (ResourceDictionary)XamlReader.Load(reader);
        styles.Add(file, dictionary);
        return dictionary;
    }
}
