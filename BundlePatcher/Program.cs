namespace BundlePatcher;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length >= 2 && string.Equals(args[0], "--audit", StringComparison.OrdinalIgnoreCase))
        {
            byte[] tpk = BundlePatcherService.LoadEmbeddedTpkBytes();
            string targetArg = args[1].Trim('"');

            List<string> targets;
            if (File.Exists(targetArg) && targetArg.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                string backupDir = Path.GetDirectoryName(Path.GetFullPath(targetArg))!;
                BackupManifest manifest = BundlePatcherService.TryLoadBackupManifest(backupDir)
                    ?? throw new InvalidOperationException("Invalid backup-manifest.json");
                targets = manifest.Entries.Select(e => e.OriginalFullPath).ToList();
            }
            else
            {
                var sel = new PatchSelection(targetArg, true, true, true, true, true, false, "");
                targets = BundlePatcherService.CollectTargetBundles(sel, out _);
            }

            BundlePatcherService.AuditBundles(targets, tpk);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
