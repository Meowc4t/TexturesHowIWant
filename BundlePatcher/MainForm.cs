namespace BundlePatcher;

public sealed partial class MainForm : Form
{
    private readonly TextBox _sptPathBox;
    private readonly Button _browseSptBtn;

    private readonly ToggleSwitch _chkWeapons;
    private readonly ToggleSwitch _chkMods;
    private readonly ToggleSwitch _chkEquipment;
    private readonly ToggleSwitch _chkCharacters;
    private readonly ToggleSwitch _chkHands;
    private readonly ToggleSwitch _chkUserMods;

    private readonly TextBox _customTargetBox;
    private readonly Button _pickCustomFolderBtn;
    private readonly Button _pickCustomFileBtn;
    private Button _btnBrowseLoadout = null!;
    private string? _resolvedLoadoutLabel;
    private List<string>? _resolvedLoadoutTargets;
    private readonly Button _clearCustomBtn;

    private readonly ToggleSwitch _chkCreateBackup;
    private readonly ToggleSwitch _chkLightweightBackup;
    private readonly TextBox _backupRootBox;
    private readonly Button _browseBackupBtn;

    private readonly Button _patchBtn;
    private readonly Button _restoreBtn;
    private readonly ProgressBar _progressBar;
    private readonly Label _statusLabel;
    private readonly TextBox _logBox;
    private readonly PatcherSettings _settings;
    private readonly ToggleSwitch _chkRememberSettings;

