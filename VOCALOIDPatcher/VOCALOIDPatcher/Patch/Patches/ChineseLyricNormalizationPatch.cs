using System;
using System.Collections.Generic;
using HarmonyLib;
using VOCALOIDPatcher.Config;
using VOCALOIDPatcher.Lyrics;
using Yamaha.VOCALOID;
using Yamaha.VOCALOID.VSM;

namespace VOCALOIDPatcher.Patch.Patches;

// Even a ranged normalization can revisit distant notes in the same part.
// Chinese G2PA would replace their saved phonemes with the default vowel.
// Temporarily protect only valid Hanzi readings, including candidate overrides.
// Harmony finalizers run on both success and exceptions.
internal static class HanziPhonemes
{
    internal static void Protect(WIVSMMidiPart? part, ref List<WIVSMNote>? changed)
    {
        if (part == null || !Settings.ChineseLyricInput)
            return;
        var bank = part.VoiceBank();
        if (bank == null || (bank.NativeLangID != ChineseLyricInput.Chinese
            && (!part.IsAi || !bank.LangIDs.Contains(ChineseLyricInput.Chinese))))
            return;

        foreach (var note in part.NotesEnumerator)
        {
            if (note.LangID != ChineseLyricInput.Chinese || note.IsProtected
                || !note.IsValidPhonemes || !ChineseLyrics.ContainsHanzi(note.Lyric))
                continue;
            (changed ??= new()).Add(note);
            note.IsProtected = true;
        }
    }

    internal static void Restore(List<WIVSMNote>? changed)
    {
        if (changed == null)
            return;
        foreach (var note in changed)
            note.IsProtected = false;
    }
}

internal sealed class ChineseRangeNormalizationPatch : PatchBase
{
    public override string PatchName => nameof(ChineseRangeNormalizationPatch);
    public override Type TargetClass => typeof(WIVSMPhonemeService);
    public override string TargetMethodName => nameof(WIVSMPhonemeService.NormalizeRangedPhonemes);
    public override Type[] ArgumentTypes => [typeof(WIVSMNote), typeof(WIVSMNote)];

    [HarmonyPrefix]
    private static void Prefix(WIVSMNote? __0, ref List<WIVSMNote>? __state) =>
        HanziPhonemes.Protect(__0?.Parent, ref __state);

    [HarmonyFinalizer]
    private static void Finalizer(List<WIVSMNote>? __state) => HanziPhonemes.Restore(__state);
}

internal sealed class ChinesePartNormalizationPatch : PatchBase
{
    public override string PatchName => nameof(ChinesePartNormalizationPatch);
    public override Type TargetClass => typeof(WIVSMPhonemeService);
    public override string TargetMethodName => nameof(WIVSMPhonemeService.NormalizeAllPhonemes);
    public override Type[] ArgumentTypes => [typeof(WIVSMMidiPart)];

    [HarmonyPrefix]
    private static void Prefix(WIVSMMidiPart? __0, ref List<WIVSMNote>? __state) =>
        HanziPhonemes.Protect(__0, ref __state);

    [HarmonyFinalizer]
    private static void Finalizer(List<WIVSMNote>? __state) => HanziPhonemes.Restore(__state);
}

internal sealed class ChineseTrackNormalizationPatch : PatchBase
{
    public override string PatchName => nameof(ChineseTrackNormalizationPatch);
    public override Type TargetClass => typeof(WIVSMMidiTrack);
    public override string TargetMethodName => nameof(WIVSMMidiTrack.NormalizeAllPhonemes);

    [HarmonyPrefix]
    private static void Prefix(WIVSMMidiTrack __instance, ref List<WIVSMNote>? __state)
    {
        if (Settings.ChineseLyricInput)
            foreach (var part in __instance.MidiParts)
                HanziPhonemes.Protect(part, ref __state);
    }

    [HarmonyFinalizer]
    private static void Finalizer(List<WIVSMNote>? __state) => HanziPhonemes.Restore(__state);
}
