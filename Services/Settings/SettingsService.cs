using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SheetLink.Services.Import;

namespace SheetLink.Services.Settings;

public class SheetLinkSettings
{
    public string GoogleCredentialsPath { get; set; } = string.Empty;
    public string GoogleSpreadsheetId { get; set; } = string.Empty;
    public string GoogleWorksheetName { get; set; } = "SheetLink";
    public string DefaultExportFormat { get; set; } = "Excel";
    public string SelectedLanguage { get; set; } = "en";
    public List<ParameterColumnMapping> ParameterMappings { get; set; } = new();
}

public static class SettingsService
{
    private static readonly string SettingsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SheetLink");

    private static readonly string SettingsFilePath = Path.Combine(SettingsFolder, "settings.json");

    public static SheetLinkSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var settings = JsonSerializer.Deserialize<SheetLinkSettings>(json);
                if (settings != null) return settings;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load settings: {ex.Message}");
        }

        return new SheetLinkSettings();
    }

    public static void SaveSettings(SheetLinkSettings settings)
    {
        try
        {
            if (!Directory.Exists(SettingsFolder))
            {
                Directory.CreateDirectory(SettingsFolder);
            }
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsFilePath, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save settings: {ex.Message}");
        }
    }
}
