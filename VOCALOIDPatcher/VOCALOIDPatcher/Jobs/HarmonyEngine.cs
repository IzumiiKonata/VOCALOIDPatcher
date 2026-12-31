using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VOCALOIDPatcher.Jobs;

internal readonly record struct LeadNote(long Start, long End, int Pitch, string Lyric);
internal readonly record struct Bar(long Start, long End, double From, double To, double[]? Times = null)
{
    // Older analysis requests omit the editor's tempo-mapped beat boundaries.
    internal int Slots => Times != null ? Times.Length - 1 : (int)Math.Max(1, (End - Start) / ((End - Start) % 480 == 0 ? 480 : 240));
    internal long Tick(int i) => Start + (End - Start) * i / Slots;
    internal double Time(int i) => Times?[i] ?? From + (To - From) * i / Slots;
    internal static double[] Boundaries(Bar[] bars) =>
        bars.SelectMany(b => Enumerable.Range(0, b.Slots).Select(b.Time)).Append(bars[^1].To).ToArray();
}
internal readonly record struct Chord(int Root, string Quality)
{
    internal static readonly string[] Names = { "C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" };
    public override string ToString() => Names[Root] + Quality;

    internal static Chord Parse(string text)
    {
        var match = Regex.Match(text, @"^([A-Ga-g])([#b]?)(m|dim|aug|sus2|sus4|7|maj7|m7|m7b5|dim7|mMaj7|6|m6|add9|9|m9|maj9|11|m11|13|m13|7sus4|7b9|7#9|add11)?(?:/[A-Ga-g][#b]?)?$");
        if (!match.Success)
            throw new FormatException(text);
        int root = "C D EF G A B".IndexOf(char.ToUpperInvariant(text[0]));
        root += match.Groups[2].Value switch { "#" => 1, "b" => -1, _ => 0 };
        return new Chord((root + 12) % 12, match.Groups[3].Value);
    }

    internal bool Contains(int pitch)
    {
        int degree = (pitch - Root + 12) % 12;
        if (degree == 0)
            return true;
        return Quality switch
        {
            "m" => degree is 3 or 7,
            "dim" => degree is 3 or 6,
            "dim7" => degree is 3 or 6 or 9,
            "mMaj7" => degree is 3 or 7 or 11,
            "aug" => degree is 4 or 8,
            "sus2" => degree is 2 or 7,
            "sus4" => degree is 5 or 7,
            "7" => degree is 4 or 7 or 10,
            "maj7" => degree is 4 or 7 or 11,
            "m7" => degree is 3 or 7 or 10,
            "m7b5" => degree is 3 or 6 or 10,
            "6" => degree is 4 or 7 or 9,
            "m6" => degree is 3 or 7 or 9,
            "add9" => degree is 2 or 4 or 7,
            "9" => degree is 2 or 4 or 7 or 10,
            "m9" => degree is 2 or 3 or 7 or 10,
            "maj9" => degree is 2 or 4 or 7 or 11,
            "11" => degree is 2 or 4 or 5 or 7 or 10,
            "m11" => degree is 2 or 3 or 5 or 7 or 10,
            "13" => degree is 2 or 4 or 7 or 9 or 10,
            "m13" => degree is 2 or 3 or 7 or 9 or 10,
            "7sus4" => degree is 5 or 7 or 10,
            "7b9" => degree is 1 or 4 or 7 or 10,
            "7#9" => degree is 3 or 4 or 7 or 10,
            "add11" => degree is 4 or 5 or 7,
            _ => degree is 4 or 7
        };
    }
}

internal sealed class HarmonyEngine
{
    internal static readonly int[] Major = { 0, 2, 4, 5, 7, 9, 11 };
    internal static readonly int[] Minor = { 0, 2, 3, 5, 7, 8, 10 };
    internal static readonly string[] Keys = Chord.Names.Concat(Chord.Names.Select(n => n + "m")).ToArray();
    internal readonly LeadNote[] Notes;
    internal readonly Bar[] Bars;
    private readonly int[] offsets;
    private readonly double[][] melody;
    private readonly double[][] melodicHarmony;
    private readonly double[][] midi;
    private readonly double[][] midiBass;
    private readonly double[][] beats;
    private readonly double[][] bass;
    private readonly double[] reliability;
    private readonly double[][] conflicts;
    private readonly bool[] hasAudio;
    private int[] localKeys = Array.Empty<int>();
    private int? detectedKey;
    private Chord[][]? inferred;
    private Chord?[]? transcription;
    private double[][]? chordScores;
    private double[][]? upper;
    private static readonly string[] Qualities =
        { "m", "", "dim", "aug", "m6", "6", "m7", "mMaj7", "maj7", "7", "dim7", "m7b5", "sus2", "sus4",
            "9", "m9", "maj9", "11", "m11", "13", "m13", "7sus4", "7b9", "7#9", "add9", "add11" };
    private static readonly Chord[] Vocabulary = Enumerable.Range(0, 12)
        .SelectMany(root => Qualities.Select(quality => new Chord(root, quality))).ToArray();
    private static readonly int[][] Tones = Vocabulary.Select(chord =>
        Enumerable.Range(0, 12).Where(chord.Contains).ToArray()).ToArray();
    private static readonly int[] CloseIntervals = { 3, 4, 5, 7, 8, 9, 12 };
    private static readonly int[] CounterIntervals = { 3, 4, 5, 7, 8, 9, 12, 15, 16 };

