# TexturesHowIWant v2.0.0-alpha.1 — Offline SPT 4.1.* AssetBundle Texture Patcher

**Run Tarkov on `Low` or `Medium` Texture Quality with `Mip Streaming = OFF` (potentially saving gigabytes of VRAM and eliminating streaming stutters) while keeping your Weapons, Ammo, Attachments, Scopes, Tactical Gear, Outfits, and First-Person Hands at full `High` (`mip 0`) resolution.**

> **OFFLINE SPT 4.1.* ONLY — NEVER USE ON LIVE EFT**
> This tool patches `.bundle` files on disk and supports **SPT 4.1.\*** only. **Never** run it on a live BSG EFT installation. Always keep backups enabled and restore original files before updating SPT.

---

### Alpha Testing Feedback Wanted (`v2.0.0-alpha.1`)
This release is marked **Alpha** while gathering broader hardware and modpack telemetry before promoting to a full `v2.0.0` stable release. If you test this build, please leave a comment sharing:
* Your **GPU & VRAM capacity** (especially **8 GB / 10 GB / 12 GB** cards)
* Your chosen **in-game preset (`Low` vs. `Medium`)** and patched categories
* Whether you enabled **Custom Mods (`SPT_Runtime\user\mods` & `BepInEx\plugins`)** and if any mod bundle had issues

---

### Important Notice for `v1.0.0` Users (Why `v2.0.0` Is Now a Standalone Tool)
Telemetry testing in **SPT 4.1 (Unity 2022.3.43f1)** proved that BSG compiles item/character bundles with `m_IsReadable = false`, which causes Unity's engine to silently ignore runtime `Texture2D.ignoreMipmapLimit = true` calls from BepInEx plugins when `Mip Streaming` is `OFF`—while turning `Mip Streaming` `ON` causes severe FPS drops and budget stutters.

**`v2.0.0` fixes this at the root** with a clean, self-contained Windows GUI tool (**`BundlePatcher.exe`**) that patches `m_IgnoreMipmapLimit = true` directly inside your offline SPT AssetBundles (including extensionless `*_gloss_nrm` bundles):
* **No BepInEx plugin required** (remove `TexturesHowIWant.dll` from `BepInEx\plugins` if you installed `v1.0.0`).
* **Works with `Mip Streaming = OFF`** — zero streaming stutters and zero extra system RAM usage.
* **Automatic Backup + `backup-manifest.json`** — backs up every targeted file before patching and includes a **1-click Restore Backup** button.

---

### Installation & Usage
1. Ensure **SPT / Escape from Tarkov is closed** (and delete `BepInEx\plugins\TexturesHowIWant.dll` if upgrading from `v1.0.0`).
2. Extract **`TexturesHowIWant-BundlePatcher-v2.0.0-alpha.1.zip`** anywhere and launch **`BundlePatcher.exe`**.
3. Browse to your **SPT 4.1.\* Root Folder** (containing `EscapeFromTarkov.exe`).
4. Toggle the categories you want at full `High` (`mip 0`) resolution:
   * **Weapons & Ammo** (`weapons`, `items\ammo`)
   * **Mods & Scopes** (`items\mods`)
   * **Gear & Armor** (`items\equipment`)
   * **Clothing & Heads** (`characters`)
   * **Hands & Gloves** (`hands`)
   * **Custom Mods** (optional — `SPT_Runtime\user\mods` & `BepInEx\plugins`)
5. Keep **Create Backup & Manifest** toggled **ON** and click **Backup & Patch** (~60–90 seconds for all ~4,391 bundles / 13,799 textures).
   * **Disk Space Note:** Enabling all vanilla categories backs up **~4,391 AssetBundles (~20.8 GB)** before patching (and up to **~35 GB** if **Custom Mods** is also toggled ON with large modpacks). Ensure you have enough free drive space before starting, and feel free to delete older timestamped backup folders once you've verified everything in-game.
6. In Tarkov graphics settings, set **Texture Quality = `Low` (or `Medium`)** and **Mip Streaming = `OFF`**.

---

### Verified Lighthouse Telemetry (`RTX 5080 16 GB`, `9800X3D`, `DSR 150%`, `Mip Streaming = OFF`)
* **Vanilla `Medium`:** `12,475 MB` peak VRAM (`3,828 MB` free) | `153.3 FPS` avg (`59.5 FPS` 1% low)
* **Patched `Medium` (`mip 0` items):** `16,108 MB` peak VRAM (`195 MB` free) | `171.3 FPS` avg (`67.0 FPS` 1% low)
* **Patched `Low` (`mip 0` items — Recommended):** `15,286 MB` peak VRAM (**`1,017 MB` free**) | **`167.0 FPS` avg (`65.9 FPS` 1% low)** — frees **822 MB** of VRAM headroom over Patched Medium while keeping all **13,799** weapon, ammo, optic, gear, outfit, and hand textures at full `High` (`mip 0`)!

*(Tip for **8 GB VRAM GPUs**: Use in-game **Textures = `Low`**, `Mip Streaming = OFF`, and toggle **only** `Weapons & Ammo`, `Mods & Scopes`, and `Hands & Gloves` in `BundlePatcher.exe`.)*

---

### Changelog — `v2.0.0-alpha.1`
* **Complete Architectural Rewrite:** Replaced non-functional runtime BepInEx promotion with an offline `AssetsTools.NET v3` AssetBundle patcher (`BundlePatcher.exe`) built specifically for **SPT 4.1.\***.
* **Full Asset Coverage (`13,799` textures):** Detects both `.bundle` and extensionless (`*_gloss_nrm`) Unity AssetBundles via `UnityFS` header magic bytes across weapons, ammo, mods, equipment, characters, and hands (plus optional `SPT_Runtime\user\mods` & `BepInEx\plugins`).
* **Safe Backup & Manifest Rollback:** Automatically saves timestamped backups with `backup-manifest.json` and supports 1-click restoration.

---

### License & Disclosure
* **License:** Apache License 2.0 (see `LICENSE` in the GitHub repository).
* **Author:** Meowcat
* **AI Assistance Disclosure:** This project’s architecture, `AssetsTools.NET` AssetBundle patcher implementation, WinForms UI, and documentation were developed with the assistance of an AI coding assistant. All source code was reviewed, built, audited, and verified in offline SPT 4.1.\* raids by the author.
