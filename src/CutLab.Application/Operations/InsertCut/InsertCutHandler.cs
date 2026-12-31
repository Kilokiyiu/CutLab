namespace CutLab.Application.Operations.InsertCut;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.Services;
using CutLab.Domain.ValueObjects;

public sealed record InsertCutCommand(
    ProjectId ProjectId,
    Guid SessionId,
    int Episode,
    int Scene,
    int AfterCut,
    AssetType AssetType,
    bool UnrecognizedOnly,
    bool DryRun,
    ConflictResolutionStrategy ConflictStrategy = ConflictResolutionStrategy.Fail);

public sealed record InsertCutResult(
    bool DryRun,
    CutNumber InsertCutNumber,
    int ReadyCount,
    int RenamedCount,
    int SkippedCount,
    int ShiftedCount,
    Guid? BatchId,
    IReadOnlyList<RenamePlanItem> Items,
    IReadOnlyList<ScanInventoryItem> PreviewItems);

public sealed partial class InsertCutHandler
{
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly IScanSessionRepository _sessionRepository;
    private readonly ICutRegistryRepository _registryRepository;
    private readonly IOperationBatchRepository _batchRepository;
    private readonly IFileSystemGateway _fileSystemGateway;
    private readonly INamingService _namingService;
    private readonly IUnitOfWork _unitOfWork;

