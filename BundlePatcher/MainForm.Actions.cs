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
        _btnBrowseLoadout.Enabled = !busy;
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

        Dictionary<string, HashSet<string>> categorizedTargets;
        string baseRoot;
        try
        {
            if (_resolvedLoadoutTargets is { Count: > 0 })
            {
                baseRoot = _sptPathBox.Text.Trim().Trim('"');
                BundlePatcherService.ValidateSptRoot(baseRoot);
                string tag = _resolvedLoadoutLabel ?? $"Loadout [{DateTime.Now:yyyy-MM-dd HH:mm}]";
                categorizedTargets = _resolvedLoadoutTargets.ToDictionary(
                    p => p,
                    _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { tag },
                    StringComparer.OrdinalIgnoreCase
                );
            }
            else
            {
                categorizedTargets = BundlePatcherService.CollectCategorizedTargets(selection, out baseRoot);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Invalid Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (categorizedTargets.Count == 0)
        {
            MessageBox.Show("No Unity AssetBundle files matched your selection.", "Nothing to Patch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string backupRoot = string.Empty;
        long newBackupBytes = 0;
        int newFileCount = categorizedTargets.Count;

        if (_chkCreateBackup.Checked)
        {
            string chosenRoot = string.IsNullOrWhiteSpace(_backupRootBox.Text)
                ? Path.Combine(Directory.Exists(_sptPathBox.Text) ? _sptPathBox.Text.Trim() : baseRoot, "BundlePatcher_Backup")
                : _backupRootBox.Text.Trim();
            backupRoot = Path.Combine(chosenRoot, BundlePatcherService.CurrentBackupFolderName);

            var existingManifest = BundlePatcherService.TryLoadBackupManifest(backupRoot);
            var existingSet = existingManifest?.Entries
                .Where(e => File.Exists(Path.Combine(backupRoot, e.BackupRelativePath)))
                .Select(e => e.OriginalFullPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
                ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var newFiles = categorizedTargets.Keys.Where(f => !existingSet.Contains(f)).ToList();
            newFileCount = newFiles.Count;
            newBackupBytes = newFiles.Sum(f => new FileInfo(f).Length);
        }

        double newGb = newBackupBytes / (1024.0 * 1024.0 * 1024.0);
        string sizeLabel = newGb >= 1.0
            ? $"{newGb:F2} GB"
            : $"{newBackupBytes / (1024.0 * 1024.0):F1} MB";

        string confirmText = _chkCreateBackup.Checked
            ? $"Found {categorizedTargets.Count} target AssetBundle file(s).\n" +
              $"New files to back up: {newFileCount} (~{sizeLabel})\n" +
              $"Already backed up (reused): {categorizedTargets.Count - newFileCount}\n\n" +
              $"Incremental backup folder:\n{backupRoot}\n\nProceed with backup and patching?"
            : $"Found {categorizedTargets.Count} AssetBundle file(s).\n\nWARNING: Backup is UNCHECKED!\n\nProceed with patching in place?";

        if (MessageBox.Show(confirmText, "Confirm Bundle Patch", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        SetUiBusy(true);
        _logBox.Clear();
        _progressBar.Minimum = 0;
        _progressBar.Maximum = categorizedTargets.Count;
        _progressBar.Value = 0;

        try
        {
            PatchSummary summary = await Task.Run(() =>
                BundlePatcherService.ExecutePatch(
                    categorizedTargets,
                    baseRoot,
                    _chkCreateBackup.Checked,
                    _chkLightweightBackup.Checked,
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
            Log($"Done! Updated {summary.UpdatedTextures} Texture2D assets across {summary.PatchedBundles} bundles (New backups: {summary.BackedUp}, Reused: {summary.ReusedExisting}, Skipped: {summary.Skipped}).");
            MessageBox.Show(
                $"Finished!\n\nBundles patched: {summary.PatchedBundles}\nTextures promoted: {summary.UpdatedTextures}\nNew backups created: {summary.BackedUp}\nExisting backups reused: {summary.ReusedExisting}\nSkipped: {summary.Skipped}\n\nSet Tarkov Texture Quality = Medium (or Low) and Mip Streaming = OFF.",
                "Patch Complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Patch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetUiBusy(false);
        }
    }


    private async Task RunRestoreAsync()
    {
        string sptRoot = _sptPathBox.Text.Trim().Trim('"');
        string baseBackupDir = string.IsNullOrWhiteSpace(_backupRootBox.Text)
            ? Path.Combine(sptRoot, "BundlePatcher_Backup")
            : _backupRootBox.Text.Trim().Trim('"');
        string currentBackupDir = Path.Combine(baseBackupDir, BundlePatcherService.CurrentBackupFolderName);

        using var dlg = new FolderBrowserDialog
        {
            Description = "Select a backup folder (e.g. Current or a legacy timestamped folder)",
            UseDescriptionForTitle = true
        };
        if (Directory.Exists(currentBackupDir)) dlg.InitialDirectory = currentBackupDir;
        else if (Directory.Exists(baseBackupDir)) dlg.InitialDirectory = baseBackupDir;

        if (dlg.ShowDialog() != DialogResult.OK) return;

        string selectedBackup = dlg.SelectedPath;
        BackupManifest? manifest = BundlePatcherService.TryLoadBackupManifest(selectedBackup);

        if (manifest == null && !Directory.Exists(sptRoot))
        {
            MessageBox.Show("This backup folder has no backup-manifest.json, so please select your main SPT installation folder in Section 1 first.", "SPT Folder Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        HashSet<string>? selectedCategories = null;
        int estimatedFiles = 0;

        if (manifest != null && manifest.Entries.Count > 0)
        {
            var categoryCounts = manifest.Entries
                .SelectMany(e => e.Categories.Distinct(StringComparer.OrdinalIgnoreCase))
                .GroupBy(c => c, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (categoryCounts.Count > 1)
            {
                selectedCategories = ShowSelectiveRestoreDialog(categoryCounts);
                if (selectedCategories == null || selectedCategories.Count == 0) return;

                estimatedFiles = manifest.Entries.Count(e =>
                    e.Categories.All(c => selectedCategories.Contains(c)));
            }
            else
            {
                estimatedFiles = manifest.Entries.Count;
                if (MessageBox.Show(
                    $"Restore all {estimatedFiles} original AssetBundle file(s) from:\n{selectedBackup}?",
                    "Confirm Restore",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    return;
                }
            }
        }
        else
        {
            estimatedFiles = Directory.GetFiles(selectedBackup, "*", SearchOption.AllDirectories)
                .Count(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

            if (estimatedFiles == 0)
            {
                MessageBox.Show("No backed-up bundle files or backup-manifest.json found in that folder.", "Empty Backup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show($"Restore {estimatedFiles} original AssetBundle file(s) back to {sptRoot}?", "Confirm Restore", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
        }

        SetUiBusy(true);
        _progressBar.Minimum = 0;
        _progressBar.Maximum = Math.Max(1, estimatedFiles);
        _progressBar.Value = 0;

        try
        {
            int restored = await Task.Run(() =>
                BundlePatcherService.RestoreBackup(
                    selectedBackup,
                    sptRoot,
                    selectedCategories,
                    (done, total) => BeginInvoke(() =>
                    {
                        _progressBar.Maximum = Math.Max(1, total);
                        _progressBar.Value = Math.Min(done, _progressBar.Maximum);
                        _statusLabel.Text = $"Restoring {done} / {total}";
                    })
                )
            );

            _statusLabel.Text = "Restore Complete!";
            Log($"Restored {restored} original AssetBundle file(s) from {selectedBackup}.");
            MessageBox.Show($"Restored {restored} original AssetBundle file(s)!", "Restore Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Restore Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetUiBusy(false);
        }
    }

    private HashSet<string>? ShowSelectiveRestoreDialog(List<IGrouping<string, string>> categoryGroups)
    {
        using var dlg = new Form
        {
            Text = "Selective Restore — Choose Sections / Loadouts to Roll Back",
            ClientSize = new Size(620, 424),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            AutoScaleMode = AutoScaleMode.Dpi,
            BackColor = BgCanvas,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9.5f)
        };

        int m = 18;
        int w = dlg.ClientSize.Width - (m * 2);

        var note = CreateMutedLabel(
            "Checked sections will be unpatched and restored to vanilla.\nShared bundles still used by unchecked sections stay patched.",
            m, 14, w
        );
        note.Height = 52;
        dlg.Controls.Add(note);

        var listBox = new CheckedListBox
        {
            Left = m,
            Top = 74,
            Width = w,
            Height = 278,
            CheckOnClick = true,
            BackColor = BgInput,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        foreach (var grp in categoryGroups)
        {
            listBox.Items.Add($"{grp.Key} ({grp.Count()} bundles)", isChecked: true);
        }
        dlg.Controls.Add(listBox);

        var btnAll = CreateFlatButton("Select All", m, 370, 114, 36);
        btnAll.Click += (_, _) =>
        {
            for (int i = 0; i < listBox.Items.Count; i++) listBox.SetItemChecked(i, true);
        };

        var btnNone = CreateFlatButton("Select None", m + 122, 370, 134, 36);
        btnNone.Click += (_, _) =>
        {
            for (int i = 0; i < listBox.Items.Count; i++) listBox.SetItemChecked(i, false);
        };

        var ok = CreateFlatButton("Restore Selected", dlg.ClientSize.Width - m - 294, 370, 176, 36, isPrimary: true);
        var cancel = CreateFlatButton("Cancel", dlg.ClientSize.Width - m - 110, 370, 110, 36);

        ok.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        dlg.Controls.AddRange([btnAll, btnNone, ok, cancel]);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        if (dlg.ShowDialog(this) != DialogResult.OK) return null;

        var chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < categoryGroups.Count; i++)
        {
            if (listBox.GetItemChecked(i))
            {
                chosen.Add(categoryGroups[i].Key);
            }
        }
        return chosen;
    }

    private void OnBrowseLoadout()
    {
        string sptRoot = _sptPathBox.Text.Trim().Trim('"');
        try
        {
            BundlePatcherService.ValidateSptRoot(sptRoot);
            var profiles = ProfileLoadoutResolver.DiscoverProfiles(sptRoot);
            if (profiles.Count == 0)
            {
                MessageBox.Show(this, "No SPT 4.1.* PMC profiles were found under SPT_Runtime\\user\\profiles.", "No Profiles Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var pickResult = ShowLoadoutConfigurator(profiles);
            if (pickResult is null) return;

            var (chosenProfile, slotSelection) = pickResult.Value;
            var result = ProfileLoadoutResolver.ResolveEquippedBundles(sptRoot, chosenProfile, slotSelection);

            if (result.BundlePaths.Count == 0)
            {
                MessageBox.Show(this, "No matching AssetBundles were found on disk for the selected profile slots.", "No Bundles Found", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _resolvedLoadoutTargets = result.BundlePaths;
            _resolvedLoadoutLabel = $"Loadout: {chosenProfile.Nickname} [{DateTime.Now:yyyy-MM-dd HH:mm}]";
            _customTargetBox.Text = $"[Profile Loadout] {chosenProfile.Nickname} ({result.BundlePaths.Count} bundles)";

            _logBox.Clear();
            Log($"Resolved profile loadout for '{chosenProfile.Nickname}' ({result.EquippedItemsCount} equipped templates -> {result.BundlePaths.Count} bundles including dependencies):");
            foreach (string b in result.BundlePaths)
            {
                Log($"  + {Path.GetFileName(b)}");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Loadout Resolution Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private (SptProfileInfo Profile, LoadoutSlotSelection Slots)? ShowLoadoutConfigurator(List<SptProfileInfo> profiles)
    {
        using var dlg = new Form
        {
            Text = "Configure Equipped Profile Loadout",
            ClientSize = new Size(660, 512),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            AutoScaleMode = AutoScaleMode.Dpi,
            BackColor = BgCanvas,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9.5f)
        };

        int m = 18;
        int w = dlg.ClientSize.Width - (m * 2);

                var profileCard = CreateCard(m, 16, w, 102, "1. Select SPT 4.1.* Profile");
        var combo = new ComboBox
        {
            Left = 16,
            Top = 54,
            Width = w - 32,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = BgInput,
            ForeColor = TextPrimary
        };
        foreach (var p in profiles) combo.Items.Add(p);
        int savedIdx = profiles.FindIndex(p => string.Equals(Path.GetFileName(p.ProfilePath), _settings.LastProfileFileName, StringComparison.OrdinalIgnoreCase));
        combo.SelectedIndex = savedIdx >= 0 ? savedIdx : 0;
        profileCard.Controls.Add(combo);
        dlg.Controls.Add(profileCard);

        var slotsCard = CreateCard(m, 132, w, 294, "2. Equipped Slots to Promote (High / mip 0)");
        int colW = (w - 48) / 2;
        int leftX = 16;
        int rightX = 32 + colW;
        int startY = 56;
        int rowStep = 44;

        var s = _settings.LastLoadoutSlots;
        var chkPrimary = CreateToggleRow(slotsCard, "Primary Weapon", leftX, startY, colW, s.PrimaryWeapon);
        var chkSecondary = CreateToggleRow(slotsCard, "Secondary Weapon", leftX, startY + rowStep, colW, s.SecondaryWeapon);
        var chkHolster = CreateToggleRow(slotsCard, "Holster (Sidearm)", leftX, startY + (rowStep * 2), colW, s.Holster);
        var chkMelee = CreateToggleRow(slotsCard, "Melee (Scabbard)", leftX, startY + (rowStep * 3), colW, s.Melee);
        var chkHands = CreateToggleRow(slotsCard, "Hands && Gloves", leftX, startY + (rowStep * 4), colW, s.HandsAndGloves);

        var chkHeadwear = CreateToggleRow(slotsCard, "Helmet, NVGs && Face", rightX, startY, colW, s.HeadwearAndFace);
        var chkRigArmor = CreateToggleRow(slotsCard, "Rig, Plates && Armor", rightX, startY + rowStep, colW, s.RigAndArmor);
        var chkClothing = CreateToggleRow(slotsCard, "Clothing && Head", rightX, startY + (rowStep * 2), colW, s.ClothingAndHead);
        var chkBackpack = CreateToggleRow(slotsCard, "Backpack && Contents", rightX, startY + (rowStep * 3), colW, s.Backpack);

        dlg.Controls.Add(slotsCard);

        var ok = CreateFlatButton("Resolve Loadout", dlg.ClientSize.Width - m - 296, 440, 176, 36, isPrimary: true);
        var cancel = CreateFlatButton("Cancel", dlg.ClientSize.Width - m - 110, 440, 110, 36);
        ok.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        dlg.Controls.AddRange([ok, cancel]);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        if (dlg.ShowDialog(this) != DialogResult.OK || combo.SelectedItem is not SptProfileInfo selected)
        {
            return null;
        }

        var slots = new LoadoutSlotSelection(
            chkPrimary.Checked,
            chkSecondary.Checked,
            chkHolster.Checked,
            chkMelee.Checked,
            chkHeadwear.Checked,
            chkRigArmor.Checked,
            chkBackpack.Checked,
            chkClothing.Checked,
            chkHands.Checked
        );

        if (!slots.PrimaryWeapon && !slots.SecondaryWeapon && !slots.Holster && !slots.Melee &&
            !slots.HeadwearAndFace && !slots.RigAndArmor && !slots.Backpack && !slots.ClothingAndHead && !slots.HandsAndGloves)
        {
            MessageBox.Show(this, "Please select at least one loadout slot to promote.", "No Slots Selected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }

        _settings.LastProfileFileName = Path.GetFileName(selected.ProfilePath);
        _settings.LastLoadoutSlots = slots;
        SaveCurrentSettings();
        return (selected, slots);
    }

    private void SaveCurrentSettings()
    {
        _settings.RememberSettings = _chkRememberSettings.Checked;
        _settings.SptRootPath = _sptPathBox.Text.Trim().Trim('"');
        _settings.CreateBackup = _chkCreateBackup.Checked;
        _settings.BackupRootPath = _backupRootBox.Text.Trim().Trim('"');
        _settings.Weapons = _chkWeapons.Checked;
        _settings.Mods = _chkMods.Checked;
        _settings.Equipment = _chkEquipment.Checked;
        _settings.Characters = _chkCharacters.Checked;
        _settings.Hands = _chkHands.Checked;
        _settings.UserMods = _chkUserMods.Checked;
        _settings.Save();
    }
}