    internal HarmonyEngine(LeadNote[] notes, Bar[] bars, LeadNote[] backing)
    {
        Notes = notes;
        conflicts = notes.Select(note => Conflicts(note, backing)).ToArray();
        Bars = bars;
        offsets = new int[bars.Length + 1];
        for (int i = 0; i < bars.Length; i++)
            offsets[i + 1] = offsets[i] + bars[i].Slots;
        int count = offsets[^1];
        melody = new double[count][];
        melodicHarmony = new double[count][];
        midi = new double[count][];
        midiBass = new double[count][];
        beats = new double[count][];
        bass = new double[count][];
        reliability = new double[count];
        hasAudio = new bool[count];
        for (int b = 0; b < bars.Length; b++)
        {
            var bar = bars[b];
            var barNotes = Histogram(notes, bar.Start, bar.End, out _);
            for (int j = 0; j < bar.Slots; j++)
            {
                int i = offsets[b] + j;
                long start = bar.Tick(j), end = bar.Tick(j + 1);
                melody[i] = Histogram(notes, start, end, out _);
                // Pool the lead across a measure: a melodic arpeggio is harmonic
                // evidence even when each individual beat contains just one note.
                melodicHarmony[i] = Normalize(Enumerable.Range(0, 12)
                    .Select(p => .65 * barNotes[p] + .35 * melody[i][p]).ToArray());
                midi[i] = Histogram(backing, start, end, out midiBass[i]);
            }
        }
        UseAudio(null);
    }

    // Timing matters: an adjacent syllable in the same beat is not a simultaneous voice.
    private static double[] Conflicts(LeadNote note, LeadNote[] backing)
    {
        var risk = new double[12];
        foreach (var voice in backing)
        {
            long overlap = Math.Min(note.End, voice.End) - Math.Max(note.Start, voice.Start);
            if (overlap <= 0)
                continue;
            double fraction = (double)overlap / (note.End - note.Start);
            int pc = voice.Pitch % 12;
            risk[(pc + 1) % 12] += fraction;
            risk[(pc + 11) % 12] += fraction;
        }
        return risk;
    }

    private static double[] Histogram(LeadNote[] notes, long start, long end, out double[] low)
    {
        var row = new double[12];
        low = new double[12];
        int lowest = 128;
        foreach (var n in notes)
        {
            long duration = Math.Min(end, n.End) - Math.Max(start, n.Start);
            if (duration <= 0)
                continue;
            row[n.Pitch % 12] += duration;
            if (duration * 2 >= end - start)
                lowest = Math.Min(lowest, n.Pitch);
        }
        if (lowest < 128 && row.Count(v => v > 0) >= 2)
            low[lowest % 12] = 1;
        return Normalize(row);
    }

    private static double[] ChordLikelihood(double[] spectrum, double[] low)
    {
        // Hellinger affinity with a uniform distribution over the chord tones.
        // The template norm penalizes extensions whose notes are missing.
        var amplitude = spectrum.Select(Math.Sqrt).ToArray();
        var likelihood = new double[Vocabulary.Length];
        for (int c = 0; c < likelihood.Length; c++)
        {
            var tones = Tones[c];
            double affinity = tones.Sum(p => amplitude[p]) / Math.Sqrt(tones.Length);
            double prior = Vocabulary[c].Quality is "" or "m" ? .45 :
                Vocabulary[c].Quality is "9" or "m9" or "maj9" or "11" or "m11" or
                    "13" or "m13" or "7sus4" or "7b9" or "7#9" or "add9" or "add11" ? -1.3 : 0;
            likelihood[c] = Math.Exp(32 * (affinity - 1) + 1.8 * low[Vocabulary[c].Root] + prior);
        }
        return Normalize(likelihood);
    }

    internal void UseAudio(Analysis? analysis)
    {
        inferred = null;
        transcription = analysis?.Chordino?.Length == beats.Length ? new Chord?[beats.Length] : null;
        detectedKey = null;
        localKeys = Array.Empty<int>();
        chordScores = new double[beats.Length][];
        upper = analysis?.Upper is { } rows && rows.Length == beats.Length * 2
            ? rows.Select(Normalize).ToArray() : null;
        for (int i = 0; i < beats.Length; i++)
        {
            bool audio = analysis != null && analysis.Beats[i].Sum() > 0;
            hasAudio[i] = audio;
            bool midiPresent = midi[i].Sum() > 0;
            beats[i] = audio ? Normalize(Enumerable.Range(0, 12).Select(p =>
                analysis!.Beats[i][p] * (midiPresent ? .75 : 1) +
                midi[i][p] * (midiPresent ? .25 : 0)).ToArray()) : midi[i];
            bass[i] = audio && midiBass[i].Sum() > 0
                ? Normalize(Enumerable.Range(0, 12).Select(p =>
                    .75 * analysis!.Bass[i][p] + .25 * midiBass[i][p]).ToArray())
                : audio ? Normalize(analysis!.Bass[i]) : midiBass[i];
            if (transcription != null && analysis!.Chordino![i] is { } label)
            {
                var chord = Chord.Parse(label);
                transcription[i] = chord;
                chordScores[i] = new double[Vocabulary.Length];
                int index = Array.IndexOf(Vocabulary, chord);
                if (index >= 0)
                    chordScores[i][index] = 1;
                // Chordino supplies a label but no calibrated probability.
                // Use its agreement with the chroma rather than claiming certainty.
                double coverage = Enumerable.Range(0, 12)
                    .Where(chord.Contains).Sum(p => beats[i][p]);
                reliability[i] = audio ? .3 + .6 * Math.Clamp((coverage - .3) / .6, 0, 1) : .25;
                continue;
            }
            chordScores[i] = ChordLikelihood(beats[i], bass[i]);
            int tones = beats[i].Count(v => v >= .12);
            double clarity = tones >= 3 ? .9 : tones == 2 ? .6 : .2;
            if (audio)
            {
                // Diffuse spectra should not force a chord on the singer.
                double concentration = beats[i].OrderDescending().Take(3).Sum();
                clarity *= Math.Clamp((concentration - .3) / .45, 0, 1);
            }
            reliability[i] = transcription != null && audio ? 0 : clarity;
            if (beats[i].Sum() == 0)
            {
                beats[i] = melody[i];
                reliability[i] = 0;
            }
        }
    }

