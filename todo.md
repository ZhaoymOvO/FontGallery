# FontGallery Architecture & Implementation Roadmap

## Overview & Tech Stack

**FontGallery** is a macOS Font Book equivalent built on `net10.0-windows` (VB.NET WinForms).

- **Font Enumeration & Core Metadata**: Enable `<UseWPF>true</UseWPF>` in `FontGallery/FontGallery.vbproj` solely to call `System.Windows.Media.Fonts` and `GlyphTypeface` (isolated via namespace aliases). WinForms remains the sole UI framework.
- **OpenType Binary Inspection**: Lightweight custom `OpenTypeMetadataReader` reading binary sfnt/TTC tables directly (zero third-party NuGet dependencies).

---

## Locked-in Architecture Decisions

- **List Granularity**:
  - **Variable Fonts** (containing an OpenType `fvar` table) are merged by `(LocalPath, FaceIndex)` into a single `FontEntry` with a right-aligned `VF` badge.
  - **Static Fonts** are listed individually per `(LocalPath, FaceIndex)`, even when sharing the same font family.
  - Deduplicate identical `(LocalPath, FaceIndex)` entries referenced via multiple family aliases.
- **Weight Display**:
  - **Variable Font**: Read `minValue`, `defaultValue`, and `maxValue` from the `fvar` `wght` axis and format as `<min>–<max> (default <default>)` (e.g., `100–900 (default 400)` or `150–700 (default 400)`).
  - **Static Font**: Display `OS/2.usWeightClass` + Subfamily (e.g., `400 (Regular)`, `300 (Light)`).
- **Language Detection**:
  - Character sampling via `GlyphTypeface.CharacterToGlyphMap` (≥80% threshold).
  - Traditional Chinese (`zh-hant`) and Simplified Chinese (`zh-hans`) sample sets each automatically add the parent `zh` tag when matched.
  - Supported tags: `en`, `zh`, `zh-hant`, `zh-hans`, `ja`, `ko`, `cyrillic`, `greek`, `arabic`.
  - Aliases: `tc`/`tw`/`hk` → `zh-hant`, `sc`/`cn` → `zh-hans`.
- **Preview Panel**:
  - Keep minimal in v1 (no font-size or weight toolbar yet).
  - Preserve user-typed preview text when switching fonts.
- **Default Selection**:
  - Automatically select index `0` in `fontList` after initial load and after every search filter update.
  - Clear `fontAttributionsList` when filtered results are empty.
- **Owner-Draw Rendering**:
  - Custom `FontListBox` (`OwnerDrawFixed`, `DoubleBuffered = True`, `TextRenderer.DrawText` for ClearType and `.otf` compatibility).
  - LRU `FontRenderCache` (~80–100 `System.Drawing.Font` instances) with `IsStyleAvailable` fallback and proper `IDisposable` cleanup.
  - Symbol/Icon fonts render their name using the system UI font with a short glyph sample on the right.

---

## Target Directory Structure

```text
FontGallery/
├── Models/
│   ├── FontEntry.vb
│   ├── VariableAxisInfo.vb
│   ├── FontMetadata.vb
│   └── SearchQuery.vb
├── Services/
│   ├── OpenTypeMetadataReader.vb
│   ├── FontDiscoveryService.vb
│   ├── FontSearchEngine.vb
│   └── FontRenderCache.vb
├── Controls/
│   └── FontListBox.vb
├── mainWindow.vb
└── searchHelpPanel.vb
```

---

## Attribution Table Fields (`fontAttributionsList`)

| Field | Data Source | Display / Omission Rule |
| :--- | :--- | :--- |
| **Family Name** | `GlyphTypeface.FamilyNames` | Prefer current culture, fallback to English |
| **Full Name** | `GlyphTypeface.Win32FaceNames` / `name` ID 4 | Full name for static faces (e.g., `Noto Sans TC Bold`) |
| **PostScript Name** | `name` table ID 6 | Omit if empty |
| **Weight** | VF: `fvar` `wght` (`min`, `default`, `max`)<br>Static: `OS/2.usWeightClass` + Subfamily | VF: `<min>–<max> (default <default>)`; Static: `400 (Regular)` |
| **Variable Axes** | `fvar` axes | Show if VF has additional axes (e.g., `wdth`, `opsz`, `slnt`) |
| **Type** | `post.isFixedPitch` + `OS/2.PANOSE` + style | Combined classification & posture (e.g., `Sans-Serif, Normal`, `Monospace, Italic`) |
| **Version** | `GlyphTypeface.VersionStrings` | Raw version string |
| **Copyright** | `GlyphTypeface.Copyrights` | Omit if empty |
| **License** | `GlyphTypeface.LicenseDescriptions` (+ `LicenseUrl`) | Omit if empty |
| **Typography Features** | `GSUB` / `GPOS` `FeatureList` | 4-byte tags mapped to readable names (e.g., `liga`, `calt`, `smcp`, `zero`, `kern`); omit if none |
| **Special Characters** | Color tables (`COLR`/`CBDT`/`sbix`/`SVG `) + Unicode sampling | Omit entire row if none detected (`Color Emoji`, `Emoji (Mono)`, `Nerd Font`, `Powerline`, `Math Symbols`, `Box Drawing`) |
| **Languages** | `CharacterToGlyphMap` sampling | Human-readable list (e.g., `English, Chinese (Traditional), Japanese`) |

