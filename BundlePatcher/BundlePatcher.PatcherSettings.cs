using System.Text.Json;

namespace BundlePatcher;

public sealed class PatcherSettings
{
    public bool RememberSettings { get; set; } = true;
    public string SptRootPath { get; set; } = string.Empty;
    public bool CreateBackup { get; set; } = true;
    public bool LightweightBackup { get; set; } = false;
    public string BackupRootPath { get; set; } = string.Empty;

    public bool Weapons { get; set; } = true;
    public bool Mods { get; set; } = true;
    public bool Equipment { get; set; } = true;
    public bool Characters { get; set; } = true;
    public bool Hands { get; set; } = true;
    public bool UserMods { get; set; } = false;

    public string LastProfileFileName { get; set; } = string.Empty;
    public LoadoutSlotSelection LastLoadoutSlots { get; set; } = new(
        PrimaryWeapon: true,
        SecondaryWeapon: true,
        Holster: true,
        Melee: true,
        HeadwearAndFace: true,
        RigAndArmor: true,
        Backpack: false,
        ClothingAndHead: true,
        HandsAndGloves: true
    );

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string GetSettingsPath() =>
        Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static PatcherSettings Load()
    {
        try
        {
            string path = GetSettingsPath();
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<PatcherSettings>(File.ReadAllText(path), JsonOpts) ?? new PatcherSettings();
            }
        }
        catch
        {
            // Fall back to defaults if corrupted
        }
        return new PatcherSettings();
    }

    public void Save()
    {
        try
        {
            string path = GetSettingsPath();
            if (!RememberSettings)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOpts));
        }
        catch
        {
            // Ignore read-only folder errors
        }
    }
}
