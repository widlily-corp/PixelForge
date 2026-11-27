using System.Diagnostics;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;

namespace PixelForge.Core.Services;

/// <summary>
/// Data contract for serializable persistent application settings.
/// </summary>
public class AppSettingsData
{
    // General
    [JsonPropertyName("language")]
    public string Language { get; set; } = "Russian";

    [JsonPropertyName("isDarkTheme")]
    public bool IsDarkTheme { get; set; } = true;

    [JsonPropertyName("checkUpdatesOnStartup")]
    public bool CheckUpdatesOnStartup { get; set; } = true;

    // Canvas & Grid
    [JsonPropertyName("defaultCanvasWidth")]
    public int DefaultCanvasWidth { get; set; } = 32;

    [JsonPropertyName("defaultCanvasHeight")]
    public int DefaultCanvasHeight { get; set; } = 32;

    [JsonPropertyName("showPixelGrid")]
    public bool ShowPixelGrid { get; set; } = true;

    [JsonPropertyName("pixelGridMinZoom")]
    public double PixelGridMinZoom { get; set; } = 4.0;

    [JsonPropertyName("tileGridWidth")]
    public int TileGridWidth { get; set; } = 16;

    [JsonPropertyName("tileGridHeight")]
    public int TileGridHeight { get; set; } = 16;

    [JsonPropertyName("checkerSize")]
    public int CheckerSize { get; set; } = 16;

    [JsonPropertyName("colorCheckerLight")]
    public string ColorCheckerLight { get; set; } = "#2A2E40";

    [JsonPropertyName("colorCheckerDark")]
    public string ColorCheckerDark { get; set; } = "#1F2332";

    // Tools
    [JsonPropertyName("defaultStabilizerStrength")]
    public int DefaultStabilizerStrength { get; set; } = 0;

    [JsonPropertyName("defaultPixelPerfect")]
    public bool DefaultPixelPerfect { get; set; } = false;

    [JsonPropertyName("defaultBrushSize")]
    public int DefaultBrushSize { get; set; } = 1;

    // Autosave & History
    [JsonPropertyName("autosaveEnabled")]
    public bool AutosaveEnabled { get; set; } = true;

    [JsonPropertyName("autosaveIntervalMinutes")]
    public int AutosaveIntervalMinutes { get; set; } = 5;

    [JsonPropertyName("maxUndoSteps")]
    public int MaxUndoSteps { get; set; } = 100;

    // Performance
    [JsonPropertyName("preloadMemory")]
    public bool PreloadMemory { get; set; } = true;

    [JsonPropertyName("hardwareAcceleration")]
    public bool HardwareAcceleration { get; set; } = true;

    // Recent Projects
    [JsonPropertyName("recentProjects")]
    public List<string> RecentProjects { get; set; } = [];

    /// <summary>
    /// Creates a deep clone of the settings data.
    /// </summary>
    public AppSettingsData Clone()
    {
        return new AppSettingsData
        {
            Language = Language,
            IsDarkTheme = IsDarkTheme,
            CheckUpdatesOnStartup = CheckUpdatesOnStartup,
            DefaultCanvasWidth = DefaultCanvasWidth,
            DefaultCanvasHeight = DefaultCanvasHeight,
            ShowPixelGrid = ShowPixelGrid,
            PixelGridMinZoom = PixelGridMinZoom,
            TileGridWidth = TileGridWidth,
            TileGridHeight = TileGridHeight,
            CheckerSize = CheckerSize,
            ColorCheckerLight = ColorCheckerLight,
            ColorCheckerDark = ColorCheckerDark,
            DefaultStabilizerStrength = DefaultStabilizerStrength,
            DefaultPixelPerfect = DefaultPixelPerfect,
            DefaultBrushSize = DefaultBrushSize,
            AutosaveEnabled = AutosaveEnabled,
            AutosaveIntervalMinutes = AutosaveIntervalMinutes,
            MaxUndoSteps = MaxUndoSteps,
            PreloadMemory = PreloadMemory,
            HardwareAcceleration = HardwareAcceleration,
            RecentProjects = new List<string>(RecentProjects)
        };
    }
}

