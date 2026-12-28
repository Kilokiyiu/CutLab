using Avalonia.Controls;
using CutLab.App.ViewModels;

namespace CutLab.App.Views;

public partial class PlaybackWindow : Window
{
    public PlaybackWindow()
    {
        InitializeComponent();
        Closed += (_, _) =>
        {
            if (DataContext is PlaybackWindowViewModel vm)
            {
                vm.Dispose();
            }
        };
    }
}
