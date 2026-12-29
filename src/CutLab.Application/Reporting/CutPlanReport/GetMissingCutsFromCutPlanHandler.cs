namespace CutLab.Application.Reporting.CutPlanReport;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;

public sealed record GetMissingCutsFromCutPlanQuery(
    ProjectId ProjectId,
    int? ScopeFromCut = null,
    int? ScopeToCut = null,
    string? VersionTagFilter = null);

public sealed class GetMissingCutsFromCutPlanHandler
{
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly ICutPlanRepository _cutPlanRepository;

    public GetMissingCutsFromCutPlanHandler(
        IAnimationProjectRepository projectRepository,
        ICutPlanRepository cutPlanRepository)
    {
        _projectRepository = projectRepository;
        _cutPlanRepository = cutPlanRepository;
    }

    public async Task<Result<CutPlanReport>> HandleAsync(
        GetMissingCutsFromCutPlanQuery query,
        CancellationToken cancellationToken = default)
    {
        var project = await _projectRepository.GetByIdAsync(query.ProjectId, cancellationToken);
        if (project is null)
        {
            return Result.Failure<CutPlanReport>("项目不存在。");
        }

        CutPlan? plan;
        try
        {
            plan = await _cutPlanRepository.GetByProjectAsync(query.ProjectId, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<CutPlanReport>(ex.Message);
        }

        if (plan is null)
        {
            return Result.Failure<CutPlanReport>("这个项目还没有镜头卡数据。");
        }

        if (plan.Cards.Count == 0)
        {
            return Result.Failure<CutPlanReport>("镜头卡清单为空，无法检测缺卡。");
        }

        if (query.ScopeFromCut is int from && query.ScopeToCut is int to && from > to)
        {
            return Result.Failure<CutPlanReport>("缺卡检测范围无效：起始镜号不能大于结束镜号。");
        }

        try
        {
            var report = CutPlanReportAnalyzer.Analyze(
                plan,
                project.Episode.Value,
                query.ScopeFromCut,
                query.ScopeToCut,
                query.VersionTagFilter);
            return Result.Success(report);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<CutPlanReport>(ex.Message);
        }
    }
}
