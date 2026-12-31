namespace CutLab.App.Services;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CutLab.App.ViewModels;
using CutLab.App.Views;
using CutLab.Application.Common;
using CutLab.Domain.Projects;
using Microsoft.Extensions.DependencyInjection;

public interface IWindowService
{
    void SetOwner(object ownerWindow);

    Task<bool> ShowProjectSettingsAsync(ProjectId projectId);

    Task<NewProjectDialogResult?> ShowNewProjectAsync();

    Task<bool> ConfirmAsync(string title, string message);

    Task<bool> ConfirmArchiveAsync(string title, string summary, IReadOnlyList<string> lines);

    Task<IncompleteBatchChoice?> ChooseIncompleteBatchAsync(string title, string summary, IReadOnlyList<string> lines);

    Task ShowOperationReportAsync(string title, string summary, IReadOnlyList<string> lines);

    Task<MountConflictChoice> ChooseMountConflictAsync(string title, string message);

    void ShowPlaybackWindow(IReadOnlyList<PreviewRowViewModel> frames, string title);
}

public enum MountConflictChoice
{
    Cancel,
    Replace,
    Share
}

public sealed class WindowService : IWindowService
{
    private Window? _owner;

    public void SetOwner(object ownerWindow)
    {
        _owner = ownerWindow as Window;
    }

    public async Task<bool> ShowProjectSettingsAsync(ProjectId projectId)
    {
        if (_owner is null)
        {
            return false;
        }

        var viewModel = Program.Services.GetRequiredService<ProjectSettingsViewModel>();
        if (!await viewModel.InitializeAsync(projectId))
        {
            return false;
        }

        var window = new ProjectSettingsWindow
        {
            DataContext = viewModel
        };

        await window.ShowDialog(_owner);
        return window.Saved;
    }

    public async Task<NewProjectDialogResult?> ShowNewProjectAsync()
    {
        if (_owner is null)
        {
            return null;
        }

        var window = new NewProjectWindow();
        await window.ShowDialog(_owner);
        return window.Created ? window.ViewModel.Result : null;
    }

    public async Task<bool> ConfirmAsync(string title, string message)
    {
        if (_owner is null)
        {
            return false;
        }

        Window? dialog = null;
        dialog = new Window
        {
            Title = title,
            Width = 440,
            Height = 180,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildConfirmContent(message, confirmed => dialog!.Close(confirmed))
        };

        var result = await dialog.ShowDialog<bool?>(_owner);
        return result == true;
    }

    public async Task<bool> ConfirmArchiveAsync(string title, string summary, IReadOnlyList<string> lines)
    {
        if (_owner is null)
        {
            return false;
        }

        Window? dialog = null;
        dialog = new Window
        {
            Title = title,
            Width = 760,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildArchiveConfirmContent(summary, lines, confirmed => dialog!.Close(confirmed))
        };

        var result = await dialog.ShowDialog<bool?>(_owner);
        return result == true;
    }

    public async Task<IncompleteBatchChoice?> ChooseIncompleteBatchAsync(
        string title,
        string summary,
        IReadOnlyList<string> lines)
    {
        if (_owner is null)
        {
            return null;
        }

        Window? dialog = null;
        dialog = new Window
        {
            Title = title,
            Width = 760,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildIncompleteBatchContent(summary, lines, choice => dialog!.Close(choice))
        };

        return await dialog.ShowDialog<IncompleteBatchChoice?>(_owner);
    }

    public async Task ShowOperationReportAsync(string title, string summary, IReadOnlyList<string> lines)
    {
        if (_owner is null)
        {
            return;
        }

        Window? dialog = null;
        dialog = new Window
        {
            Title = title,
            Width = 720,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildOperationReportContent(summary, lines, () => dialog!.Close())
        };

        await dialog.ShowDialog(_owner);
    }

    public async Task<MountConflictChoice> ChooseMountConflictAsync(string title, string message)
    {
        if (_owner is null)
        {
            return MountConflictChoice.Cancel;
        }

        Window? dialog = null;
        dialog = new Window
        {
            Title = title,
            Width = 480,
            Height = 220,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildMountConflictContent(message, choice => dialog!.Close(choice))
        };

        var result = await dialog.ShowDialog<MountConflictChoice?>(_owner);
        return result ?? MountConflictChoice.Cancel;
    }

