namespace CutLab.App.Controls;

using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using CutLab.App.ViewModels;

public sealed class PreviewDrawingCanvas : Control
{
    public static readonly StyledProperty<bool> IsDrawModeProperty =
        AvaloniaProperty.Register<PreviewDrawingCanvas, bool>(nameof(IsDrawMode));

    public static readonly StyledProperty<IList<DrawingStrokeViewModel>?> StrokesProperty =
        AvaloniaProperty.Register<PreviewDrawingCanvas, IList<DrawingStrokeViewModel>?>(nameof(Strokes));

    public static readonly StyledProperty<string> StrokeColorProperty =
        AvaloniaProperty.Register<PreviewDrawingCanvas, string>(nameof(StrokeColor), "#E74C3C");

    public static readonly StyledProperty<double> StrokeWidthProperty =
        AvaloniaProperty.Register<PreviewDrawingCanvas, double>(nameof(StrokeWidth), 3);

    private readonly List<Point> _activeStroke = [];
    private bool _isDrawing;

    static PreviewDrawingCanvas()
    {
        AffectsRender<PreviewDrawingCanvas>(
            IsDrawModeProperty,
            StrokesProperty,
            StrokeColorProperty,
            StrokeWidthProperty);
    }

    public bool IsDrawMode
    {
        get => GetValue(IsDrawModeProperty);
        set => SetValue(IsDrawModeProperty, value);
    }

    public IList<DrawingStrokeViewModel>? Strokes
    {
        get => GetValue(StrokesProperty);
        set => SetValue(StrokesProperty, value);
    }

    public string StrokeColor
    {
        get => GetValue(StrokeColorProperty);
        set => SetValue(StrokeColorProperty, value);
    }

    public double StrokeWidth
    {
        get => GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    public event EventHandler? StrokesChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == StrokesProperty || (change.Property == IsDrawModeProperty && !IsDrawMode))
        {
            CancelActiveStroke();
        }

        if (change.Property == StrokesProperty)
        {
            if (change.OldValue is INotifyCollectionChanged oldCollection)
            {
                oldCollection.CollectionChanged -= OnStrokesCollectionChanged;
            }

            if (change.NewValue is INotifyCollectionChanged newCollection)
            {
                newCollection.CollectionChanged += OnStrokesCollectionChanged;
            }

            InvalidateVisual();
        }
    }

    private void OnStrokesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            CancelActiveStroke();
        }

        InvalidateVisual();
    }

    private void CancelActiveStroke()
    {
        _isDrawing = false;
        _activeStroke.Clear();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (!IsDrawMode || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        _isDrawing = true;
        _activeStroke.Clear();
        _activeStroke.Add(NormalizePoint(e.GetPosition(this)));
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (!_isDrawing || !IsDrawMode)
        {
            return;
        }

        e.Handled = true;
        _activeStroke.Add(NormalizePoint(e.GetPosition(this)));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!_isDrawing)
        {
            return;
        }

        e.Handled = true;
        _isDrawing = false;

        if (_activeStroke.Count >= 2 && Strokes is not null)
        {
            Strokes.Add(new DrawingStrokeViewModel(StrokeColor, StrokeWidth, _activeStroke.ToList()));
            StrokesChanged?.Invoke(this, EventArgs.Empty);
        }

        _activeStroke.Clear();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (Strokes is not null)
        {
            foreach (var stroke in Strokes)
            {
                DrawStroke(context, stroke, width, height);
            }
        }

        if (_isDrawing && _activeStroke.Count >= 2)
        {
            DrawPolyline(
                context,
                ToAbsolutePoints(_activeStroke, width, height),
                ParseColor(StrokeColor),
                StrokeWidth);
        }
    }

    private static void DrawStroke(DrawingContext context, DrawingStrokeViewModel stroke, double width, double height)
    {
        if (stroke.NormalizedPoints.Count < 2)
        {
            return;
        }

        DrawPolyline(
            context,
            ToAbsolutePoints(stroke.NormalizedPoints, width, height),
            ParseColor(stroke.Color),
            stroke.Width);
    }

    private static void DrawPolyline(DrawingContext context, IList<Point> points, IBrush brush, double thickness)
    {
        if (points.Count < 2)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(points[0], false);
            for (var index = 1; index < points.Count; index++)
            {
                ctx.LineTo(points[index]);
            }
        }

        context.DrawGeometry(null, new Pen(brush, thickness), geometry);
    }

    private static IList<Point> ToAbsolutePoints(IEnumerable<Point> normalized, double width, double height) =>
        normalized.Select(point => new Point(point.X * width, point.Y * height)).ToList();

    private Point NormalizePoint(Point absolute)
    {
        var width = Math.Max(1, Bounds.Width);
        var height = Math.Max(1, Bounds.Height);
        return new Point(
            Math.Clamp(absolute.X / width, 0, 1),
            Math.Clamp(absolute.Y / height, 0, 1));
    }

    private static IBrush ParseColor(string color)
    {
        try
        {
            return new SolidColorBrush(Color.Parse(color));
        }
        catch
        {
            return Brushes.Red;
        }
    }
}
