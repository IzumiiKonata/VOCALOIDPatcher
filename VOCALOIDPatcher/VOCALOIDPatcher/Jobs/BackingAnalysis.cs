using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using VOCALOIDPatcher.Utils.Audio;

namespace VOCALOIDPatcher.Jobs;

internal record Backing(string Path, double Origin, double Begin, double End, string Name);
internal record Analysis(double[][] Chroma, double[][] Beats, double[][] Bass, double Bpm, double FirstBeat,
    double[][]? Upper = null, string?[]? Chordino = null);
internal record AnalysisRequest(Backing Audio, Bar[] Bars);

internal static class BackingAnalysis
{
    private const int Size = 4096;
    private const int Hop = 512;

    // A shorter window centered on the same instant resolves changes inside a beat.
    // Keep bass and chord recognition on the longer window for frequency resolution.
    private sealed class UpperSpectrum
    {
        private const int Window = Size / 2;
        private readonly SimpleFft fft = new(Window);
        private readonly float[] input = new float[Window];
        private readonly float[] bins = new float[Window / 2];
        private readonly double[] energy = new double[12];

        internal void Add(float[] samples, double binWidth, double tuning, double[] row)
        {
            Array.Copy(samples, (Size - Window) / 2, input, 0, Window);
            fft.MagnitudeSpectrum(input, bins);
            Array.Clear(energy);
            int first = (int)Math.Ceiling(165 / binWidth);
            int last = Math.Min(bins.Length - 2, (int)(1400 / binWidth));
            for (int i = first; i <= last; i++)
            {
                double peak = bins[i], left = bins[i - 1], right = bins[i + 1];
                if (peak < .01 || peak <= left || peak <= right)
                    continue;
                double offset = .5 * (right - left) / (2 * peak - left - right);
                double pitch = 69 + 12 * Math.Log2((i + offset) * binWidth / 440) - tuning;
                int nearest = (int)Math.Round(pitch);
                double weight = peak * Math.Exp(-8 * Math.Pow(pitch - nearest, 2));
                energy[nearest % 12] += weight;
            }
            double total = energy.Sum();
            if (total <= 0)
                return;
            for (int p = 0; p < 12; p++)
                row[p] += energy[p] / total;
        }
    }

    private readonly record struct Wave(int Format, int Channels, int Rate, int Bits, int Stride, long End)
    {
        internal float Sample(byte[] data, int offset)
        {
            float sum = 0;
            for (int channel = 0; channel < Channels; channel++, offset += Bits / 8)
                sum += Format == 3 ? BitConverter.ToSingle(data, offset) : Bits switch
                {
                    8 => (data[offset] - 128) / 128f,
                    16 => BitConverter.ToInt16(data, offset) / 32768f,
                    24 => (data[offset] | data[offset + 1] << 8 | (sbyte)data[offset + 2] << 16) / 8388608f,
                    _ => BitConverter.ToInt32(data, offset) / 2147483648f
                };
            return float.IsFinite(sum) ? sum / Channels : 0;
        }
    }

    private static Wave Header(FileStream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        if (reader.ReadUInt32() != 0x46464952 || reader.ReadUInt32() < 4 || reader.ReadUInt32() != 0x45564157)
            throw new InvalidDataException("WAV");
        int format = 0, channels = 0, rate = 0, bits = 0, stride = 0;
        long dataEnd = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            uint id = reader.ReadUInt32();
            uint length = reader.ReadUInt32();
            long next = stream.Position + length + (length & 1);
            if (id == 0x20746d66 && length >= 16)
            {
                format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                rate = reader.ReadInt32();
                reader.ReadInt32();
                stride = reader.ReadUInt16();
                bits = reader.ReadUInt16();
                if (format == 65534 && length >= 40)
                {
                    stream.Position += 8;
                    format = reader.ReadUInt16();
                }
            }
            else if (id == 0x61746164)
            {
                dataEnd = Math.Min(stream.Length, stream.Position + length);
                break;
            }
            stream.Position = next;
        }
        if (channels is < 1 or > 32 || rate is < 8000 or > 384000 || stride != channels * bits / 8 ||
            !(format == 1 && bits is 8 or 16 or 24 or 32 || format == 3 && bits == 32) || dataEnd == 0)
            throw new InvalidDataException("PCM / float WAV");