    public MainForm()
    {
        _settings = PatcherSettings.Load();

        Text = "TexturesHowIWant v2.1.0-alpha.1 — Offline SPT 4.1.* Bundle Patcher";
        ClientSize = new Size(1260, 920);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = BgCanvas;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

        int margin = 20;
        int gap = 16;
        int fullWidth = ClientSize.Width - (margin * 2);
        int halfWidth = (fullWidth - gap) / 2;
        int y = margin;

        int topCardHeight = 368;

        // LEFT CARD: SPT Path & Backup Settings
        var leftCard = CreateCard(margin, y, halfWidth, topCardHeight, "SPT Installation && Backup");
        int lx = 18;
        int lw = halfWidth - 36;

        leftCard.Controls.Add(CreateMutedLabel("SPT Root Folder (EscapeFromTarkov.exe)", lx, 46, lw));
        string initialSpt = !string.IsNullOrWhiteSpace(_settings.SptRootPath) && Directory.Exists(_settings.SptRootPath)
            ? _settings.SptRootPath
            : DetectInitialSptFolder();
        _sptPathBox = CreateDarkTextBox(lx, 72, lw - 114, initialSpt);
        _browseSptBtn = CreateFlatButton("Browse", lx + lw - 104, 69, 104, 34);
        _browseSptBtn.Click += (_, _) => PickFolder(_sptPathBox, "Select your main SPT folder");
        leftCard.Controls.AddRange([_sptPathBox, _browseSptBtn]);

        _chkCreateBackup = CreateToggleRow(leftCard, "Create Backup && Manifest", lx, 116, lw, _settings.CreateBackup);
        _chkLightweightBackup = CreateToggleRow(leftCard, "Lightweight Manifest (< 1 MB — In-Place Unpatch)", lx, 154, lw, _settings.LightweightBackup);
        _chkLightweightBackup.Enabled = _chkCreateBackup.Checked;

        leftCard.Controls.Add(CreateMutedLabel("Backup Destination (blank = SPT folder)", lx, 196, lw));
        _backupRootBox = CreateDarkTextBox(lx, 222, lw - 114, _settings.BackupRootPath, "Default: <SPT>\\BundlePatcher_Backup");
        _backupRootBox.Enabled = _chkCreateBackup.Checked;
        _browseBackupBtn = CreateFlatButton("Browse", lx + lw - 104, 219, 104, 34);
        _browseBackupBtn.Enabled = _chkCreateBackup.Checked;
        _browseBackupBtn.Click += (_, _) => PickFolder(_backupRootBox, "Select backup destination folder");
        leftCard.Controls.AddRange([_backupRootBox, _browseBackupBtn]);

        _chkCreateBackup.CheckedChanged += (_, _) =>
        {
            _chkLightweightBackup.Enabled = _chkCreateBackup.Checked;
            _backupRootBox.Enabled = _chkCreateBackup.Checked;
            _browseBackupBtn.Enabled = _chkCreateBackup.Checked;
        };

        _chkRememberSettings = CreateToggleRow(leftCard, "Remember Settings (settings.json)", lx, 266, lw, _settings.RememberSettings);
        _chkRememberSettings.CheckedChanged += (_, _) => SaveCurrentSettings();

        var noteLbl = CreateMutedLabel("Offline SPT only — never use on live EFT.", lx, 316, lw);
        noteLbl.Height = 32;
        leftCard.Controls.Add(noteLbl);
        Controls.Add(leftCard);

        // RIGHT CARD: Preset Asset Categories
        var rightCard = CreateCard(margin + halfWidth + gap, y, halfWidth, topCardHeight, "Categories to Promote (High / mip 0)");
        int rx = 18;
        int rw = halfWidth - 36;
        int rowY = 50;
        int rowStep = 48;

        _chkWeapons = CreateToggleRow(rightCard, "Weapons && Ammo (weapons, items\\ammo)", rx, rowY, rw, _settings.Weapons); rowY += rowStep;
        _chkMods = CreateToggleRow(rightCard, "Mods && Scopes (items\\mods)", rx, rowY, rw, _settings.Mods); rowY += rowStep;
        _chkEquipment = CreateToggleRow(rightCard, "Gear && Armor (items\\equipment)", rx, rowY, rw, _settings.Equipment); rowY += rowStep;
        _chkCharacters = CreateToggleRow(rightCard, "Clothing && Heads (characters)", rx, rowY, rw, _settings.Characters); rowY += rowStep;
        _chkHands = CreateToggleRow(rightCard, "Hands && Gloves (hands)", rx, rowY, rw, _settings.Hands); rowY += rowStep;
        _chkUserMods = CreateToggleRow(rightCard, "Custom Mods (SPT_Runtime\\user\\mods && plugins)", rx, rowY, rw, _settings.UserMods);
        Controls.Add(rightCard);

        y += topCardHeight + gap;

        // MIDDLE CARD: Optional Profile Loadout, Folder, or Single .bundle Override
        var customCard = CreateCard(margin, y, fullWidth, 112, "Optional Override — Target Equipped Profile Loadout, Folder, or Single .bundle");
        _customTargetBox = CreateDarkTextBox(18, 50, fullWidth - 574, string.Empty, "Leave empty to use categories above, or pick Loadout / Folder / .bundle...");
        _customTargetBox.TextChanged += (_, _) =>
        {
            if (!_customTargetBox.Text.StartsWith("[Profile Loadout]", StringComparison.Ordinal))
            {
                _resolvedLoadoutTargets = null;
                _resolvedLoadoutLabel = null;
            }
            UpdatePresetEnabledState();
        };

        _btnBrowseLoadout = CreateFlatButton("Loadout...", fullWidth - 544, 47, 130, 34);
        _btnBrowseLoadout.Click += (_, _) => OnBrowseLoadout();

        _pickCustomFolderBtn = CreateFlatButton("Folder...", fullWidth - 404, 47, 126, 34);
        _pickCustomFolderBtn.Click += (_, _) => PickFolder(_customTargetBox, "Select a folder containing .bundle files");

        _pickCustomFileBtn = CreateFlatButton(".bundle...", fullWidth - 268, 47, 130, 34);
        _pickCustomFileBtn.Click += (_, _) => PickBundleFile();

        _clearCustomBtn = CreateFlatButton("Clear", fullWidth - 128, 47, 110, 34);
        _clearCustomBtn.Click += (_, _) =>
        {
            _resolvedLoadoutTargets = null;
            _resolvedLoadoutLabel = null;
            _customTargetBox.Clear();
        };

        customCard.Controls.AddRange([_customTargetBox, _btnBrowseLoadout, _pickCustomFolderBtn, _pickCustomFileBtn, _clearCustomBtn]);
        Controls.Add(customCard);
        y += customCard.Height + gap;

        // ACTION BAR
        _patchBtn = CreateFlatButton("Backup && Patch", margin, y, 240, 38, isPrimary: true);
        _patchBtn.Click += async (_, _) => await RunPatchAsync();

        _restoreBtn = CreateFlatButton("Restore Backup...", margin + 254, y, 220, 38);
        _restoreBtn.Click += async (_, _) => await RunRestoreAsync();

        _statusLabel = new Label
        {
            Text = "Ready.",
            Left = margin + 490,
            Top = y + 8,
            Width = fullWidth - 490,
            Height = 24,
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleRight
        };
        Controls.AddRange([_patchBtn, _restoreBtn, _statusLabel]);
        y += 48;

        // PROGRESS & LOG
        _progressBar = new ProgressBar
        {
            Left = margin,
            Top = y,
            Width = fullWidth,
            Height = 18
        };
        Controls.Add(_progressBar);
        y += 28;

        _logBox = new TextBox
        {
            Left = margin,
            Top = y,
            Width = fullWidth,
            Height = ClientSize.Height - y - margin,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = BgInput,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 9.25f)
        };
        Controls.Add(_logBox);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveCurrentSettings();
        base.OnFormClosing(e);
    }
}
