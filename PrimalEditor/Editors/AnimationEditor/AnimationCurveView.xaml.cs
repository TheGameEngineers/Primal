// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using PrimalEditor.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace PrimalEditor.Editors;

class PointsToGeometryConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 3 ||
            values[0] is not IEnumerable<Point> rawPoints ||
            values[2] is not MatrixTransform transform)
        {
            return Geometry.Empty;
        }

        using var enumerator = rawPoints.GetEnumerator();
        if (!enumerator.MoveNext())
            return Geometry.Empty;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var first = new Point(enumerator.Current.X, enumerator.Current.Y);
            ctx.BeginFigure(first, false, false);

            var hasMore = false;
            while (enumerator.MoveNext())
            {
                hasMore = true;
                ctx.LineTo(new(enumerator.Current.X, enumerator.Current.Y), true, false);
            }

            if (!hasMore)
                ctx.LineTo(first, true, false);
        }

        // Attached once; mutating transform.Matrix updates the GPU/MIL transform
        // without re-running this converter or rebuilding the geometry.
        geometry.Transform = transform;
        return geometry;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

class PointsToMarkersConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 3 ||
            values[0] is not IEnumerable<Point> rawPoints ||
            values[2] is not MatrixTransform transform)
        {
            return Geometry.Empty;
        }

        using var enumerator = rawPoints.GetEnumerator();
        if (!enumerator.MoveNext())
            return Geometry.Empty;

        var geometry = new StreamGeometry();
        using (StreamGeometryContext ctx = geometry.Open())
        {
            do
            {
                var x = enumerator.Current.X;
                var y = enumerator.Current.Y;

                ctx.BeginFigure(new(x, y), isFilled: false, isClosed: false);
                // sub-pixel segment at each point using a 1e-5 offset so WPF's rasterizer
                // never culls a zero-length segment.
                ctx.LineTo(new(x + 1e-5, y), isStroked: true, isSmoothJoin: false);
            }
            while (enumerator.MoveNext());
        }

        geometry.Transform = transform;
        return geometry;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

static class ChartMath
{
    public static double Snap(double value) => Math.Round(value) + 0.5;

    /// <summary>
    /// Returns 10 ticks when zoomed in (ScaleX >= 5 px/tick), and scales in
    /// multiples of 10 ticks when zoomed out so vertical lines stay ~50 px apart.
    /// </summary>
    public static int GetHorizontalTickStep(double scaleX, double targetPixelSpacing = 50.0)
    {
        if (scaleX <= 0 || double.IsNaN(scaleX) || double.IsInfinity(scaleX))
            return 10;

        var rawTicks = targetPixelSpacing / scaleX;
        var multipleOfTen = (int)Math.Round(rawTicks / 10.0, MidpointRounding.AwayFromZero) * 10;
        return Math.Max(10, multipleOfTen);
    }

    /// <summary>
    /// Computes a clean 1-2-5 step size in data units so horizontal grid lines
    /// stay spaced at roughly <paramref name="targetPixelSpacing"/> pixels.
    /// </summary>
    public static double GetNiceStep(double scaleY, double targetPixelSpacing = 50.0)
    {
        if (scaleY <= 0 || double.IsNaN(scaleY) || double.IsInfinity(scaleY))
            return 1.0;

        var rawStep = targetPixelSpacing / scaleY;
        var exponent = Math.Floor(Math.Log10(rawStep));
        var baseVal = Math.Pow(10, exponent);
        var fraction = rawStep / baseVal;

        var niceFraction = fraction < 1.4142 ? 1.0      // sqrt(1 * 2) ~ 1.4142 
                            : fraction < 3.1623 ? 2.0   // sqrt(2 * 5) ~ 3.1623
                            : fraction < 7.0711 ? 5.0   // sqrt(5 * 10) ~ 7.0711
                            : 10.0;

        return niceFraction * baseVal;
    }
}

