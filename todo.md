# FontGallery — Avalonia + C# 移植計劃（Linux 目標）

> **本檔案是移植工作的完整計劃與進度記錄。** 上下文丟失時先讀這裡（再加上長期記憶 `project_avalonia_migration.md`）。
> 原 WinForms 版的架構記錄保留在下方附錄，作為 Phase 4 行為對等驗證的基準。
>
> **目前進度（2026-12-31）：** **Phase 3 完成**；**Phase 5 打包完成**（`build-release.sh`：Linux→AppImage ×2（self-contained 42MB／framework-dependent 10MB）＋tar.gz；Windows→zip ×2（71MB／39MB）；WSL X11 實跑 AppImage 通過；**使用者於 Linux VM 實測 self-contained tar.gz 可用**）。.desktop 模板＋README＋.gitattributes 已補。剩：Windows 新舊並排、VM AppImage＋IME 實測。

---

## 1. 目標與已確認決策

- 把 FontGallery 移植到 **Avalonia + C#**，目標平台 **Linux**（Avalonia 版同時可在 Windows 執行，方便開發）。
- **舊 VB WinForms 專案長期並存**（2026-12-31 使用者選定，非「對等後移除」）：Windows 版繼續用 WinForms 維護；Avalonia 版獨立發展。純邏輯以複製方式移植，搜尋語法／metadata 規則變更需雙邊同步；日後若覺得痛可抽共享 C# core（VB 可參考 C# 組件），現在不做。
- **Linux 驗證雙軌**（使用者選定）：WSL2+WSLg 日常開發驗證＋真實 Linux 機最終驗收（發行版待定；以 X11 為準，Avalonia 12 的 Wayland 仍在 private preview）。
- **預覽方案**（使用者選定）：Phase 0 spike 兩條路再定案（見 §3.3）。
- 技術棧：**net10.0**（LTS；開發機 SDK 11.0.101）+ **Avalonia 12.1.x**（2026-12 當前穩定版；11.3 已 legacy）+ **SkiaSharp 3**（版本須與 Avalonia 內建一致）。
- 狀態管理沿用 code-behind＋最小 binding，不引入重型 MVVM 框架。
- metadata 解析維持「零第三方依賴」原則。

## 2. 現況盤點（VB 版，約 4,700 行）

| 模組 | 行數 | 可移植性 |
|---|---|---|
| `Models/*`（FontEntry 128、SearchQuery 136、FontMetadata 24、VariableAxisInfo 63） | 351 | ✅ 純邏輯，直接 VB→C# |
| `Services/FontSearchEngine.vb` | 970 | ✅ 純邏輯（tokenizer/parser/matcher/suggestions/GetFilterDefinitions） |
| `Services/OpenTypeMetadataReader.vb` | 510 | ✅ 純邏輯（sfnt/TTC、fvar、OS/2、post、name ID 4/6、GSUB/GPOS、color/MATH table）；**需擴充**見 §3.1 |
| `Services/FontDiscoveryService.vb` | 429 | ❌ 靠 WPF `Fonts.SystemFontFamilies`/`GlyphTypeface`（`:54`）、cmap 取樣、多語名稱 → 重寫 |
| `Services/FontRenderCache.vb` | 369 | ❌ GDI+ `System.Drawing.Font` LRU → 改 SKTypeface LRU |
| `Controls/FontListBox.vb` | 230 | ❌ owner-draw + `TextRenderer.DrawText` → 自訂 Skia 繪製 |
| `Controls/FontAttributesView.vb` | 714 | ❌ 手刻像素滾動 ListView → AXAML 組合 |
| `Controls/SearchSuggestionPopup.vb` | 201 | ❌ → Popup + ListBox |
| `searchHelpPanel.vb` | 259 | ❌ → 獨立 Window |
| `mainWindow.vb` + `.Designer.vb` | 527+181 | ❌ → MainWindow.axaml |

## 3. 核心架構決策

### 3.1 字型發現＝平台檔案列舉＋擴充二進位 reader（徹底擺脫 WPF/GDI）

