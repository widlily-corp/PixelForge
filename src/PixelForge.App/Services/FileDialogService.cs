using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using PixelForge.Core.Localization;

namespace PixelForge.App.Services;

/// <summary>
/// Implements native desktop file dialogs using Avalonia's IStorageProvider.
/// </summary>
public class FileDialogService : IFileDialogService
{
    private static readonly FilePickerFileType PxProjFileType = new("PixelForge Project (*.pxproj)")
    {
        Patterns = new[] { "*.pxproj" }
    };

    private static readonly FilePickerFileType ImageFilesType = new("Image Files (*.png, *.jpg, *.jpeg, *.bmp, *.webp)")
    {
        Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp" }
    };

    private static readonly FilePickerFileType PngFileType = new("PNG Image (*.png)")
    {
        Patterns = new[] { "*.png" }
    };

    private static readonly FilePickerFileType BmpFileType = new("Lossless BMP Image (*.bmp)")
    {
        Patterns = new[] { "*.bmp" }
    };

    private static readonly FilePickerFileType GifFileType = new("Animated GIF (*.gif)")
    {
        Patterns = new[] { "*.gif" }
    };

    private static IStorageProvider? GetStorageProvider()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var targetWindow = desktop.Windows.LastOrDefault(w => w.IsActive)
                ?? desktop.Windows.LastOrDefault(w => w.IsVisible)
                ?? desktop.MainWindow;
            return targetWindow?.StorageProvider;
        }

        return null;
    }

    private static string GetLocalizedTitle(string key, string fallback)
    {
        string value = LocalizationService.Instance.Get(key);
        return string.IsNullOrEmpty(value) || string.Equals(value, key, StringComparison.Ordinal)
            ? fallback
            : value;
    }

    public async Task<string?> ShowOpenProjectDialogAsync()
    {
        var storage = GetStorageProvider();
        if (storage == null)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = GetLocalizedTitle("Dialog_OpenProject", "Open PixelForge Project"),
            AllowMultiple = false,
            FileTypeFilter = new[] { PxProjFileType, FilePickerFileTypes.All }
        }).ConfigureAwait(false);

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public Task<string?> ShowOpenImageDialogAsync()
        => ShowOpenImageDialogAsync(null);

    public async Task<string?> ShowOpenImageDialogAsync(string? title)
    {
        var storage = GetStorageProvider();
        if (storage == null)
        {
            return null;
        }

        string effectiveTitle = string.IsNullOrWhiteSpace(title)
            ? GetLocalizedTitle("Dialog_OpenImage", "Open Reference Image")
            : title;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = effectiveTitle,
            AllowMultiple = false,
            FileTypeFilter = new[] { ImageFilesType, FilePickerFileTypes.ImageAll, FilePickerFileTypes.All }
        }).ConfigureAwait(false);

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> ShowSaveProjectDialogAsync(string? defaultFileName = null)
    {
        var storage = GetStorageProvider();
        if (storage == null)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = GetLocalizedTitle("Dialog_SaveProject", "Save Project"),
            DefaultExtension = "pxproj",
            SuggestedFileName = defaultFileName ?? "untitled.pxproj",
            FileTypeChoices = new[] { PxProjFileType, FilePickerFileTypes.All }
        }).ConfigureAwait(false);

        return file?.TryGetLocalPath();
    }

    public async Task<string?> ShowExportImageDialogAsync(string defaultExtension = "png", string? defaultFileName = null)
    {
        var storage = GetStorageProvider();
        if (storage == null)
        {
            return null;
        }

        bool isBmp = string.Equals(defaultExtension, "bmp", StringComparison.OrdinalIgnoreCase);
        bool isGif = string.Equals(defaultExtension, "gif", StringComparison.OrdinalIgnoreCase);

        var choices = isGif
            ? new[] { GifFileType, PngFileType, FilePickerFileTypes.All }
            : isBmp
                ? new[] { BmpFileType, PngFileType, FilePickerFileTypes.All }
                : new[] { PngFileType, BmpFileType, FilePickerFileTypes.All };

        string ext = isGif ? "gif" : (isBmp ? "bmp" : "png");
        string defaultName = defaultFileName ?? (isGif ? "animation.gif" : (isBmp ? "export.bmp" : "export.png"));
        string title = isGif
            ? GetLocalizedTitle("Dialog_ExportGif", "Export Animated GIF")
            : isBmp
                ? GetLocalizedTitle("Dialog_ExportBmp", "Export Canvas Image")
                : GetLocalizedTitle("Dialog_ExportPng", "Export Canvas Image");

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            DefaultExtension = ext,
            SuggestedFileName = defaultName,
            FileTypeChoices = choices
        }).ConfigureAwait(false);

        return file?.TryGetLocalPath();
    }

    public async Task<string?> ShowExportFolderDialogAsync(string? title = null)
    {
        var storage = GetStorageProvider();
        if (storage == null)
        {
            return null;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title ?? GetLocalizedTitle("Dialog_ExportPngSequence", "Select Export Folder"),
            AllowMultiple = false
        }).ConfigureAwait(false);

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