class PlotGridElement : FrameworkElement
{
    public double ScaleX { get; set; } = 5.0;
    public double ScaleY { get; set; } = 1.0;
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double TargetVerticalGridSpacing { get; set; } = 50.0;
    public double TargetHorizontalGridSpacing { get; set; } = 50.0;
    public int MaxFrame { get; set; } = int.MaxValue;
    public Pen GridPen { get; set; } = new(new SolidColorBrush(Colors.DimGray), 1.0);
    public Brush OutOfRangeBrush { get; set; } = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));

    public Brush GridBrush
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                GridPen = new(field, 1.0);
            }
        }
    }

    public PlotGridElement()
    {
        GridPen.Brush.Freeze();
        GridPen.Freeze();
        OutOfRangeBrush.Freeze();
    }    

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0 || ScaleX <= 0 || ScaleY <= 0) return;

        // Darken negative ticks (< 0) and ticks beyond MaxFrame (> frameCount)
        var zeroX = ChartMath.Snap(OffsetX);
        if (zeroX > 0)
            dc.DrawRectangle(OutOfRangeBrush, null, new(0, 0, Math.Min(zeroX, w), h));

        if (MaxFrame < int.MaxValue)
        {
            var maxX = ChartMath.Snap(OffsetX + (double)MaxFrame * ScaleX);
            // Clamp against zeroX too so a negative MaxFrame never double-darkens
            var rightStart = Math.Max(0.0, Math.Max(zeroX, maxX));
            if (rightStart < w)
                dc.DrawRectangle(OutOfRangeBrush, null, new(rightStart, 0, w - rightStart, h));
        }

        // Vertical grid lines: 10-tick intervals when zoomed in,
        // multiples of 10 (~50px apart) when zoomed out
        var majorStep = ChartMath.GetHorizontalTickStep(ScaleX, TargetVerticalGridSpacing);
        var firstTick = (int)Math.Floor(-OffsetX / ScaleX);
        var lastTick = (int)Math.Ceiling((w - OffsetX) / ScaleX);
        var startMajor = firstTick - (((firstTick % majorStep) + majorStep) % majorStep);

        for (int tick = startMajor; tick <= lastTick; tick += majorStep)
        {
            var sx = ChartMath.Snap(OffsetX + tick * ScaleX);
            if (sx >= 0 && sx <= w)
                dc.DrawLine(GridPen, new(sx, 0), new(sx, h));
        }

        // Horizontal grid lines every ~50 pixels
        var stepY = ChartMath.GetNiceStep(ScaleY, TargetHorizontalGridSpacing);
        var yMax = OffsetY / ScaleY;
        var yMin = (OffsetY - h) / ScaleY;

        var firstIdx = (long)Math.Floor(yMin / stepY);
        var lastIdx = (long)Math.Ceiling(yMax / stepY);

        for (long i = firstIdx; i <= lastIdx; i++)
        {
            var sy = ChartMath.Snap(OffsetY - (i * stepY) * ScaleY);
            if (sy >= 0 && sy <= h)
                dc.DrawLine(GridPen, new(0, sy), new(w, sy));
        }
    }
}

class CrosshairElement : FrameworkElement
{
    public double ScaleX { get; set; } = 5.0;
    public double OffsetX { get; set; }
    public Point MousePosition { get; set; }
    public Pen GridPen { get; set; } = new(new SolidColorBrush(Colors.Moccasin) { Opacity = 0.5 }, 1.0) { DashStyle = DashStyles.Dash };

    public Brush GridBrush
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                GridPen = new(field, 1.0) { DashStyle = DashStyles.Dash };
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0 || ScaleX <= 0) return;

        var nearestTick = (long)Math.Round((MousePosition.X - OffsetX) / ScaleX);
        var sx = OffsetX + (nearestTick * ScaleX);

        if (sx >= 0 && sx <= w)
            dc.DrawLine(GridPen, new(sx, 0), new(sx, h));

        var sy = MousePosition.Y;
        if (sy >= 0 && sy <= h)
            dc.DrawLine(GridPen, new(0, sy), new(w, sy));
    }
}

