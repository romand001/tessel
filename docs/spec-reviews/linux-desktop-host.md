# Spec Review & Verification Record: `linux-desktop-host`

- **Change ID:** `linux-desktop-host`
- **Spec Author:** Product / Architecture Lead
- **Spec Reviewer:** Independent Spec Reviewer (Stage 2 Reviewer Agent)
- **Spec Review Status:** APPROVED
- **Implementers:** Implementation & Test Engineers (Stage 3)
- **Independent Verifier:** Independent QA / Verification Engineer (Stage 4 QA Agent)
- **Verification Status:** PASSED
- **Linux Verification:** PASSED
- **Windows Cross-Build Verification:** PASSED
- **macOS Parity Audit:** PASSED
- **Archive Status:** ARCHIVED (`openspec/changes/archive/2026-12-30-linux-desktop-host`)

---

## 1. Independent Spec Review Gate (Stage 2)

> Audit `openspec/changes/linux-desktop-host/{proposal.md, design.md, specs/, tasks.md}` and confirm `openspec validate --all --strict` passes before recording `Spec Review Status: APPROVED`.

### Spec Review Notes
- **Decision: APPROVED** — Audited `proposal.md`, `design.md`, `tasks.md`, all 6 delta specs (`linux-platform` ADDED; `app-settings`, `cross-platform-conformance`, `public-distribution`, `remote-protocol`, `testing-architecture` MODIFIED), and corresponding living specs under `openspec/specs/` against `docs/SPEC_PROCESS.md`.
- Confirmed `OPENSPEC_TELEMETRY=0 npx -y @fission-ai/openspec validate --all --strict` (15/15 passed, 0 failed) and `OPENSPEC_TELEMETRY=0 npx -y @fission-ai/openspec validate linux-desktop-host --type change --strict` both exit `0` with zero errors or warnings.
- Verified 6 explicit, well-scoped `## Out of Scope` exclusions in `proposal.md`, observable/testable `MUST` requirements and `WHEN`/`THEN` scenarios across all 6 specs with zero unintended scenario drops relative to living `openspec/specs/` (14 release assets accounted for cleanly), architectural tradeoffs + Linux hardware/Wayland/X11/packaging constraints + 4-tier `## Test Strategy & Design Decisions` in `design.md`, and complete Stage 1–5 gate tasks in `tasks.md`.
- **Non-blocking implementation notes:**
  1. *Shared ViewModel visibility & hook defaults (`src/Tessel.App.Shared`)*: Add `<InternalsVisibleTo Include="Tessel.App.Tests" />` (and `Tessel.Linux.Tests`) to `Tessel.App.Shared.csproj` so existing Windows internal-member tests stay intact. Give `WorkspaceRuntimeHooks` safe synchronous default implementations (synchronous UI dispatch + `ThemeCatalog.Resolve`) rather than relying solely on `[ModuleInitializer]` execution order in standalone unit tests.
  2. *Cross-platform test safety inside `Tessel.sln`*: Because `scripts/verify.ps1` runs `dotnet test Tessel.sln` on `windows-latest`, guard Unix-only APIs (`File.SetUnixFileMode` / `File.GetUnixFileMode` for `0600` credential/key checks, P/Invoke `sysconf`, live `/proc`/`/sys` sampling) with `OperatingSystem.IsLinux()` / `!OperatingSystem.IsWindows()` so `tests/Tessel.Linux.Tests` passes cleanly on both Linux and Windows CI runners.
  3. *AppImage relaunch & updater execution*: On Linux, launch verified `.AppImage` updates with `chmod 0755` and `UseShellExecute = false` (since `UseShellExecute = true` invokes `xdg-open` rather than executing the binary). In `LinuxAppLifecycleService.RestartApplication()`—just like `LinuxStartupRegistrationService`—prefer `$APPIMAGE` when non-empty and present on disk because `Environment.ProcessPath` points into the ephemeral FUSE/extracted `/tmp/.mount_*` directory that unmounts on exit. Pass `"linux-x64"` / `"linux-arm64"` dynamically from `RuntimeInformation.OSArchitecture` to `GitHubReleaseUpdateService`.
  4. *ARM64 cross-packaging for `.AppImage` & `.deb` on `x86_64` CI runners*: When `scripts/package-linux.sh --arch aarch64` runs on an `x86_64` `ubuntu-latest` runner, pass `ARCH=aarch64` plus `--runtime-file` pointing to the official `AppImage/type2-runtime` `runtime-aarch64` binary (or build on an ARM64 runner) so the resulting `aarch64` AppImage embeds an ARM64 runtime rather than an x86_64 stub. For `.deb`, map `x86_64 -> amd64` / `aarch64 -> arm64` in `DEBIAN/control`, enforce `chmod 0755` on `DEBIAN/`, and normalize SemVer prerelease hyphens (`~` if needed) cleanly.
  5. *Avalonia 11.3 version & Wayland/X11 frameless resize*: Pin the latest available `11.3.x` Avalonia NuGet package consistently across `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, and `Avalonia.Headless.XUnit`; verify frameless chrome (`ExtendClientAreaToDecorationsHint="True"`, `ExtendClientAreaChromeHints="NoChrome"`, `ExtendClientAreaTitleBarHeightHint="-1"` or explicit `BeginResizeDrag` edge hit-testing) avoids duplicate Wayland/X11 titlebars and degrades gracefully when a Wayland compositor ignores `Position`/`Topmost`.
  6. *Preserve existing release & README commitments*: Keep the existing `glibc 2.31` (`cargo-zigbuild`) build configuration for `package-linux-agent` intact in `.github/workflows/release.yml`, and preserve `SHA256SUMS.txt` verification instructions in `README.md` alongside the new Linux desktop sections.

---

## 2. Automated Verification Evidence (Stage 3 / Stage 4)

### Independent QA Pass Summary
- **Pass 1 (`HOLD`)**: Flagged 5 concrete defects plus documentation consistency polish:
  1. `BentoPackingPanel` resize layout cycle (58–79 Avalonia `Layout cycle detected` warnings when resizing across dispositions) and `AvaloniaHeadlessUiTests.ResizeAndLayout` not pumping `Dispatcher.UIThread.RunJobs()`.
  2. Missing frameless window edge/corner resize hit-testing (`BeginResizeDrag`) on Linux X11/Wayland in `MainWindow.axaml.cs`.
  3. `LinuxSettingsStore.Load()` prematurely clamping 1440p/4K/multi-monitor coordinates to `1920×1080` before `MainWindow` reads live `Screens.All`.
  4. Windows-specific `"Scheduled elevated logon task enabled."` status text displayed on Linux in `SettingsViewModel.LaunchOnStartup`.
  5. `GitHubReleaseUpdateService.DownloadVerifyAndLaunchAsync` calling `TryDeleteFile(targetPath)` before closing `FileStream`, risking Windows file-lock retention on SHA-256 mismatch.
  6. Minor `README.md` / `CONTRIBUTING.md` triple-platform wording gaps.
- **Pass 2 (`PASSED`)**: Independently inspected all fixes and re-ran the full verification and packaging suite cleanly with zero warnings, zero errors, and zero Avalonia layout-cycle warnings.

### Observed Command Evidence
- **`bash scripts/verify-linux.sh`** — **exit `0`** (10s):
  - All 6 Linux projects (`Tessel.Core`, `Tessel.App.Shared`, `Tessel.Linux.Telemetry`, `Tessel.Linux.App`, `Tessel.Core.Tests`, `Tessel.Linux.Tests`) built with `-warnaserror`: **0 Warning(s), 0 Error(s)**.
  - `tests/Tessel.Core.Tests`: **363 passed, 0 failed, 0 skipped** (422 ms) — validates all shared `shared/design-tokens.json` and `shared/conformance-tests/*.json` vectors (including `linux-x64` / `linux-arm64` AppImage asset matching in `notifications-and-updates.json`), CBOR/wire framing, and TLS loopback.
  - `tests/Tessel.Linux.Tests`: **14 passed, 0 failed, 0 skipped** (1 s) — validates `Avalonia.Headless.XUnit` zero-scroll `BentoPackingPanel` & `MainWindow` across `LeftAnchored` (`1240×780`, 7 tiles), `TopAnchored` (`600×780`, 7 tiles), `HorizontalRibbon` (`1080×320`, 6 tiles), and `MiniStrip` (`240×320`, 6 tiles) with zero `Layout cycle` warnings and 100% slot coverage / zero overlap, all 8 frameless resize edges (`HitTestResizeEdge`), custom Skia controls, pressable `TESSEL` titlebar menu, live 4-theme × 5-accent switching, Command Palette, 6-tab Settings (including click-to-record shortcuts & Linux XDG autostart status wording), Device Selector (inline TOFU pairing & dimmed disconnect overlay), Process Picker & read-only Detail, multi-pane split-tree workflows, Close-to-Tray lifecycle, synthetic & live unprivileged `/proc`/`/sys` telemetry & PID-reuse protection, `LinuxSettingsStore` (atomic save + 4K/multi-monitor bound preservation), `LinuxCredentialStore` (AES-256-GCM `0600` fallback), `LinuxStartupRegistrationService`, `GitHubReleaseUpdateService` (SHA-256 verification + tampered download deletion after closing stream), `--mock-snapshot`, and `shared/design-tokens.json` Linux typography/theme parity.
  - `OPENSPEC_TELEMETRY=0 npx -y @fission-ai/openspec validate --all --strict`: **15 passed, 0 failed** (including `change/linux-desktop-host`).
  - Spec Process Gate: **PASSED**.
  - `scripts/verify-linux-agent.sh`: **5 passed, 0 failed** (`cargo test` with `-D warnings` + `cargo build --release` with `-D warnings`).
- **`dotnet build Tessel.sln -p:EnableWindowsTargeting=true -warnaserror --nologo`** — **exit `0`** (1.78s):
  - All **10 projects** (`Tessel.Core`, `Tessel.Windows.Telemetry`, `Tessel.App.Shared`, `Tessel.Linux.Telemetry`, `Tessel.Core.Tests`, `Tessel.Agent`, `Tessel.App`, `Tessel.Linux.App`, `Tessel.App.Tests`, `Tessel.Linux.Tests`) compiled cleanly with **0 Warning(s), 0 Error(s)**.
- **`bash scripts/package-linux.sh --arch x86_64 --output-dir /tmp/tessel-verify-pkg`** — **exit `0`** (cleaned up `/tmp/tessel-verify-pkg`):
  - `Tessel-v0.2.0-Linux-x86_64.tar.gz` (43M, non-empty self-contained archive with `Tessel`, `.desktop`, icons).
  - `Tessel-v0.2.0-Linux-x86_64.deb` (34M, `Architecture: amd64`, validated with `dpkg-deb --info` & `--contents`: `root/root` ownership, `/opt/tessel/Tessel` `0755`, `/usr/bin/tessel` symlink, `/usr/share/applications/tessel.desktop`, hicolor icons `16..256` PNG + scalable SVG).
  - `Tessel-v0.2.0-Linux-x86_64.AppImage` (40M / 41,654,776 bytes, mode `0755`, `ELF 64-bit LSB pie executable, x86-64, static-pie linked`).
  - Cross-arch check (`--arch aarch64`) also verified: `Tessel-v0.2.0-Linux-aarch64.{tar.gz,deb,AppImage}` (`Architecture: arm64`, `ELF 64-bit LSB pie executable, ARM aarch64, static-pie linked`, mode `0755`).
- **Swift / macOS Parity & CI/Release/Docs Audit**:
  - Audited `macos/Sources/TesselCore/ReleaseUpdateEvaluator.swift`, `macos/Tests/TesselCoreTests/SharedConformanceTests.swift`, `shared/design-tokens.json`, and `shared/conformance-tests/notifications-and-updates.json` confirming exact `linux-x64`/`linux-arm64` parity and zero Swift regression risk.
  - Audited `.github/workflows/ci.yml` (`linux-desktop-verify`) and `.github/workflows/release.yml` (`package-linux-desktop`, 14 unified `SHA256SUMS.txt` assets, untouched `glibc 2.31` `cargo-zigbuild` `package-linux-agent` build), plus `README.md`, `AGENTS.md`, `CONTRIBUTING.md`, `SECURITY.md`, `.github/ISSUE_TEMPLATE/`, and `.github/PULL_REQUEST_TEMPLATE.md`.

### Environment Constraints & Honest Coverage Boundaries (`docs/SPEC_PROCESS.md`)
- Verification ran on a **headless Linux `x86_64` host** without an active X11/Wayland compositor, Windows STA WPF runner, or Apple Silicon macOS runner:
  - **Live interactive Linux desktop UX** (compositor window drag/edge-resize, KDE/GNOME StatusNotifierItem tray icon interaction, desktop `notify-send` toast popup, and live `.AppImage` GUI execution) was not executed on a physical desktop compositor and remains a manual desktop verification check; all layout, resize hit-testing, modal, theme, live `/proc`/`/sys`, service, and packaging invariants passed automatically via `Avalonia.Headless.XUnit` and `scripts/package-linux.sh`.
  - **Windows STA WPF runtime tests** (`tests/Tessel.App.Tests` via `scripts/verify.ps1`) were verified via full 10-project cross-compilation (`-p:EnableWindowsTargeting=true -warnaserror`, 0 warnings / 0 errors) and code/diff audit; runtime STA execution is deferred to the `windows-latest` GitHub Actions CI runner.
  - **macOS Swift build & test execution** (`scripts/verify-macos.sh` / `scripts/package-macos.sh`) was verified via source/conformance parity audit; runtime Apple Silicon execution is deferred to the `macos-15` GitHub Actions CI runner.

---

## 3. Verification Rubric

- [x] **1. OpenSpec Strict Validation & Governance**: `openspec validate --all --strict` exits `0` (15/15 passed); 1 ADDED (`linux-platform`) and 5 MODIFIED (`cross-platform-conformance`, `app-settings`, `remote-protocol`, `testing-architecture`, `public-distribution`) specs preserve living requirements cleanly and follow `docs/SPEC_PROCESS.md`.
- [x] **2. Shared Truth Pack & Core/Swift Parity**: `shared/design-tokens.json` (`linuxUiFont`, `linuxMonoFont`) and `shared/conformance-tests/notifications-and-updates.json` (`linux-x64`, `linux-arm64` AppImage assets) pass 100% in `tests/Tessel.Core.Tests` (363/363) and `tests/Tessel.Linux.Tests` (14/14), and are mirrored cleanly in `macos/Sources/TesselCore/ReleaseUpdateEvaluator.swift`.
- [x] **3. Shared ViewModel Extraction & Windows Non-Regression**: `src/Tessel.App.Shared` cleanly hosts the 8 ViewModels and shared services without breaking `src/Tessel.App` or `tests/Tessel.App.Tests`; `dotnet build Tessel.sln -p:EnableWindowsTargeting=true -warnaserror` succeeds across all 10 projects with 0 warnings and 0 errors.
- [x] **4. Unprivileged Native Linux Telemetry (`src/Tessel.Linux.Telemetry`)**: Synthetic `/proc`/`/sys` fixture unit tests pass across CPU topology/loads/clocks, memory, disk I/O, network, `hwmon`, `thermal_zone`, `intel-rapl`, battery, DRM GPU + APU shared power, NPU detection, and `/proc/<pid>` with PID-reuse protection; live unprivileged host `/proc` smoke test passes cleanly with safe `null` degradation.
- [x] **5. Native Linux Avalonia UI Parity (`src/Tessel.Linux.App` & `tests/Tessel.Linux.Tests`)**: `Avalonia.Headless.XUnit` verifies zero-scroll, zero-layout-cycle `BentoPackingPanel` & `MainWindow` across `LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, and `MiniStrip` (`240×320`) with `6`/`7`-tile and custom subsets, 8-edge frameless resize hit-testing, custom Skia controls (`SparklineControl`, `CoreMatrixControl`, `CoreSpectrumControl`, `TesselLogoMark`), pressable top-left `TESSEL` dropdown menu, 4 themes × 5 accents live switching, Command Palette, 6-tab Settings modal (with click-to-record shortcuts & Linux XDG autostart status), Device Selector (mDNS/TOFU/Forget/Re-pair/SSH deploy), Process Picker & read-only Detail, multi-pane split workspace, `--mock-snapshot`, and Linux platform services (`LinuxSettingsStore`, `LinuxCredentialStore`, `LinuxStartupRegistrationService`, `GitHubReleaseUpdateService`).
- [x] **6. Verification Harness, Packaging (`.tar.gz`/`.deb`/`.AppImage`), CI/Release & Docs**: `bash scripts/verify-linux.sh` exits `0` (including `scripts/verify-linux-agent.sh` 5/5 and OpenSpec strict validation 15/15), `bash scripts/package-linux.sh` produces valid `.tar.gz`, `.deb` (`dpkg-deb --info`/`--contents`), and `.AppImage` artifacts for `x86_64` and `aarch64`, `.github/workflows/{ci,release}.yml` integrate Linux desktop verification and 14-asset `SHA256SUMS.txt` releases (preserving untouched `glibc 2.31` agent builds), and root docs reflect triple-platform desktop support.

---

## 4. Sign-Off History

| Stage | Date / Timestamp (UTC) | Role | Outcome | Notes |
|---|---|---|---|---|
| Spec Submission | 2026-12-30 | Product / Architecture Lead | Submitted | Created OpenSpec change `linux-desktop-host` for .NET 10 / Avalonia UI Linux desktop host, shared ViewModel extraction, native unprivileged Linux telemetry, headless test suite, `.tar.gz`/`.deb`/`.AppImage` packaging, and triple-platform CI/release workflows. |
| Independent Spec Review | 2026-12-30 | Independent Spec Reviewer (Stage 2 Reviewer Agent) | APPROVED | Verified strict OpenSpec validation (15/15 passed), Out-of-Scope clarity, `MUST`/`WHEN`/`THEN` testability, living-spec parity (zero unintended scenario drops across all 5 modified specs), `design.md` tradeoffs/constraints/4-tier test strategy, and Stage 1–5 gate tasks; recorded 6 non-blocking implementation notes. |
| Independent Verification | 2026-12-30T16:52Z | Independent QA / Verification Engineer (Stage 4 QA Agent) | PASSED | Pass 1 held for 5 concrete defects (`BentoPackingPanel` resize layout cycle + masked test, missing frameless edge resize, `LinuxSettingsStore` premature `1920×1080` clamp, Windows startup status text on Linux, open `FileStream` during tampered update deletion) + doc polish. Pass 2 verified all fixes cleanly: `scripts/verify-linux.sh` exit `0` (`Tessel.Core.Tests` 363/363, `Tessel.Linux.Tests` 14/14 with 0 layout cycles, OpenSpec 15/15, Rust agent 5/5), 10-project `Tessel.sln` cross-build (`-p:EnableWindowsTargeting=true -warnaserror`) 0 warnings/0 errors, `scripts/package-linux.sh` valid `x86_64` & `aarch64` `.tar.gz`/`.deb`/`.AppImage`, Swift/macOS parity & 14-asset CI/release/docs audit passed; recorded headless Linux / deferred Windows STA & macOS CI boundaries honestly. |
| Archive & Sync | 2026-12-30 | Product / Architecture Lead | ARCHIVED | Archived `linux-desktop-host` into `openspec/changes/archive/2026-12-30-linux-desktop-host`, merged 1 new (`linux-platform`) and 5 updated (`app-settings`, `cross-platform-conformance`, `public-distribution`, `remote-protocol`, `testing-architecture`) capability specs into `openspec/specs/`, and confirmed final verification checks exit `0`. |
