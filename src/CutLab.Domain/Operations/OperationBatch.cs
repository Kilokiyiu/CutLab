namespace CutLab.Domain.Operations;

using CutLab.Domain.Common;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

public sealed class FileOperationEntry : Entity<Guid>
{
    internal FileOperationEntry(OperationKind kind, FilePath sourcePath, FilePath targetPath)
    {
        Id = Guid.NewGuid();
        Kind = kind;
        SourcePath = sourcePath;
        TargetPath = targetPath;
    }

    private FileOperationEntry(
        Guid id,
        OperationKind kind,
        FilePath sourcePath,
        FilePath targetPath,
        bool success,
        long? completedSize,
        long? completedLastWriteTimeUtcTicks)
    {
        Id = id;
        Kind = kind;
        SourcePath = sourcePath;
        TargetPath = targetPath;
        Success = success;
        CompletedSize = completedSize;
        CompletedLastWriteTimeUtcTicks = completedLastWriteTimeUtcTicks;
    }

    public OperationKind Kind { get; }

    public FilePath SourcePath { get; }

    public FilePath TargetPath { get; }

    public bool Success { get; private set; }

    public long? CompletedSize { get; private set; }

    public long? CompletedLastWriteTimeUtcTicks { get; private set; }

    public bool HasCompletionStamp =>
        CompletedSize is not null && CompletedLastWriteTimeUtcTicks is not null;

    public void MarkSuccess() => Success = true;

    public void MarkFailed() => Success = false;

    public void RecordCompletion(long size, long lastWriteTimeUtcTicks)
    {
        CompletedSize = size;
        CompletedLastWriteTimeUtcTicks = lastWriteTimeUtcTicks;
    }

    public bool MatchesCompletionStamp(long size, long lastWriteTimeUtcTicks) =>
        HasCompletionStamp
        && CompletedSize == size
        && CompletedLastWriteTimeUtcTicks == lastWriteTimeUtcTicks;

    public static FileOperationEntry Restore(
        Guid id,
        OperationKind kind,
        FilePath sourcePath,
        FilePath targetPath,
        bool success,
        long? completedSize = null,
        long? completedLastWriteTimeUtcTicks = null) =>
        new(id, kind, sourcePath, targetPath, success, completedSize, completedLastWriteTimeUtcTicks);
}

public sealed class OperationBatch : AggregateRoot<Guid>
{
    private readonly List<FileOperationEntry> _entries = [];

    private OperationBatch(
        Guid id,
        ProjectId projectId,
        BatchOperationType operationType)
    {
        Id = id;
        ProjectId = projectId;
        OperationType = operationType;
        Status = BatchStatus.Pending;
    }

    private OperationBatch(
        Guid id,
        ProjectId projectId,
        BatchOperationType operationType,
        BatchStatus status,
        DateTimeOffset? appliedAt,
        IEnumerable<FileOperationEntry> entries)
    {
        Id = id;
        ProjectId = projectId;
        OperationType = operationType;
        Status = status;
        AppliedAt = appliedAt;
        _entries.AddRange(entries);
    }

    public ProjectId ProjectId { get; }

    public BatchOperationType OperationType { get; }

    public BatchStatus Status { get; private set; }

    public DateTimeOffset? AppliedAt { get; private set; }

    public IReadOnlyList<FileOperationEntry> Entries => _entries.AsReadOnly();

    public static OperationBatch Create(ProjectId projectId, BatchOperationType operationType) =>
        new(Guid.NewGuid(), projectId, operationType);

    public static OperationBatch Restore(
        Guid id,
        ProjectId projectId,
        BatchOperationType operationType,
        BatchStatus status,
        DateTimeOffset? appliedAt,
        IEnumerable<FileOperationEntry> entries) =>
        new(id, projectId, operationType, status, appliedAt, entries);

    public FileOperationEntry AddEntry(OperationKind kind, FilePath sourcePath, FilePath targetPath)
    {
        var entry = new FileOperationEntry(kind, sourcePath, targetPath);
        _entries.Add(entry);
        return entry;
    }

    public Result Complete()
    {
        if (Status != BatchStatus.Pending)
        {
            return Result.Failure("仅待执行批次可以完成。");
        }

        if (_entries.Count == 0)
        {
            return Result.Failure("没有可执行的操作。");
        }

        var failed = _entries.Where(entry => !entry.Success).ToList();
        if (failed.Count > 0)
        {
            var sample = string.Join("；", failed.Take(5).Select(entry => entry.SourcePath.Value));
            return Result.Failure(
                failed.Count == _entries.Count
                    ? $"批量操作失败并已回滚：{sample}"
                    : $"批量操作存在失败项并已回滚：{sample}");
        }

        Status = BatchStatus.Applied;
        AppliedAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public Result Undo()
    {
        if (Status != BatchStatus.Applied)
        {
            return Result.Failure("仅已应用批次可以撤销。");
        }

        Status = BatchStatus.Undone;
        return Result.Success();
    }

    public Result CloseIncomplete()
    {
        if (Status != BatchStatus.Pending)
        {
            return Result.Failure("仅未完成批次可以结束。");
        }

        Status = BatchStatus.Interrupted;
        return Result.Success();
    }

    public bool CanUndo() => Status == BatchStatus.Applied;

    public IReadOnlyList<FileOperationEntry> GetSuccessfulEntries() =>
        _entries.Where(entry => entry.Success).ToList();
}
