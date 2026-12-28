namespace CutLab.App.Services;

using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class CutCatalogEntry
{
    public Guid AssetId { get; set; }

    public string CutId { get; set; } = string.Empty;

    public int? Episode { get; set; }

    public int? Scene { get; set; }

    public int? Cut { get; set; }

    public string? InsertSuffix { get; set; }

    public string SourcePath { get; set; } = string.Empty;

    public string SourceName { get; set; } = string.Empty;

    public string TargetDisplay { get; set; } = string.Empty;

    public string Status { get; set; } = "Pending";

    public string Message { get; set; } = string.Empty;

    public string? AssetTypeLabel { get; set; }

    public string Note { get; set; } = string.Empty;

    public bool IsPlaceholder { get; set; }

    public bool IsMissingCut { get; set; }

    public bool IsManuallyEdited { get; set; }
}

public sealed class CutCatalogDocument
{
    public Guid ProjectId { get; set; }

    public string SourcePath { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<CutCatalogEntry> Entries { get; set; } = [];
}

public interface ICutCatalogStore
{
    CutCatalogDocument? Load(Guid projectId);

    void Save(CutCatalogDocument document);

    void Delete(Guid projectId);
}

public sealed class JsonCutCatalogStore : ICutCatalogStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _directory;

    public JsonCutCatalogStore(string? directory = null)
    {
        _directory = directory
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CutLab",
                "catalogs");
        Directory.CreateDirectory(_directory);
    }

    public CutCatalogDocument? Load(Guid projectId)
    {
        var path = GetPath(projectId);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<CutCatalogDocument>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Save(CutCatalogDocument document)
    {
        Directory.CreateDirectory(_directory);
        document.UpdatedAt = DateTimeOffset.UtcNow;
        var json = JsonSerializer.Serialize(document, JsonOptions);
        File.WriteAllText(GetPath(document.ProjectId), json);
    }

    public void Delete(Guid projectId)
    {
        var path = GetPath(projectId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string GetPath(Guid projectId) =>
        Path.Combine(_directory, $"{projectId:D}.json");
}
