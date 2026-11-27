using System.Reflection;
using FluentAssertions;
using PixelForge.Core.Localization;
using Xunit;

namespace PixelForge.Core.Tests;

[Collection("LocalizationSharedState")]
public class LocalizationTests
{
    [Fact]
    public void DefaultLanguage_ShouldBeRussian()
    {
        var service = LocalizationService.Instance;
        service.CurrentLanguage.Should().Be(AppLanguage.Russian);
        service.IsRussian.Should().BeTrue();
        service.IsEnglish.Should().BeFalse();
    }

    [Fact]
    public void GetString_RussianAndEnglish_ShouldReturnValidTranslations()
    {
        var service = LocalizationService.Instance;

        service.SetLanguage(AppLanguage.Russian);
        service.Get("Menu_File").Should().Be("Файл");
        service.Get("Tool_Pencil").Should().Be("Карандаш");
        service["Menu_Canvas"].Should().Be("Холст");

        service.SetLanguage(AppLanguage.English);
        service.Get("Menu_File").Should().Be("File");
        service.Get("Tool_Pencil").Should().Be("Pencil");
        service["Menu_Canvas"].Should().Be("Canvas");

        // Restore
        service.SetLanguage(AppLanguage.Russian);
    }

    [Fact]
    public void ToggleLanguage_ShouldSwitchBetweenRussianAndEnglish()
    {
        var service = LocalizationService.Instance;
        service.SetLanguage(AppLanguage.Russian);

        service.ToggleLanguage();
        service.CurrentLanguage.Should().Be(AppLanguage.English);

        service.ToggleLanguage();
        service.CurrentLanguage.Should().Be(AppLanguage.Russian);
    }

    [Fact]
    public void Format_ShouldInterpolateValuesProperly()
    {
        var service = LocalizationService.Instance;

        service.SetLanguage(AppLanguage.Russian);
        var formattedRu = service.Format("Msg_LoadedProject", "my_pixel_art.pxproj");
        formattedRu.Should().Contain("my_pixel_art.pxproj");

        service.SetLanguage(AppLanguage.English);
        var formattedEn = service.Format("Msg_LoadedProject", "my_pixel_art.pxproj");
        formattedEn.Should().Be("Loaded project my_pixel_art.pxproj");

        // Restore
        service.SetLanguage(AppLanguage.Russian);
    }

    [Fact]
    public void MissingKey_ShouldReturnKeyNameAsFallback()
    {
        var service = LocalizationService.Instance;
        var unknown = service.Get("UNKNOWN_NONEXISTENT_KEY_XYZ");
        unknown.Should().Be("UNKNOWN_NONEXISTENT_KEY_XYZ");
    }

    [Theory]
    [InlineData("Preview_Scale", "Масштаб:", "Scale:")]
    [InlineData("Panel_TogglePreview", "Свернуть / развернуть предпросмотр", "Collapse / expand preview")]
    [InlineData("Splash_TelemetryRam", "ОЗУ пул 1024 МБ", "RAM Pool 1024 MB")]
    [InlineData("Splash_TelemetryJit", "Pre-JIT компиляция", "Pre-JIT Engine")]
    [InlineData("Splash_TelemetrySkia", "SkiaSharp 60+ FPS", "SkiaSharp 60+ FPS")]
    [InlineData("Splash_TelemetryUndo", "Zero-Alloc дельта", "Zero-Alloc Delta")]
    [InlineData("Splash_TelemetryOnline", "В СЕТИ", "ONLINE")]
    [InlineData("Splash_SystemTag", "x64 • .NET 8 • Skia 2.88", "x64 • .NET 8 • Skia 2.88")]
    public void NewUIAndSplashKeys_ShouldExistInRussianAndEnglish(string key, string expectedRu, string expectedEn)
    {
        var service = LocalizationService.Instance;

        service.SetLanguage(AppLanguage.Russian);
        service.Get(key).Should().Be(expectedRu);

        service.SetLanguage(AppLanguage.English);
        service.Get(key).Should().Be(expectedEn);

        // Restore
        service.SetLanguage(AppLanguage.Russian);
    }

    [Fact]
    public void Format_WithInvalidFormatPlaceholders_ShouldNotThrowAndReturnTemplate()
    {
        // Arrange
        var service = LocalizationService.Instance;
        const string badTemplateKey = "Broken {0} {5}";

        // Act
        string formatted = service.Format(badTemplateKey, "only_one_arg");

        // Assert
        formatted.Should().Be(badTemplateKey);
    }

