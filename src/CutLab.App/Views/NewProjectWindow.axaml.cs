using Avalonia.Controls;
using Avalonia.Interactivity;
using CutLab.App.Services;
using CutLab.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CutLab.App.Views;

public partial class NewProjectWindow : Window
{
    public bool Created { get; private set; }

    public NewProjectViewModel ViewModel { get; }

    public NewProjectWindow()
    {
        ViewModel = Program.Services.GetRequiredService<NewProjectViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    private async void BrowseButton_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var dialogService = Program.Services.GetRequiredService<IFileDialogService>();
            var folder = await dialogService.PickFolderAsync("选择项目存放位置");
            if (!string.IsNullOrWhiteSpace(folder))
            {
                ViewModel.ParentFolderPath = folder;
                ViewModel.ErrorMessage = string.Empty;
                return;
            }
        }
        catch (Exception)
        {
            ViewModel.ErrorMessage = "无法使用所选文件夹。请改选一个已经存在的文件夹。";
        }
    }

    private void CreateButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!ViewModel.TryBuildResult())
        {
            return;
        }

        Created = true;
        Close();
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        Created = false;
        Close();
    }
}
