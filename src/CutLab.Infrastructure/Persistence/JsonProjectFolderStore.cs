namespace CutLab.Infrastructure.Persistence;

using System.Text.Json;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Projects;

internal sealed class JsonProjectFolderStore : IProjectFolderStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _indexPath;
    private readonly object _gate = new();

    public JsonProjectFolderStore(string indexPath)
    {
        _indexPath = indexPath;
        var directory = Path.GetDirectoryName(indexPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    public void Register(ProjectId projectId, string projectFolder)
    {
        lock (_gate)
        {
            var entries = LoadEntries();
            entries.RemoveAll(entry => entry.Id == projectId.Value);
            entries.Add(new ProjectFolderIndexEntry
            {
                Id = projectId.Value,
                FolderPath = Path.GetFullPath(projectFolder)
            });
            SaveEntries(entries);
        }
    }

    public void Unregister(ProjectId projectId)
    {
        lock (_gate)
        {
            var entries = LoadEntries();
            var removed = entries.RemoveAll(entry => entry.Id == projectId.Value);
            if (removed > 0)
            {
                SaveEntries(entries);
            }
        }
    }

    public bool TryGetFolder(ProjectId projectId, out string projectFolder)
    {
        lock (_gate)
        {
            var match = LoadEntries().FirstOrDefault(entry => entry.Id == projectId.Value);
            if (match is null || string.IsNullOrWhiteSpace(match.FolderPath))
            {
                projectFolder = string.Empty;
                return false;
            }

            projectFolder = match.FolderPath;
            return true;
        }
    }

    public IReadOnlyList<(ProjectId ProjectId, string ProjectFolder)> List()
    {
        lock (_gate)
        {
            return LoadEntries()
                .Where(entry => entry.Id != Guid.Empty && !string.IsNullOrWhiteSpace(entry.FolderPath))
                .Select(entry => (new ProjectId(entry.Id), entry.FolderPath))
                .ToList();
        }
    }

    private List<ProjectFolderIndexEntry> LoadEntries()
    {
        if (!File.Exists(_indexPath))
        {
            return [];
        }

        try
        {
            var json = File.ReadAllText(_indexPath);
            var document = JsonSerializer.Deserialize<ProjectFolderIndexDocument>(json, JsonOptions);
            return document?.Projects ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void SaveEntries(List<ProjectFolderIndexEntry> entries)
    {
        var directory = Path.GetDirectoryName(_indexPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = _indexPath + ".tmp";
        var json = JsonSerializer.Serialize(new ProjectFolderIndexDocument { Projects = entries }, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Copy(tempPath, _indexPath, overwrite: true);
        File.Delete(tempPath);
    }

    private sealed class ProjectFolderIndexDocument
    {
        public List<ProjectFolderIndexEntry> Projects { get; set; } = [];
    }

    private sealed class ProjectFolderIndexEntry
    {
        public Guid Id { get; set; }

        public string FolderPath { get; set; } = string.Empty;
    }
}
