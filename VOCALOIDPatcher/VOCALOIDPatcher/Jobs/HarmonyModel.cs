using System;

namespace VOCALOIDPatcher.Jobs;

// Transposition-invariant multinomial regression. Columns are third, fourth,
// fifth and sixth. The arranger resolves the exact pitch and checks collisions.
internal static partial class HarmonyModel
{
    internal const int FeaturesPerStyle = 2 * FeatureCount;
    internal static int Offset(int style, bool above) => (style * FeaturesPerStyle + (above ? FeatureCount : 0)) * 4;

    // Log odds learned from adjacent aligned syllables, shared across registers.
    internal static double Transition(int style, int lead, int movement)
    {
        if (lead == 0)
            return 0;
        int offset = style * 3;
        int bucket = Math.Abs(lead) <= 2 ? 0 : 1;
        return (movement == 0 ? MotionWeights[offset + bucket] : 0)
            + (Math.Abs(movement) > 4 ? MotionWeights[offset + 2] : 0);
    }

    internal const int FeatureCount = 42;
    internal const int ActiveFeatures = 7;

    private static int Motion(LeadNote a, LeadNote b)
    {
        if (b.Start - a.End >= 480)
            return 0;
        return (b.Pitch - a.Pitch) switch { < -2 => 1, < 0 => 2, 0 => 3, <= 2 => 4, _ => 5 };
    }

    internal static void Features(LeadNote[] notes, int i, int key, Chord chord, Span<int> features)
    {
        var note = notes[i];
        int tonic = key < 12 ? (key + 9) % 12 : key % 12;
        features[0] = 0;
        features[1] = 1 + (note.Pitch - tonic + 12) % 12;
        features[2] = 13 + (note.Pitch - chord.Root + 12) % 12;
        features[3] = chord.Quality is "m" or "m7" or "m6" or "dim" or "m7b5" or "dim7" or "mMaj7" ? 26 : 25;
        features[4] = 27 + (i == 0 ? 0 : Motion(notes[i - 1], note));
        features[5] = 33 + (i + 1 == notes.Length ? 0 : Motion(note, notes[i + 1]));
        features[6] = (note.End - note.Start) switch { < 180 => 39, < 360 => 40, _ => 41 };
    }

    internal static double Score(LeadNote[] notes, int index, int key, Chord chord, bool above, int family, double chordTrust, int style)
    {
        if (family == 0)
            return 0;
        Span<int> features = stackalloc int[ActiveFeatures];
        Features(notes, index, key, chord, features);
        double score = 0;
        foreach (int feature in features)
        {
            int row = Offset(style, above) + feature * 4;
            double trust = feature is >= 13 and < 27 ? chordTrust : 1;
            score += trust * (Weights[row + family] - Weights[row]);
        }
        return Math.Clamp(score, -2.5, 2.5);
    }
}