---

## Search Query Syntax (`searchBox` & `searchHelpPanel`)

- **Free text**: Matches `DisplayName`, `FamilyName`, `Designer`, `Manufacturer`, and `PostScriptName`.
- **Filter keys**:
  - `type:` — `mono`, `serif`, `sans`, `script`, `display`, `symbol`, `italic`
  - `lang:` — `zh`, `zh-hant` (`tc`/`tw`/`hk`), `zh-hans` (`sc`/`cn`), `ja`, `ko`, `en`, `cyrillic`, `greek`, `arabic`
  - `var:` — `true`, `false`
  - `format:` — `ttf`, `otf`, `ttc`, `otc`
  - `feature:` (alias `feat:`) — e.g., `liga`, `calt`, `smcp`, `zero`, `kern`
  - `special:` (alias `has:`) — e.g., `emoji`, `nerd`, `powerline`, `math`
- **Modifiers**:
  - Negation: `-key:value`
  - Multi-value OR: `key:v1,v2`
  - Quoted phrases: `"Segoe UI"`
- **Single Source of Truth**: `FontSearchEngine.GetFilterDefinitions()` defines all keys, aliases, values, and examples; `searchHelpPanel` reads it dynamically.

---

## Implementation Checklist

### Phase 1: Core Data Layer & OpenType Parsing
- [x] Enable `<UseWPF>true</UseWPF>` in `FontGallery/FontGallery.vbproj`
- [x] Create `Models/FontEntry.vb`, `Models/VariableAxisInfo.vb`, and `Models/FontMetadata.vb`
- [x] Implement `Services/OpenTypeMetadataReader.vb`
  - [x] sfnt / TTC header parsing
  - [x] `fvar` table (axis tag, `minValue`, `defaultValue`, `maxValue`, named instances)
  - [x] `OS/2` table (`usWeightClass`, `PANOSE`)
  - [x] `post` table (`isFixedPitch`)
  - [x] `name` table (PostScript name ID 6, Full name ID 4)
  - [x] `GSUB` / `GPOS` `FeatureList` (4-byte feature tags)
  - [x] Color table presence (`COLR`, `CBDT`, `sbix`, `SVG `)
- [x] Implement `Services/FontDiscoveryService.vb`
  - [x] Async `Task.Run` enumeration via WPF `GlyphTypeface`
  - [x] VF merging vs static file splitting
  - [x] `(LocalPath, FaceIndex)` deduplication
  - [x] Language & special-character sampling
  - [x] Symbol-font detection

### Phase 2: Search Engine & Render Cache
- [x] Create `Models/SearchQuery.vb`
- [x] Implement `Services/FontSearchEngine.vb`
  - [x] Tokenizer (quotes, negation, comma-separated multi-values)
  - [x] Parser & Matcher
  - [x] Alias normalization (`tc`/`tw`/`hk`, `sc`/`cn`, `feat`, `has`)
  - [x] `GetFilterDefinitions()` metadata for `searchHelpPanel`
- [x] Implement `Services/FontRenderCache.vb`
  - [x] LRU cache (~100 `Font` instances)
  - [x] `GdiFamilyName` + `FontStyle` availability fallback
  - [x] `IDisposable` resource cleanup

### Phase 3: Custom UI & Main Window Integration
- [x] Implement `Controls/FontListBox.vb`
  - [x] `OwnerDrawFixed` & double buffering
  - [x] `TextRenderer.DrawText` self-rendering
  - [x] Right-aligned `VF` badge rendering
  - [x] Symbol-font fallback name + glyph sample
- [x] Update `mainWindow`
  - [x] Replace `fontList` with `FontListBox`
  - [x] Async initial load
  - [x] 150ms search debounce
  - [x] Default index-0 selection on load and filter update
  - [x] Preview font update while preserving user text
  - [x] Grouped `fontAttributionsList` with `Ctrl+C` value copy
- [x] Wire `searchHelpPanel.vb`
  - [x] Dynamically render `FontSearchEngine.GetFilterDefinitions()`
  - [x] Click-to-insert example queries into `mainWindow.searchBox`
- [x] Build and verify on `net10.0-windows`

