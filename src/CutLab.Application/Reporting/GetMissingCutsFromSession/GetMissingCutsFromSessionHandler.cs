namespace CutLab.Application.Reporting.GetMissingCutsFromSession;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.ValueObjects;

public sealed record GetMissingCutsFromSessionQuery(
    ProjectId ProjectId,
    Guid SessionId,
    int? ScopeFromCut = null,
    int? ScopeToCut = null);

public sealed record MissingCutsFromSessionDto(
    CutScope Scope,
    IReadOnlyList<MissingCut> MissingCuts,
    IReadOnlyList<MissingInsertSuffix> MissingInsertSuffixes,
    int RegisteredCount,
    int TotalExpected);

public sealed class GetMissingCutsFromSessionHandler
{
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly IScanSessionRepository _sessionRepository;
    private readonly ICutRegistryRepository _registryRepository;
    private readonly IUnitOfWork _unitOfWork;

    public GetMissingCutsFromSessionHandler(
        IAnimationProjectRepository projectRepository,
        IScanSessionRepository sessionRepository,
        ICutRegistryRepository registryRepository,
        IUnitOfWork unitOfWork)
    {
        _projectRepository = projectRepository;
        _sessionRepository = sessionRepository;
        _registryRepository = registryRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<MissingCutsFromSessionDto>> HandleAsync(
        GetMissingCutsFromSessionQuery query,
        CancellationToken cancellationToken = default)
    {
        var project = await _projectRepository.GetByIdAsync(query.ProjectId, cancellationToken);
        if (project is null)
        {
            return Result.Failure<MissingCutsFromSessionDto>("项目不存在。");
        }

        var session = await _sessionRepository.GetByIdAsync(query.SessionId, cancellationToken);
        if (session is null)
        {
            return Result.Failure<MissingCutsFromSessionDto>("扫描会话不存在。");
        }

        if (session.ProjectId != query.ProjectId)
        {
            return Result.Failure<MissingCutsFromSessionDto>("扫描会话与项目不匹配。");
        }

        var recognizedCuts = session.GetRecognized()
            .Where(asset => asset.ParsedCut is not null)
            .Select(asset => asset.ParsedCut!.Value)
            .Distinct()
            .OrderBy(cut => cut.Episode)
            .ThenBy(cut => cut.Scene)
            .ThenBy(cut => cut.Cut)
            .ToList();

        if (recognizedCuts.Count == 0)
        {
            return Result.Failure<MissingCutsFromSessionDto>("扫描结果中没有可识别的卡号。");
        }

        var preferredEpisode = project.Episode.Value;
        var groups = recognizedCuts
            .GroupBy(cut => (cut.Episode, cut.Scene))
            .OrderByDescending(group => group.Key.Episode == preferredEpisode)
            .ThenBy(group => group.Key.Episode)
            .ThenBy(group => group.Key.Scene)
            .ToList();

        var allMissing = new List<MissingCut>();
        var allInsertGaps = new List<MissingInsertSuffix>();
        var registeredCount = 0;
        var totalExpected = 0;
        CutScope? primaryScope = null;

        foreach (var group in groups)
        {
            var groupCuts = group.ToList();
            var minCut = query.ScopeFromCut ?? groupCuts.Min(c => c.Cut);
            var maxCut = query.ScopeToCut ?? groupCuts.Max(c => c.Cut);
            if (minCut > maxCut)
            {
                return Result.Failure<MissingCutsFromSessionDto>("缺卡检测范围无效：起始镜号不能大于结束镜号。");
            }

            var scope = new CutScope(
                new EpisodeNumber(group.Key.Episode),
                group.Key.Scene,
                new CutNumber(group.Key.Episode, group.Key.Scene, minCut),
                new CutNumber(group.Key.Episode, group.Key.Scene, maxCut));

            primaryScope ??= scope;

            var registry = await _registryRepository.GetByProjectAsync(query.ProjectId, scope, cancellationToken)
                           ?? CutRegistry.Create(query.ProjectId, scope);

            foreach (var cut in groupCuts.Where(item => item.IsWithin(scope)))
            {
                registry.RegisterCut(cut);
            }

            await _registryRepository.SaveAsync(registry, cancellationToken);

            var missing = registry.DetectGaps();
            var insertGaps = registry.DetectInsertSuffixGaps();
            allMissing.AddRange(missing);
            allInsertGaps.AddRange(insertGaps);
            registeredCount += registry.Cuts.Count;
            totalExpected += Math.Max(0, maxCut - minCut + 1);
        }

        await _unitOfWork.CommitAsync(cancellationToken);

        if (primaryScope is null)
        {
            return Result.Failure<MissingCutsFromSessionDto>("未能确定缺卡检测范围。");
        }

        return Result.Success(new MissingCutsFromSessionDto(
            primaryScope.Value,
            allMissing,
            allInsertGaps,
            registeredCount,
            totalExpected));
    }
}