class XAxisElement : FrameworkElement
{
    public double ScaleX { get; set; } = 5.0;
    public double OffsetX { get; set; }
    public double TargetVerticalGridSpacing { get; set; } = 50.0;
    public Pen TickPen { get; set; } = new(Brushes.DimGray, 1.0);
    public Brush TextBrush { get; set; } = Brushes.DimGray;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0 || ScaleX <= 0) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface("Segoe UI");

        var majorStep = ChartMath.GetHorizontalTickStep(ScaleX, TargetVerticalGridSpacing);
        var firstTick = (int)Math.Floor(-OffsetX / ScaleX);
        var lastTick = (int)Math.Ceiling((w - OffsetX) / ScaleX);

        for (int tick = firstTick; tick <= lastTick; tick++)
        {
            var sx = ChartMath.Snap(OffsetX + tick * ScaleX);
            if (sx < 0 || sx > w) continue;

            var isMajor = ((tick % majorStep) + majorStep) % majorStep == 0;

            if (isMajor)
            {
                // Large tick + numeric label aligned with vertical grid lines
                dc.DrawLine(TickPen, new(sx, 0), new(sx, 10));

                var text = new FormattedText(
                    tick.ToString(CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    11,
                    TextBrush,
                    dpi);

                dc.DrawText(text, new(sx - text.Width / 2.0, 12));
            }
            else if (ScaleX >= 2.0)
            {
                // Small tick every integer unit when individual ticks are distinguishable
                dc.DrawLine(TickPen, new(sx, 0), new(sx, 5));
            }
            else if (((tick % 10) + 10) % 10 == 0)
            {
                // Small tick every 10 units when zoomed out between 1.0 and 2.0 px/tick
                dc.DrawLine(TickPen, new(sx, 0), new(sx, 5));
            }
        }
    }
}

class YAxisElement : FrameworkElement
{
    public double ScaleY { get; set; } = 1.0;
    public double OffsetY { get; set; }
    public double TargetHorizontalGridSpacing { get; set; } = 50.0;
    public Pen TickPen { get; set; } = new(Brushes.DimGray, 1.0);
    public Brush TextBrush { get; set; } = Brushes.DimGray;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0 || ScaleY <= 0) return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface("Segoe UI");

        var stepY = ChartMath.GetNiceStep(ScaleY, TargetHorizontalGridSpacing);
        var yMax = OffsetY / ScaleY;
        var yMin = (OffsetY - h) / ScaleY;

        var firstIdx = (long)Math.Floor(yMin / stepY);
        var lastIdx = (long)Math.Ceiling(yMax / stepY);

        for (long i = firstIdx; i <= lastIdx; i++)
        {
            var val = Math.Round(i * stepY, 10);
            var sy = ChartMath.Snap(OffsetY - val * ScaleY);
            if (sy < 0 || sy > h) continue;

            dc.DrawLine(TickPen, new(w - 6, sy), new(w, sy));

            var text = new FormattedText(
                val.ToString("G6", CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                11,
                TextBrush,
                dpi);

            dc.DrawText(text, new(w - 9 - text.Width, sy - text.Height / 2.0));
        }
    }
}

// NOTE: we could also inherit from ViewModeBase, but I choose not to, just to keep
//       the control separated from the editor's code.
class ChartSeries : INotifyPropertyChanged
{
    public string Name
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = string.Empty;

    public Brush Stroke
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = Brushes.DodgerBlue;

    public double StrokeThickness
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = 1.0;

    public PenLineCap MarkerShape
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = PenLineCap.Square;

    public double MarkerSize
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = 3;

