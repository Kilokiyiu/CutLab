namespace CutLab.Infrastructure.Persistence;

using System.Text.Json;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

internal sealed class JsonOperationBatchRepository : IOperationBatchRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storeDirectory;
    private readonly object _gate = new();

    public JsonOperationBatchRepository(string storeDirectory)
    {
        _storeDirectory = storeDirectory;
        Directory.CreateDirectory(_storeDirectory);
    }

    public Task SaveAsync(OperationBatch batch, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var path = GetPath(batch.ProjectId);
            var list = LoadList(path);
            list.RemoveAll(item => item.Id == batch.Id);
            list.Add(OperationBatchDto.FromDomain(batch));
            list = list
                .OrderByDescending(item => item.AppliedAt ?? DateTimeOffset.MinValue)
                .Take(100)
                .ToList();
            AtomicWrite(path, list);
        }

        return Task.CompletedTask;
    }

    public Task<OperationBatch?> GetLastAppliedAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var batch = LoadList(GetPath(projectId))
                .Where(item => item.Status == BatchStatus.Applied)
                .OrderByDescending(item => item.AppliedAt)
                .Select(item => item.ToDomain())
                .FirstOrDefault(item => item is not null);
            return Task.FromResult(batch);
        }
    }

    public Task<IReadOnlyList<OperationBatch>> ListRecentAsync(
        ProjectId projectId,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var batches = LoadList(GetPath(projectId))
                .OrderByDescending(item => item.AppliedAt ?? DateTimeOffset.MinValue)
                .Take(limit)
                .Select(item => item.ToDomain())
                .Where(item => item is not null)
                .Cast<OperationBatch>()
                .ToList();
            return Task.FromResult<IReadOnlyList<OperationBatch>>(batches);
        }
    }

    public Task<IReadOnlyList<OperationBatch>> ListPendingAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var batches = LoadList(GetPath(projectId))
                .Where(item => item.Status == BatchStatus.Pending)
                .Select(item => item.ToDomain())
                .Where(item => item is not null)
                .Cast<OperationBatch>()
                .ToList();
            return Task.FromResult<IReadOnlyList<OperationBatch>>(batches);
        }
    }

    public Task<OperationBatch?> GetByIdAsync(
        ProjectId projectId,
        Guid batchId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var batch = LoadList(GetPath(projectId))
                .Where(item => item.Id == batchId)
                .Select(item => item.ToDomain())
                .FirstOrDefault(item => item is not null);
            return Task.FromResult(batch);
        }
    }

    private string GetPath(ProjectId projectId) =>
        Path.Combine(_storeDirectory, $"{projectId.Value:N}.operations.json");

    private List<OperationBatchDto> LoadList(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<OperationBatchDto>>(json, JsonOptions) ?? [];
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"操作历史无法读取：{path}（{ex.Message}）", ex);
        }
    }

    private static void AtomicWrite(string path, List<OperationBatchDto> list)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = path + ".tmp";
        var json = JsonSerializer.Serialize(list, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Copy(tempPath, path, overwrite: true);
        File.Delete(tempPath);
    }

    private sealed class OperationBatchDto
    {
        public Guid Id { get; set; }
        public Guid ProjectId { get; set; }
        public BatchOperationType OperationType { get; set; }
        public BatchStatus Status { get; set; }
        public DateTimeOffset? AppliedAt { get; set; }
        public List<OperationEntryDto> Entries { get; set; } = [];

        public static OperationBatchDto FromDomain(OperationBatch batch) =>
            new()
            {
                Id = batch.Id,
                ProjectId = batch.ProjectId.Value,
                OperationType = batch.OperationType,
                Status = batch.Status,
                AppliedAt = batch.AppliedAt,
                Entries = batch.Entries.Select(OperationEntryDto.FromDomain).ToList()
            };

        public OperationBatch? ToDomain()
        {
            try
            {
                var entries = Entries.Select(entry => entry.ToDomain()).ToList();
                return OperationBatch.Restore(
                    Id,
                    new ProjectId(ProjectId),
                    OperationType,
                    Status,
                    AppliedAt,
                    entries);
            }
            catch
            {
                return null;
            }
        }
    }

    private sealed class OperationEntryDto
    {
        public Guid Id { get; set; }
        public OperationKind Kind { get; set; }
        public string SourcePath { get; set; } = string.Empty;
        public string TargetPath { get; set; } = string.Empty;
        public bool Success { get; set; }
        public long? CompletedSize { get; set; }
        public long? CompletedLastWriteTimeUtcTicks { get; set; }

        public static OperationEntryDto FromDomain(FileOperationEntry entry) =>
            new()
            {
                Id = entry.Id,
                Kind = entry.Kind,
                SourcePath = entry.SourcePath.Value,
                TargetPath = entry.TargetPath.Value,
                Success = entry.Success,
                CompletedSize = entry.CompletedSize,
                CompletedLastWriteTimeUtcTicks = entry.CompletedLastWriteTimeUtcTicks
            };

        public FileOperationEntry ToDomain() =>
            FileOperationEntry.Restore(
                Id,
                Kind,
                new FilePath(SourcePath),
                new FilePath(TargetPath),
                Success,
                CompletedSize,
                CompletedLastWriteTimeUtcTicks);
    }
}
