namespace CutLab.Application.Common;

using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;

public static class EpisodeSceneResolver
{
    public static (int Episode, int Scene) Resolve(ScanSession session, AnimationProject project)
    {
        var episode = project.Episode.Value;
        var recognized = session.GetRecognized()
            .Where(asset => asset.ParsedCut is not null)
            .Select(asset => asset.ParsedCut!.Value)
            .ToList();

        if (recognized.Count == 0)
        {
            return (episode, 1);
        }

        var inProjectEpisode = recognized.Where(cut => cut.Episode == episode).ToList();
        var pool = inProjectEpisode.Count > 0 ? inProjectEpisode : recognized;
        var scene = pool
            .GroupBy(cut => cut.Scene)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .First()
            .Key;

        var resolvedEpisode = inProjectEpisode.Count > 0
            ? episode
            : pool.GroupBy(cut => cut.Episode)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key)
                .First()
                .Key;

        return (resolvedEpisode, scene);
    }
}
