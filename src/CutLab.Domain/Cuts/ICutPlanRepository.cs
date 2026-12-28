namespace CutLab.Domain.Cuts;

using CutLab.Domain.Projects;

public interface ICutPlanRepository
{
    Task<CutPlan?> GetByProjectAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    Task SaveAsync(CutPlan plan, CancellationToken cancellationToken = default);
}
