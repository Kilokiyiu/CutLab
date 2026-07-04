namespace CutLab.App.Services;

public sealed class DrawingStrokeData
{
    public string Color { get; set; } = "#E74C3C";

    public double Width { get; set; } = 3;

    public List<DrawingPointData> Points { get; set; } = [];
}

public sealed class DrawingPointData
{
    public double X { get; set; }

    public double Y { get; set; }
}

public sealed class CutDrawingDocument
{
    public string CutKey { get; set; } = string.Empty;

    public string? SourceFilePath { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<DrawingStrokeData> Strokes { get; set; } = [];
}

public interface ICutDrawingStore
{
    Task<CutDrawingDocument?> LoadAsync(string projectId, string cutKey, CancellationToken cancellationToken = default);

    Task SaveAsync(string projectId, CutDrawingDocument document, CancellationToken cancellationToken = default);

    Task DeleteAsync(string projectId, string cutKey, CancellationToken cancellationToken = default);
}

public sealed class JsonCutDrawingStore : ICutDrawingStore
{
    private static readonly string RootDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CutLab",
        "drawings");

    public async Task<CutDrawingDocument?> LoadAsync(
        string projectId,
        string cutKey,
        CancellationToken cancellationToken = default)
    {
        var path = BuildPath(projectId, cutKey);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            return await System.Text.Json.JsonSerializer.DeserializeAsync<CutDrawingDocument>(stream, cancellationToken: cancellationToken);
        }
        catch (IOException)
        {
            return null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public async Task SaveAsync(
        string projectId,
        CutDrawingDocument document,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(RootDirectory, Sanitize(projectId));
        Directory.CreateDirectory(directory);

        document.UpdatedAt = DateTimeOffset.UtcNow;
        var path = BuildPath(projectId, document.CutKey);
        await using var stream = File.Create(path);
        await System.Text.Json.JsonSerializer.SerializeAsync(
            stream,
            document,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true },
            cancellationToken);
    }

    public Task DeleteAsync(string projectId, string cutKey, CancellationToken cancellationToken = default)
    {
        var path = BuildPath(projectId, cutKey);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private static string BuildPath(string projectId, string cutKey) =>
        Path.Combine(RootDirectory, Sanitize(projectId), $"{Sanitize(cutKey)}.json");

    private static string Sanitize(string value)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(invalid, '_');
        }

        return string.IsNullOrWhiteSpace(value) ? "default" : value.Trim();
    }
}
