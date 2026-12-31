using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VOCALOIDPatcher.Jobs;

internal static class HarmonyPreview
{
    private const int Rate = 24000;

    internal static MemoryStream Render(LeadNote[] lead, int[] harmony, Dictionary<long, int> continuations,
        Func<long, double> time, Backing? backing = null) =>
        Render(lead, new[] { harmony }, new[] { continuations }, time, backing);

    internal static MemoryStream Render(LeadNote[] lead, int[][] harmonies, Dictionary<long, int>[] continuations,
        Func<long, double> time, Backing? backing = null)
    {
        double origin = time(lead[0].Start);
        double duration = Math.Min(30, time(lead.Max(n => n.End)) - origin);
        var samples = new float[(int)(duration * Rate)];
        var changes = continuations.Select(events => events.OrderBy(pair => pair.Key).ToArray()).ToArray();
        if (backing != null)
            BackingAnalysis.MixPreview(backing, origin, Rate, samples);
        for (int i = 0; i < lead.Length; i++)
        {
            var note = lead[i];
            double start = time(note.Start) - origin;
            if (start >= duration)
                break;
            double end = time(note.End) - origin;
            Add(samples, start, end, note.Pitch, true);
            for (int voice = 0; voice < harmonies.Length; voice++)
            {
                int pitch = harmonies[voice][i];
                if (pitch < 0)
                    continue;
                double segmentStart = start;
                foreach (var (tick, next) in changes[voice])
                {
                    if (tick <= note.Start || tick >= note.End)
                        continue;
                    double change = time(tick) - origin;
                    Add(samples, segmentStart, change, pitch, false);
                    pitch = next;
                    segmentStart = change;
                }
                Add(samples, segmentStart, end, pitch, false);
            }
        }

        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        writer.Write("RIFF"u8);
        writer.Write(36 + samples.Length * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(Rate);
        writer.Write(Rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(samples.Length * 2);
        for (int i = 0; i < samples.Length; i++)
        {
            double fade = Math.Min(1, (samples.Length - i) / (Rate * .04));
            writer.Write((short)(Math.Tanh(samples[i]) * fade * short.MaxValue));
        }
        stream.Position = 0;
        return stream;
    }

    private static void Add(float[] samples, double start, double end, int pitch, bool lead)
    {
        int first = Math.Max(0, (int)(start * Rate));
        int last = Math.Min(samples.Length, (int)(end * Rate));
        double frequency = 440 * Math.Pow(2, (pitch - 69) / 12.0);
        double step = 2 * Math.PI * frequency / Rate;
        for (int i = first; i < last; i++)
        {
            double t = (double)(i - first) / Rate;
            double envelope = Math.Min(1, Math.Min(t / .012, (last - i) / (Rate * .035)));
            double phase = (i - first) * step;
            double tone = Math.Sin(phase) + .24 * Math.Sin(phase * 2) + .08 * Math.Sin(phase * 3);
            samples[i] += (float)(tone * envelope * (lead ? .32 : .25));
        }
    }
}
