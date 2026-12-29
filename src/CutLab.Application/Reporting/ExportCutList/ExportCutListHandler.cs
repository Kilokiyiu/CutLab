namespace CutLab.Application.Reporting.ExportCutList;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Application.Reporting.CutPlanReport;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.ValueObjects;

public sealed record ExportCutListCommand(
    ProjectId ProjectId,
    Guid? SessionId,
    string OutputPath,
    string? VersionTagFilter = null);

public sealed record ExportCutListResult(string OutputPath, int RowCount);

public sealed class ExportCutListHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly IScanSessionRepository _sessionRepository;
    private readonly ICutListExportService _exportService;

    public ExportCutListHandler(
        ICutPlanRepository cutPlanRepository,
        IAnimationProjectRepository projectRepository,
        IScanSessionRepository sessionRepository,
        ICutListExportService exportService)
    {
        _cutPlanRepository = cutPlanRepository;
        _projectRepository = projectRepository;
        _sessionRepository = sessionRepository;
        _exportService = exportService;
    }

    public async Task<Result<ExportCutListResult>> HandleAsync(
        ExportCutListCommand command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command.OutputPath))
        {
            return Result.Failure<ExportCutListResult>("导出路径不能为空。");
        }

        CutPlan? plan;
        try
        {
            plan = await _cutPlanRepository.GetByProjectAsync(command.ProjectId, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<ExportCutListResult>(ex.Message);
        }

        if (plan is not null)
        {
            if (plan.Cards.Count == 0)
            {
                return Result.Failure<ExportCutListResult>("镜头卡清单为空，没有可导出的清单。");
            }

            var project = await _projectRepository.GetByIdAsync(command.ProjectId, cancellationToken);
            if (project is null)
            {
                return Result.Failure<ExportCutListResult>("项目不存在。");
            }

            try
            {
                var report = CutPlanReportAnalyzer.Analyze(
                    plan,
                    project.Episode.Value,
                    versionTagFilter: command.VersionTagFilter);
                await _exportService.ExportAsync(command.OutputPath, report.CutListRows, cancellationToken);
                return Result.Success(new ExportCutListResult(command.OutputPath, report.CutListRows.Count));
            }
            catch (InvalidOperationException ex)
            {
                return Result.Failure<ExportCutListResult>(ex.Message);
            }
        }

        if (command.SessionId is null)
        {
            return Result.Failure<ExportCutListResult>("扫描会话不存在。");
        }

        var session = await _sessionRepository.GetByIdAsync(command.SessionId.Value, cancellationToken);
        if (session is null)
        {
            return Result.Failure<ExportCutListResult>("扫描会话不存在。");
        }

        if (session.ProjectId != command.ProjectId)
        {
            return Result.Failure<ExportCutListResult>("扫描会话与项目不匹配。");
        }

        var filteredSession = ScanAssetFilter.CreateFilteredView(session, command.VersionTagFilter);
        var renameItems = RenamePlanBuilder.Build(filteredSession)
            .ToDictionary(item => item.AssetId);

        var rows = filteredSession.Assets
            .OrderBy(asset => asset.ParsedCut?.Cut ?? int.MaxValue)
            .ThenBy(asset => asset.OriginalPath.Value, StringComparer.OrdinalIgnoreCase)
            .Select(asset => MapRow(asset, renameItems.GetValueOrDefault(asset.Id)))
            .ToList();

        await _exportService.ExportAsync(command.OutputPath, rows, cancellationToken);
        return Result.Success(new ExportCutListResult(command.OutputPath, rows.Count));
    }

    private static CutListExportRow MapRow(ProductionAsset asset, RenamePlanItem? renameItem)
    {
        var cut = asset.ParsedCut;
        var cutId = cut is null ? string.Empty : cut.Value.ToString();
        var assetType = asset.AssetType?.ToString() ?? string.Empty;

        return new CutListExportRow(
            cutId,
            cut?.Episode ?? 0,
            cut?.Scene ?? 0,
            cut?.Cut ?? 0,
            assetType,
            Path.GetFileName(asset.OriginalPath.Value),
            asset.OriginalPath.Value,
            asset.RecognitionStatus.ToString(),
            asset.ProposedFileName?.Value ?? string.Empty,
            renameItem?.Status.ToString() ?? string.Empty,
            renameItem?.Message ?? string.Empty,
            asset.VersionTag?.Value ?? string.Empty);
    }
}