    public void ShowPlaybackWindow(IReadOnlyList<PreviewRowViewModel> frames, string title)
    {
        var viewModel = new PlaybackWindowViewModel();
        viewModel.LoadFrames(frames, title);
        var window = new PlaybackWindow
        {
            DataContext = viewModel
        };
        if (_owner is not null)
        {
            window.Show(_owner);
        }
        else
        {
            window.Show();
        }
    }

    private static Control BuildConfirmContent(string message, Action<bool> close)
    {
        var panel = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16
        };

        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };

        var cancelButton = new Button { Content = "取消" };
        cancelButton.Click += (_, _) => close(false);
        buttons.Children.Add(cancelButton);

        var okButton = new Button { Content = "确定", Classes = { "primary" } };
        okButton.Click += (_, _) => close(true);
        buttons.Children.Add(okButton);

        panel.Children.Add(buttons);
        return panel;
    }

    private static Control BuildArchiveConfirmContent(
        string summary,
        IReadOnlyList<string> lines,
        Action<bool> close)
    {
        var panel = new DockPanel { Margin = new Thickness(20) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 16, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);

        var cancelButton = new Button { Content = "取消" };
        cancelButton.Click += (_, _) => close(false);
        buttons.Children.Add(cancelButton);

        var confirmButton = new Button { Content = "执行归档", Classes = { "primary" } };
        confirmButton.Click += (_, _) => close(true);
        buttons.Children.Add(confirmButton);
        panel.Children.Add(buttons);

        var body = new DockPanel();
        var summaryBlock = new TextBlock
        {
            Text = summary,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(summaryBlock, Dock.Top);
        body.Children.Add(summaryBlock);
        body.Children.Add(new ScrollViewer
        {
            Content = new TextBlock
            {
                Text = string.Join(Environment.NewLine, lines),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            }
        });
        panel.Children.Add(body);
        return panel;
    }

    private static Control BuildIncompleteBatchContent(
        string summary,
        IReadOnlyList<string> lines,
        Action<IncompleteBatchChoice> close)
    {
        var panel = new DockPanel { Margin = new Thickness(20) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 16, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);

        var keepButton = new Button { Content = "保留现状并结束" };
        keepButton.Click += (_, _) => close(IncompleteBatchChoice.KeepAndClose);
        buttons.Children.Add(keepButton);

        var rollbackButton = new Button { Content = "回滚可确认的项", Classes = { "primary" } };
        rollbackButton.Click += (_, _) => close(IncompleteBatchChoice.RollbackSafeItems);
        buttons.Children.Add(rollbackButton);
        panel.Children.Add(buttons);

        var body = new DockPanel();
        var summaryBlock = new TextBlock
        {
            Text = summary,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(summaryBlock, Dock.Top);
        body.Children.Add(summaryBlock);
        body.Children.Add(new ScrollViewer
        {
            Content = new TextBlock
            {
                Text = string.Join(Environment.NewLine, lines),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            }
        });
        panel.Children.Add(body);
        return panel;
    }

    private static Control BuildOperationReportContent(
        string summary,
        IReadOnlyList<string> lines,
        Action close)
    {
        var panel = new DockPanel { Margin = new Thickness(20) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var okButton = new Button { Content = "确定", Classes = { "primary" } };
        okButton.Click += (_, _) => close();
        buttons.Children.Add(okButton);
        panel.Children.Add(buttons);

        var body = new DockPanel();
        var summaryBlock = new TextBlock
        {
            Text = summary,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(summaryBlock, Dock.Top);
        body.Children.Add(summaryBlock);
        body.Children.Add(new ScrollViewer
        {
            Content = new TextBlock
            {
                Text = string.Join(Environment.NewLine, lines),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            }
        });
        panel.Children.Add(body);
        return panel;
    }

    private static Control BuildMountConflictContent(string message, Action<MountConflictChoice> close)
    {
        var panel = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16
        };

        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };

        var cancelButton = new Button { Content = "取消" };
        cancelButton.Click += (_, _) => close(MountConflictChoice.Cancel);
        buttons.Children.Add(cancelButton);

        var shareButton = new Button { Content = "挂到多张卡" };
        shareButton.Click += (_, _) => close(MountConflictChoice.Share);
        buttons.Children.Add(shareButton);

        var replaceButton = new Button { Content = "更换挂载", Classes = { "primary" } };
        replaceButton.Click += (_, _) => close(MountConflictChoice.Replace);
        buttons.Children.Add(replaceButton);

        panel.Children.Add(buttons);
        return panel;
    }
}
