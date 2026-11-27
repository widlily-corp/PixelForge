using System.Xml.Linq;
using FluentAssertions;
using PixelForge.App.ViewModels;
using PixelForge.Core.Localization;
using PixelForge.Core.Services;
using Xunit;

namespace PixelForge.App.Tests;

public class SettingsViewModelTests
{
    [Fact]
    public void SettingsViewModel_Initialization_ShouldPopulateFromAppSettings()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            service.DefaultCanvasWidth = 48;
            service.MaxUndoSteps = 150;
            service.Language = AppLanguage.English;

            var vm = new SettingsViewModel(service);

            vm.DefaultCanvasWidth.Should().Be(48);
            vm.MaxUndoSteps.Should().Be(150);
            vm.SelectedLanguage.Should().Be(AppLanguage.English);
            vm.SelectedTabIndex.Should().Be(0);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsViewModel_TabSelection_ShouldUpdateTabIndices()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            using var vm = new SettingsViewModel(service);

            vm.SelectTab(2);
            vm.SelectedTabIndex.Should().Be(2);

            vm.SelectTab(5);
            vm.SelectedTabIndex.Should().Be(5);

            // Test string parameter (as passed from XAML CommandParameter)
            vm.SelectTab("1");
            vm.SelectedTabIndex.Should().Be(1);

            // Test clamping out-of-range index
            vm.SelectTab(99);
            vm.SelectedTabIndex.Should().Be(5);

            // Test null or invalid string does not crash
            vm.SelectTab(null);
            vm.SelectedTabIndex.Should().Be(5);
            vm.SelectTab("invalid");
            vm.SelectedTabIndex.Should().Be(5);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsViewModel_QuickPresetCommands_ShouldUpdateDimensions()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            using var vm = new SettingsViewModel(service);

            vm.ApplyPresetCommand.Execute("16x16");
            vm.DefaultCanvasWidth.Should().Be(16);
            vm.DefaultCanvasHeight.Should().Be(16);

            vm.ApplyPresetCommand.Execute("64x64");
            vm.DefaultCanvasWidth.Should().Be(64);
            vm.DefaultCanvasHeight.Should().Be(64);

            vm.ApplyPresetCommand.Execute("128x128");
            vm.DefaultCanvasWidth.Should().Be(128);
            vm.DefaultCanvasHeight.Should().Be(128);

            vm.ApplyPresetCommand.Execute("invalid");
            vm.DefaultCanvasWidth.Should().Be(128);
            vm.DefaultCanvasHeight.Should().Be(128);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsViewModel_ApplyCanvasPreset_ShouldUpdateDimensions()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            var vm = new SettingsViewModel(service);

            var preset = new CanvasPresetItem(64, 64, "64 × 64");
            vm.ApplyCanvasPreset(preset);

            vm.DefaultCanvasWidth.Should().Be(64);
            vm.DefaultCanvasHeight.Should().Be(64);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsViewModel_SaveAndApply_ShouldPersistAndRaiseEvents()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            var vm = new SettingsViewModel(service);

            bool appliedFired = false;
            bool closeFired = false;
            vm.SettingsApplied += (_, _) => appliedFired = true;
            vm.RequestClose += (_, _) => closeFired = true;

            vm.DefaultCanvasWidth = 128;
            vm.DefaultCanvasHeight = 128;
            vm.DefaultStabilizerStrength = 7;
            vm.DefaultPixelPerfect = true;
            vm.AutosaveIntervalMinutes = 15;
            vm.MaxUndoSteps = 220;

            vm.SaveAndApply();

            appliedFired.Should().BeTrue();
            closeFired.Should().BeTrue();

            service.DefaultCanvasWidth.Should().Be(128);
            service.DefaultCanvasHeight.Should().Be(128);
            service.DefaultStabilizerStrength.Should().Be(7);
            service.DefaultPixelPerfect.Should().BeTrue();
            service.AutosaveIntervalMinutes.Should().Be(15);
            service.MaxUndoSteps.Should().Be(220);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsViewModel_ResetToDefaults_ShouldRestoreFactoryDefaultsInVM()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            var vm = new SettingsViewModel(service)
            {
                DefaultCanvasWidth = 512,
                MaxUndoSteps = 400,
                IsDarkTheme = false
            };

            vm.ResetToDefaults();

            vm.DefaultCanvasWidth.Should().Be(32);
            vm.MaxUndoSteps.Should().Be(100);
            vm.IsDarkTheme.Should().BeTrue();
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsViewModel_Cancel_ShouldRaiseRequestCloseWithoutSaving()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            service.DefaultCanvasWidth = 32;

