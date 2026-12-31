using System;
using System.Collections.Generic;
using HarmonyLib;
using VOCALOIDPatcher.Config;
using VOCALOIDPatcher.Lyrics;
using VOCALOIDPatcher.Utils;
using Yamaha.VOCALOID;
using Yamaha.VOCALOID.VSM;

namespace VOCALOIDPatcher.Patch.Patches;

internal static class ChineseLyricInput
{
    internal const int Chinese = (int)VSMLanguageID.Chinese;

    internal static bool IsChineseVoice(WIVSMNote note)
    {
        // A multilingual AI bank may also be singing Japanese kanji. Support
        // non-native Chinese only when the note itself is already Chinese.
        var part = note.Parent;
        var bank = part?.VoiceBank();
        return bank != null && (bank.NativeLangID == Chinese
            || (part!.IsAi && note.LangID == Chinese && bank.LangIDs.Contains(Chinese)));
    }

    internal static ChineseLyrics? Prepare(WIVSMNote? note, string lyrics)
    {
        if (note == null || !ChineseLyrics.ContainsHanzi(lyrics) || !Settings.ChineseLyricInput)
            return null;

        try
        {
            if (!IsChineseVoice(note))
                return null;
            return lyrics.Length == 1
                ? ChineseLyrics.Parse(lyrics, note.Prev?.Lyric, note.Next?.Lyric)
                : ChineseLyrics.Parse(lyrics);
        }
        catch (Exception e)
        {
            Debug.Print($"[ChineseLyricInput] {e.Message}");
            return null;
        }
    }

    // Keep the dictionary's phonemes but store the original characters in
    // Lyric. The first untouched note belongs to the editor, even on overflow.
    internal static bool WriteHanzi(WIVSMNote? note, WIVSMNote? next, ChineseLyrics input)
    {
        foreach (var token in input.Syllables)
        {
            if (note == null || note.Equals(next))
                break;
            if (!string.Equals(note.Lyric, token.Reading, StringComparison.OrdinalIgnoreCase))
                return false; // Do not guess the alignment of an unexpected segmentation.
            if (token.Hanzi != null)
                note.Lyric = token.Hanzi;
            note = note.Next;
        }
        return true;
    }
}

// All three editor entry points (floating editor, inspector, Insert Lyrics)
// call the auto-priority service inside their own transaction. Use the Chinese
// dictionary explicitly so short syllables like "ai" are not guessed as English.
internal sealed class ChineseLyricInputPatch : PatchBase
{
    public override string PatchName => nameof(ChineseLyricInputPatch);
    public override Type TargetClass => typeof(WIVSMPhonemeService);
    public override string TargetMethodName => nameof(WIVSMPhonemeService.SetLyricsAndPhonemesByAutoPriority);
    public override Type[] ArgumentTypes => [typeof(WIVSMNote), typeof(string), typeof(WIVSMNote).MakeByRefType()];

    [HarmonyPrefix]
    private static bool Prefix(WIVSMPhonemeService __instance, WIVSMNote __0, string __1,
        ref WIVSMNote? __2, ref bool __result)
    {
        var input = ChineseLyricInput.Prepare(__0, __1);
        if (input == null)
            return true;

        __result = __instance.SetLyricsAndPhonemesByLangID(__0, input.Pinyin, ChineseLyricInput.Chinese, out __2)
            && ChineseLyricInput.WriteHanzi(__0, __2, input);
        return false;
    }
}

// Explicit language calls include Replace Lyrics and unlocking phonemes.
internal sealed class ChineseLyricLanguagePatch : PatchBase
{
    public override string PatchName => nameof(ChineseLyricLanguagePatch);
    public override Type TargetClass => typeof(WIVSMPhonemeService);
    public override string TargetMethodName => nameof(WIVSMPhonemeService.SetLyricsAndPhonemesByLangID);
    public override Type[] ArgumentTypes => [typeof(WIVSMNote), typeof(string), typeof(int), typeof(WIVSMNote).MakeByRefType()];

    [HarmonyPrefix]
    private static void Prefix(WIVSMNote __0, ref string __1, int __2, out ChineseLyrics? __state)
    {
        __state = __2 == ChineseLyricInput.Chinese ? ChineseLyricInput.Prepare(__0, __1) : null;
        if (__state != null)
            __1 = __state.Pinyin;
    }

    [HarmonyPostfix]
    private static void Postfix(WIVSMNote __0, WIVSMNote? __3, ref bool __result, ChineseLyrics? __state)
    {
        if (__result && __state != null)
            __result = ChineseLyricInput.WriteHanzi(__0, __3, __state);
    }
}

internal sealed class ChineseLyricCandidatePatch : PatchBase
{
    public override string PatchName => nameof(ChineseLyricCandidatePatch);
    public override Type TargetClass => typeof(WIVSMPhonemeService);
    public override string TargetMethodName => nameof(WIVSMPhonemeService.CandidatePhonemes);
    public override Type[] ArgumentTypes => [typeof(WIVSMNote), typeof(string)];

    [HarmonyPrefix]
    private static void Prefix(WIVSMNote __0, ref string __1, out ChineseLyrics? __state)
    {
        __state = ChineseLyricInput.Prepare(__0, __1);
        if (__state != null)
            __1 = __state.Pinyin;
    }

    [HarmonyPostfix]
    private static void Postfix(WIVSMPhonemeService __instance, WIVSMNote __0, string __1,
        List<CandidateSyllable> __result, ChineseLyrics? __state)
    {
        if (__state == null)
            return;
        __result.RemoveAll(c => c.LangID != ChineseLyricInput.Chinese);
        if (__state.Syllables.Count == 1 && __state.Syllables[0].Hanzi is { } hanzi)
        {
            // Pinyin queries bypass this patch. Keep the contextual reading first.
            foreach (var reading in ChineseLyrics.Readings(hanzi[0]))
            {
                if (reading == __1 || ChineseLyrics.ContainsHanzi(reading))
                    continue;
                foreach (var candidate in __instance.CandidatePhonemes(__0, reading))
                    if (candidate.LangID == ChineseLyricInput.Chinese && !__result.Contains(candidate))
                        __result.Add(candidate);
            }
        }

        // The floating editor commits a selected candidate directly, without
        // going through the normal text submission path.
        __result.RemoveAll(c => c.SyllableSegs.Count != __state.Syllables.Count);
        foreach (var candidate in __result)
            for (int i = 0; i < candidate.SyllableSegs.Count; i++)
                if (__state.Syllables[i].Hanzi is { } label)
                    candidate.SyllableSegs[i].Syllable = label;
    }
}