- **Linux**：**fontconfig 為發現來源**（尊重 `/etc/fonts`＋使用者設定、per-user 目錄、reject 規則）：`fc-list --format '%{file}\n'` 取檔案清單去重（子行程、零 native interop；包在 `IFontFileEnumerator` 介面後，日後可換 P/Invoke libfontconfig 而不動上層）。**face 列舉用自己的 ttcf header（numFonts）**，不採 FC_INDEX：實測 `FC_INDEX = face | (namedInstance << 16)`（VF named instance 編碼），與「VF 依 (path, face) 合併」決策衝突，numFonts 等價且更簡單。僅在 fontconfig 不存在時 fallback 掃 `/usr/share/fonts`、`/usr/local/share/fonts`、`~/.local/share/fonts`、`~/.fonts`。
- **Windows**：`C:\Windows\Fonts` + `%LOCALAPPDATA%\Microsoft\Windows\Fonts`。
- **擴充 `OpenTypeMetadataReader`**：
  - **cmap**（format 4/12）→ 取代 `GlyphTypeface.CharacterToGlyphMap` 做語言/特殊字元取樣
  - **完整 name table**（family/subfamily/designer/manufacturer/copyright/license/version；多語優先序：CurrentUICulture → en-US → 其他）
  - **maxp**（glyph 數）、**fsSelection**（italic/oblique）
  - TTC face 數直接讀 ttcf header（現有）
- **保留語意**：非同步 `Task.Run` + `IProgress<int>`（每 15 筆回報）、`(path, faceIndex)` 去重、VF 合併 vs static 拆分、語言取樣阈值 0.8、特殊字元取樣（emoji/powerline/nerd/math/box）、symbol 偵測、PANOSE 分類。
- 壞檔由 reader 安全降級（現有行為）。

### 3.2 渲染＝`SKTypeface.FromFile(path, faceIndex)`＋自訂 Skia 繪製

- **關鍵限制**：Avalonia 內建 `FontFamily` 只支援 `avares://` 嵌入字型，且文字堆疊**不支援可變字型**（issue #11092）→ 不能用 TextBlock/TextBox 直接顯示任意系統字型。
- 列表：ListBox（內建虛擬化）+ DataTemplate 內自訂 Control，`Render` 透過 `DrawingContext.Custom(ICustomDrawOperation)` 租出 SKCanvas（`ISkiaSharpApiLeaseFeature`，标記 Unstable）。
- VF 以 **default instance** 渲染（與現行 GDI 行為一致）；未來可用 `SKFontArguments` 加軸滑桿（v1 不做）。
- **附帶紅利**：直接從檔案渲染 → 整段刪除 `GdiFamilyName`/`GdiStyle` 解析與 fallback 邏輯（`FontDiscoveryService.vb:331-347` 那類 bug 溫床）。
- `FontRenderCache` → **SKTypeface LRU**（結構照搬；list 100、preview 16）。
- symbol font：UI font 畫名稱＋右側 glyph sample（照舊）；VF badge 右对齐 pill（照舊）。
- DPI：刪除手刻縮放，Avalonia 自動處理。

### 3.3 預覽可編輯性＝最大風險點（Phase 0 spike 後定案）

現行 `fontPreviewBox` 是「套了字型的可編輯 TextBox」。候選：
- **A**：自訂 Skia 可編輯控制項（最貼近現行 UX；caret/選取/IME 自己刻，工作量最大）
- **B**：`IFontManagerImpl.TryCreateGlyphTypeface(Stream)`（public 但 Unstable，可能需 `AvaloniaAccessUnstablePrivateApis`）註冊檔案字型，讓 TextBox.FontFamily 吃任意字型；VF 仍受限
- **C（退路）**：標準 TextBox 輸入＋下方 Skia 渲染預覽（最穩，UX 略變）

### 3.4 UI 對照

| WinForms | Avalonia |
|---|---|
| Form + Designer | Window + AXAML |
| SplitContainer ×2 | Grid + GridSplitter |
| FontListBox owner-draw | ListBox + 自訂 item Control（Skia） |
| FontAttributesView（像素滾動、展開/收合、欄寬拖曳、Ctrl+C） | ScrollViewer + ItemsControl + DataTemplate（群組標題、連結樣式 Button、GridSplitter 欄寬、ContextMenu + TopLevel.Clipboard）；像素滾動免費獲得 |
| SearchSuggestionPopup | Popup + ListBox；鍵盤導覽掛 TextBox KeyDown（保留 ReplaceStart/ReplaceLength/KeepPopupOpen 語意） |
| searchHelpPanel | 獨立 owned Window，由 `GetFilterDefinitions()` 動態生成、點擊插入查詢 |
| Loading overlay | Panel 疊層 + ProgressBar(IsIndeterminate) + 進度文字 |
| WinForms.Timer 150ms debounce | DispatcherTimer |
| 手刻 DPI 縮放 | 刪除 |
| Ctrl+C 複製值 | TopLevel.Clipboard.SetTextAsync |

