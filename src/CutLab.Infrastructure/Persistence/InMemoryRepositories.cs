namespace CutLab.Infrastructure.Persistence;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Cuts;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

internal sealed class InMemoryCutRegistryRepository : ICutRegistryRepository
{
    private readonly Dictionary<string, CutRegistry> _store = [];

    public Task<CutRegistry?> GetByProjectAsync(
        ProjectId projectId,
        CutScope scope,
        CancellationToken cancellationToken = default)
    {
        _store.TryGetValue(BuildKey(projectId, scope), out var registry);
        return Task.FromResult(registry);
    }

    public Task SaveAsync(CutRegistry registry, CancellationToken cancellationToken = default)
    {
        _store[BuildKey(registry.ProjectId, registry.Scope)] = registry;
        return Task.CompletedTask;
    }

    private static string BuildKey(ProjectId projectId, CutScope scope) =>
        $"{projectId.Value}:{scope.Episode.Value}:{scope.Scene}:{scope.From.Cut}:{scope.To.Cut}";
}

internal sealed class InMemoryOperationBatchRepository : IOperationBatchRepository
{
    private readonly List<OperationBatch> _batches = [];

    public Task SaveAsync(OperationBatch batch, CancellationToken cancellationToken = default)
    {
        _batches.RemoveAll(b => b.Id == batch.Id);
        _batches.Add(Clone(batch));
        return Task.CompletedTask;
    }

    public Task<OperationBatch?> GetLastAppliedAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var batch = _batches
            .Where(b => b.ProjectId == projectId && b.Status == BatchStatus.Applied)
            .OrderByDescending(b => b.AppliedAt)
            .Select(Clone)
            .FirstOrDefault();

        return Task.FromResult(batch);
    }

    public Task<IReadOnlyList<OperationBatch>> ListRecentAsync(
        ProjectId projectId,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var batches = _batches
            .Where(b => b.ProjectId == projectId)
            .OrderByDescending(b => b.AppliedAt ?? DateTimeOffset.MinValue)
            .Take(limit)
            .Select(Clone)
            .ToList();

        return Task.FromResult<IReadOnlyList<OperationBatch>>(batches);
    }

    public Task<IReadOnlyList<OperationBatch>> ListPendingAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var batches = _batches
            .Where(b => b.ProjectId == projectId && b.Status == BatchStatus.Pending)
            .Select(Clone)
            .ToList();
        return Task.FromResult<IReadOnlyList<OperationBatch>>(batches);
    }

    public Task<OperationBatch?> GetByIdAsync(
        ProjectId projectId,
        Guid batchId,
        CancellationToken cancellationToken = default)
    {
        var batch = _batches.FirstOrDefault(b => b.ProjectId == projectId && b.Id == batchId);
        return Task.FromResult(batch is null ? null : Clone(batch));
    }

    private static OperationBatch Clone(OperationBatch batch) =>
        OperationBatch.Restore(
            batch.Id,
            batch.ProjectId,
            batch.OperationType,
            batch.Status,
            batch.AppliedAt,
            batch.Entries.Select(entry => FileOperationEntry.Restore(
                entry.Id,
                entry.Kind,
                entry.SourcePath,
                entry.TargetPath,
                entry.Success,
                entry.CompletedSize,
                entry.CompletedLastWriteTimeUtcTicks)));
}

internal sealed class JsonUnitOfWork : Application.Common.Interfaces.IUnitOfWork
{
    public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
