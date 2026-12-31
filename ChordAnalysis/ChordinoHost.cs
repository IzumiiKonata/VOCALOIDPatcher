using System.Runtime.InteropServices;
using VOCALOIDPatcher.Utils.Audio;

namespace ChordAnalysis;

// Vamp C ABI (vamp/vamp.h). The bundled Windows x64 plugin owns all native
// objects and feature buffers. Copy strings before releasing each feature set.
internal static unsafe class ChordinoHost
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Descriptor
    {
        public uint ApiVersion;
        public byte* Identifier;
        public nint Name, Description, Maker;
        public int PluginVersion;
        public nint Copyright;
        public uint ParameterCount;
        public nint Parameters;
        public uint ProgramCount;
        public nint Programs;
        public int InputDomain;
        public delegate* unmanaged[Cdecl]<Descriptor*, float, nint> Instantiate;
        public delegate* unmanaged[Cdecl]<nint, void> Cleanup;
        public delegate* unmanaged[Cdecl]<nint, uint, uint, uint, int> Initialise;
        public nint Reset, GetParameter, SetParameter, GetCurrentProgram, SelectProgram;
        public delegate* unmanaged[Cdecl]<nint, uint> PreferredStep, PreferredBlock;
        public nint MinChannels, MaxChannels;
        public delegate* unmanaged[Cdecl]<nint, uint> OutputCount;
        public delegate* unmanaged[Cdecl]<nint, uint, byte**> GetOutput;
        public delegate* unmanaged[Cdecl]<byte**, void> ReleaseOutput;
        public delegate* unmanaged[Cdecl]<nint, float**, int, int, FeatureList*> Process;
        public delegate* unmanaged[Cdecl]<nint, FeatureList*> Remaining;
        public delegate* unmanaged[Cdecl]<FeatureList*, void> ReleaseFeatures;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FeatureList
    {
        public uint Count;
        public Feature* Features;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Feature
    {
        public int HasTimestamp, Seconds, Nanoseconds;
        public uint ValueCount;
        public float* Values;
        public byte* Label;
    }

    internal static List<(double Time, string? Label)> Read(float[] mono, int rate, double origin)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Runtime", "nnls-chroma.dll");
        nint library = NativeLibrary.Load(path);
        try
        {
            var get = (delegate* unmanaged[Cdecl]<uint, uint, Descriptor*>)
                NativeLibrary.GetExport(library, "vampGetPluginDescriptor");
            for (uint index = 0; ; index++)
            {
                var plugin = get(2, index);
                if (plugin == null)
                    throw new InvalidDataException("Missing Chordino plugin");
                if (Marshal.PtrToStringUTF8((nint)plugin->Identifier) != "chordino")
                    continue;
                if (plugin->InputDomain != 1)
                    throw new InvalidDataException("Expected a frequency-domain plugin");
                nint handle = plugin->Instantiate(plugin, rate);
                if (handle == 0)
                    throw new InvalidDataException("Chordino instantiation failed");
                try
                {
                    return Process(plugin, handle, mono, rate, origin);
                }
                finally
                {
                    plugin->Cleanup(handle);
                }
            }
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    private static uint FindOutput(Descriptor* plugin, nint handle)
    {
        uint count = plugin->OutputCount(handle);
        for (uint i = 0; i < count; i++)
        {
            // The first field of VampOutputDescriptor is its identifier.
            var output = plugin->GetOutput(handle, i);
            if (output == null)
                continue;
            try
            {
                if (Marshal.PtrToStringUTF8((nint)(*output)) == "simplechord")
                    return i;
            }
            finally
            {
                plugin->ReleaseOutput(output);
            }
        }
        throw new InvalidDataException("Missing Chordino simplechord output");
    }

    private static List<(double Time, string? Label)> Process(
        Descriptor* plugin, nint handle, float[] mono, int rate, double origin)
    {
        int size = checked((int)plugin->PreferredBlock(handle));
        int step = checked((int)plugin->PreferredStep(handle));
        if (step <= 0 || size < 2 || !System.Numerics.BitOperations.IsPow2(size) ||
            plugin->Initialise(handle, 1, (uint)step, (uint)size) == 0)
            throw new InvalidDataException("Invalid Chordino block configuration");
        uint output = FindOutput(plugin, handle);
        var changes = new List<(double Time, string? Label)>();
        void Collect(FeatureList* lists)
        {
            if (lists == null)
                return;
            try
            {
                var list = lists[output];
                for (int i = 0; i < list.Count; i++)
                {
                    var feature = list.Features[i];
                    string? label = Marshal.PtrToStringUTF8((nint)feature.Label);
                    double time = origin + feature.Seconds + feature.Nanoseconds / 1e9;
                    changes.Add((time, label == "N" ? null : label));
                }
            }
            finally
            {
                plugin->ReleaseFeatures(lists);
            }
        }

        // Vamp uses a periodic Hann window, centered at the timestamp, with
        // the two halves exchanged before the unnormalized forward FFT.
        var fft = new SimpleFft(size);
        var samples = new float[size];
        var window = new float[size];
        var real = new float[size / 2 + 1];
        var imaginary = new float[real.Length];
        var spectrum = new float[size + 2];
        for (int i = 0; i < size; i++)
            window[i] = (float)(.5 - .5 * Math.Cos(Math.Tau * i / size));
        fixed (float* input = spectrum)
        {
            // Match the previous host's 1024-sample input blocks. Its buffering
            // adapter flushes one final padded block, not a full window of silence.
            const int inputBlock = 1024;
            int paddedLength = (mono.Length + inputBlock - 1) / inputBlock * inputBlock;
            int last = Math.Max(0, (paddedLength - size + step - 1) / step) * step;
            for (int center = 0; center <= last; center += step)
            {
                for (int i = 0; i < size; i++)
                {
                    int source = center + i - size / 2;
                    samples[i ^ (size / 2)] = (uint)source < mono.Length ? mono[source] * window[i] : 0;
                }
                fft.ComplexSpectrum(samples, real, imaginary);
                for (int i = 0; i < real.Length; i++)
                {
                    spectrum[2 * i] = real[i];
                    spectrum[2 * i + 1] = imaginary[i];
                }
                int nanos = (int)Math.Round((center % rate) * 1e9 / rate);
                Collect(plugin->Process(handle, &input, center / rate, nanos));
            }
        }
        Collect(plugin->Remaining(handle));
        return changes;
    }
}
