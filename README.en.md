# War on the Sea Trainer

[简体中文](README.md) | [English](README.en.md)

A BepInEx trainer plugin for *War on the Sea* `1.09a`, providing campaign management, an Air Operations panel, direct ship cargo editing, a carrier and base aircraft editor, in-battle boosts, manual main-battery aim lead and dispersion calibration, and 8-language UI localization.

> Version: **1.1.0** | Target Game: *War on the Sea* `1.09a` (Steam `BuildID 21123044`)
>
> **Important: This update requires starting a new campaign save. Compatibility with existing saves from earlier versions is not guaranteed.**

## Quick Installation

1. Install **[BepInEx 5.x](https://github.com/BepInEx/BepInEx/releases)** (64-bit `5.4.23.6` recommended) into your game directory and launch the game once to generate the BepInEx folders.
2. Download `WarOnTheSeaTrainer.dll` from Releases and place it in `BepInEx/plugins/` (ensure only one copy of this plugin exists anywhere under `BepInEx/plugins/`).
   - All 8 language packs are embedded and work out of the box. To customize translations, you may optionally place the `locales/` folder in `BepInEx/plugins/locales/` to override the built-in strings.
3. Launch the game and press **`F8`** (customizable in the **Settings** tab) to toggle the panel.

> **Recommendation:** Back up your campaign saves before making changes.

## Key Features

The panel automatically switches tabs based on the active scene (**Status / Settings** in the main menu, **Campaign / Carrier / Base / Settings** on the campaign map, and **Tactical / Dispersion / Settings** in tactical combat).

### Campaign Map
- **Campaign Toggles (saved per campaign via sidecar file):**
  - **Free Port Ship Recruitment (preserves task force size limit):** Unlocks native New Task Force and ship recruitment controls at eligible player-controlled ports, exposes available ship classes across all factions, allows recruiting ships ahead of their commissioning dates, and removes Command Point cost.
  - **Night Carrier Operations:** Removes night launch/recovery restrictions and night forced returns for player carriers (fuel-exhaustion returns still apply).
  - **Friendly Air Zero Launch/Recovery Cooldown:** Covers all friendly bases, carriers, and floatplane-equipped ships (enemies unaffected); zeroes launch cooldowns, adds no cooldown on normal recovery, clears existing friendly ship and base cooldowns when enabled, and updates launch-panel time previews to `0` live.
- **Air Operations Panel ("Flight Deck / Flight Line"):** Accessible from the **Air Operations** button outside the native airfield/fleet/air-group map card (also linked to the native air-strike opener and quick-launch). Supports pre-staging with loadouts, scheduled launches, single-lane per-aircraft takeoff/landing queues, post-landing servicing, in-flight divert/RTB, inter-platform ferry transfers, auto-resume queues with night carrier operations support, and built-in English / Simplified Chinese switching.
- **Direct Ship Cargo:** Opt-in toggle in the **Campaign** tab (off by default; automatically resets when starting or loading a campaign). While enabled, clicking the native Manage Cargo arrows loads or unloads the selected ship directly at sea or in port without modifying shore stockpiles, while preserving ship capacity and single-cargo rules (turn off after use to avoid accidental edits).
- **Custom Command Points Adjustment:** Add or subtract any integer amount (negative values floor at `0`), with overflow protection.
- **Base & Map Tools:** Reinforce friendly bases, safely capture non-friendly bases following native game rules, and set enemy bases on fire (per-base toggle that suppresses enemy airbase launches, saved per campaign); toggle full-map visibility (spotted contacts remain vanilla red, unspotted contacts appear in translucent amber-orange) and base radius rings.
- **Carrier & Base Aircraft Editor ("Carrier / Base" Tab):** Automatically switches views based on whether a friendly carrier task force or friendly base is selected—carriers support per-slot aircraft type and count (`0–999`) editing, while friendly airfields support per-slot type editing with capacity display (keeping native airfield-level counts). Both share a validated global pool of registered aircraft with keyword search and include a **Restore Defaults** button; saving is blocked while aircraft are airborne or the native air operations window is open to prevent state corruption.

### Tactical Combat
- **In-Battle Boosts (supports roster multi-selection; automatically restored after battle or before saving):**
  - Three independent reversible toggles: **Weapon Fire Rate & Ammo Boost**, **Speed & Turn Rate Boost**, and **Radar / Sonar / ESM Boost**. Effects apply only to the current engagement and automatically revert before leaving combat or saving so campaign saves are never polluted. Multipliers are customizable in the **Settings** tab.
  - With one friendly ship selected, expand **Main-gun reload time** to see the original interval and set a new value in seconds. This is mutually exclusive with the fire-rate and ammo boost. Reload bars keep the current scale until the next cycle.
- **Tactical Utilities:** Manual main-battery/torpedo minimap lead indicator and time-of-flight display, fast fire-control solutions (≥99%), auto-repair for selected friendly ships, one-click ammo replenishment, and sink currently targeted enemy ship.
- **Manual primary game spread:** Choose a game preset family and independently adjust footprint size (10–300%) and Sigma (0.1–4). Only player manual surface main-battery AP/HE uses it. The existing campaign switch is preserved; legacy effective-rate entries are ignored. Optional per-ship Sigma overrides are supported by copying and renaming `presets/ship-sigma.example.ini` to `BepInEx/config/ship-sigma.ini` (UTF-8, exact game unit IDs such as `iowa=1.9`) at plugin startup; unlisted ships use the current family value.

### Settings & Localization
- **Custom Hotkey:** Customize the main panel toggle key (default `F8`), with native UI input-field focus detection to prevent accidental triggers while typing.
- **8-Language Live Switching:** Supports Simplified Chinese, English, Japanese, Korean, German, French, Russian, and Spanish with a multi-font fallback chain.
- **Module Isolation & Build Probing:** Each feature loads under an independent Harmony instance; if a minor game update changes the assembly hash, the plugin falls back to per-method structural probing, skipping only incompatible modules with log output while keeping all other features functional. Compatibility with third-party mods is not guaranteed, though PRs to maintain compatibility are welcome.

## Configuration & Save Compatibility

- **Global Config:** `BepInEx/config/TrainerDev.cfg` (stores language, hotkey, aim-lead toggle, in-battle boost multipliers, and manual dispersion parameters).
- **Campaign Sidecar File:** Campaign-scoped toggles (Free Port Ship Recruitment, Night Carrier Operations, No Carrier Cooldown, and Manual Dispersion toggle) and suppressed enemy airbase states are saved per campaign in `<persistentDataPath>/save/campaign_trainer/<save_name>.trainer.json`. They restore automatically on load and are cleaned up when a save is deleted, without altering the main game save structure.
- **Extended Ship Save Data:** Out-of-roster ship classes recruited via Free Port Ship Recruitment or custom carrier air wings are stored in an extended campaign save field. Keep this plugin enabled when continuing such saves; to roll back, restore a matching save backup.

## Building from Source

Requires Windows, PowerShell 5.1+, a .NET SDK (with Roslyn `csc.dll`), and a legally installed local copy of *War on the Sea* `1.09a` with BepInEx 5.x:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -GameRoot 'D:\SteamLibrary\steamapps\common\War on the Sea'
```

Pass `-BepInExRoot '<path>'` if BepInEx is stored separately. Build artifacts are written to `dist/WarOnTheSeaTrainer.dll` and `dist/locales/`.

## License & Disclaimer

- Licensed under the **GNU General Public License v3.0 (GPL-3.0)**: free to use and modify, provided that any publicly distributed modified or derivative version is also released under GPL-3.0 with full corresponding source code. Includes a **Host Application Linking Exception** under GPLv3 Section 7 (permitting linking and runtime operation with the proprietary game—including legally obtained, user-installed modified game assemblies and third-party mods/extensions—the Unity runtime, and BepInEx / HarmonyX, while keeping full GPL-3.0 copyleft obligations for derivative works of this plugin and granting no redistribution rights to third-party files). See [LICENSE](LICENSE) (authoritative English text), [LICENSE.zh-CN.md](LICENSE.zh-CN.md) (unofficial Chinese reference), [LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md), and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- **Unofficial Project & Disclaimer:** This is an independently developed third-party community plugin with no affiliation, partnership, or endorsement from Killerfish Games. This repository and its releases contain no game files, assets, or decompiled code. The plugin operates via local BepInEx runtime injection for personal entertainment and technical study only; back up your saves before use. The author assumes no responsibility for game updates breaking compatibility, save corruption, or third-party conflicts.
- **Compatibility Notice:** The internal plugin identifier `TrainerDev` and associated config keys are retained solely for backward compatibility with existing configurations; this project is independently maintained.
