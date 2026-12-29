namespace CutLab.Application.Common.Interfaces;

using CutLab.Domain.Projects;

public interface IProjectFolderStore
{
    void Register(ProjectId projectId, string projectFolder);

    void Unregister(ProjectId projectId);

    bool TryGetFolder(ProjectId projectId, out string projectFolder);

    IReadOnlyList<(ProjectId ProjectId, string ProjectFolder)> List();
}