    public Brush MarkerBrush
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
            }
        }
    } = Brushes.AliceBlue;

    public ObservableCollection<Point> Points
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field?.CollectionChanged -= OnPointsCollectionChanged;

            field = value ?? [];
            field.CollectionChanged += OnPointsCollectionChanged;

            OnPropertyChanged();
            OnPropertyChanged(nameof(PointsRevision));
        }
    } = [];

    // Increments whenever items inside Points are added/removed/reset
    public int PointsRevision { get; private set; }

    public event PropertyChangedEventHandler PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void OnPointsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        PointsRevision++;
        OnPropertyChanged(nameof(PointsRevision));
    }

    public ChartSeries()
    {
        Points.CollectionChanged += OnPointsCollectionChanged;
    }
}
/// <summary>
/// Interaction logic for AnimationEditor.xaml
/// </summary>
partial class AnimationCurveView : UserControl
{
    public static readonly DependencyProperty SeriesSourceProperty =
        DependencyProperty.Register(nameof(SeriesSource), typeof(IEnumerable<ChartSeries>), typeof(AnimationCurveView),
            new PropertyMetadata(null, OnSeriesSourceChanged));

    public static readonly DependencyProperty DefaultTickSpacingProperty =
        DependencyProperty.Register(nameof(DefaultTickSpacing), typeof(double), typeof(AnimationCurveView),
            new PropertyMetadata(5.0, OnLayoutParameterChanged));

    public static readonly DependencyProperty MinTickSpacingProperty =
        DependencyProperty.Register(nameof(MinTickSpacing), typeof(double), typeof(AnimationCurveView),
            new PropertyMetadata(1.0, OnLayoutParameterChanged)); // 10 ticks in 10 px = 1 px/tick

    public static readonly DependencyProperty MaxTickSpacingProperty =
        DependencyProperty.Register(nameof(MaxTickSpacing), typeof(double), typeof(AnimationCurveView),
            new PropertyMetadata(100.0, OnLayoutParameterChanged)); // 1 tick = 100 px

    public static readonly DependencyProperty TargetVerticalGridSpacingProperty =
        DependencyProperty.Register(nameof(TargetVerticalGridSpacing), typeof(double), typeof(AnimationCurveView),
            new PropertyMetadata(50.0, OnLayoutParameterChanged));

    public static readonly DependencyProperty TargetHorizontalGridSpacingProperty =
        DependencyProperty.Register(nameof(TargetHorizontalGridSpacing), typeof(double), typeof(AnimationCurveView),
            new PropertyMetadata(50.0, OnLayoutParameterChanged));

    public static readonly DependencyProperty MinTickSpacingForMarkersProperty =
    DependencyProperty.Register(nameof(MinTickSpacingForMarkers), typeof(double), typeof(AnimationCurveView),
        new PropertyMetadata(16.0, OnLayoutParameterChanged));

    public static readonly DependencyProperty MarkersOpacityProperty =
    DependencyProperty.Register(nameof(MarkersOpacity), typeof(double), typeof(AnimationCurveView),
        new PropertyMetadata(0.0));

