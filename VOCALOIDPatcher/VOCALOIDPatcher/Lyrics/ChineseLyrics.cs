using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ToolGood.Words.Pinyin;

namespace VOCALOIDPatcher.Lyrics;

internal sealed class ChineseLyrics
{
    internal readonly record struct Syllable(string Reading, string? Hanzi);
    public IReadOnlyList<Syllable> Syllables { get; }
    public string Pinyin { get; }

    private ChineseLyrics(List<Syllable> syllables)
    {
        Syllables = syllables;
        Pinyin = string.Join(" ", syllables.Select(s => s.Reading));
    }

    private static bool IsHanzi(char c) => c is >= '\u3400' and <= '\u4dbf' or >= '\u4e00' and <= '\u9fff';
    public static bool ContainsHanzi(string? text) => !string.IsNullOrEmpty(text) && text.Any(IsHanzi);

    private static string Normalize(string reading) =>
        reading.ToLowerInvariant().Replace("u:", "v").Replace('ü', 'v');

    public static IEnumerable<string> Readings(char hanzi) =>
        WordsHelper.GetAllPinyin(hanzi).Select(Normalize).Distinct();

    private static string AdjacentHanzi(string? lyric) =>
        lyric is { Length: 1 } && IsHanzi(lyric[0]) ? lyric : string.Empty;

    public static ChineseLyrics? Parse(string text, string? previous = null, string? next = null)
    {
        if (!ContainsHanzi(text))
            return null;

        var result = new List<Syllable>();
        var phrase = new StringBuilder();
        for (int i = 0; i < text.Length;)
        {
            char c = text[i++];
            if (IsHanzi(c))
            {
                phrase.Append(c);
                continue;
            }

            // The Insert Lyrics dialog separates existing notes with spaces.
            if (char.IsWhiteSpace(c) && c is not ('\r' or '\n'))
                continue;

            if (!FlushPhrase())
                return null;

            if (c is '-' or '－')
                result.Add(new("-", null));
            else if (char.IsAsciiLetterOrDigit(c) || c is 'ü' or 'Ü')
            {
                int start = i - 1;
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is 'ü' or 'Ü'
                    || (text[i] == ':' && text[i - 1] is 'u' or 'U')))
                    i++;
                result.Add(new(text[start..i], null));
            }
            else if (!char.IsWhiteSpace(c) && !"，。！？、；：…“”‘’（）《》【】,.!?;:\"'()".Contains(c))
                return null; // Unknown notation, Kana, supplementary characters, etc.
        }

        return FlushPhrase() ? new ChineseLyrics(result) : null;

        bool FlushPhrase()
        {
            if (phrase.Length == 0)
                return true;

            // Use adjacent lyrics to disambiguate single-note edits such as 音乐 / 快乐.
            string left = text.Length == 1 ? AdjacentHanzi(previous) : string.Empty;
            string right = text.Length == 1 ? AdjacentHanzi(next) : string.Empty;
            string context = left + phrase + right;
            var readings = WordsHelper.GetPinyinList(context);
            if (readings.Length != context.Length)
                return false;

            for (int j = 0; j < phrase.Length; j++)
            {
                // The Chinese G2PA dictionary has no standalone "eng" or "yo".
                string reading = phrase[j] switch
                {
                    '嗯' => "en",
                    '哟' or '喲' or '唷' => "you",
                    _ => Normalize(readings[j + left.Length])
                };
                if (reading.Length == 0 || !reading.All(char.IsAsciiLetter))
                    return false;
                result.Add(new(reading, phrase[j].ToString()));
            }
            phrase.Clear();
            return true;
        }
    }
}