    [Fact]
    public void Dictionaries_ShouldHaveExactKeyParityAndNonEmptyValues()
    {
        // Arrange
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var ruDict = (Dictionary<string, string>)typeof(LocalizationService).GetField("StringsRu", flags)!.GetValue(null)!;
        var enDict = (Dictionary<string, string>)typeof(LocalizationService).GetField("StringsEn", flags)!.GetValue(null)!;

        // Act
        var missingInEn = ruDict.Keys.Except(enDict.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        var missingInRu = enDict.Keys.Except(ruDict.Keys, StringComparer.OrdinalIgnoreCase).ToList();

        // Assert
        ruDict.Count.Should().Be(enDict.Count);
        missingInEn.Should().BeEmpty();
        missingInRu.Should().BeEmpty();
        ruDict.Values.Should().OnlyContain(v => !string.IsNullOrWhiteSpace(v));
        enDict.Values.Should().OnlyContain(v => !string.IsNullOrWhiteSpace(v));
    }

    [Theory]
    [InlineData("Ref_Overlay")]
    [InlineData("Splash_StageFinish")]
    [InlineData("Splash_StageFinishDetail")]
    [InlineData("Splash_Ready")]
    [InlineData("Splash_ReadyDetail")]
    [InlineData("Dialog_OpenProject")]
    [InlineData("Dialog_SaveProject")]
    [InlineData("Dialog_ExportPng")]
    [InlineData("Dialog_ExportBmp")]
    [InlineData("Dialog_ExportGif")]
    [InlineData("Dialog_ExportSpritesheet")]
    [InlineData("Dialog_ExportPngSequence")]
    [InlineData("Dialog_OpenImage")]
    [InlineData("Dialog_UnsavedTitle")]
    [InlineData("Dialog_UnsavedMessage")]
    [InlineData("Dialog_Save")]
    [InlineData("Dialog_DontSave")]
    [InlineData("Dialog_Cancel")]
    [InlineData("Error_OperationFailed")]
    [InlineData("Error_InvalidHex")]
    [InlineData("Error_InvalidDimensions")]
    [InlineData("Status_Busy")]
    [InlineData("Timeline_FrameLabel")]
    [InlineData("Timeline_Empty")]
    [InlineData("Layers_Empty")]
    [InlineData("Palette_Empty")]
    [InlineData("Hotkey_MiddleClick")]
    [InlineData("Hotkey_MouseWheel")]
    [InlineData("Hotkey_Transform")]
    [InlineData("Hotkey_TransformDesc")]
    [InlineData("Hotkey_FlipV")]
    [InlineData("Hotkey_FlipVDesc")]
    [InlineData("Hotkey_FlipH")]
    [InlineData("Hotkey_FlipHDesc")]
    [InlineData("Settings_NavDisplay")]
    [InlineData("Settings_NavCanvas")]
    [InlineData("Settings_NavTools")]
    [InlineData("Settings_NavShortcuts")]
    [InlineData("Settings_NavUpdates")]
    [InlineData("Settings_NavAbout")]
    [InlineData("GradientPreset_Fire")]
    [InlineData("GradientPreset_Ocean")]
    [InlineData("GradientPreset_Neon")]
    [InlineData("GradientPreset_Gold")]
    [InlineData("GradientPreset_Forest")]
    [InlineData("GradientPreset_Sunset")]
    public void Wave1AddedKeys_ShouldExistInRussianAndEnglish(string key)
    {
        // Arrange
        var service = LocalizationService.Instance;

        try
        {
            // Act & Assert
            service.SetLanguage(AppLanguage.Russian);
            var ru = service.Get(key);
            ru.Should().NotBeNullOrWhiteSpace();
            ru.Should().NotBe(key);

            service.SetLanguage(AppLanguage.English);
            var en = service.Get(key);
            en.Should().NotBeNullOrWhiteSpace();
            en.Should().NotBe(key);
        }
        finally
        {
            service.SetLanguage(AppLanguage.Russian);
        }
    }

    [Fact]
    public async Task CurrentLanguage_ConcurrentToggles_ShouldRemainConsistent()
    {
        // Arrange
        var service = LocalizationService.Instance;
        service.SetLanguage(AppLanguage.Russian);

        try
        {
            // Act: even number of toggles concurrently
            var tasks = Enumerable.Range(0, 10)
                .Select(i => Task.Run(() =>
                {
                    service.ToggleLanguage();
                    string text = service.Get("Menu_File");
                    text.Should().NotBeNullOrEmpty();
                    service.ToggleLanguage();
                }))
                .ToArray();
            await Task.WhenAll(tasks);

            // Assert
            service.CurrentLanguage.Should().Be(AppLanguage.Russian);
        }
        finally
        {
            service.SetLanguage(AppLanguage.Russian);
        }
    }
}
