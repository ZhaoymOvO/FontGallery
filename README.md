# FontGallery

A macOS FontBook-style installed system font previewer.

Two implementations live in this repository (side by side):

| Project | Platform | Status |
| :--- | :--- | :--- |
| `FontGallery/` — VB.NET WinForms (`net10.0-windows`) | Windows | Legacy, original version (1.0.x) |
| `FontGallery.Avalonia/` — C# Avalonia 12 + SkiaSharp (`net10.0`) | Linux + Windows | New cross-platform port |

The Avalonia port renders each font face directly from its file with
`SKTypeface.FromFile(path, faceIndex)`, so TTC/OTC face indices and variable
fonts are shown accurately. On Linux fonts are discovered through fontconfig
(`fc-list`); on Windows by scanning the system font folders.

## screenshots

<p align="center">
<img src="res/img/screenshot1.png" alt="screenshot1" height="400"/>
<img src="res/img/screenshot2.png" alt="screenshot2" height="300"/>
</p>

## Build and run (Avalonia port)

Requires the .NET 10 SDK.

```
dotnet run --project FontGallery.Avalonia/FontGallery.Avalonia.csproj
```

Tests (xUnit v3, Microsoft.Testing.Platform — needs the repo `global.json`):

```
dotnet build FontGallery.Tests/FontGallery.Tests.csproj
dotnet test --project FontGallery.Tests/FontGallery.Tests.csproj --no-build
```

### Release builds

`build-release.sh` (Git Bash on Windows or bash on Linux) publishes both variants
for each requested runtime identifier:

- **self-contained** — bundles the .NET runtime (single-file on Windows, AppImage on Linux)
- **framework-dependent** — needs a .NET 10 runtime installed

```
bash build-release.sh                    # linux-x64 + win-x64
bash build-release.sh --rid=linux-x64    # one RID (repeatable)
bash build-release.sh --appimage-only    # only rebuild AppImages from existing publish dirs
```

Output goes to `release/` (git-ignored):

| RID | Files |
| :--- | :--- |
| `linux-x64` | `FontGallery.Avalonia-<ver>-x86_64.AppImage` (self-contained), `…-x86_64-framework-dependent.AppImage`, plus `<name>-linux-x64(-self-contained)/` and `.tar.gz` |
| `win-x64` | `FontGallery.Avalonia-<ver>-win-x64(-self-contained)/` and `.zip` |

AppImage generation needs `appimagetool` (found on `PATH`, via `$APPIMAGETOOL`, or
downloaded automatically to `~/.cache/FontGallery/appimagetool`). On a Windows host
the AppImage step is delegated to WSL if available; otherwise build it on Linux.

The Windows legacy build keeps using `build-release.cmd`.

## Keyboard / editing

- Search box: `key:value` filters, `-key:value` exclusion, `key:v1,v2` OR,
  `"quoted phrase"`; autocomplete below the box (`Ctrl+Space` lists all keys;
  `Up`/`Down`/`Tab`/`Enter`/`Escape`); the `?` button opens the syntax guide.
- Preview box: click to edit, drag-select, double-click a word, `Ctrl+C`/`X`/`V`/`A`,
  IME input (CJK preedit supported).

---

### Legacy WinForms version (Windows only)

Built with `build-release.cmd` (see the appendix in `todo.md` for its architecture).
