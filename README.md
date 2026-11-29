# TexturesHowIWant v2.0.0-alpha.1 — Offline SPT 4.1.* AssetBundle Texture Patcher

**Keep world & terrain textures on `Low` or `Medium` (saving gigabytes of VRAM with `Mip Streaming = OFF`) while promoting Weapons, Ammo, Attachments, Scopes, Tactical Gear, Clothing, and First-Person Hands to full `High` (`mip 0`) resolution.**

> **OFFLINE SPT 4.1.* ONLY — NEVER USE ON LIVE ESCAPE FROM TARKOV**
> Modifying `.bundle` files in a live Battlestate Games installation violates BSG's Terms of Service and will trigger anti-cheat / integrity bans. This tool is built and verified strictly for offline **SPT 4.1.\* (Unity 2022.3.43f1)**.

> **ALPHA RELEASE (`v2.0.0-alpha.1`)**
> While all 13,799 vanilla target textures have been audited and benchmarked on a 16 GB GPU setup, this standalone AssetBundle patcher is marked **Alpha** while gathering wider community telemetry across **8 GB / 12 GB GPUs** and large **Custom Modpacks**. Always keep **Create Backup & Manifest** enabled!

---

## Why `v2.0.0` Switched From a BepInEx Plugin to an Offline Patcher

In `v1.0.0`, this project attempted to promote textures at runtime using a BepInEx plugin (`Texture2D.ignoreMipmapLimit = true`). Telemetry testing in **SPT 4.1 (Unity 2022.3.43f1)** revealed two hard engine constraints:

1. **With Mip Streaming = OFF:** BSG compiles weapon, attachment, gear, character, and hand AssetBundles with `m_IsReadable = false` and `m_IgnoreMipmapLimit = false`. Unity's C++ graphics engine silently ignores runtime `Texture2D.ignoreMipmapLimit = true` assignments on non-readable textures (`activeLimit` remains locked to `globalLimit`).
2. **With Mip Streaming = ON:** Unity's streaming manager introduces severe frame-time stutters, FPS drops, and mip budget eviction thrashing.