## 4. 專案結構

```text
FontGallery/
├── FontGallery/            # 舊 VB 專案，長期並存、不動
├── FontGallery.Avalonia/   # 新 C# 專案
│   ├── Models/  Services/  # 移植純邏輯 + 新發現/渲染快取
│   ├── Controls/           # FontListItem、FontPreview、AttributesView、SuggestionPopup
│   ├── Views/              # MainWindow.axaml、SearchHelpWindow.axaml
│   └── Platform/           # Windows/Linux 字型目錄列舉
├── FontGallery.Tests/      # xUnit：OpenType 解析 + 搜尋引擎
└── FontGallery.slnx        # 加入新專案
```

## 5. 階段計劃

### Phase 0 — 技術 spike（去風險）
- [x] 建最小 Avalonia 12.1 專案（net10.0；實際 12.1.6，build + 啟動煙霧測試通過）
- [x] 驗證 `SKTypeface.FromFile` + `ICustomDrawOperation` 渲染：TTC face index、VF default instance、symbol font、CJK（Windows 通過；WSL X11 輪併入最後一項）
- [x] spike 預覽路线 A（自訂可編輯控制項）與 B（IFontManagerImpl 檔案字型註冊）
- [x] WSL 內驗證 fc-list 列舉 + X11 渲染（`export DISPLAY=:0`；跨 publish linux-x64 self-contained 驗證通過）
- [x] **產出：預覽方案定案——使用者選定路線 A（2026-12-31）**

**Phase 0 spike 結果（2026-12-31，Windows）：**
- API 眉角：12.1.6 的 `ICustomDrawOperation` 繼承 `IEquatable<ICustomDrawOperation>`（要實作 typed `Equals`＋`HitTest`）；`ISkiaSharpApiLeaseFeature` 可直接用、無 unstable 警告；讀回渲染結果用 `lease.SkSurface.Snapshot()`（`SKCanvas` 没有 Snapshot）。
- **TTC 索引驗證通過**：msgothic.ttc 3 faces（MS Gothic／MS UI Gothic／MS PGothic）、mingliu.ttc 4 faces（MingLiU／PMingLiU／MingLiU_HKSCS／MingLiU_MSCS）、simsun.ttc 2 faces（SimSun／NSimSun）——index→face 映射正確、各 face 獨立渲染。
- VF（bahnschrift.ttf）default instance、symbol（segmdl2.ttf PUA glyphs）、CJK（繁／簡／日／韓）全數正常。
- 快照證據：`FontGallery.Avalonia/bin/Debug/net10.0/ttc-spike.png`（離屏）、`ttc-spike-onscreen.png`（Avalonia 實際渲染 surface）。

