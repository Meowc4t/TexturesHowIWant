# TexturesHowIWant — Roadmap

This document tracks planned improvements following the `v2.0.0-alpha.1` release of the offline SPT 4.1.* AssetBundle Texture Patcher (`BundlePatcher.exe`).

---

## v2.0.0-alpha.1 (Current Release)
* Offline `AssetsTools.NET v3` AssetBundle patcher (`m_IgnoreMipmapLimit = true`) for **SPT 4.1.\* (Unity 2022.3.43f1)**.
* Detects both `.bundle` and extensionless (`*_gloss_nrm`) UnityFS AssetBundles across `weapons`, `items\ammo`, `items\mods`, `items\equipment`, `characters`, `hands`, plus optional `SPT_Runtime\user\mods` and `BepInEx\plugins`.
* Full timestamped file backups with `backup-manifest.json` and one-click full restoration.

---

## v2.0.0 Stable (Post-Alpha Stabilization)
* **Community Telemetry Validation:** Verify VRAM savings, stability, and frame pacing across **8 GB / 10 GB / 12 GB GPUs** and large **Custom Modpacks** (`SPT_Runtime\user\mods` and `BepInEx\plugins`).
* **Pre-Flight Disk Space Estimate:** Display the exact required backup size (in MB/GB) inside the confirmation prompt before starting a backup and patch run.
* **Custom Modpack Edge-Case Hardening:** Address any unusual compression flags, nested folders, or custom TypeTree variants reported during alpha testing.

---

## v2.1.0 (Storage & Workflow Enhancements)
* **Profile Loadout Scanner (`Patch Equipped Loadout`):**
  * Read the user's SPT profile JSON (`SPT_Runtime\user\profiles\<id>.json`) to inspect their currently equipped PMC gear, weapon build, attachments, ammo, clothing, head, and hands (`Inventory.equipment` + `Customization`).
  * Resolve each `_tpl` ID to its exact `Prefab.path` via SPT's item/customization templates (plus any shared `CAB-...` texture dependencies) so players on **6 GB / 8 GB GPUs** can patch **only their equipped loadout** (~25–60 bundles, ~200 MB backup) in seconds instead of all 4,391 bundles.
* **Lightweight Manifest Mode (In-Place Unpatch):**
  * Optional backup mode that records each patched bundle's path and the exact `PathID` list of modified `Texture2D` assets in `backup-manifest.json` (`< 1 MB` total) instead of duplicating `~20.8 GB` of raw `.bundle` files on disk.
  * Restores by flipping `m_IgnoreMipmapLimit` back to `false` on the recorded `PathID`s and repacking with `LZ4` (functionally identical in Unity, while retaining Full File Copy Backup as the default for byte-for-byte SPT file-hash preservation).
* **Section-Tagged Incremental Backup & Restore:**
  * Tag each entry in `backup-manifest.json` with its source category (`Weapons`, `Mods`, `Equipment`, `Characters`, `Hands`, `CustomMods`, `Loadout`, `Override`).
  * **Selective Restore:** Allow users (such as 8 GB GPU players tuning VRAM usage) to roll back individual categories (e.g., `Characters` and `Equipment`) without restoring or re-patching the entire installation.
  * **Incremental Patching:** Allow adding new categories or newly equipped loadouts to an existing patched installation without duplicating already-backed-up files or overwriting original vanilla backups.

---

## Community / Pull Request Candidates
* **Medium (`mip 1`) Target Tier for Low-VRAM GPUs:** Optional mip-stripping mode (`m_Width >>= 1`, `m_Height >>= 1`, `m_MipCount -= 1`) to promote selected textures from `Low` (`mip 2`) to `Medium` (`mip 1`) rather than `High` (`mip 0`).
