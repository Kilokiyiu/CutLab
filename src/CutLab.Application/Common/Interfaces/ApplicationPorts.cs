namespace CutLab.Application.Common.Interfaces;

using CutLab.Application.Common;
using CutLab.Domain.Operations;
using CutLab.Domain.ValueObjects;

public interface IFileSystemGateway
{
    IAsyncEnumerable<FilePath> EnumerateFilesAsync(
        WorkspacePath root,
        bool recursive,
        CancellationToken cancellationToken = default);

    Task ApplyOperationsAsync(
        OperationBatch batch,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FileOperationRevertResult>> RevertOperationsAsync(
        OperationBatch batch,
        CancellationToken cancellationToken = default);

    IReadOnlyList<IncompleteBatchItemReport> InspectIncompleteBatch(OperationBatch batch);

    Task<IReadOnlyList<FileOperationRevertResult>> RevertSafeIncompleteEntriesAsync(
        OperationBatch batch,
        CancellationToken cancellationToken = default);

    // 复制归档会顺带建出卡号目录。撤销或回滚删掉复制件后，这些空目录也要去掉，但不能删掉 stopDirectory 本身。
    void RemoveEmptyCopyAncestors(OperationBatch batch, string stopDirectory);
}

public sealed record OperationProgress(int Completed, int Total, string? CurrentFile);

public interface IUnitOfWork
{
    Task CommitAsync(CancellationToken cancellationToken = default);
}