            var vm = new SettingsViewModel(service);
            bool closeFired = false;
            vm.RequestClose += (_, _) => closeFired = true;

            vm.DefaultCanvasWidth = 1024;
            vm.Cancel();

            closeFired.Should().BeTrue();
            service.DefaultCanvasWidth.Should().Be(32);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void SettingsWindow_XAML_ShouldDeclareAllRequiredControlsAndTabs()
    {
        var xamlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../src/PixelForge.App/Views/SettingsWindow.axaml");
        if (!File.Exists(xamlPath))
        {
            xamlPath = Path.GetFullPath("src/PixelForge.App/Views/SettingsWindow.axaml");
        }

        File.Exists(xamlPath).Should().BeTrue();

        var xml = XDocument.Load(xamlPath);
        var xmlStr = xml.ToString();

        // Check tabs and headers
        xmlStr.Should().Contain("Dlg_SettingsTab_General");
        xmlStr.Should().Contain("Dlg_SettingsTab_Canvas");
        xmlStr.Should().Contain("Dlg_SettingsTab_Tools");
        xmlStr.Should().Contain("Dlg_SettingsTab_Autosave");
        xmlStr.Should().Contain("Dlg_SettingsTab_Performance");
        xmlStr.Should().Contain("Dlg_SettingsTab_Hotkeys");

        // Check action buttons
        xmlStr.Should().Contain("SaveAndApplyCommand");
        xmlStr.Should().Contain("ResetToDefaultsCommand");
        xmlStr.Should().Contain("CancelCommand");

        // Verify fragile DataTemplate $parent cast is NOT present (prevents crash on Avalonia type resolution)
        xmlStr.Should().NotContain("$parent[Window].((vm:SettingsViewModel)DataContext)");
        xmlStr.Should().Contain("ApplyPresetCommand");
        xmlStr.Should().Contain("TextOnAccentBrush");
        xmlStr.Should().Contain("IconSettingsGeneral");
        xmlStr.Should().Contain("Hotkey_Transform");
        xmlStr.Should().Contain("IsCancel=\"True\"");
    }

    [Fact]
    public void SettingsViewModel_Validation_ShouldValidateHexColorsAndDimensions()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"settings_vm_test_{Guid.NewGuid():N}.json");
        try
        {
            var service = new AppSettingsService(tempFile);
            using var vm = new SettingsViewModel(service);

            vm.CanSaveAndApply.Should().BeTrue();
            vm.HasValidationErrors.Should().BeFalse();
            vm.CheckerLightError.Should().BeNull();
            vm.CheckerDarkError.Should().BeNull();
            vm.DimensionsError.Should().BeNull();

            // Invalid light hex
            vm.ColorCheckerLight = "not-a-hex";
            vm.IsCheckerLightValid.Should().BeFalse();
            vm.CheckerLightError.Should().Be(LocalizationService.Instance["Error_InvalidHex"]);
            vm.CanSaveAndApply.Should().BeFalse();
            vm.SaveAndApplyCommand.CanExecute(null).Should().BeFalse();

            // Valid light hex restores state
            vm.ColorCheckerLight = "#AABBCC";
            vm.IsCheckerLightValid.Should().BeTrue();
            vm.CheckerLightPreviewColor.R.Should().Be(0xAA);
            vm.CheckerLightPreviewColor.G.Should().Be(0xBB);
            vm.CheckerLightPreviewColor.B.Should().Be(0xCC);
            vm.CanSaveAndApply.Should().BeTrue();

            // Invalid dimensions
            vm.DefaultCanvasWidth = 0;
            vm.AreDimensionsValid.Should().BeFalse();
            vm.DimensionsError.Should().Be(LocalizationService.Instance["Error_InvalidDimensions"]);
            vm.CanSaveAndApply.Should().BeFalse();
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void MainWindow_XAML_ShouldDeclareSettingsMenuItems()
    {
        var xamlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../src/PixelForge.App/Views/MainWindow.axaml");
        if (!File.Exists(xamlPath))
        {
            xamlPath = Path.GetFullPath("src/PixelForge.App/Views/MainWindow.axaml");
        }

        File.Exists(xamlPath).Should().BeTrue();

        var xml = XDocument.Load(xamlPath);
        var xmlStr = xml.ToString();

        xmlStr.Should().Contain("MenuSettingsFile");
        xmlStr.Should().Contain("MenuSettingsEdit");
        xmlStr.Should().Contain("OpenSettingsCommand");
    }
}
