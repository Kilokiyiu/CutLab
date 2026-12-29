namespace CutLab.App.Services;

public interface IFileDialogService
{
    void SetOwner(object ownerWindow);

    Task<string?> PickFolderAsync(string? title = null);

    Task<IReadOnlyList<string>> PickFilesAsync(string title, IReadOnlyList<string> patterns);

    Task<string?> SaveExcelFileAsync(string suggestedFileName);

    Task<string?> SaveVideoFileAsync(string suggestedFileName);

    Task<string?> SaveProjectConfigFileAsync(string suggestedFileName);

    Task<string?> OpenProjectConfigFileAsync();

    Task<string?> SaveMissingCutsFileAsync(string suggestedFileName);

    Task<string?> OpenAnyFileAsync(string title, IReadOnlyList<string> patterns);
}
