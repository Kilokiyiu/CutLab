namespace CutLab.App.ViewModels;

using Avalonia;

public sealed class DrawingStrokeViewModel
{
    public DrawingStrokeViewModel(string color, double width, IReadOnlyList<Point> normalizedPoints)
    {
        Color = color;
        Width = width;
        NormalizedPoints = normalizedPoints.ToList();
    }

    public string Color { get; }

    public double Width { get; }

    public IList<Point> NormalizedPoints { get; }

    public static DrawingStrokeViewModel FromData(Services.DrawingStrokeData data) =>
        new(
            data.Color,
            data.Width,
            data.Points.Select(point => new Point(point.X, point.Y)).ToList());

    public Services.DrawingStrokeData ToData() =>
        new()
        {
            Color = Color,
            Width = Width,
            Points = NormalizedPoints
                .Select(point => new Services.DrawingPointData { X = point.X, Y = point.Y })
                .ToList()
        };
}
