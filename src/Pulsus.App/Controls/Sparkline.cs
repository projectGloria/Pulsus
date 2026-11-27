using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulsus.Core.Metrics;

namespace Pulsus.App.Controls;

/// <summary>
/// A small history line drawn by hand into a <see cref="WriteableBitmap"/>. A Polyline or StreamGeometry would
/// build new geometry objects on every tick for every tile; this keeps one bitmap and one pixel array per
/// tile and only reallocates them when the tile changes size.
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(RingBuffer<float>), typeof(Sparkline), new PropertyMetadata(null, OnDataChanged));

    /// <summary>Bind to a counter the owner bumps after adding a sample; the buffer itself never changes identity.</summary>
    public static readonly DependencyProperty VersionProperty = DependencyProperty.Register(
        nameof(Version), typeof(int), typeof(Sparkline), new PropertyMetadata(0, OnDataChanged));

    /// <summary>Fixed top of the scale (100 for percentages); NaN scales to the data in view.</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Sparkline), new PropertyMetadata(double.NaN, OnDataChanged));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline), new PropertyMetadata(Brushes.Gray, OnDataChanged));

    private WriteableBitmap? _bitmap;
    private int[] _pixels = [];
    private int _width;
    private int _height;
    private double _dpiScale = 1;

    public RingBuffer<float>? Source
    {
        get => (RingBuffer<float>?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public int Version
    {
        get => (int)GetValue(VersionProperty);
        set => SetValue(VersionProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((Sparkline)d).Redraw();

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Allocate();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Allocate();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_bitmap is not null)
            dc.DrawImage(_bitmap, new Rect(0, 0, ActualWidth, ActualHeight));
    }

    private void Allocate()
    {
        // Device pixels, so the line stays crisp at 150% and 200% scaling instead of being stretched.
        _dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int width = (int)Math.Round(ActualWidth * _dpiScale);
        int height = (int)Math.Round(ActualHeight * _dpiScale);
        if (width == _width && height == _height && _bitmap is not null)
            return;
        _width = width;
        _height = height;
        if (width < 2 || height < 2)
        {
            _bitmap = null;
            _pixels = [];
            return;
        }
        double dpi = 96 * _dpiScale;
        _bitmap = new WriteableBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32, null);
        _pixels = new int[width * height];
        Redraw();
        InvalidateVisual();
    }

    private void Redraw()
    {
        if (_bitmap is null)
            return;
        Array.Clear(_pixels);
        RingBuffer<float>? source = Source;
        if (source is not null && source.Count > 1)
            Draw(source);
        // WritePixels marks the bitmap dirty; the next composition picks it up without a layout pass.
        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), _pixels, _width * 4, 0);
    }

    private void Draw(RingBuffer<float> source)
    {
        (double min, double max) = Range(source);
        Color color = Stroke is SolidColorBrush b ? b.Color : Colors.Gray;
        int line = Premultiply(color, 255);
        int fill = Premultiply(color, 46);
        int thickness = Math.Max(1, (int)Math.Round(1.25 * _dpiScale));

        // Newest sample sits on the right edge; a part-filled buffer leaves the left side empty, as time has not reached it.
        int capacity = source.Capacity;
        double step = (_width - 1) / (double)(capacity - 1);
        int offset = capacity - source.Count;

        int prevX = -1, prevY = 0;
        for (int i = 0; i < source.Count; i++)
        {
            float v = source[i];
            int x = (int)Math.Round((offset + i) * step);
            if (!float.IsFinite(v))
            {
                prevX = -1; // A missing reading is a gap, not a dip to zero.
                continue;
            }
            int y = ToRow(v, min, max, thickness);
            if (prevX < 0)
                Column(x, y, y, thickness, line, fill);
            else
                Segment(prevX, prevY, x, y, thickness, line, fill);
            prevX = x;
            prevY = y;
        }
    }

    /// <summary>Walks the segment one pixel column at a time, joining rows vertically so steep jumps stay connected.</summary>
    private void Segment(int x0, int y0, int x1, int y1, int thickness, int line, int fill)
    {
        int lastY = y0;
        for (int x = x0 + 1; x <= x1; x++)
        {
            int y = y0 + (int)Math.Round((y1 - y0) * (x - x0) / (double)(x1 - x0));
            Column(x, Math.Min(lastY, y), Math.Max(lastY, y), thickness, line, fill);
            lastY = y;
        }
    }

    private void Column(int x, int top, int bottom, int thickness, int line, int fill)
    {
        if ((uint)x >= (uint)_width)
            return;
        int lineEnd = Math.Min(_height - 1, bottom + thickness - 1);
        for (int y = Math.Max(0, top); y <= lineEnd; y++)
            _pixels[y * _width + x] = line;
        // Soft area under the line; only written where the line isn't, so the stroke stays opaque.
        for (int y = lineEnd + 1; y < _height; y++)
            if (_pixels[y * _width + x] == 0)
                _pixels[y * _width + x] = fill;
    }

    private int ToRow(float value, double min, double max, int thickness)
    {
        double t = (value - min) / (max - min);
        t = Math.Clamp(t, 0, 1);
        int usable = _height - thickness;
        return (int)Math.Round((1 - t) * usable);
    }

    private (double Min, double Max) Range(RingBuffer<float> source)
    {
        if (!double.IsNaN(Maximum))
            return (0, Maximum);
        double min = double.MaxValue, max = double.MinValue;
        for (int i = 0; i < source.Count; i++)
        {
            float v = source[i];
            if (!float.IsFinite(v)) continue;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        if (min > max)
            return (0, 1);
        // A flat line in the middle reads as "steady"; a tiny wobble stretched to full height would look like chaos.
        double pad = Math.Max((max - min) * 0.15, Math.Max(Math.Abs(max) * 0.05, 1));
        return (Math.Max(0, min - pad), max + pad);
    }

    private static int Premultiply(Color c, byte alpha)
    {
        int r = c.R * alpha / 255, g = c.G * alpha / 255, b = c.B * alpha / 255;
        return (alpha << 24) | (r << 16) | (g << 8) | b;
    }
}