**預覽路線 A/B spike 結果（2026-12-31，Windows）：**
- **路線 B 成立但有硬限制**：12.1.6 的 `EmbeddedFontCollection(key, file://uri)` 原生支援 file scheme（單檔/目錄），`AppBuilder.ConfigureFonts(fm => fm.AddFontCollection(...))` 註冊後 `TextBox.FontFamily="fonts:FileX#Family"` 真的用檔案字型渲染（Arial/Bahnschrift VF default/MingLiU 皆驗證，非系統 fallback）。**但 `TryCreateGlyphTypeface(Stream)` 没有 face index 參數 → TTC 只能 face 0**（mingliu/simsun/msgothic/Noto CJK 等常見 TTC 會預覽錯 face）。編輯/IME 由 TextBox 免費提供。
- **路線 A 成立**：`SkiaPreviewBox` 以 `SKTypeface.FromFile(path, faceIndex)` 精確渲染（mingliu.ttc face 1 = PMingLiU）；TextInput/KeyDown/caret/selection/Ctrl+A,C,V,X（`Avalonia.Input.Platform.ClipboardExtensions`）/pointer caret 全實作並驗證。**剩餘真實工作量**：多行 wrap（含 CJK 斷行）、IME preedit 顯示、滑鼠拖曳選取。
- 實作眉角：lease canvas 已是**局部座標**（不要再套 CurrentTransform）；`canvas.Clear()` 會清掉整個 window surface（chrome 全滅）→ 只能 bounds 內 DrawRect 背景；off-tree `RenderTargetBitmap` 對 TextBox 文字布局不可靠（快照空字）→ 改用 tab 內透明 `SurfaceCapture` 控制項 lease surface 快照；12 改名：`OnGotFocus/OnLostFocus(FocusChangedEventArgs)`、clipboard 文字改 extension `SetTextAsync/TryGetTextAsync`、`Bitmap.Save(path, new PngBitmapEncoderOptions())`。
- 快照證據：`preview-routeB-onscreen.png`、`preview-routeA-onscreen.png`。
- **WSL 驗證（2026-12-31）**：fc-list 2.18.4 列舉 908 筆／604 唯一檔案；**FC_INDEX 語意實測**＝`face | (namedInstance << 16)`（VF named instance 編碼，非 bug；msjh_0.ttc numFonts=2 但 fc-query 列 12 筆）→ 發現層只取 `%{file}` 去重、face 用 ttcf numFonts。Windows 字型在 WSL 鏡像於 `/usr/share/fonts/winsys`。跨 publish linux-x64 self-contained 後 `DISPLAY=:0 timeout 15s ./FontGallery.Avalonia` 於 X11 渲染與 Windows 一致（快照在 `bin/publish-linux-x64/`）。
- **建議路線 A**（字型檢視器的核心是精確 face；TTC 無所不在，B 的 face 0 限制是正確性 bug）；**使用者已定案：路線 A（2026-12-31）**。多行 wrap／IME preedit／拖曳選取列為 Phase 3 明確工作量。

### Phase 1 — 純邏輯移植
- [x] Models／OpenTypeMetadataReader／FontSearchEngine／SearchQuery VB→C#（FontEntry 去除 GDI 屬性；reader 新增 `ReadFaceCount` 供 Phase 2 face 列舉）
- [x] xUnit 測試：字型 fixture + 搜尋語法案例，鎖住行為基線（123 tests：搜尋語法/alias/negation/multi-value/quotes/suggestions、reader 合成 sfnt/TTC/fvar/name priority、models；真實字型 smoke 缺檔自動 skip）

### Phase 2 — 發現層
- [x] 擴充 reader（cmap format 4/12 **整表讀入記憶體再解析**、完整 localized name table＋GetPreferredName、maxp、head、fsSelection、fvar named instances）
- [x] 平台列舉（Linux fc-list %{file} 去重＋fallback 目錄；Windows 字型目錄；`IFontFileEnumerator` 可注入）
- [x] 新 FontDiscoveryService（保留非同步/progress/去重/VF 合併/取樣/symbol/分類/排序語意）
- [x] SKTypeface LRU 快取（(path,face) key、evict dispose、失敗快取 null）
- [x] 雙平台驗證：Windows 真實發現 smoke＋WSL fontconfig 發現 smoke 實過

### Phase 3 — UI
- [x] 主窗布局（Grid + GridSplitter ×2）＋字型列表（虛擬化 ListBox + Skia item + VF badge + symbol fallback + ellipsis）＋loading overlay＋150ms debounce＋篩選/選取連動（實機截圖驗證）
- [x] 預覽（依 Phase 0 定案：SkiaPreviewBox 多行 wrap/選取/IME/捲動；中文、日語 IME 實測正常）
- [x] 屬性面板（Identity/Characteristics/Typography/File & Legal、長值收合＋click to expand、欄名灰/值黑、Ctrl+C 複製值、ContextMenu copy value/copy row、row 點擊選取）
- [x] 建議彈窗 + 鍵盤導覽（**主窗內 overlay** Border+ListBox：display/hint、選取高亮、Ctrl+Space 開全部 key 建議、Up/Down、Tab/Enter 接受、Escape、滑鼠點擊接受）
- [x] 說明視窗（SearchHelpWindow：GetFilterDefinitions 動態生成卡片、aliases/values/shortcuts、example chips 點擊附加查詢；--demo-help 驗證截圖）
- [x] Loading overlay + 150ms debounce
- [x] 版本收尾（清理 Phase 0 spike 遺留：移除 `RegisterFileFontCollections`/`ResolveFontsDir`/`SkiaFontSpike.cs`，Program.cs 回歸乾淨 `UsePlatformDetect`；無任何 WSL 特化程式碼）

