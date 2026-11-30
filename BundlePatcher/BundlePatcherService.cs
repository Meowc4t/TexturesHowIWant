using System.Reflection;
using System.Text.Json;

namespace BundlePatcher;

public sealed record PatchSelection(
    string SptRoot,
    bool Weapons,
    bool Mods,
    bool Equipment,
    bool Characters,
    bool Hands,
    bool UserMods,
    string CustomTargetPath
);

public sealed record PatchSummary(int BackedUp, int PatchedBundles, int UpdatedTextures, int Skipped);

public sealed record BackupEntry(string BackupRelativePath, string OriginalFullPath);

public sealed record BackupManifest(DateTime CreatedUtc, List<BackupEntry> Entries);

public static partial class BundlePatcherService
{
    public const string ManifestFileName = "backup-manifest.json";

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static byte[] LoadEmbeddedTpkBytes()
    {
        var asm = Assembly.GetExecutingAssembly();
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("classdata.tpk", StringComparison.OrdinalIgnoreCase));

        if (resName != null)
        {
            using Stream? s = asm.GetManifestResourceStream(resName);
            if (s != null)
            {
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        string diskPath = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (File.Exists(diskPath))
        {
            return File.ReadAllBytes(diskPath);
        }

        throw new FileNotFoundException("classdata.tpk was neither embedded in the executable nor found next to BundlePatcher.exe.");
    }

    public static bool IsUnityBundleFile(string filePath)
    {
        if (filePath.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filePath.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length < 7) return false;
            Span<byte> header = stackalloc byte[7];
            return fs.Read(header) == 7 &&
                   header[0] == (byte)'U' &&
                   header[1] == (byte)'n' &&
                   header[2] == (byte)'i' &&
                   header[3] == (byte)'t' &&
                   header[4] == (byte)'y' &&
                   header[5] == (byte)'F' &&
                   header[6] == (byte)'S';
        }
        catch
        {
            return false;
        }
    }

    public static void ValidateSptRoot(string sptRoot)
    {
        if (string.IsNullOrWhiteSpace(sptRoot) || !Directory.Exists(sptRoot))
        {
            throw new DirectoryNotFoundException("Please select a valid SPT installation folder first.");
        }

        string exePath = Path.Combine(sptRoot, "EscapeFromTarkov.exe");
        string contentPath = Path.Combine(sptRoot, "EscapeFromTarkov_Data", "StreamingAssets", "Windows", "assets", "content");

        if (!File.Exists(exePath) || !Directory.Exists(contentPath))
        {
            throw new InvalidOperationException(
                "The selected folder does not appear to be an SPT root folder.\n\n" +
                "Please select the main folder containing EscapeFromTarkov.exe and EscapeFromTarkov_Data."
            );
        }

        bool hasSptBinary =
            File.Exists(Path.Combine(sptRoot, "SPT.Server.exe")) ||
            File.Exists(Path.Combine(sptRoot, "SPT.Launcher.exe")) ||
            File.Exists(Path.Combine(sptRoot, "SPT", "SPT.Server.exe")) ||
            Directory.Exists(Path.Combine(sptRoot, "BepInEx"));

        if (!hasSptBinary)
        {
            throw new InvalidOperationException(
                "SPT files (SPT.Server.exe / SPT.Launcher.exe / BepInEx) were not found in this folder.\n\n" +
                "This patcher is strictly for offline SPT installations — never use it on live Escape from Tarkov."
            );
        }
    }

    public static List<string> CollectTargetBundles(PatchSelection sel, out string baseRootForBackup)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string custom = sel.CustomTargetPath.Trim().Trim('"');

        if (!string.IsNullOrWhiteSpace(custom))
        {
            if (File.Exists(custom) && IsUnityBundleFile(custom))
            {
                baseRootForBackup = Path.GetDirectoryName(Path.GetFullPath(custom)) ?? AppContext.BaseDirectory;
                files.Add(Path.GetFullPath(custom));
                return files.ToList();
            }

            if (Directory.Exists(custom))
            {
                baseRootForBackup = Path.GetFullPath(custom);
                foreach (string f in Directory.EnumerateFiles(custom, "*", SearchOption.AllDirectories))
                {
                    if (IsUnityBundleFile(f)) files.Add(Path.GetFullPath(f));
                }
                return files.ToList();
            }

            throw new DirectoryNotFoundException($"Custom path not found: {custom}");
        }

