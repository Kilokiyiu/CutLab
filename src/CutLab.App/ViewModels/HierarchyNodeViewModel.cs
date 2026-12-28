namespace CutLab.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

public enum HierarchyNodeKind
{
    Root,
    Episode,
    Scene,
    Unrecognized
}

public partial class HierarchyNodeViewModel : ObservableObject
{
    public HierarchyNodeViewModel(
        HierarchyNodeKind kind,
        string title,
        int? episode = null,
        int? scene = null,
        int cutCount = 0)
    {
        Kind = kind;
        Title = title;
        Episode = episode;
        Scene = scene;
        CutCount = cutCount;
        Children = [];
    }

    public HierarchyNodeKind Kind { get; }

    public string Title { get; }

    public int? Episode { get; }

    public int? Scene { get; }

    [ObservableProperty]
    private int _cutCount;

    public string DisplayTitle => CutCount > 0 ? $"{Title}（{CutCount}）" : Title;

    public ObservableCollection<HierarchyNodeViewModel> Children { get; }

    public bool MatchesCut(int? episode, int? scene, bool isUnrecognized)
    {
        return Kind switch
        {
            HierarchyNodeKind.Root => true,
            HierarchyNodeKind.Unrecognized => isUnrecognized,
            HierarchyNodeKind.Episode => !isUnrecognized && Episode == episode,
            HierarchyNodeKind.Scene => !isUnrecognized && Episode == episode && Scene == scene,
            _ => true
        };
    }
}