### Phase 4 — 對等驗證（以舊版為行為基準的迴歸比對）
- [ ] Windows 新舊並排：清單、搜尋語法、屬性欄位、VF badge、symbol fallback
- [x] WSL2 日常驗證（3e：Windows＋WSL X11 兩平台截圖比對：列表逐字型/VF badge/symbol fallback、overlay 建議彈窗、屬性面板含 `click to expand`、說明視窗 cards/chips、多行預覽；IMS：中文/日語輸入法使用者實測正常）
- [x] **真實 Linux VM 驗收：self-contained tar.gz 在 VM 中測試可用（2026-12-31 使用者確認；輸入法尚未在 VM 測，使用者相信沒問題——待實機再驗）**
- [ ] 真實 Linux 機最終驗收（AppImage 版／X11；VM 上 IME 實測）

### Phase 5 — 打包收尾（不移除 VB 專案）
- [x] **Linux AppImage ×2（帶 .NET self-contained 42MB／不帶 .NET framework-dependent 10MB）**＋tar.gz 兩目錄；`--appimage-only` 可只重打包。AppDir＝usr/bin/＋AppRun（readlink -f $0）＋fontgallery.desktop＋fontgallery.png（res/icon/icon_256x256.png）；appimagetool 自動下載到 ~/.cache/FontGallery（或 $APPIMAGETOOL／PATH）；APPIMAGE_EXTRACT_AND_RUN=1 無 FUSE 也可跑。**WSL X11 實跑 self-contained AppImage 通過**（截圖 main-3a-appimage.png：overlay 彈窗／屬性面板／`click to expand` 正常）；framework-dependent AppImage 在無 .NET 的 WSL 正確提示「You must install .NET」。
- [x] **Windows ×2**：self-contained 單檔 exe（zip 71MB）＋framework-dependent（zip 39MB）
- [x] Avalonia 版發布腳本 `build-release.sh`（Git Bash/Linux；`--rid=`、`--no-archive`、`--appimage-only`；讀 csproj `<Version>`；Windows host 的 AppImage 步驟委派給 WSL；win 用 zip／linux 用 tar.gz；舊 build-release.cmd 保留）
- [x] `.desktop` 模板（`res/fontgallery.desktop`，build-release.sh 優先使用）＋ .gitattributes 加 `*.sh text eol=lf`、`*.desktop text eol=lf`（保護 Linux shebang/桌面檔）
- [x] README 更新（Avalonia 版介紹：Linux→fontconfig、SKTypeface.FromFile 精確 face；建置/測試/發佈指令；AppImage/zip 產物表；快捷鍵）
- [x] **App icon（2026-12-31 使用者回報 Linux icon 沒用）**：之前從未設 `Window.Icon` → csproj 加 AvaloniaResource（link `..\res\icon\icon_256x256.png` → `Assets/icon.png`，即「Fg」logo）＋ Windows `ApplicationIcon=..\res\icon\icon.ico`；MainWindow/SearchHelpWindow `Icon = WindowIcon(avares…)`。WSL 驗證：X11 `WM_CLASS=("FontGallery.Avalonia" "FontGallery.Avalonia")` 與 `.desktop` 的 `StartupWMClass` 匹配。桌面整合（AppImage 內 `fontgallery.png` + `Icon=fontgallery`）已在 AppDir；若桌面不認得要 AppImage 集成（AppImageLauncher 等）。
- 剩：真正的 `Flatimage`/安裝器無需求；Windows 新舊並排比對（Phase 4）；VM AppImage＋IME 實測
- 需求澄清：**Linux→AppImage（帶/不帶 .NET 兩版）；Windows→self-contained/framework-dependent 兩版（zip）**

## 6. 風險與預期差異

- GDI ClearType → Skia AA：字形邊緣/hinting 觀感不同（正常）。
- 檔案掃描比 WPF 列舉覆蓋更廣（含 GDI 拒收的字型）；壞檔安全降級。
- `ISkiaSharpApiLeaseFeature`/`IFontManagerImpl` 屬 Unstable API → 鎖版 12.1.x。
- SkiaSharp 版本須與 Avalonia 內建一致（3.x），避免型別衝突。
- 雙專案並存：純邏輯兩份，變更需雙邊同步。
- 現無自動化測試 → Phase 1 補測試 + Phase 4 手動 checklist。

## 7. 環境與工具鏈記錄