        string sptRoot = sel.SptRoot.Trim().Trim('"');
        ValidateSptRoot(sptRoot);

        baseRootForBackup = Path.GetFullPath(sptRoot);
        string contentRoot = Path.Combine(sptRoot, "EscapeFromTarkov_Data", "StreamingAssets", "Windows", "assets", "content");

        void AddTree(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (IsUnityBundleFile(f)) files.Add(Path.GetFullPath(f));
            }
        }

        if (sel.Weapons)
        {
            AddTree(Path.Combine(contentRoot, "weapons"));
            AddTree(Path.Combine(contentRoot, "items", "weapons"));
            AddTree(Path.Combine(contentRoot, "items", "mods"));
        }
        if (sel.Mods) AddTree(Path.Combine(contentRoot, "items", "mods"));
        if (sel.Equipment) AddTree(Path.Combine(contentRoot, "items", "equipment"));
        if (sel.Characters) AddTree(Path.Combine(contentRoot, "characters"));
        if (sel.Hands) AddTree(Path.Combine(contentRoot, "hands"));
        if (sel.UserMods)
        {
            AddTree(Path.Combine(sptRoot, "SPT_Runtime", "user", "mods"));
            AddTree(Path.Combine(sptRoot, "BepInEx", "plugins"));
        }

        return files.ToList();
    }

    public static void SaveBackupManifest(string backupRoot, List<BackupEntry> entries)
    {
        var manifest = new BackupManifest(DateTime.UtcNow, entries);
        string json = JsonSerializer.Serialize(manifest, JsonOpts);
        File.WriteAllText(Path.Combine(backupRoot, ManifestFileName), json);
    }

    public static BackupManifest? TryLoadBackupManifest(string backupFolder)
    {
        string manifestPath = Path.Combine(backupFolder, ManifestFileName);
        if (!File.Exists(manifestPath)) return null;
        string json = File.ReadAllText(manifestPath);
        return JsonSerializer.Deserialize<BackupManifest>(json);
    }

    public static int RestoreBackup(string backupFolder, string fallbackTargetRoot, Action<int, int> onProgress)
    {
        BackupManifest? manifest = TryLoadBackupManifest(backupFolder);
        if (manifest != null && manifest.Entries.Count > 0)
        {
            int restoredFromManifest = 0;
            for (int i = 0; i < manifest.Entries.Count; i++)
            {
                BackupEntry entry = manifest.Entries[i];
                string src = Path.Combine(backupFolder, entry.BackupRelativePath);
                if (File.Exists(src))
                {
                    string? destDir = Path.GetDirectoryName(entry.OriginalFullPath);
                    if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                    File.Copy(src, entry.OriginalFullPath, overwrite: true);
                    restoredFromManifest++;
                }

                if ((i + 1) % 10 == 0 || i + 1 == manifest.Entries.Count)
                {
                    onProgress(i + 1, manifest.Entries.Count);
                }
            }
            return restoredFromManifest;
        }

        var backupFiles = Directory.GetFiles(backupFolder, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        int restored = 0;

        for (int i = 0; i < backupFiles.Length; i++)
        {
            string bakFile = backupFiles[i];
            string rel = Path.GetRelativePath(backupFolder, bakFile);
            string dest = Path.Combine(fallbackTargetRoot, rel);

            if (Directory.Exists(Path.GetDirectoryName(dest)))
            {
                File.Copy(bakFile, dest, overwrite: true);
                restored++;
            }

            if ((i + 1) % 10 == 0 || i + 1 == backupFiles.Length)
            {
                onProgress(i + 1, backupFiles.Length);
            }
        }

        return restored;
    }
}
