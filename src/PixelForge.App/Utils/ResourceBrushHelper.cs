using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PixelForge.App.Utils;

/// <summary>
/// Centralized helper for resolving themed <see cref="IBrush"/> resources safely across controls and windows.
/// </summary>
public static class ResourceBrushHelper
{
    /// <summary>
    /// Resolves a brush resource by key, checking <paramref name="host"/> first and falling back to
    /// <see cref="Application.Current"/> using its active <see cref="Application.ActualThemeVariant"/>.
    /// </summary>
    /// <param name="host">Optional control or window to search first.</param>
    /// <param name="resourceKey">The resource key to look up.</param>
    /// <param name="fallback">Fallback brush returned when the key is missing or not an <see cref="IBrush"/>.</param>
    /// <returns>The resolved brush or <paramref name="fallback"/>.</returns>
    public static IBrush GetBrush(IResourceHost? host, string resourceKey, IBrush fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        if (string.IsNullOrWhiteSpace(resourceKey))
        {
            return fallback;
        }

        var themeVariant = Application.Current?.ActualThemeVariant;
        if (host != null &&
            host.TryFindResource(resourceKey, themeVariant, out var hostResource) &&
            hostResource is IBrush hostBrush)
        {
            return hostBrush;
        }

        if (Application.Current != null &&
            Application.Current.TryFindResource(resourceKey, themeVariant, out var appResource) &&
            appResource is IBrush appBrush)
        {
            return appBrush;
        }

        return fallback;
    }

    /// <summary>
    /// Resolves a brush resource from <see cref="Application.Current"/> using its active
    /// <see cref="Application.ActualThemeVariant"/>.
    /// </summary>
    /// <param name="resourceKey">The resource key to look up.</param>
    /// <param name="fallback">Fallback brush returned when the key is missing or not an <see cref="IBrush"/>.</param>
    /// <returns>The resolved brush or <paramref name="fallback"/>.</returns>
    public static IBrush GetResourceBrush(string resourceKey, IBrush fallback)
    {
        return GetBrush(null, resourceKey, fallback);
    }
}
