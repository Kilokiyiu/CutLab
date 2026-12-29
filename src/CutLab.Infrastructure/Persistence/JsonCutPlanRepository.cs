namespace CutLab.Infrastructure.Persistence;

using System.Text.Json;
using CutLab.Application.Common.Interfaces;
using CutLab.Application.Projects.ProjectFolder;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

internal sealed class JsonCutPlanRepository : ICutPlanRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storeDirectory;
    private readonly IProjectFolderStore? _folderStore;

    public JsonCutPlanRepository(string storeDirectory, IProjectFolderStore? folderStore = null)
    {
        _storeDirectory = storeDirectory;
        _folderStore = folderStore;
        Directory.CreateDirectory(_storeDirectory);
    }

    // 文件存在但读不出来时抛出异常，调用方不能把它当成空项目再保存，否则会覆盖用户数据。
    public async Task<CutPlan?> GetByProjectAsync(ProjectId projectId, CancellationToken cancellationToken = default)
    {
        var path = GetPath(projectId);
        if (!File.Exists(path))
        {
            return null;
        }

        CutPlanDto? dto;
        try
        {
            await using var stream = File.OpenRead(path);
            dto = await JsonSerializer.DeserializeAsync<CutPlanDto>(stream, JsonOptions, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"镜头卡数据无法读取：{path}（{ex.Message}）", ex);
        }

        if (dto is null)
        {
            throw new InvalidDataException($"镜头卡数据为空：{path}");
        }

        return dto.ToDomain();
    }

    public async Task SaveAsync(CutPlan plan, CancellationToken cancellationToken = default)
    {
        var path = GetPath(plan.ProjectId);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = path + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, CutPlanDto.FromDomain(plan), JsonOptions, cancellationToken);
        }

        File.Copy(tempPath, path, overwrite: true);
        File.Delete(tempPath);
    }

    private string GetPath(ProjectId projectId)
    {
        if (_folderStore is not null && _folderStore.TryGetFolder(projectId, out var projectFolder))
        {
            return ProjectFolderLayout.CutPlanFilePath(projectFolder);
        }

        return Path.Combine(_storeDirectory, $"{projectId.Value}.json");
    }

    private sealed class CutPlanDto
    {
        public int SchemaVersion { get; set; } = 2;
        public Guid Id { get; set; }
        public Guid ProjectId { get; set; }
        public string SourcePath { get; set; } = string.Empty;
        public List<string> ScannedFolders { get; set; } = [];
        public bool ManualMountWorkflowReady { get; set; }
        public List<CutCardDto> Cards { get; set; } = [];
        public List<string> ManuallyUnmountedPaths { get; set; } = [];
        public List<UnmountedFileDto> UnmountedFiles { get; set; } = [];

        public static CutPlanDto FromDomain(CutPlan plan) =>
            new()
            {
                SchemaVersion = 2,
                Id = plan.Id,
                ProjectId = plan.ProjectId.Value,
                SourcePath = plan.SourcePath,
                ScannedFolders = plan.ScannedFolders.ToList(),
                ManualMountWorkflowReady = plan.ManualMountWorkflowReady,
                Cards = plan.Cards.Select(CutCardDto.FromDomain).ToList(),
                ManuallyUnmountedPaths = plan.ManuallyUnmountedPaths.ToList(),
                UnmountedFiles = plan.UnmountedFiles.Select(UnmountedFileDto.FromDomain).ToList()
            };

        public CutPlan ToDomain() =>
            CutPlan.Restore(
                Id,
                new ProjectId(ProjectId),
                Cards.Select(card => card.ToDomain()),
                ManuallyUnmountedPaths,
                UnmountedFiles.Select(file => file.ToDomain()),
                SourcePath,
                ScannedFolders,
                ManualMountWorkflowReady);
    }

    private sealed class CutCardDto
    {
        public Guid Id { get; set; }
        public int Episode { get; set; }
        public int Scene { get; set; }
        public int Cut { get; set; }
        public string? InsertSuffix { get; set; }
        public string Note { get; set; } = string.Empty;
        public CutProductionStatus Status { get; set; }
        public List<CutMountDto> Mounts { get; set; } = [];

        public static CutCardDto FromDomain(CutCard card) =>
            new()
            {
                Id = card.Id,
                Episode = card.CutNumber.Episode,
                Scene = card.CutNumber.Scene,
                Cut = card.CutNumber.Cut,
                InsertSuffix = card.CutNumber.InsertSuffix,
                Note = card.Note,
                Status = card.Status,
                Mounts = card.Mounts.Select(CutMountDto.FromDomain).ToList()
            };

        public CutCard ToDomain() =>
            CutCard.Restore(
                Id,
                new CutNumber(Episode, Scene, Cut, InsertSuffix),
                Note,
                Status,
                Mounts.Select(mount => mount.ToDomain()));
    }

    private sealed class CutMountDto
    {
        public Guid Id { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public string? AssetTypeLabel { get; set; }
        public string? VersionTag { get; set; }
        public MountSource Source { get; set; }
        public bool IsAdopted { get; set; }
        public string? ArchivedPath { get; set; }

        public static CutMountDto FromDomain(CutMount mount) =>
            new()
            {
                Id = mount.Id,
                FilePath = mount.FilePath.Value,
                AssetTypeLabel = mount.AssetTypeLabel,
                VersionTag = mount.VersionTag?.Value,
                Source = mount.Source,
                IsAdopted = mount.IsAdopted,
                ArchivedPath = mount.ArchivedPath?.Value
            };

        public CutMount ToDomain() =>
            CutMount.Restore(
                Id,
                new FilePath(FilePath),
                AssetTypeLabel,
                VersionTag is null ? null : new VersionTag(VersionTag),
                Source,
                IsAdopted,
                ArchivedPath is null ? null : new FilePath(ArchivedPath));
    }

    private sealed class UnmountedFileDto
    {
        public string FilePath { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;

        public static UnmountedFileDto FromDomain(UnmountedFile file) =>
            new() { FilePath = file.FilePath.Value, Note = file.Note };

        public UnmountedFile ToDomain() => new(new FilePath(FilePath), Note);
    }
}