**The `v2.0.0` Solution:**
`BundlePatcher.exe` patches the serialized `Texture2D` metadata (`m_IgnoreMipmapLimit = true`) directly inside targeted offline SPT AssetBundles (repacked cleanly with `LZ4` compression via `AssetsTools.NET v3`), while keeping `m_IsReadable = false`.
* **Zero runtime CPU/memory overhead** (nothing runs inside `BepInEx\plugins`).
* **Works with `Mip Streaming = OFF`** (zero streaming stutters).
* **Detects both `.bundle` and extensionless AssetBundles** (such as BSG's `*_gloss_nrm` shared normal/gloss bundles) via `UnityFS` header magic bytes.

---

## Lighthouse Benchmarks (`SPT 4.1`, `Mip Streaming = OFF`, `DSR 150%`)

Tested on **Lighthouse** (`AMD Ryzen 7 9800X3D`, `NVIDIA RTX 5080 16 GB`, `32 GB DDR5`, `DSR 150%`, `Mip Streaming = OFF`):

| Metric (HWiNFO64 / PresentMon) | Vanilla `Medium` | Patched `Medium` (`mip 0` items) | Patched `Low` (`mip 0` items) |
| :--- | :--- | :--- | :--- |
| **World / Terrain Textures** | `Medium` (`mip 1`) | `Medium` (`mip 1`) | `Low` (`mip 2`) |
| **Weapons, Ammo, Mods, Gear, Outfits, Hands** | `Medium` (`mip 1`) | **`High` (`mip 0`)** | **`High` (`mip 0`)** |
| **GPU Memory Usage (Peak)** | `76.5%` (`12,475 MB`) | **`96.9%` (`15,792 MB`)** | **`93.8%` (`15,286 MB`)** |
| **GPU Memory Available (Min)** | `3,828 MB` | **`511 MB`** | **`1,017 MB` (>1 GB headroom)** |
| **GPU D3D Memory Dedicated (Max)** | `12,185 MB` | **`15,504 MB`** | **`14,997 MB`** |
| **Framerate Presented (Avg)** | `153.3 FPS` | **`152.4 FPS`** | **`167.0 FPS`** |
| **1% Low / 0.1% Low (Avg)** | `59.5 / 57.2 FPS` | **`59.6 / 57.5 FPS`** | **`65.9 / 63.4 FPS`** |

### Recommended In-Game Settings
* **12 GB – 16 GB+ GPUs (or 4K / DLDSR):** Set **Texture Quality = `Low`** (or `Medium`) and **Mip Streaming = `OFF`**. `Low` keeps over **1 GB** of free VRAM cushion on heavy maps like Lighthouse/Streets while all **13,799** weapon, ammo, optic, gear, outfit, and hand textures render at full **`High` (`mip 0`)**.
* **8 GB GPUs:** Set **Texture Quality = `Low`** and **Mip Streaming = `OFF`**, and in `BundlePatcher.exe` enable **only** `Weapons & Ammo`, `Mods & Scopes`, and `Hands & Gloves` (leaving `Gear & Armor` and `Clothing & Heads` unchecked to save an extra ~1–1.5 GB of VRAM).

---

## How to Use

1. **Close SPT / Escape from Tarkov** completely (and remove any `v1.0.0` `TexturesHowIWant.dll` from `BepInEx\plugins`).
2. Download and extract **`TexturesHowIWant-BundlePatcher-v2.0.0-alpha.1.zip`** anywhere on your PC.
3. Run **`BundlePatcher.exe`**.
4. Select your **SPT 4.1.\* Root Folder** (the folder containing `EscapeFromTarkov.exe`, `SPT.Server.exe` / `SPT.Launcher.exe`, and `SPT_Runtime`).
5. Choose which asset categories to promote to `High` (`mip 0`), or pick a specific folder / single bundle file under **Optional Override**:
   * **Weapons & Ammo** (`weapons`, `items\ammo`)
   * **Mods & Scopes** (`items\mods`)
   * **Gear & Armor** (`items\equipment`)
   * **Clothing & Heads** (`characters`)
   * **Hands & Gloves** (`hands`)
   * **Custom Mods** (optional — `SPT_Runtime\user\mods` & `BepInEx\plugins`)
6. Leave **Create Backup & Manifest** enabled (saves untouched copies + `backup-manifest.json` to `<SPT>\BundlePatcher_Backup\<Timestamp>\`) and click **Backup & Patch**.
   * **Disk Space Note:** Enabling all vanilla categories backs up **~4,391 AssetBundles (~20.8 GB)** before patching (and up to **~35 GB** if **Custom Mods** is also toggled ON with large modpacks). Ensure you have enough free drive space before starting, and feel free to delete older timestamped backup folders once you've verified everything in-game.
7. Launch SPT and set **Texture Quality = `Low` or `Medium`** and **Mip Streaming = `OFF`**.

### One-Click Rollback / Restore
Before updating SPT or verifying game files, open **`BundlePatcher.exe`**, click **Restore Backup...**, and select your timestamped folder inside `BundlePatcher_Backup`. Using `backup-manifest.json`, every modified AssetBundle is restored to its exact original location.

---

## Repository Layout
* `BundlePatcher/` — C# (`net8.0-windows`) WinForms application using `AssetsTools.NET v3` and an embedded Unity `2022.3.43f1` TypeTree (`classdata.tpk`).
* `deprecated/` — Archived `v1.0.0` runtime BepInEx plugin and diagnostic telemetry code.

## Credits
* Built with [AssetsTools.NET](https://github.com) (`v3.0.5`) by nesrak1.

## License & Disclosure
* **License:** Licensed under the [Apache License 2.0](LICENSE).
* **Author:** Meowcat
* **AI Assistance Disclosure:** This project’s architecture, `AssetsTools.NET` bundle patcher implementation, WinForms UI, and documentation were developed with the assistance of an AI coding assistant. All source code was reviewed, built, audited, and verified in offline SPT 4.1.\* raids by the author.