    public static readonly DependencyProperty CurrentFrameProperty =
    DependencyProperty.Register(nameof(CurrentFrame), typeof(int), typeof(AnimationCurveView),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnCurrentFrameChanged, CoerceCurrentFrame));

    public static readonly DependencyProperty MinFrameProperty =
        DependencyProperty.Register(nameof(MinFrame), typeof(int), typeof(AnimationCurveView),
            new PropertyMetadata(0, OnFrameBoundsChanged));

    public static readonly DependencyProperty MaxFrameProperty =
        DependencyProperty.Register(nameof(MaxFrame), typeof(int), typeof(AnimationCurveView),
            new PropertyMetadata(int.MaxValue, OnFrameBoundsChanged));

    public static readonly DependencyProperty SliderPositionXProperty =
        DependencyProperty.Register(nameof(SliderPositionX), typeof(double), typeof(AnimationCurveView),
            new PropertyMetadata(10.5));

    internal IEnumerable<ChartSeries> SeriesSource
    {
        get => (IEnumerable<ChartSeries>)GetValue(SeriesSourceProperty);
        set => SetValue(SeriesSourceProperty, value);
    }

    public double DefaultTickSpacing
    {
        get => (double)GetValue(DefaultTickSpacingProperty);
        set => SetValue(DefaultTickSpacingProperty, value);
    }

    public double MinTickSpacing
    {
        get => (double)GetValue(MinTickSpacingProperty);
        set => SetValue(MinTickSpacingProperty, value);
    }

    public double MaxTickSpacing
    {
        get => (double)GetValue(MaxTickSpacingProperty);
        set => SetValue(MaxTickSpacingProperty, value);
    }

    public double TargetVerticalGridSpacing
    {
        get => (double)GetValue(TargetVerticalGridSpacingProperty);
        set => SetValue(TargetVerticalGridSpacingProperty, value);
    }

    public double TargetHorizontalGridSpacing
    {
        get => (double)GetValue(TargetHorizontalGridSpacingProperty);
        set => SetValue(TargetHorizontalGridSpacingProperty, value);
    }

    public double MinTickSpacingForMarkers
    {
        get => (double)GetValue(MinTickSpacingForMarkersProperty);
        set => SetValue(MinTickSpacingForMarkersProperty, value);
    }

    public double MarkersOpacity
    {
        get => (double)GetValue(MarkersOpacityProperty);
        set => SetValue(MarkersOpacityProperty, value);
    }

    public int CurrentFrame
    {
        get => (int)GetValue(CurrentFrameProperty);
        set => SetValue(CurrentFrameProperty, value);
    }

    public int MinFrame
    {
        get => (int)GetValue(MinFrameProperty);
        set => SetValue(MinFrameProperty, value);
    }

    public int MaxFrame
    {
        get => (int)GetValue(MaxFrameProperty);
        set => SetValue(MaxFrameProperty, value);
    }

    public double SliderPositionX
    {
        get => (double)GetValue(SliderPositionXProperty);
        private set => SetValue(SliderPositionXProperty, value);
    }

    public MatrixTransform DataToScreenTransform { get; } = new();

    private double _scaleX = 5.0;
    private double _scaleY = 1.0;
    private double _offsetX = 10.0;
    private double _offsetY = 100.0;

    private bool _isPanning;
    private Point _lastMousePos;
    private bool _hasAutoFittedY;
    private Cursor _defaultCursor;

    private bool _isDraggingSlider;
    private double _sliderDragOffsetX;

    public AnimationCurveView()
    {
        InitializeComponent();
        _scaleX = Math.Clamp(DefaultTickSpacing, MinTickSpacing, MaxTickSpacing);
        UpdateSliderPosition();
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e) => Focus();

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e) => Focus();

    private static void OnLayoutParameterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not AnimationCurveView ctrl) return;

        ctrl._scaleX = Math.Clamp(ctrl._scaleX, ctrl.MinTickSpacing, ctrl.MaxTickSpacing);
        ctrl.GridVisual.TargetVerticalGridSpacing = ctrl.TargetVerticalGridSpacing;
        ctrl.GridVisual.TargetHorizontalGridSpacing = ctrl.TargetHorizontalGridSpacing;
        ctrl.XAxisVisual.TargetVerticalGridSpacing = ctrl.TargetVerticalGridSpacing;
        ctrl.YAxisVisual.TargetHorizontalGridSpacing = ctrl.TargetHorizontalGridSpacing;
        ctrl.UpdateViewport();
    }

    private static void OnSeriesSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not AnimationCurveView ctrl) return;

        ctrl.DetachCollectionHandlers(e.OldValue as IEnumerable<ChartSeries>);
        ctrl.AttachCollectionHandlers(e.NewValue as IEnumerable<ChartSeries>);

        ctrl._hasAutoFittedY = false;
        ctrl.AutoFitVerticalRange();
    }

    private void AttachCollectionHandlers(IEnumerable<ChartSeries> seriesList)
    {
        if (seriesList == null) return;

        if (seriesList is INotifyCollectionChanged observable)
            observable.CollectionChanged += OnSeriesCollectionChanged;

        foreach (var series in seriesList)
            series.PropertyChanged += OnSeriesItemPropertyChanged;
    }

    private void DetachCollectionHandlers(IEnumerable<ChartSeries> seriesList)
    {
        if (seriesList == null) return;

        if (seriesList is INotifyCollectionChanged observable)
            observable.CollectionChanged -= OnSeriesCollectionChanged;

        foreach (var series in seriesList)
            series.PropertyChanged -= OnSeriesItemPropertyChanged;
    }

    private void OnSeriesCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
            foreach (ChartSeries s in e.OldItems)
                s.PropertyChanged -= OnSeriesItemPropertyChanged;

        if (e.NewItems != null)
            foreach (ChartSeries s in e.NewItems)
                s.PropertyChanged += OnSeriesItemPropertyChanged;

        AutoFitVerticalRange();
    }

    private void OnSeriesItemPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChartSeries.Points) or nameof(ChartSeries.PointsRevision))
            AutoFitVerticalRange();
    }

    private static void OnCurrentFrameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {        
        if (d is not AnimationCurveView ctrl) return;

        // NOTE: KeepSliderCentered can be used as a more expensive alternative.
        if (ctrl.PageSliderIntoView((int)e.OldValue, (int)e.NewValue))
            ctrl.UpdateViewport();
        else
            ctrl.UpdateSliderPosition();
    }

    private static void OnFrameBoundsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not AnimationCurveView ctrl) return;
        ctrl.CoerceValue(CurrentFrameProperty);
        ctrl.UpdateViewport();
    }

    private static object CoerceCurrentFrame(DependencyObject d, object baseValue)
    {
        if (d is not AnimationCurveView ctrl) return baseValue;
        var min = Math.Min(ctrl.MinFrame, ctrl.MaxFrame);
        var max = Math.Max(ctrl.MinFrame, ctrl.MaxFrame);
        return Math.Clamp((int)baseValue, min, max);
    }

    private void OnPlotSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_hasAutoFittedY && PlotHost.ActualHeight > 0)
            AutoFitVerticalRange();
        else
            UpdateViewport();
    }

    public void AutoFitVerticalRange()
    {
        var h = PlotHost.ActualHeight;
        if (h <= 0) return;

        var minY = double.PositiveInfinity;
        var maxY = double.NegativeInfinity;

        if (SeriesSource != null)
        {
            foreach (var series in SeriesSource)
            {
                if (series?.Points == null) continue;
                foreach (var pt in series.Points)
                {
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
            }
        }

        if (double.IsInfinity(minY) || double.IsInfinity(maxY))
        {
            minY = 0;
            maxY = 10;
        }
        else if (Math.Abs(maxY - minY) < 1e-12)
        {
            var pad = Math.Abs(minY) > 1e-6 ? Math.Abs(minY) * 0.1 : 1.0;
            minY -= pad;
            maxY += pad;
        }

        var span = maxY - minY;
        var paddedMin = minY - span * 0.1;
        var paddedMax = maxY + span * 0.1;

        _scaleY = h / (paddedMax - paddedMin);
        _offsetY = paddedMax * _scaleY;
        _hasAutoFittedY = true;

        UpdateViewport();
    }

    private void UpdateViewport()
    {
        DataToScreenTransform.Matrix = new(_scaleX, 0, 0, -_scaleY, _offsetX, _offsetY);

        var start = MinTickSpacingForMarkers * 0.5;
        var end = MinTickSpacingForMarkers;
        var scale = double.Clamp(_scaleX, start, end);
        var opacity = scale / start - 1;
        // Set opacity to exactly 0 for XAML visibility trigger to work.
        MarkersOpacity = opacity.IsTheSameAs(0) ? 0 : opacity;

        GridVisual.ScaleX = _scaleX;
        GridVisual.ScaleY = _scaleY;
        GridVisual.OffsetX = _offsetX;
        GridVisual.OffsetY = _offsetY;
        GridVisual.MaxFrame = MaxFrame - 1;
        GridVisual.InvalidateVisual();

        XAxisVisual.ScaleX = _scaleX;
        XAxisVisual.OffsetX = _offsetX;
        XAxisVisual.InvalidateVisual();

        YAxisVisual.ScaleY = _scaleY;
        YAxisVisual.OffsetY = _offsetY;
        YAxisVisual.InvalidateVisual();

        CrosshairVisual.ScaleX = _scaleX;
        CrosshairVisual.OffsetX = _offsetX;
        CrosshairVisual.InvalidateVisual();

        UpdateSliderPosition();
    }

    private void OnPlotMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1)
        {
            _scaleX = Math.Clamp(DefaultTickSpacing, MinTickSpacing, MaxTickSpacing);
            _offsetX = 10.0;
            AutoFitVerticalRange();
            return;
        }
    }

    private void OnPlotMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isPanning = true;
        _lastMousePos = e.GetPosition(PlotHost);
        PlotHost.CaptureMouse();
        _defaultCursor = PlotHost.Cursor;
        PlotHost.Cursor = Cursors.SizeAll;
    }

    private void OnPlotMouseMove(object sender, MouseEventArgs e)
    {
        var current = e.GetPosition(PlotHost);
        CrosshairVisual.MousePosition = current;
        CrosshairVisual.InvalidateVisual();

        var x = (int)Math.Round((current.X - _offsetX) / _scaleX);
        var y = (_offsetY - current.Y) / _scaleY;
        MouseCoordinates.Text = $"{x}, {y:G4}";

        if (_isPanning)
        {
            _offsetX += current.X - _lastMousePos.X;
            _offsetY += current.Y - _lastMousePos.Y;
            _lastMousePos = current;
            UpdateViewport();
        }
    }

    private void OnPlotMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning) return;
        _isPanning = false;
        PlotHost.ReleaseMouseCapture();
        PlotHost.Cursor = _defaultCursor ?? Cursors.Arrow;
    }

    private void OnPlotLostMouseCapture(object sender, MouseEventArgs e)
    {
        _isPanning = false;
        PlotHost.Cursor = _defaultCursor ?? Cursors.Arrow;
    }

    private void OnPlotMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var mouse = e.GetPosition(PlotHost);
        var factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;

        // Horizontal zoom anchored at cursor X, clamped to [1.0, 100.0] px/tick
        var dataX = (mouse.X - _offsetX) / _scaleX;
        var newScaleX = Math.Clamp(_scaleX * factor, MinTickSpacing, MaxTickSpacing);
        _offsetX = mouse.X - dataX * newScaleX;
        _scaleX = newScaleX;

        // No vertical zoom when Shift is held
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
        {
            var dataY = (_offsetY - mouse.Y) / _scaleY;
            var newScaleY = Math.Clamp(_scaleY * factor, 1e-9, 1e9);
            _offsetY = mouse.Y + dataY * newScaleY;
            _scaleY = newScaleY;
        }

        UpdateViewport();
        e.Handled = true;
    }

    private void OnPlotMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        _scaleX = Math.Clamp(DefaultTickSpacing, MinTickSpacing, MaxTickSpacing);
        _offsetX = 10.0;
        AutoFitVerticalRange();
    }

    /// <summary>
    /// Scrolls the chart grid horizontally to keep the slider centered once it
    /// crosses the center line while advancing forward or backward.
    /// Returns true if the viewport offset changed.
    /// </summary>
    private bool KeepSliderCentered(int previousFrame, int currentFrame)
    {
        if (_isDraggingSlider || _isPanning || PlotHost.ActualWidth <= 0 || _scaleX <= 0)
            return false;

        var width = PlotHost.ActualWidth;
        var centerX = width * 0.5;
        var oldScreenX = _offsetX + previousFrame * _scaleX;
        var newScreenX = _offsetX + currentFrame * _scaleX;

        // Small tolerance keeps the slider locked at center despite floating-point drift
        const double epsilon = 0.5;

        var movingForward = currentFrame > previousFrame;
        var movingBackward = currentFrame < previousFrame;

        var shouldCenterForward = movingForward && newScreenX > centerX &&
                                  (oldScreenX <= centerX + epsilon || newScreenX > width);

        var shouldCenterBackward = movingBackward && newScreenX < centerX &&
                                   (oldScreenX >= centerX - epsilon || newScreenX < 0);

        if (!shouldCenterForward && !shouldCenterBackward)
            return false;

        _offsetX = centerX - currentFrame * _scaleX;
        return true;
    }

    /// <summary>
    /// Flips the chart horizontally by one page when the slider reaches either
    /// side margin (or goes off-screen), placing it on the opposite side.
    /// Returns true if the viewport offset changed.
    /// </summary>
    private bool PageSliderIntoView(int previousFrame, int currentFrame, double pageMargin = 20.0)
    {
        if (_isDraggingSlider || _isPanning || PlotHost.ActualWidth <= 0 || _scaleX <= 0)
            return false;

        var width = PlotHost.ActualWidth;
        var margin = Math.Min(pageMargin, width * 0.25);
        var leftEdge = margin;
        var rightEdge = width - margin;

        var screenX = _offsetX + currentFrame * _scaleX;
        var movingForward = currentFrame > previousFrame;
        var movingBackward = currentFrame < previousFrame;

        double targetOffsetX;

        if (movingForward && (screenX >= rightEdge || screenX < 0))
        {
            // Reached right margin (or scrolled off the left): place slider at leftEdge
            targetOffsetX = leftEdge - currentFrame * _scaleX;
        }
        else if (movingBackward && (screenX <= leftEdge || screenX > width))
        {
            // Reached left margin (or scrolled off the right): place slider at rightEdge
            targetOffsetX = rightEdge - currentFrame * _scaleX;
        }
        else
        {
            return false;
        }

        if (_offsetX.IsTheSameAs(targetOffsetX))
            return false;

        _offsetX = targetOffsetX;
        return true;
    }

    private void UpdateSliderPosition()
    {
        // Matches ChartMath.Snap in PlotGridElement and XAxisElement so the 1px line
        // aligns directly on the exact same pixel column as the tick and grid line.
        SliderPositionX = ChartMath.Snap(_offsetX + CurrentFrame * _scaleX);
    }

    private void OnSliderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = true;
        var mouse = e.GetPosition(PlotHost);
        var sliderScreenX = _offsetX + CurrentFrame * _scaleX;
        _sliderDragOffsetX = mouse.X - sliderScreenX;
        FrameSlider.CaptureMouse();
        e.Handled = true;
    }

    private void OnSliderMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSlider) return;

        var adjustedX = e.GetPosition(PlotHost).X - _sliderDragOffsetX;
        CurrentFrame = (int)Math.Round((adjustedX - _offsetX) / _scaleX);
    }

    private void OnSliderMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingSlider) return;
        _isDraggingSlider = false;
        FrameSlider.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnSliderLostMouseCapture(object sender, MouseEventArgs e)
    {
        _isDraggingSlider = false;
    }

    private void OnXAxisMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var mouseX = e.GetPosition(PlotHost).X;

        _isDraggingSlider = true;
        CurrentFrame = (int)Math.Round((mouseX - _offsetX) / _scaleX);

        if (FrameSlider.CaptureMouse())
            _sliderDragOffsetX = 0;
        else
            _isDraggingSlider = false;

        e.Handled = true;

    }
}
