namespace BundlePatcher;

public sealed partial class MainForm
{
    private static string DetectInitialSptFolder()
    {
        string baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (Directory.Exists(Path.Combine(baseDir, "EscapeFromTarkov_Data", "StreamingAssets")))
        {
            return baseDir;
        }
        return string.Empty;
    }

    private void UpdatePresetEnabledState()
    {
        bool usePresets = string.IsNullOrWhiteSpace(_customTargetBox.Text);
        _chkWeapons.Enabled = usePresets;
        _chkMods.Enabled = usePresets;
        _chkEquipment.Enabled = usePresets;
        _chkCharacters.Enabled = usePresets;
        _chkHands.Enabled = usePresets;
        _chkUserMods.Enabled = usePresets;
    }

    private static void PickFolder(TextBox targetBox, string description)
    {
        using var dlg = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true };
        if (Directory.Exists(targetBox.Text)) dlg.InitialDirectory = targetBox.Text;
        if (dlg.ShowDialog() == DialogResult.OK) targetBox.Text = dlg.SelectedPath;
    }

    private void PickBundleFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Select a Unity AssetBundle file (.bundle or extensionless)",
            Filter = "Unity AssetBundle (*.bundle; all files)|*.bundle;*.*|All files (*.*)|*.*"
        };
        if (Directory.Exists(_sptPathBox.Text)) dlg.InitialDirectory = _sptPathBox.Text;
        if (dlg.ShowDialog() == DialogResult.OK) _customTargetBox.Text = dlg.FileName;
    }

    private void Log(string msg)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Log(msg));
            return;
        }
        _logBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
    }

    private void SetUiBusy(bool busy)
    {
        _patchBtn.Enabled = !busy;
        _restoreBtn.Enabled = !busy;
        _browseSptBtn.Enabled = !busy;
        _pickCustomFolderBtn.Enabled = !busy;
        _pickCustomFileBtn.Enabled = !busy;
        _clearCustomBtn.Enabled = !busy;
        _chkCreateBackup.Enabled = !busy;
        if (!busy) UpdatePresetEnabledState();
    }

    private async Task RunPatchAsync()
    {
        byte[] tpkBytes;
        try
        {
            tpkBytes = BundlePatcherService.LoadEmbeddedTpkBytes();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Missing classdata.tpk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var selection = new PatchSelection(
            _sptPathBox.Text,
            _chkWeapons.Checked,
            _chkMods.Checked,
            _chkEquipment.Checked,
            _chkCharacters.Checked,
            _chkHands.Checked,
            _chkUserMods.Checked,
            _customTargetBox.Text
        );

        List<string> targets;
        string baseRoot;
        try
        {
            targets = BundlePatcherService.CollectTargetBundles(selection, out baseRoot);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Invalid Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (targets.Count == 0)
        {
            MessageBox.Show("No Unity AssetBundle files matched your selection.", "Nothing to Patch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string backupRoot = string.Empty;
        if (_chkCreateBackup.Checked)
        {
            string chosenRoot = string.IsNullOrWhiteSpace(_backupRootBox.Text)
                ? Path.Combine(Directory.Exists(_sptPathBox.Text) ? _sptPathBox.Text.Trim() : baseRoot, "BundlePatcher_Backup")
                : _backupRootBox.Text.Trim();
            backupRoot = Path.Combine(chosenRoot, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
        }

        string confirmText = _chkCreateBackup.Checked
            ? $"Found {targets.Count} AssetBundle file(s) (.bundle + extensionless).\n\nBackups will be saved to:\n{backupRoot}\n\nProceed with backup and patching?"
            : $"Found {targets.Count} AssetBundle file(s).\n\nWARNING: Backup is UNCHECKED!\n\nProceed with patching in place?";

        if (MessageBox.Show(confirmText, "Confirm Bundle Patch", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        SetUiBusy(true);
        _logBox.Clear();
        _progressBar.Minimum = 0;
        _progressBar.Maximum = targets.Count;
        _progressBar.Value = 0;

        try
        {
            PatchSummary summary = await Task.Run(() =>
                BundlePatcherService.ExecutePatch(
                    targets,
                    baseRoot,
                    _chkCreateBackup.Checked,
                    backupRoot,
                    tpkBytes,
                    Log,
                    (done, total) => BeginInvoke(() =>
                    {
                        _progressBar.Value = Math.Min(done, _progressBar.Maximum);
                        _statusLabel.Text = $"{done} / {total}";
                    })
                )
            );

            _statusLabel.Text = "Complete!";
            Log($"Done! Updated {summary.UpdatedTextures} Texture2D assets across {summary.PatchedBundles} bundles (Skipped: {summary.Skipped}).");
            MessageBox.Show(
                $"Finished!\n\nBundles patched: {summary.PatchedBundles}\nTextures promoted: {summary.UpdatedTextures}\nSkipped: {summary.Skipped}\n\nSet Tarkov Texture Quality = Medium (or Low) and Mip Streaming = OFF.",
                "Patch Complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
        }
        finally
        {
            SetUiBusy(false);
        }
    }

    private async Task RunRestoreAsync()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Select a timestamped backup folder inside BundlePatcher_Backup",
            UseDescriptionForTitle = true
        };
        string sptRoot = _sptPathBox.Text.Trim().Trim('"');
        string defaultBackupDir = Path.Combine(sptRoot, "BundlePatcher_Backup");
        if (Directory.Exists(defaultBackupDir)) dlg.InitialDirectory = defaultBackupDir;

        if (dlg.ShowDialog() != DialogResult.OK) return;

        string selectedBackup = dlg.SelectedPath;
        BackupManifest? manifest = BundlePatcherService.TryLoadBackupManifest(selectedBackup);
        int totalFiles = manifest?.Entries.Count ?? Directory.GetFiles(selectedBackup, "*", SearchOption.AllDirectories)
            .Count(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

        if (totalFiles == 0)
        {
            MessageBox.Show("No backed-up bundle files or backup-manifest.json found in that folder.", "Empty Backup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (manifest == null && !Directory.Exists(sptRoot))
        {
            MessageBox.Show("This backup folder has no backup-manifest.json, so please select your main SPT installation folder in Section 1 first.", "SPT Folder Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string targetSummary = manifest != null
            ? $"their exact original locations recorded in {BundlePatcherService.ManifestFileName}"
            : sptRoot;

        if (MessageBox.Show($"Restore {totalFiles} original AssetBundle file(s) back to {targetSummary}?", "Confirm Restore", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        SetUiBusy(true);
        _progressBar.Minimum = 0;
        _progressBar.Maximum = totalFiles;
        _progressBar.Value = 0;

        int restored = await Task.Run(() =>
            BundlePatcherService.RestoreBackup(
                selectedBackup,
                sptRoot,
                (done, total) => BeginInvoke(() =>
                {
                    _progressBar.Value = Math.Min(done, _progressBar.Maximum);
                    _statusLabel.Text = $"Restored {done}/{total}";
                })
            )
        );

        Log($"Restored {restored} original AssetBundle file(s) from {selectedBackup}.");
        MessageBox.Show($"Restored {restored} original AssetBundle file(s)!", "Restore Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        SetUiBusy(false);
    }
}