    public InsertCutHandler(
        IAnimationProjectRepository projectRepository,
        IScanSessionRepository sessionRepository,
        ICutRegistryRepository registryRepository,
        IOperationBatchRepository batchRepository,
        IFileSystemGateway fileSystemGateway,
        INamingService namingService,
        IUnitOfWork unitOfWork)
    {
        _projectRepository = projectRepository;
        _sessionRepository = sessionRepository;
        _registryRepository = registryRepository;
        _batchRepository = batchRepository;
        _fileSystemGateway = fileSystemGateway;
        _namingService = namingService;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<InsertCutResult>> HandleAsync(
        InsertCutCommand command,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var project = await _projectRepository.GetByIdAsync(command.ProjectId, cancellationToken);
        if (project is null)
        {
            return Result.Failure<InsertCutResult>("项目不存在。");
        }

        var session = await _sessionRepository.GetByIdAsync(command.SessionId, cancellationToken);
        if (session is null)
        {
            return Result.Failure<InsertCutResult>("扫描会话不存在。");
        }

        if (session.ProjectId != command.ProjectId)
        {
            return Result.Failure<InsertCutResult>("扫描会话与项目不匹配。");
        }

        if (command.Episode < 1 || command.Scene < 1)
        {
            return Result.Failure<InsertCutResult>("请先选择要插卡的集和场。");
        }

        var shiftPlanResult = CutInsertShiftPlanner.Build(session, command.Episode, command.Scene, command.AfterCut);
        if (shiftPlanResult.IsFailure || shiftPlanResult.Value is null)
        {
            return Result.Failure<InsertCutResult>(shiftPlanResult.Error ?? "无法计算插卡方案。");
        }

        var shiftPlan = shiftPlanResult.Value;
        var versionTag = project.DefaultVersionTag;
        var items = BuildRenameItems(session, project, shiftPlan, command, versionTag);
        var readyItems = items.Where(item => item.Status == RenamePlanStatus.Ready).ToList();
        var previewItems = InsertCutPreviewBuilder.Build(
            session,
            shiftPlan,
            items,
            project,
            _namingService,
            command.AssetType,
            versionTag);

        if (command.DryRun)
        {
            return Result.Success(new InsertCutResult(
                true,
                shiftPlan.InsertCut,
                readyItems.Count,
                0,
                items.Count - readyItems.Count,
                shiftPlan.RenumberMap.Count,
                null,
                items,
                previewItems));
        }

        await UpdateRegistryAsync(
            command.ProjectId,
            session,
            shiftPlan,
            cancellationToken);

        if (readyItems.Count == 0)
        {
            return Result.Success(new InsertCutResult(
                false,
                shiftPlan.InsertCut,
                0,
                0,
                items.Count,
                shiftPlan.RenumberMap.Count,
                null,
                items,
                previewItems));
        }

        var batch = OperationBatch.Create(command.ProjectId, BatchOperationType.Rename);
        AddStagedRenameEntries(batch, readyItems);

        var commitResult = await OperationBatchCommit.SavePlanApplyAndCompleteAsync(
            batch,
            _batchRepository,
            _fileSystemGateway,
            progress,
            cancellationToken);
        if (commitResult.IsFailure)
        {
            return Result.Failure<InsertCutResult>(commitResult.Error ?? "插卡重命名未完成。");
        }

        await _unitOfWork.CommitAsync(cancellationToken);

        var renamedCount = readyItems.Count; // Complete() already guarantees all staged ops succeeded (incl. two-phase temps).
        return Result.Success(new InsertCutResult(
            false,
            shiftPlan.InsertCut,
            readyItems.Count,
            renamedCount,
            items.Count - renamedCount,
            shiftPlan.RenumberMap.Count,
            batch.Id,
            items,
            previewItems));
    }

    private async Task UpdateRegistryAsync(
        ProjectId projectId,
        ScanSession session,
        InsertShiftPlan shiftPlan,
        CancellationToken cancellationToken)
    {
        var insertCut = shiftPlan.InsertCut;
        var recognizedCuts = session.GetRecognized()
            .Where(asset => asset.ParsedCut is { } cut
                            && cut.Episode == insertCut.Episode
                            && cut.Scene == insertCut.Scene)
            .Select(asset => asset.ParsedCut!.Value)
            .Distinct()
            .ToList();

        if (recognizedCuts.Count == 0)
        {
            return;
        }

        var scopeFrom = Math.Min(recognizedCuts.Min(cut => cut.Cut), insertCut.Cut);
        var scopeTo = Math.Max(recognizedCuts.Max(cut => cut.Cut), insertCut.Cut) + 1;

        var scope = new CutScope(
            new EpisodeNumber(insertCut.Episode),
            insertCut.Scene,
            new CutNumber(insertCut.Episode, insertCut.Scene, scopeFrom),
            new CutNumber(insertCut.Episode, insertCut.Scene, scopeTo));

        var registry = await _registryRepository.GetByProjectAsync(projectId, scope, cancellationToken)
                       ?? CutRegistry.Create(projectId, scope);

        foreach (var cut in recognizedCuts)
        {
            registry.RegisterCut(cut);
        }

        registry.RegisterCut(shiftPlan.InsertCut);
        await _registryRepository.SaveAsync(registry, cancellationToken);
    }

    private List<RenamePlanItem> BuildRenameItems(
        ScanSession session,
        AnimationProject project,
        InsertShiftPlan shiftPlan,
        InsertCutCommand command,
        VersionTag? versionTag)
    {
        var candidates = new List<RenameCandidate>();

        foreach (var asset in session.Assets)
        {
            CutNumber? targetCut = null;

            if (asset.ParsedCut is { } parsedCut
                && shiftPlan.RenumberMap.TryGetValue(parsedCut, out var shiftedCut))
            {
                targetCut = shiftedCut;
            }
            else if (command.UnrecognizedOnly
                     && asset.RecognitionStatus == RecognitionStatus.Unrecognized)
            {
                targetCut = shiftPlan.InsertCut;
            }

            if (targetCut is null)
            {
                continue;
            }

            var assetType = asset.AssetType ?? command.AssetType;
            var extension = Path.GetExtension(asset.OriginalPath.Value);
            var effectiveVersionTag = asset.VersionTag ?? versionTag;
            var naming = _namingService.GenerateFileName(
                project.NamingConvention,
                targetCut.Value,
                assetType,
                extension,
                effectiveVersionTag);

            if (naming.IsFailure)
            {
                candidates.Add(new RenameCandidate(
                    asset.Id,
                    asset.OriginalPath,
                    asset.OriginalPath,
                    new FileName(Path.GetFileName(asset.OriginalPath.Value)),
                    RenamePlanStatus.Skipped,
                    naming.Error ?? "无法生成目标文件名。"));
                continue;
            }

            var directory = Path.GetDirectoryName(asset.OriginalPath.Value) ?? string.Empty;
            var targetFullPath = Path.Combine(directory, naming.Value.Value);
            var targetPath = new FilePath(targetFullPath);
            var samePath = string.Equals(
                asset.OriginalPath.Value,
                targetFullPath,
                StringComparison.OrdinalIgnoreCase);

            candidates.Add(new RenameCandidate(
                asset.Id,
                asset.OriginalPath,
                targetPath,
                naming.Value,
                samePath ? RenamePlanStatus.AlreadyNamed : RenamePlanStatus.Ready,
                samePath ? "已是目标卡号。" : null));
        }

        var movingSourcePaths = new HashSet<string>(
            candidates
                .Where(candidate => candidate.Status == RenamePlanStatus.Ready)
                .Select(candidate => candidate.SourcePath.Value),
            StringComparer.OrdinalIgnoreCase);

        var items = new List<RenamePlanItem>();
        var targetPaths = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            if (candidate.Status is RenamePlanStatus.Skipped or RenamePlanStatus.AlreadyNamed)
            {
                items.Add(candidate.ToPlanItem());
                continue;
            }

            var resolution = TargetPathConflictResolver.ResolveRename(
                candidate.TargetPath.Value,
                candidate.ProposedFileName,
                candidate.AssetId,
                targetPaths,
                command.ConflictStrategy,
                movingSourcePaths);

            items.Add(new RenamePlanItem(
                candidate.AssetId,
                candidate.SourcePath,
                resolution.TargetPath,
                resolution.ProposedFileName,
                resolution.Status,
                resolution.Message));
        }

        return items;
    }

    private sealed record RenameCandidate(
        Guid AssetId,
        FilePath SourcePath,
        FilePath TargetPath,
        FileName ProposedFileName,
        RenamePlanStatus Status,
        string? Message)
    {
        public RenamePlanItem ToPlanItem() =>
            new(AssetId, SourcePath, TargetPath, ProposedFileName, Status, Message);
    }

    private static void AddStagedRenameEntries(OperationBatch batch, IReadOnlyList<RenamePlanItem> readyItems)
    {
        var staging = new List<(FilePath TempPath, FilePath TargetPath)>();
        foreach (var item in readyItems)
        {
            var directory = Path.GetDirectoryName(item.SourcePath.Value) ?? string.Empty;
            var extension = Path.GetExtension(item.SourcePath.Value);
            var tempPath = new FilePath(Path.Combine(directory, $".cutlab-{item.AssetId:N}{extension}"));
            batch.AddEntry(OperationKind.Rename, item.SourcePath, tempPath);
            staging.Add((tempPath, item.TargetPath));
        }

        foreach (var (tempPath, targetPath) in staging)
        {
            batch.AddEntry(OperationKind.Rename, tempPath, targetPath);
        }
    }
}