        return new Wave(format, channels, rate, bits, stride, dataEnd);
    }

    internal static void MixPreview(Backing backing, double origin, int outputRate, float[] samples)
    {
        using var stream = new FileStream(backing.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var wave = Header(stream);
        double begin = Math.Max(origin, backing.Begin);
        double end = Math.Min(origin + (double)samples.Length / outputRate, backing.End);
        if (begin >= end)
            return;
        long offset = (long)Math.Max(0, (begin - backing.Origin) * wave.Rate);
        stream.Position += offset * wave.Stride;
        int frames = (int)Math.Min((wave.End - stream.Position) / wave.Stride,
            Math.Ceiling((end - begin) * wave.Rate) + 1);
        if (frames <= 0)
            return;
        var data = new byte[frames * wave.Stride];
        stream.ReadExactly(data);
        int start = (int)Math.Round((begin - origin) * outputRate);
        for (int i = start; i < samples.Length; i++)
        {
            double index = (i - start) * (double)wave.Rate / outputRate;
            int source = (int)index;
            if (source + 1 >= frames)
                break;
            float a = wave.Sample(data, source * wave.Stride);
            float b = wave.Sample(data, (source + 1) * wave.Stride);
            samples[i] += .65f * (a + (b - a) * (float)(index - source));
        }
    }

    internal static Analysis Read(Backing backing, Bar[] bars, CancellationToken token,
        Func<float[], int, double, string?[]?>? transcribe = null)
    {
        using var stream = new FileStream(backing.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var wave = Header(stream);
        int rate = wave.Rate, stride = wave.Stride;
        int decimation = Math.Max(1, rate / 11025);
        double step = (double)Hop * decimation / rate;
        double begin = Math.Max(backing.Begin, bars[0].From);
        double end = Math.Min(backing.End, bars[^1].To);
        long skip = Math.Max(0, (long)((begin - backing.Origin) * rate));
        stream.Position += skip * stride;
        double origin = backing.Origin + (double)skip / rate;
        var fft = new SimpleFft(Size);
        var samples = new float[Size];
        var spectrum = new float[Size / 2];
        var bytes = new byte[Hop * stride * decimation];
        var mono = transcribe == null ? null : new List<float>();
        var energy = new List<double>();
        var chroma = bars.Select(_ => new double[12]).ToArray();
        var boundaries = Bar.Boundaries(bars);
        var beats = Enumerable.Range(0, boundaries.Length - 1).Select(_ => new double[12]).ToArray();
        var bass = Enumerable.Range(0, beats.Length).Select(_ => new double[12]).ToArray();
        var upper = Enumerable.Range(0, beats.Length * 2).Select(_ => new double[12]).ToArray();
        var shortWindow = new UpperSpectrum();
        var peaks = new double[12];
        var low = new double[12];
        // Circular averaging tracks concert-pitch drift without discontinuities near +/-50 cents.
        double tuningX = 0, tuningY = 0, tuningMass = 0;
        int bar = 0, beat = 0;
        long remaining = Math.Min((wave.End - stream.Position) / stride, (long)Math.Ceiling((end - origin) * rate));
        // Flush the centered Hann window so short clips and final beats receive evidence too.
        int tail = Size / (2 * Hop);
        while (remaining > 0 || tail-- > 0)
        {
            token.ThrowIfCancellationRequested();
            int frames = (int)Math.Clamp(remaining, 0, Hop * decimation);
            stream.ReadExactly(bytes.AsSpan(0, frames * stride));
            Array.Clear(bytes, frames * stride, bytes.Length - frames * stride);
            remaining -= frames;
            Array.Copy(samples, Hop, samples, 0, Size - Hop);
            double power = 0;
            for (int i = 0; i < Hop; i++)
            {
                float sum = 0;
                for (int j = 0; j < decimation; j++)
                {
                    float sample = wave.Sample(bytes, (i * decimation + j) * stride);
                    if (i * decimation + j < frames)
                        mono?.Add(sample);
                    sum += sample;
                }
                samples[Size - Hop + i] = sum / decimation;
                power += samples[Size - Hop + i] * samples[Size - Hop + i];
            }
            fft.MagnitudeSpectrum(samples, spectrum);
            double time = origin + (energy.Count + 1 - Size / (2.0 * Hop)) * step;
            while (bar < bars.Length - 1 && time >= bars[bar].To)
                bar++;
            while (beat < beats.Length - 1 && time >= boundaries[beat + 1])
                beat++;
            energy.Add(Math.Sqrt(power / Hop));
            if (time < begin || time >= end || time >= bars[^1].To)
                continue;
            Array.Clear(peaks);
            Array.Clear(low);
            double tuning = Math.Sqrt(tuningX * tuningX + tuningY * tuningY) > .35 * tuningMass
                ? Math.Atan2(tuningY, tuningX) / Math.Tau : 0;
            int half = time < (boundaries[beat] + boundaries[beat + 1]) * .5 ? 0 : 1;
            shortWindow.Add(samples, 2.0 * rate / (Size * decimation), tuning, upper[2 * beat + half]);
            float maximum = 0;
            for (int bin = 1; bin < spectrum.Length && bin * rate / (double)(Size * decimation) < 1800; bin++)
                maximum = Math.Max(maximum, spectrum[bin]);
            for (int bin = 1; bin < spectrum.Length - 1; bin++)
            {
                double frequency = (double)bin * rate / (Size * decimation);
                if (frequency > 1800)
                    break;
                float value = spectrum[bin];
                if (frequency < 40 || value < Math.Max(.01, maximum * .035) ||
                    value < spectrum[bin - 1] || value < spectrum[bin + 1])
                    continue;
                double left = spectrum[bin - 1], right = spectrum[bin + 1];
                double curvature = 2 * value - left - right;
                if (curvature > 0)
                    frequency *= 1 + (right - left) / (2 * curvature * bin);
                double pitch = 69 + 12 * Math.Log2(frequency / 440);
                double amplitude = Math.Pow(value / maximum, .75);
                if (frequency is >= 135 and <= 1000)
                {
                    tuningX += amplitude * Math.Cos(Math.Tau * pitch);
                    tuningY += amplitude * Math.Sin(Math.Tau * pitch);
                    tuningMass += amplitude;
                }
                pitch -= tuning;
                int nearest = (int)Math.Round(pitch);
                // Smooth pitch confidence suppresses broadband drum transients between semitones.
                double weight = amplitude * Math.Exp(-6 * Math.Pow(nearest - pitch, 2));
                if (frequency < 135)
                    low[nearest % 12] += weight * weight;
                peaks[nearest % 12] += weight;
            }
            // Subtract the chroma floor before normalizing: a noisy frame is not twelve equal votes.
            double floor = peaks.Average() * .45;
            for (int p = 0; p < peaks.Length; p++)
                peaks[p] = Math.Max(0, peaks[p] - floor);
            double strength = peaks.Sum();
            if (strength == 0)
                continue;
            for (int p = 0; p < 12; p++)
            {
                beats[beat][p] += peaks[p] / strength;
                bass[beat][p] += low[p] / strength;
                chroma[bar][p] += peaks[p];
            }
        }
        if (chroma.All(row => row.Sum() == 0))
            throw new InvalidDataException("No tonal audio");
        energy.RemoveRange(energy.Count - Size / (2 * Hop), Size / (2 * Hop));
        var (bpm, firstBeat) = FindBeat(energy, step);
        var chords = mono == null ? null : transcribe!(mono.ToArray(), rate, origin);
        return new Analysis(chroma, beats, bass, bpm, origin + firstBeat, Upper: upper, Chordino: chords);
    }

    private static (double Bpm, double Beat) FindBeat(List<double> levels, double step)
    {
        if (levels.Count * step < 4)
            return (0, 0);
        var peaks = levels.Select((x, i) => Math.Max(0, x - (i == 0 ? 0 : levels[i - 1]))).ToArray();
        double energy = peaks.Sum(x => x * x);
        if (energy == 0)
            return (0, 0);
        double best = .12;
        int period = 0;
        var scores = new double[(int)(1 / step) + 2];
        for (int lag = (int)(.3 / step) - 1; lag < scores.Length; lag++)
        {
            double score = 0;
            for (int i = lag; i < peaks.Length; i++)
                score += peaks[i] * peaks[i - lag];
            scores[lag] = score / energy;
            if (score / energy > best && lag > .3 / step && lag <= 1 / step)
            {
                period = lag;
                best = score / energy;
            }
        }
        if (period == 0)
            return (0, 0);
        double curvature = 2 * best - scores[period - 1] - scores[period + 1];
        double offset = curvature > 0 ? (scores[period + 1] - scores[period - 1]) / (2 * curvature) : 0;
        double duration = (period + Math.Clamp(offset, -.5, .5)) * step;
        // Estimate pulse phase from repeated attacks instead of treating a pickup as beat one.
        double bestPulse = -1;
        int phase = 0;
        for (int candidate = 0; candidate < period; candidate++)
        {
            double pulse = 0;
            for (double t = candidate; t < peaks.Length - .5; t += duration / step)
                pulse += peaks[(int)Math.Round(t)];
            if (pulse > bestPulse)
            {
                bestPulse = pulse;
                phase = candidate;
            }
        }
        return (60 / duration, phase * step);
    }
}
