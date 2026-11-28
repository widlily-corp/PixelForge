namespace PixelForge.App.Services;

/// <summary>
/// Provides abstracted file dialog services for opening, saving, and exporting files.
/// </summary>
public interface IFileDialogService
{
    /// <summary>
    /// Shows the file open dialog for .pxproj projects.
    /// </summary>
    Task<string?> ShowOpenProjectDialogAsync();

    /// <summary>
    /// Shows the file open dialog for images (PNG, JPEG, BMP, WEBP).
    /// </summary>
    Task<string?> ShowOpenImageDialogAsync();

    /// <summary>
    /// Shows the file open dialog for images (PNG, JPEG, BMP, WEBP) with a custom localized title.
    /// </summary>
    Task<string?> ShowOpenImageDialogAsync(string? title) => ShowOpenImageDialogAsync();

    /// <summary>
    /// Shows the file save dialog for saving .pxproj projects.
    /// </summary>
    Task<string?> ShowSaveProjectDialogAsync(string? defaultFileName = null);

    /// <summary>
    /// Shows the file save dialog for exporting images (PNG, BMP, GIF).
    /// </summary>
    Task<string?> ShowExportImageDialogAsync(string defaultExtension = "png", string? defaultFileName = null);

    /// <summary>
    /// Shows the folder picker dialog for exporting image sequences.
    /// </summary>
    Task<string?> ShowExportFolderDialogAsync(string? title = null);
}