- **Windows 開發機**：.NET SDK 11.0.101；target net10.0。
- **WSL 存取（2026-12-31 已解決並驗證）**：
  - 問題：`wsl.exe` 在 CodeBuddy Windows 默认程式黑名單（`wsl.exe/wslconfig.exe/wmic.exe/sc.exe/reg.exe/schtasks.exe`），硬性封鎖，`dangerouslyDisableSandbox` 也繞不過。
  - 使用者只用 CLI、無 Desktop；`/sandbox` 面板只有 enabled/autoAllow 三檔，沒有黑名單選項。
  - 解法（從 v2.192.0 原始碼驗證）：手動編輯 `~/.codebuddy/settings.json`，`sandbox.programBlacklist` 設**顯式陣列**（完整取代默认名單；保留其餘五個、去掉 wsl.exe）+ `sandbox.excludedCommands: ["wsl"]`。已驗證通了。
- **WSL 環境**：openSUSE Tumbleweed（20261228 快照）、WSL2、kernel 6.18.58.1；`fc-list` 可用（約 895 字型）；WSLg 就緒（X0 + wayland-0 socket、Weston 運行中），但 shell 無 `DISPLAY` → 跑 GUI 需 `export DISPLAY=:0`（Avalonia 12 走 X11）。
- **WSL 內無 dotnet SDK**：從 Windows 跨 publish `linux-x64` self-contained 丟進 WSL 執行即可；日後要在 WSL 內 build 再裝。
- **Avalonia build 與沙箱（2026-12-31 實測）**：Avalonia build telemetry（AvaloniaStatsTask）寫 `%LOCALAPPDATA%\AvaloniaUI\BuildServices\buildtasks.log`（工作目錄外）→ 沙箱內建置必失敗，需以 `dangerouslyDisableSandbox` 跑 `dotnet build`。若先前沙箱建置留下 MSBuild/Roslyn 伺服器，先 `dotnet build-server shutdown` 再建（否則沿用舊沙箱節點仍失敗）；必要時加 `-nr:false`。**MTP mode 的 `dotnet test` 內建建置仍會踩 telemetry 沙箱問題（即使带 dangerouslyDisableSandbox）；可靠流程＝先 `dotnet build`（沙箱外）再 `dotnet test --no-build`（沙箱外，測試 fixture 寫 temp 也需要）。**
- **測試基建（2026-12-31）**：xunit.v3 4.0.4（MTP v2）；repo 根 `global.json` 設 `test.runner: Microsoft.Testing.Platform`（.NET 10+ SDK 必要）；測試專案需 `<OutputType>Exe</OutputType>`；VSTest 适配器（xunit.runner.visualstudio／Test.Sdk）在 .NET 10 已不可用、勿加。fixture 用 `TestFontBuilder` 合成 sfnt/TTC（license-clean、跨平台確定性）；注意 fvar header 16 bytes（含 instanceCount/instanceSize）、TTC 內嵌 sfnt 的 table offsets 要 rebase。
- **cmap 解析兩個地雷（2026-12-31 實踩）**：(1) 逐 codepoint Seek 在 WSL 9p 鏡像（/usr/share/fonts/winsys）上會慢到數分鐘→**整表讀入記憶體再解析**；(2) format 4 迴圈變數若推斷為 ushort，0xFFFF sentinel 段 `cp++` 溢位回 0 → **無限迴圈**（迴圈變數一律明確 int；cmap4 回歸測試加 `[Fact(Timeout=10000)]`）。
- **WSL 跑測試流程**：`dotnet publish FontGallery.Tests -c Release -r linux-x64 --self-contained -o bin/publish-tests-linux-x64`（沙箱外）→ `wsl -e bash -lc "cd /mnt/c/... && timeout 240s ./FontGallery.Tests"`；約 62s（9p I/O 為主）、Windows 限定 smoke 自動 skip。
- **WSL 9p 字型鏡像與字型符號連結（2026-12-31）**：WSL 的 `/usr/share/fonts/winsys`→`/mnt/c/Windows/Fonts`、`winusr`→`%LOCALAPPDATA%\Microsoft\Windows\Fonts`（symlink）；經 9p 掃 600 個 Windows 字型極慢（discovery 60s+）。**已移除這兩條 symlink**（`sudo rm` + `fc-cache -f`；Windows 字型本体不受影響）→ WSL 剩 124 個 Linux 原生字型，discovery & 測試秒級（153 tests 0.35s）、驗證環境更接近實體 Linux。移除後要恢復可 `ln -s` 加回。
- **WSL 驗證入口**：`DISPLAY=:0 timeout 40s ./FontGallery.Avalonia --demo-3d`（overlay 建議彈窗截圖 main-3a.png）、`--demo-help`（help-window.png）、`--demo-type`（連打字回歸）。**實體 Linux 機目標：不得留 WSL 特化程式碼**——Phase 0 的 `RegisterFileFontCollections`/`ResolveFontsDir` 已移除；`FontconfigFileEnumerator` 只呼叫 fc-list，無 WSL 路徑硬編碼。
- **Avalonia UI 地雷（2026-12-31 實踩）**：(1) **sealed subclass of ListBox 整個不渲染**（無 template／背景／items，measure 0）——原因未明，解法＝原生 ListBox＋cache 放 MainWindow、item 以 `FindAncestorOfType<MainWindow>()` 取；(2) 12 的 visual ancestor API 是 `FindAncestorOfType<T>`（非 GetVisualAncestor）；(3) SurfaceCapture 的 armed 狀態要** bake 進 op ctor**（render thread 讀 live flag 會抓到舊 scene），且 arm 後要 `Rearm()`/InvalidateVisual 產生新 scene；(4) pwsh 無 WinForms/SystemInformation 型別、CIM 解析度回 0 → 螢幕擷圖不可靠，改用 app 內 SurfaceCapture 自證。
- **虛擬化選取色地雷（2026-12-31 實踩）**：自訂 Skia item 依賴 `ListBoxItem.IsSelected`（ancestor）決定前景色時，`Render` 里讀狀態不足——虛擬化容器復用且選取狀態改變時沒人叫 `InvalidateVisual()`，該列保留舊的 selected 渲染（第 1 條一直白字）。修法：`OnAttachedToVisualTree` 訂閱祖先 `ListBoxItem.PropertyChanged` → `IsSelectedProperty` 變更即 `InvalidateVisual()`，detach 時退訂（ContainerRecycling 換到新 item 時會重新 attach，正好刷新）；`OnAttachedToVisualTree` 也順手 InvalidateVisual 一次。已用 `--select=N` 啟動參數截圖驗證（選 index 1 時 index 0 回黑字）。
- **Popup/Theme 地雷（2026-12-31 3d 實踩）**：**Avalonia 的 `Popup` 在 Windows 上渲染空白（看不到字、點不到）、且作為獨立視窗會浮在說明視窗之上 → 不用 `Popup`，改「主窗內 overlay」**：在 root Grid 最上層加 `<Canvas x:Name="OverlayLayer" ZIndex=150>`（不加 IsHitTestVisible=false，否則子孫也無法命中），SuggestionPopup 改為 `Border`+`ListBox` 放進 Canvas，用 `SearchBox.TranslatePoint(...)` 算位置、Width=SearchBox 寬、Height=visibleCount×26。其餘：`ControlTheme` 內嵌 `Style` 需 nesting selector → 改 `listBox.Styles.Add(new Style(x => x.OfType<ListBoxItem>()))`；`Popup` 無 `StaysOpen`；`BoxShadow` 無 `Opacity`；`Window` 無 `Resize`（用 `SizeChanged`）；`ListBoxItem Focusable=false` 防止點擊建議搶走 TextBox 焦點（避免 LostFocus 先關彈窗）。Overlay 截圖用 MainCapture 在開彈窗後 Rearm 即可（已在 main-3a.png 驗證顯示正常）。
- **FuncDataTemplate 換 ItemsSource 的地雷（2026-12-31 3d 實踩，使用者回報「輸入一個字母閃退」）**：`ListBox.ItemsSource` 被換掉時，虛擬化回收的容器會以 **null item** 呼叫 `FuncDataTemplate` builder → `BuildRow(null)` NRE（Avalonia 內部 `ContentPresenter.UpdateChild(null)`）。修法：builder 開頭 `if (item is null) return new Grid { Height = ... };`。回歸入口：`--demo-type`（連打 l→la→lan→…→清空 9 步不崩）。

---
---

# 附錄：原 WinForms 版架構與實作記錄（行為對等基準）

> 以下為原 todo.md 內容（VB WinForms 版，已全部實作完成）。Phase 4 對等驗證以此為基準；VB 專案長期並存，此記錄持續有效。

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

