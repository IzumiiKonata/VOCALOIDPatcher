using VOCALOIDPatcher.Jobs;

namespace ChordAnalysis;

internal static class Chordino
{
    internal static string?[]? Transcribe(float[] mono, int rate, double origin, Bar[] bars)
    {
        if (mono.Length == 0)
            return null;

        List<(double Time, string? Label)> changes;
        try
        {
            changes = ChordinoHost.Read(mono, rate, origin);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException
            or BadImageFormatException or InvalidDataException)
        {
            Console.Error.WriteLine(ex.Message);
            return null;
        }
        if (changes.Count == 0)
            return null;

        // Project the decoded segments onto the tempo map by maximum overlap,
        // including no-chord regions.
        var boundaries = Bar.Boundaries(bars);
        var result = new string?[boundaries.Length - 1];
        int first = 0;
        for (int i = 0; i < result.Length; i++)
        {
            while (first + 1 < changes.Count && changes[first + 1].Time <= boundaries[i])
                first++;
            double longest = 0;
            for (int j = first; j < changes.Count && changes[j].Time < boundaries[i + 1]; j++)
            {
                double end = j + 1 < changes.Count ? changes[j + 1].Time : origin + (double)mono.Length / rate;
                double overlap = Math.Min(end, boundaries[i + 1]) - Math.Max(changes[j].Time, boundaries[i]);
                if (overlap > longest)
                {
                    longest = overlap;
                    result[i] = changes[j].Label;
                }
            }
        }
        return result.Any(label => label != null) ? result : null;
    }
}
