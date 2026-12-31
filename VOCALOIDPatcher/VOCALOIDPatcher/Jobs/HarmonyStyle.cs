using System;
using System.Linq;

namespace VOCALOIDPatcher.Jobs;

// These are scoring profiles for the same phrase optimizer, not separate
// harmonizers. The automatic choice uses observable song features only.
internal sealed record HarmonyStyle(string Name, double ChordBias, double ThirdBias,
    double HoldBias, double LeapPenalty, double DissonancePenalty)
{
    internal static readonly HarmonyStyle Neutral = new("Neutral", 0, 0, 0, 0, 0);
    internal static readonly HarmonyStyle[] Profiles =
    {
        new("Modern Pop", .5, .9, .1, .25, .3),
        new("J-Pop / VOCALOID", .5, .5, -.2, .05, .25),
        new("Rock", .25, -.3, .2, .1, .1),
        new("R&B / Soul", .85, -.2, .5, .3, -.1),
        new("Jazz", 1.1, -.7, .3, .05, -.35),
        new("Electronic / Dance", .7, .3, .55, .4, .3),
        new("Ambient", .7, -.3, .85, .6, .25),
        new("Classical / Choral", 1, .1, .4, .65, .55)
    };

    internal static (HarmonyStyle Profile, double Confidence) Classify(
        Chord[][] progression, LeadNote[] lead, Bar[] bars, double bpm)
    {
        var chords = progression.SelectMany(group => group).ToArray();
        if (chords.Length == 0 || bars.Length == 0)
            return (Profiles[0], 0);
        double extended = chords.Count(c => c.Quality is "7" or "maj7" or "m7" or
            "m7b5" or "dim7" or "mMaj7" or "6" or "m6" or "9" or "m9" or
            "maj9" or "11" or "m11" or "13" or "m13" or "7b9" or "7#9") /
            (double)chords.Length;
        double changes = chords.Length / (double)bars.Length;
        double duration = Math.Max(.1, bars[^1].To - bars[0].From);
        double density = lead.Length / duration;
        double[] scores =
        {
            .3 + .3 * (1 - extended),
            .2 + .25 * Math.Clamp(density - 1.5, 0, 2) + .15 * (bpm >= 100 ? 1 : 0),
            .1 + .3 * (1 - extended) + .2 * (bpm >= 105 ? 1 : 0),
            .1 + .6 * extended + .15 * (bpm < 105 ? 1 : 0),
            .05 + .8 * extended + .2 * Math.Clamp(changes - 1, 0, 2),
            .05 + .35 * (bpm >= 120 ? 1 : 0) + .2 * (changes <= 1 ? 1 : 0),
            .05 + .45 * (bpm < 80 ? 1 : 0) + .15 * (density < 1 ? 1 : 0),
            .05 + .25 * (density < 1 ? 1 : 0) + .2 * (bpm < 100 ? 1 : 0)
        };
        var ranked = scores.Select((value, index) => (value, index))
            .OrderByDescending(item => item.value).ToArray();
        double confidence = Math.Clamp((ranked[0].value - ranked[1].value) /
            Math.Max(.01, ranked[0].value), 0, 1);
        return (Profiles[ranked[0].index], confidence);
    }
}