    internal (int Key, int? Alternative) DetectKey()
    {
        double[] major = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
        double[] minor = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };
        var histogram = new double[12];
        var roots = new double[12];
        var harmony = new double[Vocabulary.Length];
        for (int i = 0; i < beats.Length; i++)
        {
            for (int p = 0; p < 12; p++)
            {
                histogram[p] += beats[i][p] + .45 * melody[i][p];
                roots[p] += bass[i][p];
            }
            if (chordScores == null || reliability[i] == 0)
                continue;
            for (int c = 0; c < Vocabulary.Length; c++)
            {
                double weight = chordScores[i][c];
                harmony[c] += weight;
                for (int p = 0; p < 12; p++)
                    if (Vocabulary[c].Contains(p))
                        histogram[p] += weight * .4;
            }
        }
        histogram = Normalize(histogram);
        roots = Normalize(roots);
        harmony = Normalize(harmony);
        var scores = Enumerable.Range(0, 24).Select(key =>
        {
            var profile = key < 12 ? major : minor;
            double mean = profile.Average();
            double norm = Math.Sqrt(profile.Sum(x => Math.Pow(x - mean, 2)));
            double score = histogram.Select((v, i) => v * (profile[(i - key + 24) % 12] - mean)).Sum() / norm;
            int root = key % 12;
            double coverage = Scale(key).Sum(p => histogram[(p + root) % 12]);
            // The raised leading tone of a minor dominant is common in otherwise diatonic music.
            if (key >= 12)
                coverage += .65 * histogram[(root + 11) % 12];
            int tonic = root * Qualities.Length + (key < 12 ? 1 : 0);
            double ending = Notes.Length > 0 && Notes[^1].Pitch % 12 == root ? .035 : 0;
            double cadence = 0;
            for (int i = 1; i < beats.Length; i++)
                cadence += bass[i - 1][(root + 7) % 12] * bass[i][root];
            return score + .65 * coverage + .14 * roots[root] + .15 * harmony[tonic]
                + ending + .045 * Math.Min(1, cadence);
        }).ToArray();
        int[] order = Enumerable.Range(0, 24).OrderByDescending(k => scores[k]).ToArray();
        detectedKey = order[0];
        localKeys = TrackKeys(order[0]);
        return (order[0], scores[order[0]] - scores[order[1]] < .085 ? order[1] : null);
    }

    // Track pitch collections, not relative major/minor labels. Switching requires
    // several beats of consistent evidence so a secondary dominant can stand alone.
    private int[] TrackKeys(int key)
    {
        int home = key < 12 ? key : (key + 3) % 12;
        var states = Enumerable.Range(0, 12).ToArray();
        var diatonic = states.Select(k => Vocabulary.Select(c => states.All(p =>
            !c.Contains(p) || Major.Contains((p - k + 12) % 12))).ToArray()).ToArray();
        var path = BestPath(Bars.Select(_ => states).ToArray(), (b, k) =>
        {
            double score = k == home ? .18 : 0;
            for (int i = offsets[b]; i < offsets[b + 1]; i++)
            {
                score += .3 * bass[i][k];
                foreach (int degree in Major)
                {
                    int p = (k + degree) % 12;
                    score += .65 * melody[i][p] + reliability[i] * beats[i][p];
                }
                if (chordScores != null)
                    for (int c = 0; c < Vocabulary.Length; c++)
                        if (diatonic[k][c])
                            score += .4 * chordScores[i][c];
            }
            return score;
        }, (_, a, b) => a == b ? 0 : -2.8);
        return path.Select(k => key < 12 ? k : 12 + (k + 9) % 12).ToArray();
    }

    internal int KeyAt(int key, int bar) => detectedKey == key ? localKeys[bar] : key;

    internal double EvidenceAt(int bar) => reliability[offsets[bar]..offsets[bar + 1]].Average();

    private static int[] Scale(int key) => key < 12 ? Major : Minor;

    internal string Infer(int key)
    {
        var decoded = transcription != null && transcription.All(chord => chord.HasValue)
            ? transcription.Select(chord => chord!.Value).ToArray()
            : Decode(key);
        inferred = Bars.Select((bar, i) =>
        {
            var group = decoded[offsets[i]..offsets[i + 1]];
            for (int step = group.Length; step > 1; step--)
                if (group.Length % step == 0 && group.Select((c, j) => c == group[j / step * step]).All(x => x))
                    return group.Where((_, j) => j % step == 0).ToArray();
            return group;
        }).ToArray();
        return string.Join(" | ", inferred.Select(group => string.Join(" ", group)));
    }

    private Chord[] Decode(int key)
    {
        // Uniform change costs let every state share the best switch predecessor.
        // This keeps Viterbi decoding linear in the size of the chord vocabulary.
        var scores = new double[Vocabulary.Length];
        var parents = new int[beats.Length][];
        for (int b = 0; b < Bars.Length; b++)
        {
            int local = KeyAt(key, b);
            var scale = Scale(local);
            var outside = Tones.Select(tones => tones.Count(p => !scale.Contains((p - local + 24) % 12))).ToArray();
            for (int slot = 0; slot < Bars[b].Slots; slot++)
            {
                int i = offsets[b] + slot;
                int best = Array.IndexOf(scores, scores.Max());
                double changeCost = slot == 0 ? 1.25 : 1.8;
                double change = scores[best] - changeCost;
                parents[i] = new int[scores.Length];
                for (int c = 0; c < scores.Length; c++)
                {
                    bool stay = scores[c] >= change;
                    parents[i][c] = stay ? c : best;
                    double trust = reliability[i];
                    double logEvidence = Math.Log(.001 + chordScores![i][c]);
                    double leadFit = Tones[c].Sum(p => melody[i][p]);
                    double melodicFit = Tones[c].Sum(p => melodicHarmony[i][p]);
                    // The selected track can spell a chord over several notes.
                    // Restrict this weaker cue to triads so a sparse melody does
                    // not invent unsupported sevenths or altered extensions.
                    double melodicEvidence = Vocabulary[c].Quality is "" or "m" or "dim"
                        ? 1.2 * melodicFit : .35 * melodicFit;
                    double prior = Vocabulary[c].Quality is "" or "m" ? .55 : 0;
                    scores[c] = (stay ? scores[c] : change) + trust * logEvidence
                        + (1 - trust) * (leadFit + melodicEvidence + prior)
                        - (.12 + .45 * (1 - trust)) * outside[c];
                }
            }
        }
        var decoded = new Chord[beats.Length];
        int state = Array.IndexOf(scores, scores.Max());
        for (int i = decoded.Length - 1; i >= 0; i--)
        {
            decoded[i] = transcription?[i] ?? Vocabulary[state];
            state = parents[i][state];
        }
        return decoded;
    }

    private static double[] Normalize(double[] row)
    {
        double sum = row.Sum();
        return sum == 0 ? row : row.Select(value => value / sum).ToArray();
    }

    internal Chord[][] Parse(string progression)
    {
        var groups = progression.Split('|').Select(group => group
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(Chord.Parse).ToArray()).ToArray();
        if (groups.Any(group => group.Length == 0))
            throw new FormatException("|");
        return groups;
    }

    private int BarIndex(long tick)
    {
        int index = Array.BinarySearch(Bars, new Bar(tick, 0, 0, 0),
            Comparer<Bar>.Create((a, b) => a.Start.CompareTo(b.Start)));
        return index < 0 ? ~index - 1 : index;
    }

    internal Chord At(Chord[][] groups, long tick)
    {
        int index = BarIndex(tick);
        var bar = Bars[index];
        var symbols = groups[index % groups.Length];
        int position = (int)((tick - bar.Start) * symbols.Length / (bar.End - bar.Start));
        return symbols[Math.Min(position, symbols.Length - 1)];
    }

    internal Dictionary<long, int> Counterline(Chord[][] progression, int[] pitches, bool above, int key)
    {
        var result = new Dictionary<long, int>();
        var boundaries = Bars.SelectMany((bar, i) =>
        {
            int count = progression[i % progression.Length].Length;
            return Enumerable.Range(0, count).Select(j => bar.Start + (bar.End - bar.Start) * j / count);
        }).ToArray();
        for (int i = 0; i < Notes.Length; i++)
        {
            var note = Notes[i];
            int pitch = pitches[i];
            long start = note.Start;
            foreach (long tick in boundaries)
            {
                if (pitch < 0 || tick < start + 720 || tick > note.End - 720)
                    continue;
                var chord = At(progression, tick);
                if (chord.Contains(pitch) || chord == At(progression, tick - 1) ||
                    chord != At(progression, tick + 479))
                    continue;
                int local = KeyAt(key, BarIndex(tick));
                var options = CounterIntervals.Select(d => note.Pitch + (above ? d : -d))
                    .Where(p => p is >= 0 and <= 127 && chord.Contains(p)
                        && Math.Abs(p - pitch) <= 2 && conflicts[i][p % 12] < .25
                        && (!IsGlide(i) || Diatonic(p, local)));
                int next = options.OrderBy(p => Math.Abs(p - pitch)).FirstOrDefault(pitch);
                if (next == pitch || (i + 1 < Notes.Length && pitches[i + 1] >= 0 &&
                    Math.Abs(next - pitches[i + 1]) > Math.Abs(pitch - pitches[i + 1])))
                    continue;
                result[tick] = next;
                break;
            }
        }
        return result;
    }

    private readonly record struct Context(Chord Chord, int Bar, int Slot, int Half, double Fraction, double Trust, bool Manual);

    // Intersect the whole sung note with both the beat grid and user-entered chord changes.
    private Context[] Contexts(LeadNote note, Chord[][] progression)
    {
        var result = new List<Context>();
        for (int b = BarIndex(note.Start); b < Bars.Length && Bars[b].Start < note.End; b++)
        {
            var bar = Bars[b];
            var group = progression[b % progression.Length];
            bool manual = inferred == null || !group.SequenceEqual(inferred[b]);
            long length = bar.End - bar.Start;
            for (int j = 0; j < bar.Slots; j++)
            {
                int slot = offsets[b] + j;
                long from = Math.Max(note.Start, bar.Tick(j));
                long to = Math.Min(note.End, bar.Tick(j + 1));
                while (from < to)
                {
                    int k = (int)((from - bar.Start) * group.Length / length);
                    long next = Math.Min(to, bar.Start + (length * (k + 1) + group.Length - 1) / group.Length);
                    long middle = (bar.Tick(j) + bar.Tick(j + 1)) / 2;
                    int half = 2 * slot + (from < middle ? 0 : 1);
                    if (upper != null && from < middle)
                        next = Math.Min(next, middle);
                    double fraction = (double)(next - from) / (note.End - note.Start);
                    result.Add(new Context(group[k], b, slot, half, fraction, manual ? 1 : reliability[slot], manual));
                    from = next;
                }
            }
        }
        return result.ToArray();
    }

    private static bool Connected(LeadNote a, LeadNote b) =>
        b.Start - a.End is >= -30 and <= 40 && Math.Abs(a.Pitch - b.Pitch) <= 4;

    private bool IsGlide(int index)
    {
        var n = Notes[index];
        bool before = index > 0 && Connected(Notes[index - 1], n);
        bool after = index + 1 < Notes.Length && Connected(n, Notes[index + 1]);
        return n.Lyric == "-" || ((before || after) && (n.End - n.Start <= 120 ||
            (after && Notes[index + 1].Lyric == "-" && n.End - n.Start <= 240)));
    }

    // Treat a short chromatic pickup and its sustained target as one gesture.
    // Prefer a diatonic third at the target even when it colors the current chord.
    private bool SlideLanding(int i, int key)
    {
        if (i == 0)
            return false;
        var pickup = Notes[i - 1];
        var target = Notes[i];
        return Connected(pickup, target) && target.End - target.Start >= 240 &&
            pickup.End - pickup.Start <= 160 && Math.Abs(target.Pitch - pickup.Pitch) is 1 or 2 &&
            (target.Lyric == "-" || !Diatonic(pickup.Pitch, key)) && Diatonic(target.Pitch, key);
    }

    private bool SupportsAlteration(Context[] rows, int pitch)
    {
        double support = 0;
        foreach (var row in rows)
        {
            if (!row.Chord.Contains(pitch))
                continue;
            if (row.Manual || (row.Trust >= .55 &&
                (beats[row.Slot][pitch % 12] >= .1 || upper?[row.Half][pitch % 12] >= .15)))
                support += row.Fraction;
        }
        return support >= .5;
    }

    private static bool Diatonic(int pitch, int key) =>
        Scale(key).Contains((pitch - key + 24) % 12);

    private (int Pitch, double Strength) ProminentTone(Context[] rows)
    {
        if (upper == null)
            return (-1, 0);
        var profile = new double[12];
        foreach (var row in rows)
            if (!row.Manual)
                for (int p = 0; p < 12; p++)
                    profile[p] += row.Fraction * upper[row.Half][p];
        int peak = Array.IndexOf(profile, profile.Max());
        double second = 0;
        for (int p = 0; p < 12; p++)
            if (p != peak)
                second = Math.Max(second, profile[p]);
        double strength = Math.Clamp((profile[peak] - Math.Max(.18, second)) * 5, 0, 1);
        return (peak, strength);
    }

    private static int Family(int distance) => distance switch
    {
        3 or 4 => 0, 5 => 1, 7 => 2, 8 or 9 => 3, _ => -1
    };

    // Arrange each part against the already chosen voices. The DP inside Arrange
    // optimizes each entire phrase; the extra spacing term couples the parts.
    internal int[][] ArrangeVoices(int key, Chord[][] progression, int count, int preferredStyle,
        int rhythmMode, bool firstAbove, int minPitch = 0, int maxPitch = 127,
        int[]? previous = null, bool[]? locked = null, HarmonyStyle? profile = null)
    {
        if (count < 1 || count > 16 || preferredStyle is < 0 or > 1 || rhythmMode is < 0 or > 2 ||
            minPitch < 0 || maxPitch > 127 || minPitch > maxPitch)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (locked != null && (locked.Length != Notes.Length || previous?.Length != Notes.Length))
            throw new ArgumentException("Locked notes require a matching previous line.");
        if (locked != null && Enumerable.Range(0, Notes.Length).Any(index => locked[index] &&
            previous![index] >= 0 && (previous[index] < minPitch || previous[index] > maxPitch)))
            throw new ArgumentException("A locked pitch is outside the selected voice range.");
        var voices = new int[count][];
        for (int v = 0; v < count; v++)
        {
            int style = rhythmMode switch { 0 => 0, 2 => 1, _ => v % 2 == 0 ? preferredStyle : 1 - preferredStyle };
            bool above = v % 2 == 0 ? firstAbove : !firstAbove;
            voices[v] = Arrange(key, progression, style, above, v == 0 ? previous : null,
                v == 0 ? locked ?? new bool[Notes.Length] : new bool[Notes.Length],
                v, voices[..v], minPitch, maxPitch, profile);
        }
        return voices;
    }

    internal int[] Arrange(int key, Chord[][] progression, int style, bool above, int[]? previous, bool[] locked,
        int voiceIndex = 0, int[][]? otherVoices = null, int minPitch = 0, int maxPitch = 127,
        HarmonyStyle? profile = null)
    {
        profile ??= HarmonyStyle.Neutral;
        var result = Enumerable.Repeat(-1, Notes.Length).ToArray();
        int start = 0;
        while (start < Notes.Length)
        {
            int end = start + 1;
            while (end < Notes.Length && Notes[end].Start - Notes[end - 1].End < 480)
                end++;
            int first = start;
            if (style == 1 && Notes[end - 1].End - Notes[start].Start > 1920)
            {
                long entry = Notes[start].Start + Math.Min(960, (Notes[end - 1].End - Notes[start].Start) / 4);
                while (first < end - 1 && Notes[first].Start < entry)
                    first++;
                int entryIndex = first;
                while (first < end && Notes[first].Lyric == "-")
                    first++;
                if (first == end)
                {
                    first = entryIndex;
                    while (first > start && Notes[first].Lyric == "-")
                        first--;
                }
            }
            var indices = Enumerable.Range(start, end - start)
                .Where(i => locked[i] ? previous![i] >= 0 : i >= first).ToArray();
            var contexts = indices.Select(i => Contexts(Notes[i], progression)).ToArray();
            var chords = contexts.Select(rows => rows.GroupBy(r => r.Chord)
                .OrderByDescending(g => g.Sum(r => r.Fraction)).First().Key).ToArray();
            var glides = indices.Select(IsGlide).ToArray();
            var landings = indices.Select(i => SlideLanding(i, KeyAt(key, BarIndex(Notes[i].Start)))).ToArray();
            var prominent = contexts.Select(ProminentTone).ToArray();
            var choices = indices.Select((i, position) =>
            {
                if (locked[i])
                    return new[] { previous![i] };
                int lead = Notes[i].Pitch;
                var intervals = style == 1 ? CounterIntervals : CloseIntervals;
                // Give later parts separate registers while retaining the original
                // candidate set for the first part.
                int octave = voiceIndex / 2 * 12;
                var candidates = intervals.Select(d => lead + (above ? d + octave : -d - octave))
                    .Where(p => p >= minPitch && p <= maxPitch && p is >= 0 and <= 127).ToArray();
                if (candidates.Length == 0)
                    candidates = Enumerable.Range(Math.Max(0, minPitch), Math.Max(0, Math.Min(127, maxPitch) - Math.Max(0, minPitch) + 1))
                        .Where(p => above ? p > lead : p < lead)
                        .OrderBy(p => Math.Abs(Math.Abs(p - lead) - (4 + octave))).Take(8).ToArray();
                if (otherVoices != null && candidates.Length > 0)
                {
                    var separated = candidates.Where(p => otherVoices.All(line => line[i] < 0 ||
                        Math.Abs(line[i] - p) >= 3)).ToArray();
                    if (separated.Length > 0)
                        candidates = separated;
                }
                // If a clean voicing exists, learned preferences must never override
                // a persistent semitone collision with another audible singer.
                var clean = candidates.Where(p => conflicts[i][p % 12] < .25).ToArray();
                if (clean.Length > 0)
                    candidates = clean;
                int local = KeyAt(key, BarIndex(Notes[i].Start));
                var tonal = candidates.Where(p => Diatonic(p, local) ||
                    (!glides[position] && SupportsAlteration(contexts[position], p))).ToArray();
                if (tonal.Length > 0)
                    candidates = tonal;
                // A sustained chord tone may form a temporary second as the lead
                // approaches it. Only allow this as a continuation, never as an attack.
                int pedal = lead + (above ? 2 : -2);
                if (style == 1 && candidates.Length > 0 && position > 0 && indices[position - 1] == i - 1 &&
                    pedal is >= 0 and <= 127 && Diatonic(pedal, local) && conflicts[i][pedal % 12] < .25 &&
                    chords[position].Contains(pedal) && chords[position - 1].Contains(pedal) &&
                    contexts[position].Any(row => row.Trust >= .55))
                    candidates = candidates.Append(pedal).ToArray();
                return candidates.Length == 0 ? new[] { Math.Clamp(lead + (above ? 4 : -4),
                    Math.Max(0, minPitch), Math.Min(127, maxPitch)) } : candidates;
            }).ToArray();
            int[] pitches = BestPath(choices, (i, pitch) =>
            {
                var note = Notes[indices[i]];
                int distance = Math.Abs(pitch - note.Pitch);
                int relativeDistance = Math.Max(0, distance - voiceIndex / 2 * 12);
                bool third = relativeDistance is 3 or 4;
                int index = indices[i];
                bool sameBefore = index > start && Notes[index - 1].Pitch == note.Pitch;
                bool sameAfter = index + 1 < end && Notes[index + 1].Pitch == note.Pitch;
                bool repeated = sameBefore || sameAfter;
                bool repeatedRun = (sameBefore && sameAfter) ||
                    (sameBefore && index - 2 >= start && Notes[index - 2].Pitch == note.Pitch) ||
                    (sameAfter && index + 2 < end && Notes[index + 2].Pitch == note.Pitch);
                bool sustained = repeated || note.End - note.Start >= 360;
                bool accent = sustained || (i == indices.Length - 1 && note.End - note.Start >= 300);
                int family = Family(relativeDistance);
                double score = relativeDistance == 2 ? .5 : family < 0 ? -4 : third ? 2 : relativeDistance is 5 or 7 ? 1.5 : 0;
                if (third)
                    score += profile.ThirdBias;
                score -= 16 * Math.Min(1, conflicts[index][pitch % 12]);
                if (otherVoices != null)
                    foreach (var line in otherVoices)
                        if (line[index] >= 0)
                        {
                            int spacing = Math.Abs(pitch - line[index]);
                            score -= spacing == 0 ? 24 : spacing < 3 ? 12 : spacing < 5 ? 3 : 0;
                        }
                if (!glides[i] && prominent[i].Pitch == pitch % 12 && chords[i].Contains(pitch))
                    score += 2 * prominent[i].Strength;
                foreach (var row in contexts[i])
                {
                    int local = KeyAt(key, row.Bar);
                    bool inScale = Diatonic(pitch, local);
                    var chord = row.Chord;
                    bool tone = chord.Contains(pitch);
                    var evidence = beats[row.Slot];
                    double support = evidence[pitch % 12];
                    double clash = hasAudio[row.Slot]
                        ? Math.Max(evidence[(pitch + 11) % 12], evidence[(pitch + 1) % 12]) : 0;
                    // With no backing, let the learned contour and scale influence longer
                    // notes but keep a stronger third prior on quick passing tones.
                    double confidence = Math.Max(reliability[row.Slot], accent ? .42 : .18);
                    bool close = style == 0 && !row.Manual;
                    if (family >= 0)
                    {
                        double preference = HarmonyModel.Score(Notes, index, local, chord, above, family, row.Trust, style);
                        // Close harmony retains the singer's contour. The secondary line
                        // has more scope to follow the learned interval distribution.
                        double influence = row.Manual ? .4 : style == 0 ? 1.15 : 1.65;
                        score += row.Fraction * (confidence * preference * influence +
                            (third && style == 0 ? (close ? 2.4 : 3 * (1 - confidence)) : 0));
                    }
                    double strength = style == 1 ? 4.5 : accent ? 5 : 1.6;
                    // In close harmony, thirds carry the melody. Leave greater harmonic
                    // freedom to the secondary voice so it can hold common tones.
                    if (close)
                        strength *= .33;
                    bool landing = landings[i] && !row.Manual;
                    if (glides[i] && (!sustained || landing))
                        strength *= .45;
                    if (style == 0 && landing && third && inScale)
                        score += row.Fraction * 4;
                    if (row.Trust == 1 && reliability[row.Slot] == 0 && accent)
                        strength = 7;
                    double fit = tone ? strength : 0;
                    fit += tone ? profile.ChordBias : -profile.DissonancePenalty;
                    // A weak upper neighbour of a prominent bass creates a flat ninth,
                    // even when the key alone would favour a diatonic third.
                    int below = (pitch + 11) % 12;
                    if (!row.Manual && !landing && !tone && hasAudio[row.Slot] &&
                        bass[row.Slot][below] > .35 && evidence[below] > .15 &&
                        support < .12 && upper?[row.Half][pitch % 12] is not >= .18)
                        score -= row.Fraction * Math.Min(9, 45 * (evidence[below] - support));
                    // The bass may change before the inferred chord. A fourth
                    // above a sustained bass can be supported by doubling that bass.
                    if (!above && distance == 5 && inScale && !row.Manual && !glides[i] &&
                        hasAudio[row.Slot] && row.Slot > 0 && hasAudio[row.Slot - 1] &&
                        support >= .16 && bass[row.Slot][pitch % 12] >= .25 &&
                        bass[row.Slot - 1][pitch % 12] >= .25 && !tone)
                        score += row.Fraction * Math.Min(12, 60 * support);
                    // On repeated suspensions, compare the root with the added ninth
                    // directly. A squarely diatonic third can still mask the bass.
                    if (!above && repeatedRun && !row.Manual && !glides[i] && hasAudio[row.Slot] &&
                        (note.Pitch - chord.Root + 12) % 12 == 5 && pitch % 12 == chord.Root && inScale)
                    {
                        double rootAdvantage = support - evidence[(chord.Root + 2) % 12];
                        score += row.Fraction * Math.Clamp(rootAdvantage * 50, 0, 7);
                    }
                    // A repeated ninth over a major triad is a sustained tension.
                    // Prefer the diatonic sixth underneath it to introducing an
                    // unconfirmed dominant seventh, especially on repeated syllables.
                    if (!above && repeated && chord.Quality == "" &&
                        (note.Pitch - chord.Root + 12) % 12 == 2 && hasAudio[row.Slot])
                    {
                        if (distance == 5 && inScale)
                            fit += style == 1 && !row.Manual && bass[row.Slot][chord.Root] > .35 ? 10 : 5;
                        if (distance == 4 && support < .15)
                            fit -= 3;
                    }
                    if (close && !landing && support < .06 && hasAudio[row.Slot] &&
                        evidence[(pitch + 1) % 12] + evidence[(pitch + 11) % 12] > .24)
                        score -= row.Fraction * 9;
                    if (!tone && (chord.Contains(pitch + 1) || chord.Contains(pitch - 1)))
                        fit -= landing ? 1 : close ? 1.2 : accent ? 5 : 1.5 + 2 * reliability[row.Slot];
                    if (style == 1 && pitch % 12 == chord.Root)
                        fit += .6;
                    if (clash > .18 && support < .08)
                        fit -= Math.Min(5, (clash - support) * 14);
                    if (!row.Manual && upper != null)
                    {
                        var detail = upper[row.Half];
                        double same = detail[pitch % 12];
                        double adjacent = Math.Max(detail[(pitch + 1) % 12], detail[(pitch + 11) % 12]);
                        double risk = Math.Max(0, adjacent - same - .1);
                        double localFit = Math.Min(close ? .65 : 1.6, same * 5) - Math.Min(6, risk * 18);
                        if (!landing && clash > .18 && support < .06)
                            localFit -= Math.Min(5, 16 * (clash - support));
                        score += row.Fraction * localFit;
                    }
                    // Don't manufacture chromatic passing tones just to keep an exact semitone offset.
                    if (!inScale)
                        score -= row.Fraction * (tone ? 9 * (1 - row.Trust) : 12);
                    score += row.Fraction * (row.Trust * fit +
                        reliability[row.Slot] * Math.Clamp((support - clash) * 3, -1, 1));
                }
                return score;
            }, (i, a, b) =>
            {
                int movement = b - a;
                if (style == 1 && !locked[indices[i]] && movement != 0 &&
                    Math.Abs(b - Notes[indices[i]].Pitch) == 2)
                    return double.NegativeInfinity;
                int lead = Notes[indices[i]].Pitch - Notes[indices[i - 1]].Pitch;
                int leap = Math.Abs(movement);
                int span = Math.Abs(lead);
                bool sameChord = chords[i] == chords[i - 1];
                double score = -.25 * leap - 1.6 * Math.Max(0, leap - Math.Max(3, span));
                score += movement == 0 ? profile.HoldBias : 0;
                score -= profile.LeapPenalty * Math.Max(0, leap - 3);
                // Moving perfect fifths/octaves in parallel obscure two independent
                // voices. A held common tone is fine and does not incur this cost.
                int beforeInterval = Math.Abs(a - Notes[indices[i - 1]].Pitch) % 12;
                int afterInterval = Math.Abs(b - Notes[indices[i]].Pitch) % 12;
                if (movement != 0 && lead * movement > 0 &&
                    beforeInterval == afterInterval && beforeInterval is 0 or 7)
                    score -= 3.5;
                bool glide = (glides[i] || glides[i - 1]) &&
                    Connected(Notes[indices[i - 1]], Notes[indices[i]]);
                if (!glide)
                    score += HarmonyModel.Transition(style, lead, movement) * (style == 0 && leap > 4 ? .25 : 1);
                if (glide)
                {
                    // Keep a short pickup connected to its destination. Holding is
                    // preferable to an octave flip or a zigzag on a chromatic slide.
                    score -= 7 * Math.Max(0, leap - Math.Max(2, span));
                    if (lead * movement < 0)
                        score -= 5;
                    if (landings[i] && lead * movement > 0 && leap <= 2)
                    {
                        score += style == 0 ? 5 : 7;
                        if (style == 0 && Math.Abs(Notes[indices[i]].Pitch - b) is 3 or 4)
                            score += 4;
                    }
                }
                // At a change of harmony the outgoing fifth can become an added
                // ninth. Allow it to anticipate a clear arrival in the next beat.
                if (!glide && !above && movement == lead && movement == -5 &&
                    a % 12 == chords[i - 1].Root && chords[i - 1].Contains(b) &&
                    (b + 12 - chords[i].Root) % 12 == 2 &&
                    contexts[i - 1].All(r => !r.Manual) && contexts[i].All(r => !r.Manual))
                {
                    int slot = contexts[i][0].Slot;
                    if (slot > 0 && contexts[i - 1][^1].Slot == slot - 1 && slot + 1 < beats.Length &&
                        hasAudio[slot - 1] && hasAudio[slot] && hasAudio[slot + 1] &&
                        beats[slot + 1][b % 12] >= .2 &&
                        Math.Max(beats[slot][(b + 1) % 12], beats[slot][(b + 11) % 12]) < .18 &&
                        (beats[slot - 1][b % 12] >= .1 || upper?[slot * 2 - 1][b % 12] >= .1))
                    {
                        // Counterpoint otherwise penalizes both the leap and the non-triad tone.
                        score += Math.Min(1, beats[slot + 1][b % 12] / .3) * (style == 1 ? 19 : 10);
                    }
                }
                var prior = prominent[i - 1];
                var current = prominent[i];
                int motion = (current.Pitch - prior.Pitch + 18) % 12 - 6;
                double tracking = !glide && Math.Abs(motion) is >= 1 and <= 4 &&
                    chords[i - 1].Contains(prior.Pitch) && chords[i].Contains(current.Pitch)
                    ? Math.Min(prior.Strength, current.Strength) : 0;
                if (tracking > 0 && leap <= 4)
                {
                    score += tracking * (movement * motion > 0 ? 2 : movement * motion < 0 ? -1 : 0);
                    if (lead == 0 && a % 12 == prior.Pitch && b % 12 == current.Pitch)
                        score += tracking * 7;
                }
                if (style == 0)
                    score -= .9 * Math.Max(0, leap - 5);
                if (lead == 0 && movement != 0)
                {
                    score -= sameChord ? 8 * (1 - tracking) : 1;
                }
                if (style == 1)
                {
                    score -= Math.Max(0, leap - 4) * 1.2;
                    score += movement == 0 ? 1.8 : movement * lead < 0 && leap <= 3 ? .6 : 0;
                    if (!glide && movement != 0 && sameChord && Notes[indices[i]].Start % 480 != 0)
                        score -= .8;
                }
                else
                {
                    // Preserve direction and turning points, allowing the major/minor third to alternate.
                    double follow = lead == 0 ? 1 - tracking : 1;
                    score -= .62 * follow * Math.Max(0, Math.Abs(movement - lead) - 1);
                    if (lead * movement < 0)
                        score -= 4;
                    if (lead != 0 && movement == 0)
                        score -= glide ? .35 : 1.8;
                    int before = Math.Abs(a - Notes[indices[i - 1]].Pitch);
                    int after = Math.Abs(b - Notes[indices[i]].Pitch);
                    if (Family(before) == Family(after))
                        score += .8;
                    // Repeated parallel fourths/fifths mask the chord's defining third.
                    if (movement != 0 && sameChord && before == after && after is 5 or 7)
                        score -= 2.4;
                    if (before is 3 or 4 && after is 3 or 4 && movement * lead > 0)
                        score += .85;
                    if (after is 3 or 4 && chords[i].Contains(b))
                        score += .6;
                    if (Math.Abs(movement) <= 2 && !chords[i - 1].Contains(a) && chords[i].Contains(b))
                        score += .65;
                }
                return score;
            }, (i, a, b, c) =>
            {
                int firstStep = b - a;
                int secondStep = c - b;
                if (firstStep * secondStep >= 0)
                    return 0;
                int leadA = Notes[indices[i - 2]].Pitch;
                int leadB = Notes[indices[i - 1]].Pitch;
                int leadC = Notes[indices[i]].Pitch;
                if ((leadB - leadA) * (leadC - leadB) < 0)
                {
                    int excess = Math.Min(Math.Abs(firstStep), Math.Abs(secondStep))
                        - Math.Min(Math.Abs(leadB - leadA), Math.Abs(leadC - leadB));
                    return -Math.Max(0, excess - 1) * 2;
                }
                return -4 - Math.Min(Math.Abs(firstStep), Math.Abs(secondStep)) * 2;
            });
            for (int i = 0; i < indices.Length; i++)
                result[indices[i]] = pitches[i];
            start = end;
        }
        return result;
    }

    private static int[] VoicePath(int[][] choices, Func<int, int, double> value,
        Func<int, int, int, double> transition, Func<int, int, int, int, double> contour)
    {
        var parents = new int[choices.Length][,];
        var scores = new double[1, choices[0].Length];
        for (int i = 0; i < choices[0].Length; i++)
            scores[0, i] = value(0, choices[0][i]);
        for (int i = 1; i < choices.Length; i++)
        {
            var previous = choices[i - 1];
            var current = choices[i];
            var next = new double[previous.Length, current.Length];
            parents[i] = new int[previous.Length, current.Length];
            for (int c = 0; c < current.Length; c++)
            {
                double noteScore = value(i, current[c]);
                for (int b = 0; b < previous.Length; b++)
                {
                    double best = double.NegativeInfinity;
                    for (int a = 0; a < scores.GetLength(0); a++)
                    {
                        double candidate = scores[a, b];
                        if (i > 1)
                            candidate += contour(i, choices[i - 2][a], previous[b], current[c]);
                        if (candidate > best)
                        {
                            best = candidate;
                            parents[i][b, c] = a;
                        }
                    }
                    next[b, c] = best + noteScore + transition(i, previous[b], current[c]);
                }
            }
            scores = next;
        }
        int left = 0, right = 0;
        for (int a = 0; a < scores.GetLength(0); a++)
            for (int b = 0; b < scores.GetLength(1); b++)
                if (scores[a, b] > scores[left, right])
                    (left, right) = (a, b);
        var path = new int[choices.Length];
        for (int i = path.Length - 1; i > 0; i--)
        {
            path[i] = choices[i][right];
            (left, right) = (parents[i][left, right], left);
        }
        path[0] = choices[0][right];
        return path;
    }

    private static int[] BestPath(int[][] choices, Func<int, int, double> value, Func<int, int, int, double> transition,
        Func<int, int, int, int, double>? contour = null)
    {
        if (choices.Length == 0)
            return Array.Empty<int>();
        if (contour != null && choices.Length > 1)
            return VoicePath(choices, value, transition, contour);
        var parents = new int[choices.Length][];
        var scores = choices[0].Select(p => value(0, p)).ToArray();
        for (int i = 1; i < choices.Length; i++)
        {
            parents[i] = new int[choices[i].Length];
            var next = new double[choices[i].Length];
            for (int j = 0; j < next.Length; j++)
            {
                double best = double.NegativeInfinity;
                for (int k = 0; k < scores.Length; k++)
                {
                    double score = scores[k] + transition(i, choices[i - 1][k], choices[i][j]);
                    if (score > best)
                    {
                        best = score;
                        parents[i][j] = k;
                    }
                }
                next[j] = best + value(i, choices[i][j]);
            }
            scores = next;
        }
        var path = new int[choices.Length];
        int index = Array.IndexOf(scores, scores.Max());
        for (int i = path.Length - 1; i >= 0; i--)
        {
            path[i] = choices[i][index];
            if (i > 0)
                index = parents[i][index];
        }
        return path;
    }
}
