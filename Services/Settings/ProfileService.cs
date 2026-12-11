using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SheetLink.Models;

namespace SheetLink.Services.Settings;

/// <summary>
///     Manages saving, loading, listing, and deleting SheetLink configuration profiles in %AppData%\SheetLink\Profiles.
/// </summary>
public static class ProfileService
{
    private static readonly string ProfilesFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SheetLink",
        "Profiles");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static List<string> GetProfileNames()
    {
        var names = new List<string>();
        try
        {
            if (Directory.Exists(ProfilesFolder))
            {
                var files = Directory.GetFiles(ProfilesFolder, "*.json");
                foreach (var f in files)
                {
                    names.Add(Path.GetFileNameWithoutExtension(f));
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to enumerate profiles: {ex.Message}");
        }
        return names;
    }

    public static SheetLinkProfile? LoadProfile(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        try
        {
            string path = Path.Combine(ProfilesFolder, $"{name}.json");
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<SheetLinkProfile>(json);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load profile '{name}': {ex.Message}");
        }

        return null;
    }

    public static bool SaveProfile(SheetLinkProfile profile)
    {
        if (profile == null || string.IsNullOrWhiteSpace(profile.Name)) return false;

        try
        {
            if (!Directory.Exists(ProfilesFolder))
            {
                Directory.CreateDirectory(ProfilesFolder);
            }

            profile.LastSaved = DateTime.Now;
            string path = Path.Combine(ProfilesFolder, $"{profile.Name}.json");
            var json = JsonSerializer.Serialize(profile, JsonOptions);
            File.WriteAllText(path, json);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save profile '{profile.Name}': {ex.Message}");
            return false;
        }
    }

    public static bool DeleteProfile(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;

        try
        {
            string path = Path.Combine(ProfilesFolder, $"{name}.json");
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to delete profile '{name}': {ex.Message}");
        }

        return false;
    }
}
