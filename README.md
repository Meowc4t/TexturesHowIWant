# TexturesHowIWant

A lightweight, event-driven BepInEx 5 plugin for **SPT 4.1.x (Unity 2022.3 LTS)** that keeps weapons, attachments, optics, wearable gear, first-person hands, and character models at full **High (`mip 0`)** resolution while allowing Escape from Tarkov’s global **Texture Quality** setting to run at **Medium** or **Low**.

---

## Overview & How It Works

In Unity 2022, setting Escape from Tarkov’s **Texture Quality** to **Medium** or **Low** sets `QualitySettings.globalTextureMipmapLimit` to `1` or `2`, downscaling every `Texture2D` in memory across both the environment and player equipment.

**TexturesHowIWant** hooks two lifecycle events via Harmony with zero per-frame (`Update`) overhead:
1. **`EFT.AssetsManager.AssetPoolObject.OnGetFromPool` (`PooledItemPrefabPatch`):** Promotes all `Texture2D` properties across pooled weapons, weapon mods, optics, helmets, NVGs, headsets, rigs, armor, backpacks, and loot items.
2. **`PlayerBody.Init` (`PlayerBodyInitPatch`):** Promotes base character models, heads, clothing (`LoddedSkin`), boots, and first-person arms/hands/watches across the menu preview, local player, and (optionally) other PMCs and bots.

Each unique `Texture2D` instance ID is tracked in a `HashSet<int>` and promoted once via:
```csharp
tex2d.ignoreMipmapLimit = true;
tex2d.requestedMipmapLevel = 0;
```
Static world geometry, terrain, buildings, and foliage never pass through these hooks and remain at the global mipmap limit—typically saving **4–5.5+ GB of VRAM** on modded setups while preserving crisp first-person and character visuals.

---

## Installation (Pre-Built Release)

1. Extract the release `.zip` directly into your root SPT installation folder so that the DLL lands at:
   ```text
   <SPT_ROOT>/BepInEx/plugins/Meowcat.TexturesHowIWant.dll
   ```
2. Launch SPT, open **Settings -> Graphics**, and set **Texture Quality** to **Medium** (or **Low**).
3. *(Optional)* Press **F12** in-game or edit `BepInEx/config/Meowcat.TexturesHowIWant.cfg` to adjust settings.

---

## Configuration Options

| Setting | Default | Description |
| :--- | :--- | :--- |
| `Force High Resolution Weapons & Gear` | `true` | Promotes weapon, attachment, hand/clothing, and rig/armor textures to `mip 0`. Requires game restart to revert textures already promoted in memory. |
| `Include Other PMCs & Bots` | `true` | Promotes character heads, clothing, and hands on AI bots and other PMCs (shared pooled weapons/gear are promoted globally). |
| `Enable Logging` | `false` | Writes summary counts of promoted textures to `BepInEx/LogOutput.log`. |
| `Enable Debug Logging` | `false` | Writes every promoted texture name and resolution to `LogOutput.log` (recommended `false` for normal gameplay). |

---

## Building from Source

### Prerequisites
* **.NET SDK** supporting **`netstandard2.1`** (.NET 6.0+ SDK or Visual Studio 2022 / Rider).
* A working **SPT 4.1.x** installation (default project paths assume `C:\Games\SPT-4.1`).

### Build Steps
1. Clone the repository:
   ```bash
   git clone https://github.com
   cd TexturesHowIWant
   ```
2. If your SPT 4.1 installation is not located at `C:\Games\SPT-4.1`, update the `<HintPath>` and `PostBuild` copy paths in `Meowcat.TexturesHowIWant.csproj` (or pass `-p:SptDir="D:\Your\SPT\Path"` if using the parameterized `.csproj`).
3. Build the Release DLL:
   ```bash
   dotnet build -c Release
   ```
4. Building automatically copies `Meowcat.TexturesHowIWant.dll` into `BepInEx\plugins\` and packages a ready-to-distribute `Meowcat.TexturesHowIWant.zip` in the project root via the `PackageModForDistribution` MSBuild target.

---

## Project Structure

```text
TexturesHowIWant/
├── Plugin.cs                                  # BepInEx entry point, config bindings, and Texture2D promotion helper
├── Patches/
│   └── PlayerAndWeaponTexturePatches.cs       # Harmony postfixes for PlayerBody.Init and AssetPoolObject.OnGetFromPool
├── Meowcat.TexturesHowIWant.csproj            # netstandard2.1 project file, SPT references, and auto-zip packaging target
├── LICENSE                                    # Apache License 2.0
└── README.md
```

---

## License & Disclosure
- **License:** Licensed under the [Apache License 2.0](LICENSE).
- **Author:** Meowcat
- **AI Assistance Disclosure:** This project’s architecture, Harmony patch implementation, and documentation were developed with the assistance of an AI coding assistant. All source code was reviewed, built, and verified in live SPT 4.1.x raids by the author.
