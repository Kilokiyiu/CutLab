namespace CutLab.Application.Common;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Operations;

public static class OperationBatchCommit
{
    public static async Task<Result> SavePlanApplyAndCompleteAsync(
        OperationBatch batch,
        IOperationBatchRepository batchRepository,
        IFileSystemGateway fileSystemGateway,
        IProgress<OperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            await batchRepository.SaveAsync(batch, cancellationToken);
        }
        catch (Exception ex)
        {
            return Result.Failure($"没有可靠的操作计划，未开始写入。{ex.Message}");
        }

        await fileSystemGateway.ApplyOperationsAsync(batch, progress, cancellationToken);

        try
        {
            await batchRepository.SaveAsync(batch, cancellationToken);
        }
        catch (Exception ex)
        {
            return Result.Failure($"文件可能已经写入，但完成记录未能保存。请重新打开项目核对未完成批次。{ex.Message}");
        }

        var completeResult = batch.Complete();
        if (completeResult.IsFailure)
        {
            batch.CloseIncomplete();
            await TrySaveAsync(batchRepository, batch, cancellationToken);
            return completeResult;
        }

        try
        {
            await batchRepository.SaveAsync(batch, cancellationToken);
        }
        catch (Exception ex)
        {
            return Result.Failure($"文件已写入，但操作历史未能标成完成。请重新打开项目核对未完成批次。{ex.Message}");
        }

        return Result.Success();
    }

    private static async Task TrySaveAsync(
        IOperationBatchRepository batchRepository,
        OperationBatch batch,
        CancellationToken cancellationToken)
    {
        try
        {
            await batchRepository.SaveAsync(batch, cancellationToken);
        }
        catch
        {
            // 写入已经回滚或中断。历史保存失败时，重开项目仍可能看到未完成批次。
        }
    }
}
