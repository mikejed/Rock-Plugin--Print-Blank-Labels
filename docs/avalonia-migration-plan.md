# Cross-Platform Migration Plan — WPF → Avalonia

**Goal:** Ship Print Blank NextGen Labels on Windows (x64 / ARM64 / x86) **and** macOS
(ARM64 / x64) from one codebase, with a native-looking UI on each OS and the **least
long-term maintenance** — i.e. lean on stock, themed controls, own almost no custom
templates.

**Status:** implemented on `main` (Avalonia 12 / FluentAvalonia 3, .NET 10), replacing the WPF app
in place. Windows x64 self-contained single-file build verified (launches, UI renders). macOS and
the other RIDs are not yet built/verified — needs a Mac or a CI macOS runner (§7, §9).

---

## 1. Decisions (the short version)

| Question | Decision | Why |
|---|---|---|
| UI framework | **Avalonia 12** | Closest to WPF (XAML + MVVM); real cross-platform desktop incl. macOS. (Drafted against Avalonia 11; 12 is the current line and was adopted to stay on the latest, lowest-maintenance release.) |
| Look & feel | **FluentAvalonia 3** on top of Avalonia's Fluent theme | Brings WinUI/Fluent v2 controls and the themed `FAAppWindow` chrome. **FA3 prefixes its controls with `FA`** (`FASymbolIcon`, `FAAppWindow`, `FAContentDialog`, `FAComboBox`); icons are the curated `FASymbol` enum, not WPF-UI's `Xxx24` names. Smallest gap to today's look. |
| Approach | **Re-express, don't port** | Rebuild each screen from stock controls; let the theme handle hover/selected/done states. No WPF-trigger translation. |
| MVVM plumbing | **CommunityToolkit.Mvvm** | Replaces hand-rolled `ViewModelBase` / `RelayCommand` (which depend on WPF's `CommandManager`). Source-generated, zero-maintenance. |
| Imaging in Core | **SkiaSharp** | Replaces `System.Drawing.Common` (Windows-only). Avalonia already renders via Skia, so it's a natural dependency. |
| macOS signing | **Unsigned**, documented unblock steps | Technical audience; removes notarization/signing from scope. |

**Not chosen:** .NET MAUI (diverges hardest from current XAML, weak macOS-desktop story) and
Uno (port *toward* WinUI, heavier runtime). Both would raise maintenance, not lower it.

> Note on "native": Avalonia draws its own controls with Skia and themes them to match — a
> macOS user is **not** getting literal `NSButton`s. "Native" here means the Fluent theme
> that follows OS light/dark and accent color, plus the real platform window chrome. Literal
> native widgets would require MAUI and more custom work; rejected per the maintenance goal.

---

## 2. Target platforms (Runtime Identifiers)

| Platform | RID | Notes |
|---|---|---|
| Windows x64 | `win-x64` | Primary today. |
| Windows ARM64 | `win-arm64` | |
| Windows 32-bit ("x32") | `win-x86` | Least-tested path; verify SkiaSharp native bits load. |
| macOS Apple Silicon | `osx-arm64` | |
| macOS Intel | `osx-x64` | |

---

## 3. Target solution structure

Split the UI into a shared Avalonia project plus thin per-OS heads, so platform-specific
packaging/entry points stay isolated and the shared UI is built once.

```
<repo root>/
├─ src/
│  ├─ PrintBlanks.Core/            # net10.0 (dropped -windows). SkiaSharp instead of System.Drawing.
│  ├─ PrintBlanks.App/             # shared Avalonia UI: App.axaml, Views/, ViewModels/. net10.0.
│  └─ PrintBlanks.Desktop/         # single head for all 5 RIDs; app.manifest + .ico (Info.plist/.icns on CI)
├─ docs/
│  └─ avalonia-migration-plan.md   # this file
├─ Installations/                  # kept — Rock Shop plugin installers (updated at release time)
└─ PrintBlanks.slnx                # existing solution, extended with the Desktop head
```

Notes:
- The current `PrintBlanks.App` (WPF) is replaced **entirely, in place on `main`** — the Avalonia
  UI reuses the `PrintBlanks.App` project folder. No fallback branch is kept in the tree; the last
  working WPF Windows-x64 build is preserved in git history at tag `v4.0-wpf-x64` (commit 4df24af).
- **Decided: one `PrintBlanks.Desktop` head serves all five RIDs.** A split into separate
  Windows/Mac heads is done only if something forces it — e.g. per-OS `Info.plist`/manifest or
  icon handling that can't live cleanly in one project. Don't split pre-emptively.
- Solution: the repo already has `PrintBlanks.slnx` (the XML solution format, understood by
  `dotnet`); it was extended with the Desktop head rather than adding a legacy `.sln`.

---

## 4. Core project migration (`PrintBlanks.Core`)

The engine is mostly portable already. Two changes:

### 4.1 Target framework
- `net10.0-windows` → **`net10.0`**.
- Remove `[SupportedOSPlatform("windows")]` from `ImageRaster` / `IconRaster` once Skia-based.

### 4.2 `System.Drawing.Common` → SkiaSharp
Two files use it; both are self-contained and mechanical to convert:

- **`Rendering/ImageRaster.cs`**
  - `Image.FromStream` → `SKBitmap.Decode` / `SKImage.FromEncodedData`.
  - White canvas + fit-and-center `DrawImage` → `SKCanvas` on an `SKBitmap`, `Clear(White)`,
    `DrawBitmap` with a scaled/centered dest `SKRect`.
  - `PackGrf` per-pixel `GetPixel` loop → `SKBitmap.GetPixel` (or `ReadPixels` into a span for
    speed). The 1-bit MSB-first packing logic is unchanged.
- **`Rendering/IconRaster.cs`**
  - `PrivateFontCollection.AddMemoryFont` → `SKTypeface.FromStream(embeddedTtfStream)`.
  - `GraphicsPath.AddString` + measure + `Matrix` transform + `FillPath` →
    `SKFont`/`SKTextBlob` or `SKPath` from the glyph, measure bounds, scale/center with
    `SKMatrix`, `canvas.DrawPath`/`DrawText` in black. Keep the 0.9 fit factor and centering.

The GRF output only needs to *look* right — it's a 1-bit image of a logo or icon, and a few
edge pixels differing (GDI+ vs. Skia anti-aliasing, before the hard 1-bit threshold) is
invisible at 203 dpi. Byte-identical output is not required; a regression test (see §9) is
still worth having as a cheap sanity check. Note: text, barcodes/QR, and `^GB`/`^GE`/`^GD`
shapes are native ZPL drawn by the printer, so the imaging swap can't affect them at all.

### 4.3 Printing (`Services/ZebraPrinter.cs`)
Two targets, both raw passthrough so no print driver ever reinterprets the ZPL:
- `SendTcp` (raw socket :9100) — cross-platform, direct to a networked printer's IP.
- `SendToPrinter` / `ListInstalledPrinters` — send to an OS-installed printer by name. The
  printer is set up once at the OS level (local USB, a TCP/IP port, or one shared from another
  PC), then addressed by name. On Windows the raw bytes go through the spooler with the
  winspool `RAW` datatype, which bypasses the driver; on macOS/Linux they go to the CUPS queue
  via `lp -o raw`, which bypasses the filter chain. Enumeration is `EnumPrinters` on Windows and
  `lpstat -e` elsewhere. This replaces the earlier UNC file-write "share" target, which only
  worked on Windows and had no real macOS equivalent.

### 4.4 Settings path (`PrintBlanks.App/Settings.cs` — moves with the UI)
- Already uses `Environment.SpecialFolder.ApplicationData`, which resolves per-OS
  (`%AppData%` on Windows, `~/.config` or `~/Library/Application Support` on macOS). Keep it;
  just confirm the folder name `PrintNextGenBlanks` reads/writes correctly on macOS.

---

## 5. App (UI) migration — the re-expression

Rebuild the UI from stock controls. The construct-by-construct map:

> **As built (FluentAvalonia 3):** controls are `FA`-prefixed (`FASymbolIcon`, `FAAppWindow`,
> `FAContentDialog`, `FAComboBox`); icons come from the `FASymbol` enum (`CloudDownload`, `Delete`,
> `Refresh`, `Back`, `Forward`, `Print`). The step rail is a `ListBox` with a custom
> `ItemContainerTheme` (flat rows) + a number-bubble item template. Step visibility and the
> primary-button accent bind to plain VM bools, so **every WPF value converter was deleted**.
> WPF `MessageBox` → `FAContentDialog`; `TextBox.Watermark` → `PlaceholderText` (Avalonia 12).

| Today (WPF + WPF-UI) | Native replacement | Custom code kept |
|---|---|---|
| `ui:FluentWindow` + `ui:TitleBar` + `WindowBackdropType="Mica"` | FluentAvalonia **`AppWindow`** (extend-into-titlebar, Mica on Win11, native chrome on macOS) | none |
| 4 stacked `DockPanel`s + `StepVisibilityConverter` | **View-per-step**: one `UserControl`+VM per step, selected by `DataTemplate`; host in a `TransitioningContentControl` | none (tiny DataTemplates) |
| `RailStepButton` templated button + triggers | **`ListBox`** bound to `Steps`, single-select, **fixed width (no collapse)**; theme paints hover/selected | small item template: number/check glyph via `IsVisible` bindings |
| `LabelTab` / `LabelTabControl` templated tabs | stock **`TabControl`** with default Fluent tabs | none |
| `ui:Card` | shared **`Border`** style (corner radius + theme layer/card brush) | one style |
| `PreviewMat` templated `ContentControl` | **`Border`** (it's already two nested borders) | one style |
| `ui:Button Appearance="Primary"/"Secondary"/"Transparent"` | FluentAvalonia `Button` with `Classes="accent"` / default / `Classes="transparent"` | none |
| `ui:SymbolIcon Xxx24` | FluentAvalonia **`SymbolIcon`** (same WinUI icon set) | none |
| `ui:TextBox PlaceholderText` | stock `TextBox` `Watermark` | none |
| `ui:PasswordBox` (ServerDialog) | `TextBox` with `PasswordChar`/`RevealPassword` or FluentAvalonia equivalent | none |
| `RadioButton` / `ComboBox` / `ScrollViewer` / `Image` / `ItemsControl` | same stock controls, themed | none |
| `BoolToVisibilityConverter` | **delete** — bind directly to `IsVisible` (bool in Avalonia) | none |
| `CountToAppearanceConverter` | style selector on a bool, or keep a 5-line converter | minimal |
| `DynamicResource TextFillColorPrimaryBrush`, `AccentFillColorDefaultBrush`, `SystemAccentColorSecondary`, … | FluentAvalonia theme resource keys (mostly same WinUI token names) + `ThemeDictionaries` for auto light/dark | none |
| `Background_MouseLeftButtonDown` blur hack | drop — not needed with Avalonia focus handling | none |
| `pack://application:,,,/…` resource URIs | `avares://PrintBlanks.App/…` | none |

### 5.1 MVVM plumbing
- `ViewModelBase` (plain `INotifyPropertyChanged`) → CommunityToolkit `ObservableObject`
  (`[ObservableProperty]` source-gen) — optional but removes boilerplate.
- `RelayCommand` / `AsyncRelayCommand` use WPF's `CommandManager.RequerySuggested`, which
  **does not exist in Avalonia**. Replace with CommunityToolkit `RelayCommand` /
  `AsyncRelayCommand` (`[RelayCommand]`), which handle `CanExecute` re-evaluation natively.
- `MainViewModel` and the other view models port with mostly namespace/command-attribute
  edits; their logic is framework-agnostic.

### 5.2 The one genuinely custom piece — **decided: custom `ListBox` stepper**
There is **no native wizard-stepper** control in Fluent/Avalonia, so the left step rail stays
custom — but only as a **data-bound `ListBox` item template** (number bubble + check glyph
driven by `IsDone`/`IsActive` bindings), not a full `ControlTemplate` + trigger block. ~12
lines, zero triggers. This keeps the numbered-progress wizard feel the current app has.

The rail is a **fixed-width, non-collapsing pane** — no hamburger toggle, no icon-only
collapsed state. That removes the toggle button, the collapse/expand visual states, and the
width animation entirely, so the only custom markup is the item template itself. (The
`NavigationView` option was considered and rejected: zero custom code, but it reframes the app
as navigation rather than a guided flow.)

---

## 6. Platform-specific concerns

- **Windows 11 Mica / rounded corners:** via `AppWindow`; degrades gracefully on Win10.
- **macOS title bar:** native traffic-light buttons; `AppWindow` handles the extend-into-content
  layout. Don't try to reproduce the Windows title bar on Mac.
- **Accent color:** both OSes expose a system accent the Fluent theme picks up — your
  `AccentWeakBrush` becomes a theme-derived brush, no manual management.
- **macOS unsigned distribution:** produce a `.app` bundle (see §7). Gatekeeper will block it;
  **on macOS 15 Sequoia+ the right-click → Open bypass is gone.** Ship these instructions:
  - Terminal: `xattr -dr com.apple.quarantine "/Applications/Print Blank NextGen Labels.app"`
  - or System Settings → Privacy & Security → **Open Anyway** after the first blocked launch.

---

## 7. Build & packaging

### Windows (per RID)
```powershell
dotnet publish src\PrintBlanks.Desktop\PrintBlanks.Desktop.csproj -c Release -r win-x64   -p:PublishSingleFile=true --self-contained
dotnet publish src\PrintBlanks.Desktop\PrintBlanks.Desktop.csproj -c Release -r win-arm64 -p:PublishSingleFile=true --self-contained
dotnet publish src\PrintBlanks.Desktop\PrintBlanks.Desktop.csproj -c Release -r win-x86   -p:PublishSingleFile=true --self-contained
```

### macOS (`.app` bundle)
- Publish `osx-arm64` and `osx-x64` self-contained, then wrap each in a `.app` bundle
  (`Contents/MacOS/<exe>`, `Contents/Info.plist`, `Contents/Resources/<icon>.icns`).
- Build the bundle **on a Mac** (or CI with a macOS runner) so permissions/layout are right.
  Consider the Avalonia community bundling approach or a small script; a universal binary
  (merge arm64+x64 with `lipo`) is optional — two separate `.app`s is simpler.

### CI builds (GitHub Actions) — no Mac required
- **macOS runners build the `.app` without you owning a Mac.** Use `runs-on: macos-14`
  (Apple Silicon / `osx-arm64`) and `macos-13` (Intel / `osx-x64`) with `actions/setup-dotnet`,
  then `dotnet publish -r osx-arm64` / `-r osx-x64` and the bundling step on the runner.
- Windows RIDs (`win-x64/arm64/x86`) build on `windows-latest` (or cross-publish from Linux).
  One workflow with a build matrix produces all five, uploading each as a build artifact or
  attaching to a GitHub Release.
- **Unsigned = no secrets.** Shipping unsigned means no Apple certificate, notarization
  credentials, or signing secrets — the workflow is just publish → bundle → upload.
- **Cost:** free for a public repo. For a private repo, macOS runner minutes bill at ~10× the
  Linux rate, so prefer a public repo or budget for it.

### Delivery
- Publish self-contained single-file exes; macOS ships as a (zipped) `.app` bundle.
- **Do not git-commit builds** — files get added to the repo by the user.

---

## 8. Phased work plan

| Phase | Work | Rough effort |
|---|---|---|
| 0 | Add `.sln`; create empty Avalonia app that launches a blank `AppWindow` on Win + Mac | 0.5 day |
| 1 | **Core:** TFM → net10.0; swap `ImageRaster`/`IconRaster` to SkiaSharp; add GRF regression test | 1–1.5 days |
| 2 | **MVVM:** bring over view models; swap to CommunityToolkit `ObservableObject`/`RelayCommand` | 0.5–1 day |
| 3 | **Shell:** `AppWindow`, theme/resources, Card/PreviewMat border styles, step rail (ListBox) | 1 day |
| 4 | **Step views:** rebuild Steps 1–4 + ServerDialog as stock-control UserControls | 2–3 days |
| 5 | **Polish:** light/dark, accent, per-OS title bar, spacing parity pass | 1 day |
| 6 | **Package:** Windows single-file × 3 RIDs; macOS `.app` × 2 RIDs; unblock docs | 1 day |

Ballpark: **~1.5–2 focused weeks** to a polished build on both OSes. Phases 1–2 are low-risk
and could even land first against the existing WPF UI to de-risk the Core change.

---

## 9. Testing & verification

- **GRF sanity check (not a fidelity gate):** render a known logo + a known FA glyph through
  the SkiaSharp pipeline and confirm the `^GFA` output is sane — right dimensions/byte count,
  not inverted, not blank, visually matches. Capturing today's output to diff against is a
  convenient baseline, but a few differing edge pixels are fine; this only catches gross
  regressions (bad scaling, inversion, empty render), not sub-pixel drift.
- **Headless Core tests** run anywhere once the `-windows` TFM is dropped.
- **Manual smoke on each OS:** load from Rock, configure fields, preview renders, print over
  IP:9100 to a real/emulated Zebra, settings persist to the right per-OS folder.
- **x86 specifically:** confirm SkiaSharp's native `libSkiaSharp` 32-bit binaries load.

---

## 10. Risks & open questions

- **GRF rendering** — Skia rendering of logos/FA glyphs may differ sub-pixel from GDI+, but
  only logos and icons use the GRF path and the 1-bit threshold absorbs minor AA differences;
  it's invisible at 203 dpi. Low risk — just eyeball a printed logo + icon once on a real printer.
- **UNC share printing** — now a cross-platform file write (§4.3); verify it behaves against
  the real share, especially a Windows printer-share endpoint vs. a plain file-share folder.
- **FluentAvalonia version pinning** against Avalonia 11.x — keep them in lockstep.
- **macOS `.app` bundling** — produced on a GitHub Actions `macos-14`/`macos-13` runner (§7);
  no local Mac needed. You just can't hand-verify launch on macOS without access to one —
  rely on a tester or a cloud Mac for the first smoke test.
```
