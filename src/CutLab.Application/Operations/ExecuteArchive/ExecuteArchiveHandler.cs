namespace CutLab.Application.Operations.ExecuteArchive;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.Services;
using CutLab.Domain.ValueObjects;

public sealed record ExecuteArchiveCommand(
    ProjectId ProjectId,
    Guid? SessionId,
    ArchiveExecutionMode Mode,
    bool DryRun,
    ConflictResolutionStrategy ConflictStrategy = ConflictResolutionStrategy.Fail,
    string? ExpectedFingerprint = null);

public sealed record ExecuteArchiveResult(
    bool DryRun,
    ArchiveExecutionMode Mode,
    int ReadyCount,
    int ExecutedCount,
    int SkippedCount,
    Guid? BatchId,
    IReadOnlyList<ArchivePlanItem> Items,
    string Fingerprint);

public sealed class ExecuteArchiveHandler
{
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly IScanSessionRepository _sessionRepository;
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly IOperationBatchRepository _batchRepository;
    private readonly IFileSystemGateway _fileSystemGateway;
    private readonly IArchivePathResolver _archivePathResolver;
    private readonly INamingService _namingService;
    private readonly IUnitOfWork _unitOfWork;

    public ExecuteArchiveHandler(
        IAnimationProjectRepository projectRepository,
        IScanSessionRepository sessionRepository,
        ICutPlanRepository cutPlanRepository,
        IOperationBatchRepository batchRepository,
        IFileSystemGateway fileSystemGateway,
        IArchivePathResolver archivePathResolver,
        INamingService namingService,
        IUnitOfWork unitOfWork)
    {
        _projectRepository = projectRepository;
        _sessionRepository = sessionRepository;
        _cutPlanRepository = cutPlanRepository;
        _batchRepository = batchRepository;
        _fileSystemGateway = fileSystemGateway;
        _archivePathResolver = archivePathResolver;
        _namingService = namingService;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<ExecuteArchiveResult>> HandleAsync(
        ExecuteArchiveCommand command,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var project = await _projectRepository.GetByIdAsync(command.ProjectId, cancellationToken);
        if (project is null)
        {
            return Result.Failure<ExecuteArchiveResult>("项目不存在。");
        }

        CutPlan? plan;
        try
        {
            plan = await _cutPlanRepository.GetByProjectAsync(command.ProjectId, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<ExecuteArchiveResult>(ex.Message);
        }

        if (plan is not null)
        {
            return await HandleCutPlanArchiveAsync(project, plan, command, progress, cancellationToken);
        }

        return await HandleSessionArchiveAsync(project, command, progress, cancellationToken);
    }

    private async Task<Result<ExecuteArchiveResult>> HandleCutPlanArchiveAsync(
        AnimationProject project,
        CutPlan plan,
        ExecuteArchiveCommand command,
        IProgress<OperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var items = ArchivePlanBuilder.BuildCopyPlan(
            project,
            plan,
            _archivePathResolver,
            _namingService,
            command.ConflictStrategy);
        var fingerprint = ArchivePlanBuilder.ComputeFingerprint(items);
        var readyItems = items.Where(item => item.Status == ArchivePlanStatus.Ready).ToList();

        if (command.DryRun)
        {
            return Result.Success(new ExecuteArchiveResult(
                true,
                ArchiveExecutionMode.CopyFiles,
                readyItems.Count,
                0,
                items.Count(item => item.Status != ArchivePlanStatus.Ready),
                null,
                items,
                fingerprint));
        }

        if (!string.Equals(command.ExpectedFingerprint, fingerprint, StringComparison.Ordinal))
        {
            return Result.Failure<ExecuteArchiveResult>("预览之后文件或归档位置有变化，请重新核对后再执行。");
        }

        if (readyItems.Count == 0)
        {
            return Result.Failure<ExecuteArchiveResult>("没有可执行的归档项。");
        }

        var batch = OperationBatch.Create(command.ProjectId, BatchOperationType.Copy);
        foreach (var item in readyItems)
        {
            if (item.OperationKind == ArchiveOperationKind.CreateDirectory)
            {
                batch.AddEntry(OperationKind.CreateDirectory, item.TargetPath, item.TargetPath);
            }
            else if (item.SourcePath is { } sourcePath)
            {
                batch.AddEntry(OperationKind.Copy, sourcePath, item.TargetPath);
            }
        }

        var commitResult = await OperationBatchCommit.SavePlanApplyAndCompleteAsync(
            batch,
            _batchRepository,
            _fileSystemGateway,
            progress,
            cancellationToken);
        if (commitResult.IsFailure)
        {
            TryRemoveRolledBackCopyDirectories(project, batch);
            return Result.Failure<ExecuteArchiveResult>(commitResult.Error ?? "归档未完成。");
        }

        foreach (var item in readyItems.Where(item =>
                     item.OperationKind == ArchiveOperationKind.CopyFile && item.MountId is not null))
        {
            var recorded = plan.RecordMountArchive(item.MountId!.Value, item.TargetPath);
            if (recorded.IsFailure)
            {
                return Result.Failure<ExecuteArchiveResult>(recorded.Error ?? "归档位置未能写入镜头卡。");
            }
        }

        await _cutPlanRepository.SaveAsync(plan, cancellationToken);
        await _unitOfWork.CommitAsync(cancellationToken);

        var executedCount = batch.GetSuccessfulEntries().Count;
        return Result.Success(new ExecuteArchiveResult(
            false,
            ArchiveExecutionMode.CopyFiles,
            readyItems.Count,
            executedCount,
            items.Count(item => item.Status != ArchivePlanStatus.Ready),
            batch.Id,
            items,
            fingerprint));
    }

    private async Task<Result<ExecuteArchiveResult>> HandleSessionArchiveAsync(
        AnimationProject project,
        ExecuteArchiveCommand command,
        IProgress<OperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (command.SessionId is null)
        {
            return Result.Failure<ExecuteArchiveResult>("扫描会话不存在。");
        }

        var session = await _sessionRepository.GetByIdAsync(command.SessionId.Value, cancellationToken);
        if (session is null)
        {
            return Result.Failure<ExecuteArchiveResult>("扫描会话不存在。");
        }

        if (session.ProjectId != command.ProjectId)
        {
            return Result.Failure<ExecuteArchiveResult>("扫描会话与项目不匹配。");
        }

        var items = ArchivePlanBuilder.Build(
            project,
            session,
            _archivePathResolver,
            command.Mode,
            command.ConflictStrategy);
        var fingerprint = ArchivePlanBuilder.ComputeFingerprint(items);
        var readyItems = items.Where(item => item.Status == ArchivePlanStatus.Ready).ToList();

        if (command.DryRun)
        {
            return Result.Success(new ExecuteArchiveResult(
                true,
                command.Mode,
                readyItems.Count,
                0,
                items.Count - readyItems.Count,
                null,
                items,
                fingerprint));
        }

        if (readyItems.Count == 0)
        {
            return Result.Failure<ExecuteArchiveResult>("没有可执行的归档项。");
        }

        var batch = OperationBatch.Create(
            command.ProjectId,
            command.Mode == ArchiveExecutionMode.CreateDirectoriesOnly
                ? BatchOperationType.CreateDirectories
                : BatchOperationType.Move);

        foreach (var item in readyItems)
        {
            if (item.OperationKind == ArchiveOperationKind.CreateDirectory)
            {
                batch.AddEntry(OperationKind.CreateDirectory, item.TargetPath, item.TargetPath);
            }
            else if (item.SourcePath is { } sourcePath)
            {
                batch.AddEntry(OperationKind.Move, sourcePath, item.TargetPath);
            }
        }

        var commitResult = await OperationBatchCommit.SavePlanApplyAndCompleteAsync(
            batch,
            _batchRepository,
            _fileSystemGateway,
            progress,
            cancellationToken);
        if (commitResult.IsFailure)
        {
            return Result.Failure<ExecuteArchiveResult>(commitResult.Error ?? "归档未完成。");
        }

        await _unitOfWork.CommitAsync(cancellationToken);

        var executedCount = batch.GetSuccessfulEntries().Count;
        return Result.Success(new ExecuteArchiveResult(
            false,
            command.Mode,
            readyItems.Count,
            executedCount,
            items.Count - executedCount,
            batch.Id,
            items,
            fingerprint));
    }

    private void TryRemoveRolledBackCopyDirectories(AnimationProject project, OperationBatch batch)
    {
        if (batch.OperationType != BatchOperationType.Copy)
        {
            return;
        }

        // 完成记录保存失败时复制件还在，不能清目录。只有回滚后一项都没留下，才去掉空目录。
        if (batch.Entries.Any(entry => entry.Success))
        {
            return;
        }

        _fileSystemGateway.RemoveEmptyCopyAncestors(batch, project.RootPath.Value);
    }
}
