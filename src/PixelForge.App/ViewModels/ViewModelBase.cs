using CommunityToolkit.Mvvm.ComponentModel;
using PixelForge.Core.Localization;

namespace PixelForge.App.ViewModels;

/// <summary>
/// Abstract base class for all ViewModels in the application.
/// </summary>
public abstract class ViewModelBase : ObservableObject, IDisposable
{
    private readonly EventHandler<AppLanguage> _languageChangedHandler;
    private bool _disposed;

    /// <summary>
    /// Centralized dynamic localization service instance for XAML bindings: {Binding Loc[Key]}
    /// </summary>
    public LocalizationService Loc => LocalizationService.Instance;

    protected ViewModelBase()
    {
        _languageChangedHandler = OnLocalizationLanguageChanged;
        LocalizationService.Instance.LanguageChanged += _languageChangedHandler;
    }

    private void OnLocalizationLanguageChanged(object? sender, AppLanguage language)
    {
        OnPropertyChanged(nameof(Loc));
        OnLanguageChanged(language);
    }

    /// <summary>
    /// Invoked when the application interface language changes.
    /// </summary>
    protected virtual void OnLanguageChanged(AppLanguage language)
    {
    }

    /// <summary>
    /// Releases managed event subscriptions and resources held by the ViewModel.
    /// </summary>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            LocalizationService.Instance.LanguageChanged -= _languageChangedHandler;
        }

        _disposed = true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
