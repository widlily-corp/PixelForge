using System.Reflection;

namespace PixelForge.Core;

/// <summary>
/// Provides unified access to application version information compiled into assemblies.
/// </summary>
public static class AppVersionInfo
{
    private static readonly Lazy<string> _currentVersion = new(() =>
    {
        var assembly = typeof(AppVersionInfo).Assembly;
        var infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var assemblyVersion = assembly.GetName().Version;
        return ResolveVersion(infoVersion, assemblyVersion);
    });

    /// <summary>
    /// Resolves a semantic version string from informational version metadata (preserving pre-release suffixes
    /// and stripping build metadata after '+') with fallback to assembly version.
    /// </summary>
    public static string ResolveVersion(string? informationalVersion, Version? assemblyVersion)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            int plusIndex = informationalVersion.IndexOf('+');
            var withoutMetadata = plusIndex >= 0
                ? informationalVersion[..plusIndex]
                : informationalVersion;
            var clean = withoutMetadata.Trim().TrimStart('v', 'V');
            if (!string.IsNullOrWhiteSpace(clean))
            {
                return clean;
            }
        }

        if (assemblyVersion != null && assemblyVersion.Major >= 0)
        {
            return $"{assemblyVersion.Major}.{Math.Max(0, assemblyVersion.Minor)}.{Math.Max(0, assemblyVersion.Build)}";
        }

        return "0.1.0";
    }

    /// <summary>
    /// Gets the current semantic application version (e.g., "0.1.3").
    /// </summary>
    public static string CurrentVersion => _currentVersion.Value;

    /// <summary>
    /// Gets the formatted version string with leading 'v' (e.g., "v0.1.3").
    /// </summary>
    public static string FullVersionString => $"v{CurrentVersion}";
}