/// <summary>
/// Manages user configuration, persistent recent project history, and application preferences.
/// Adheres to transactional, atomic disk writes.
/// </summary>
public class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsFilePath;
    private readonly object _syncLock = new();
    private AppSettingsData _data = new();

    /// <summary>
    /// Event raised whenever settings are saved or updated.
    /// </summary>
    public event EventHandler? SettingsChanged;

    /// <summary>
    /// Event raised when persisting settings to disk fails.
    /// </summary>
    public event EventHandler<Exception>? SaveFailed;

    /// <summary>
    /// Current raw settings snapshot.
    /// </summary>
    public AppSettingsData Data
    {
        get
        {
            lock (_syncLock)
            {
                return _data;
            }
        }
    }

    public AppLanguage Language
    {
        get
        {
            lock (_syncLock)
            {
                return Enum.TryParse<AppLanguage>(_data.Language, true, out var lang) ? lang : AppLanguage.Russian;
            }
        }
        set
        {
            lock (_syncLock)
            {
                _data.Language = value.ToString();
            }
            Save();
        }
    }

    public bool IsDarkTheme
    {
        get { lock (_syncLock) return _data.IsDarkTheme; }
        set
        {
            lock (_syncLock) { _data.IsDarkTheme = value; }
            Save();
        }
    }

    public bool CheckUpdatesOnStartup
    {
        get { lock (_syncLock) return _data.CheckUpdatesOnStartup; }
        set
        {
            lock (_syncLock) { _data.CheckUpdatesOnStartup = value; }
            Save();
        }
    }

    public int DefaultCanvasWidth
    {
        get { lock (_syncLock) return _data.DefaultCanvasWidth; }
        set
        {
            lock (_syncLock) { _data.DefaultCanvasWidth = Math.Clamp(value, 1, 4096); }
            Save();
        }
    }

    public int DefaultCanvasHeight
    {
        get { lock (_syncLock) return _data.DefaultCanvasHeight; }
        set
        {
            lock (_syncLock) { _data.DefaultCanvasHeight = Math.Clamp(value, 1, 4096); }
            Save();
        }
    }

    public bool ShowPixelGrid
    {
        get { lock (_syncLock) return _data.ShowPixelGrid; }
        set
        {
            lock (_syncLock) { _data.ShowPixelGrid = value; }
            Save();
        }
    }

    public double PixelGridMinZoom
    {
        get { lock (_syncLock) return _data.PixelGridMinZoom; }
        set
        {
            lock (_syncLock)
            {
                _data.PixelGridMinZoom = double.IsNaN(value) || double.IsInfinity(value)
                    ? 4.0
                    : Math.Clamp(value, 1.0, 32.0);
            }
            Save();
        }
    }

    public int TileGridWidth
    {
        get { lock (_syncLock) return _data.TileGridWidth; }
        set
        {
            lock (_syncLock) { _data.TileGridWidth = Math.Clamp(value, 1, 1024); }
            Save();
        }
    }

    public int TileGridHeight
    {
        get { lock (_syncLock) return _data.TileGridHeight; }
        set
        {
            lock (_syncLock) { _data.TileGridHeight = Math.Clamp(value, 1, 1024); }
            Save();
        }
    }

    public int CheckerSize
    {
        get { lock (_syncLock) return _data.CheckerSize; }
        set
        {
            lock (_syncLock) { _data.CheckerSize = Math.Clamp(value, 2, 256); }
            Save();
        }
    }

    public string ColorCheckerLight
    {
        get { lock (_syncLock) return _data.ColorCheckerLight; }
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && PixelColor.TryParse(value, out _))
            {
                lock (_syncLock) { _data.ColorCheckerLight = value.Trim(); }
                Save();
            }
        }
    }

    public string ColorCheckerDark
    {
        get { lock (_syncLock) return _data.ColorCheckerDark; }
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && PixelColor.TryParse(value, out _))
            {
                lock (_syncLock) { _data.ColorCheckerDark = value.Trim(); }
                Save();
            }
        }
    }

    public int DefaultStabilizerStrength
    {
        get { lock (_syncLock) return _data.DefaultStabilizerStrength; }
        set
        {
            lock (_syncLock) { _data.DefaultStabilizerStrength = Math.Clamp(value, 0, 10); }
            Save();
        }
    }

    public bool DefaultPixelPerfect
    {
        get { lock (_syncLock) return _data.DefaultPixelPerfect; }
        set
        {
            lock (_syncLock) { _data.DefaultPixelPerfect = value; }
            Save();
        }
    }

    public int DefaultBrushSize
    {
        get { lock (_syncLock) return _data.DefaultBrushSize; }
        set
        {
            lock (_syncLock) { _data.DefaultBrushSize = Math.Clamp(value, 1, 64); }
            Save();
        }
    }

    public bool AutosaveEnabled
    {
        get { lock (_syncLock) return _data.AutosaveEnabled; }
        set
        {
            lock (_syncLock) { _data.AutosaveEnabled = value; }
            Save();
        }
    }

    public int AutosaveIntervalMinutes
    {
        get { lock (_syncLock) return _data.AutosaveIntervalMinutes; }
        set
        {
            lock (_syncLock) { _data.AutosaveIntervalMinutes = Math.Clamp(value, 1, 60); }
            Save();
        }
    }

    public int MaxUndoSteps
    {
        get { lock (_syncLock) return _data.MaxUndoSteps; }
        set
        {
            lock (_syncLock) { _data.MaxUndoSteps = Math.Clamp(value, 10, 500); }
            Save();
        }
    }

    public bool PreloadMemory
    {
        get { lock (_syncLock) return _data.PreloadMemory; }
        set
        {
            lock (_syncLock) { _data.PreloadMemory = value; }
            Save();
        }
    }

    public bool HardwareAcceleration
    {
        get { lock (_syncLock) return _data.HardwareAcceleration; }
        set
        {
            lock (_syncLock) { _data.HardwareAcceleration = value; }
            Save();
        }
    }

    public IReadOnlyList<string> RecentProjects
    {
        get
        {
            lock (_syncLock)
            {
                return _data.RecentProjects.ToArray();
            }
        }
    }

    public AppSettingsService(string? customSettingsFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customSettingsFilePath))
        {
            _settingsFilePath = customSettingsFilePath;
        }
        else
        {
            var appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "PixelForge");
            _settingsFilePath = Path.Combine(appDataDir, "settings.json");
        }

        Load();
    }

    /// <summary>
    /// Applies a complete settings snapshot and persists to disk.
    /// </summary>
    public void ApplySettings(AppSettingsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var sanitized = Sanitize(data.Clone());
        lock (_syncLock)
        {
            _data = sanitized;
        }
        Save();
    }

    /// <summary>
    /// Resets all settings to default factory values, optionally preserving recent projects list.
    /// </summary>
    public void ResetToDefaults(bool preserveRecentProjects = true)
    {
        lock (_syncLock)
        {
            var recents = preserveRecentProjects ? new List<string>(_data.RecentProjects) : new List<string>();
            _data = new AppSettingsData
            {
                RecentProjects = recents
            };
        }
        Save();
    }

    /// <summary>
    /// Adds a project file path to the top of the recent projects list, pruning duplicates and limiting to 10 entries.
    /// </summary>
    public void AddRecentProject(string filePath)
    {
        if (!TryNormalizePath(filePath, out var fullPath))
        {
            return;
        }

        lock (_syncLock)
        {
            _data.RecentProjects.RemoveAll(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase));
            _data.RecentProjects.Insert(0, fullPath);

            if (_data.RecentProjects.Count > 10)
            {
                _data.RecentProjects.RemoveRange(10, _data.RecentProjects.Count - 10);
            }
        }

        Save();
    }

    /// <summary>
    /// Removes a specified project path from the recent list.
    /// </summary>
    public void RemoveRecentProject(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        bool removed;
        lock (_syncLock)
        {
            if (TryNormalizePath(filePath, out var fullPath))
            {
                removed = _data.RecentProjects.RemoveAll(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase)) > 0;
            }
            else
            {
                removed = _data.RecentProjects.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase)) > 0;
            }
        }

        if (removed)
        {
            Save();
        }
    }

    /// <summary>
    /// Clears all stored recent projects.
    /// </summary>
    public void ClearRecentProjects()
    {
        bool hadItems;
        lock (_syncLock)
        {
            hadItems = _data.RecentProjects.Count > 0;
            if (hadItems)
            {
                _data.RecentProjects.Clear();
            }
        }

        if (hadItems)
        {
            Save();
        }
    }

    /// <summary>
    /// Reads settings from disk or initializes defaults if not present.
    /// </summary>
    public void Load()
    {
        AppSettingsData nextData = new();
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                var json = File.ReadAllText(_settingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettingsData>(json, JsonOptions);
                if (loaded != null)
                {
                    nextData = Sanitize(loaded);
                }
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Failed to load settings from '{_settingsFilePath}', falling back to defaults: {ex.Message}");
            nextData = new AppSettingsData();
        }

        lock (_syncLock)
        {
            _data = nextData;
        }
    }

    /// <summary>
    /// Performs an atomic, transactional save to disk using a unique temporary file.
    /// </summary>
    public void Save()
    {
        bool succeeded;
        Exception? error = null;
        string? tempPath = null;

        lock (_syncLock)
        {
            try
            {
                var dir = Path.GetDirectoryName(_settingsFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                tempPath = $"{_settingsFilePath}.{Guid.NewGuid():N}.tmp";
                var json = JsonSerializer.Serialize(_data, JsonOptions);
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _settingsFilePath, overwrite: true);
                tempPath = null;
                succeeded = true;
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* Ignore cleanup errors */ }
                }

                Trace.TraceWarning($"Failed to save settings to '{_settingsFilePath}': {ex.Message}");
                error = ex;
                succeeded = false;
            }
        }

        if (succeeded)
        {
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (error != null)
        {
            SaveFailed?.Invoke(this, error);
        }
    }

    private static AppSettingsData Sanitize(AppSettingsData data)
    {
        var defaults = new AppSettingsData();

        if (!Enum.TryParse<AppLanguage>(data.Language, true, out var lang))
        {
            data.Language = defaults.Language;
        }
        else
        {
            data.Language = lang.ToString();
        }

        data.DefaultCanvasWidth = data.DefaultCanvasWidth <= 0
            ? defaults.DefaultCanvasWidth
            : Math.Clamp(data.DefaultCanvasWidth, 1, 4096);
        data.DefaultCanvasHeight = data.DefaultCanvasHeight <= 0
            ? defaults.DefaultCanvasHeight
            : Math.Clamp(data.DefaultCanvasHeight, 1, 4096);

        data.PixelGridMinZoom = double.IsNaN(data.PixelGridMinZoom) || double.IsInfinity(data.PixelGridMinZoom) || data.PixelGridMinZoom < 1.0
            ? defaults.PixelGridMinZoom
            : Math.Clamp(data.PixelGridMinZoom, 1.0, 32.0);

        data.TileGridWidth = data.TileGridWidth <= 0
            ? defaults.TileGridWidth
            : Math.Clamp(data.TileGridWidth, 1, 1024);
        data.TileGridHeight = data.TileGridHeight <= 0
            ? defaults.TileGridHeight
            : Math.Clamp(data.TileGridHeight, 1, 1024);

        data.CheckerSize = data.CheckerSize <= 0
            ? defaults.CheckerSize
            : Math.Clamp(data.CheckerSize, 2, 256);

        data.ColorCheckerLight = PixelColor.TryParse(data.ColorCheckerLight, out _)
            ? data.ColorCheckerLight.Trim()
            : defaults.ColorCheckerLight;
        data.ColorCheckerDark = PixelColor.TryParse(data.ColorCheckerDark, out _)
            ? data.ColorCheckerDark.Trim()
            : defaults.ColorCheckerDark;

        data.DefaultStabilizerStrength = Math.Clamp(data.DefaultStabilizerStrength, 0, 10);
        data.DefaultBrushSize = data.DefaultBrushSize <= 0
            ? defaults.DefaultBrushSize
            : Math.Clamp(data.DefaultBrushSize, 1, 64);
        data.AutosaveIntervalMinutes = data.AutosaveIntervalMinutes <= 0
            ? defaults.AutosaveIntervalMinutes
            : Math.Clamp(data.AutosaveIntervalMinutes, 1, 60);
        data.MaxUndoSteps = data.MaxUndoSteps <= 0
            ? defaults.MaxUndoSteps
            : Math.Clamp(data.MaxUndoSteps, 10, 500);

        data.RecentProjects ??= [];
        return data;
    }

    private static bool TryNormalizePath(string? filePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(filePath) || filePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        try
        {
            fullPath = Path.GetFullPath(filePath);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            Trace.TraceWarning($"Ignoring invalid recent project path '{filePath}': {ex.Message}");
            return false;
        }
    }
}
