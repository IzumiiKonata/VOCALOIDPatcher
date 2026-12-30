using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using VOCALOIDPatcher.Utils.Audio;

namespace VOCALOIDPatcher.UI.Widgets;

public sealed class SpectrumView : FrameworkElement
{
    private const int FftSize = 1024;
    private const int Points = 80;
    private const double MinFreq = 40.0;
    private const double MaxFreq = 18000.0;
    private const double MinDb = -82.0;
    private const double MaxDb = -12.0;
    private const double AttackSmoothing = 0.95;
    private const double DecaySmoothing = 0.68;
    private const int LowFreqSmoothCount = 22;

    private static readonly Pen CurvePen;
    private static readonly Brush FillBrush;
    private static readonly Brush BaselineBrush;

    private readonly WasapiLoopbackCapture _capture = new();
    private readonly SimpleFft _fft = new(FftSize);
    private readonly float[] _samples = new float[FftSize];
    private readonly float[] _magnitudes = new float[FftSize / 2];
    private readonly double[] _levels = new double[Points];
    private readonly double[] _display = new double[Points];
    private readonly double[] _render = new double[Points];
    private readonly object _dataLock = new();

    private bool _enabled;
    private volatile bool _analyzing;
    private int _analysisGeneration;
    private int _renderPending;
    private Thread? _analysisThread;

    static SpectrumView()
    {
        var accent = EditorTheme.Current?.GetColor("Accent") ?? Color.FromRgb(0x29, 0xAB, 0xE2);

        CurvePen = new Pen(new SolidColorBrush(accent), 1.3);
        CurvePen.Brush.Freeze();
        CurvePen.Freeze();

        var fill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, accent.R, accent.G, accent.B), 0));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x10, accent.R, accent.G, accent.B), 1));
        fill.Freeze();
        FillBrush = fill;

        BaselineBrush = new SolidColorBrush(EditorTheme.Current?.GetColor("SpectrumLine")
            ?? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        BaselineBrush.Freeze();
    }

    public SpectrumView()
    {
        Width = 150;
        Height = 26;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;

        Loaded += (_, _) => Sync();
        Unloaded += (_, _) => Sync();
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Sync();
        }
    }

    private void Sync()
    {
        if (_enabled && IsLoaded)
        {
            if (!_capture.IsRunning) _capture.Start();
            StartAnalysis();
        }
        else
        {
            StopAnalysis();
            if (_capture.IsRunning) _capture.Stop();
            lock (_dataLock)
            {
                Array.Clear(_levels, 0, _levels.Length);
                Array.Clear(_display, 0, _display.Length);
            }
            InvalidateVisual();
        }
    }

    private void StartAnalysis()
    {
        if (_analyzing) return;
        _analyzing = true;
        var generation = ++_analysisGeneration;
        _analysisThread = new Thread(() => AnalysisLoop(generation))
        {
            IsBackground = true,
            Name = "VOCALOIDPatcher.SpectrumAnalysis"
        };
        _analysisThread.Start();
    }

    private void StopAnalysis()
    {
        _analysisGeneration++;
        _analyzing = false;
        _analysisThread = null;
    }

    private void AnalysisLoop(int generation)
    {
        while (_analyzing && generation == _analysisGeneration)
        {
            try
            {
                if (!_capture.WaitForData(50))
                    continue;

                Analyze();
                RequestRender();
            }
            catch
            {
                /* ignore */
            }
        }
    }

    private void RequestRender()
    {
        if (Interlocked.Exchange(ref _renderPending, 1) != 0)
            return;

        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            Interlocked.Exchange(ref _renderPending, 0);
            InvalidateVisual();
        }));
    }

    private void Analyze()
    {
        _capture.ReadLatest(_samples);
        _fft.MagnitudeSpectrum(_samples, _magnitudes);

        var sampleRate = _capture.SampleRate;
        var binHz = sampleRate / (double)FftSize;
        var bins = _magnitudes.Length;
        var ratio = MaxFreq / MinFreq;
        var norm = 2.0 / FftSize;

        for (var i = 0; i < Points; i++)
        {
            var loPos = MinFreq * Math.Pow(ratio, i / (double)(Points - 1)) / binHz;
            var hiPos = MinFreq * Math.Pow(ratio, (i + 1.0) / (Points - 1)) / binHz;

            double mag;
            if (hiPos - loPos >= 2.0)
            {
                var lo = (int)loPos;
                var hi = (int)hiPos;
                if (lo < 1) lo = 1;
                if (hi > bins) hi = bins;

                var peak = 0f;
                for (var b = lo; b < hi; b++)
                    if (_magnitudes[b] > peak)
                        peak = _magnitudes[b];
                mag = peak;
            }
            else
            {
                var pos = (loPos + hiPos) * 0.5;
                var lo = (int)pos;
                if (lo < 1) lo = 1;
                var hi = lo + 1;
                if (hi >= bins) hi = bins - 1;
                var frac = pos - lo;
                mag = _magnitudes[lo] * (1 - frac) + _magnitudes[hi] * frac;
            }

            var db = 20.0 * Math.Log10(mag * norm + 1e-9);
            var level = (db - MinDb) / (MaxDb - MinDb);
            if (!(level > 0.0)) level = 0.0;
            else if (level > 1.0) level = 1.0;

            var smoothing = level > _levels[i] ? AttackSmoothing : DecaySmoothing;
            _levels[i] += (level - _levels[i]) * smoothing;
        }

        SpatialSmooth();
    }

    private void SpatialSmooth()
    {
        lock (_dataLock)
        {
            Array.Copy(_levels, _display, Points);

            for (var i = 0; i < LowFreqSmoothCount && i < Points; i++)
            {
                var l = _levels[i == 0 ? 0 : i - 1];
                var c = _levels[i];
                var r = _levels[i == Points - 1 ? Points - 1 : i + 1];
                var blurred = l * 0.3 + c * 0.4 + r * 0.3;

                var weight = 1.0 - (double)i / LowFreqSmoothCount;
                _display[i] = c + (blurred - c) * weight;
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.DrawRectangle(BaselineBrush, null, new Rect(0, h - 1, w, 1));

        if (!_enabled) return;

        var display = _render;
        lock (_dataLock)
            Array.Copy(_display, display, Points);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(0, h), true, true);

            for (var i = 0; i < Points; i++)
            {
                var x = i / (double)(Points - 1) * w;
                var y = h - display[i] * (h - 1);
                ctx.LineTo(new Point(x, y), true, false);
            }

            ctx.LineTo(new Point(w, h), true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(FillBrush, null, geometry);

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(new Point(0, h - display[0] * (h - 1)), false, false);
            for (var i = 1; i < Points; i++)
            {
                var x = i / (double)(Points - 1) * w;
                var y = h - display[i] * (h - 1);
                ctx.LineTo(new Point(x, y), true, true);
            }
        }

        line.Freeze();
        dc.DrawGeometry(null, CurvePen, line);
    }
}
