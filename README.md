<p align="center">
  <img src="src/Tessel.App/Assets/Tessel.svg" alt="Tessel logo" width="64" height="64" />
</p>

<h1 align="center">Tessel</h1>

<p align="center">
  <strong>Pure native hardware &amp; process monitor for Windows 10/11 and macOS 13+.</strong><br />
  Obsidian Telemetry design &bull; Silicon Die CPU heatmap &bull; Zero-scroll adaptive Bento grid &bull; Keyboard-first process palette
</p>

<p align="center">
  <a href="https://github.com/romand001/tessel/actions/workflows/ci.yml">
    <img src="https://github.com/romand001/tessel/actions/workflows/ci.yml/badge.svg" alt="Dual-Platform CI" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/license-MIT-38BDF8.svg" alt="MIT License" />
  </a>
  <img src="https://img.shields.io/badge/Windows-10%2F11%20x64-0E1014?logo=windows&logoColor=38BDF8" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/macOS-13%2B%20Apple%20Silicon-0E1014?logo=apple&logoColor=818CF8" alt="macOS 13+ Apple Silicon" />
</p>

<p align="center">
  <img src="docs/screenshots/dashboard-wide.png" alt="Tessel Obsidian Telemetry wide desktop dashboard" width="100%" />
</p>

---

## Highlights

- **100% Native, Zero Electron / WebView:** Built in **C# / WPF (.NET 10)** on Windows and **Swift / SwiftUI** on macOS, using lightweight vector sparklines and frozen brushes to keep idle overhead near ~1% CPU.
- **Zero-Scroll Adaptive Bento Packing:** A deterministic aspect-ratio-aware grid solver (`LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, `MiniStrip`) fills 100% of any window proportion with zero scrollbars or dead gaps—down to a `240×320` always-on-top side-monitor strip.
- **Silicon Die CPU Heatmap:** Per-core and per-thread utilization mapped along a monotonic linear-RGB luminance curve (deep slate → cyan → warm amber → hot coral) with `>= 4.5:1` WCAG contrast, instant **Physical / Logical** toggling, and adaptive hover tooltips (clock, per-core temperature, and SMU wattage when exposed).
- **Unified Thermals & Power + Dynamic NPU:** Package/die/SSD temperatures, CPU/GPU/System wattage (with `Shared (APU)` detection), fan RPMs, and battery status in one tile—plus an automatic 7th **NPU** tile whenever Windows NPU or Apple Neural Engine telemetry is active.
- **Keyboard-First Process Palette (`Ctrl+P` / `Cmd+P`):** Code-editor-style searchable Process Picker and read-only live Process Detail modal polled strictly on demand so the dashboard stays clean.
- **Offline & Transparent:** Zero analytics, zero update pings, read-only in v1, and strictly local JSON preference storage.

## Views

<table>
  <tr>
    <td width="50%" valign="top">
      <strong>Peak APU &amp; Active NPU (7-Tile Layout)</strong><br />
      <img src="docs/screenshots/dashboard-npu-load.png" alt="Tessel peak APU load with active NPU tile" />
    </td>
    <td width="50%" valign="top">
      <strong>Keyboard-First Process Picker (<code>Ctrl+P</code> / <code>Cmd+P</code>)</strong><br />
      <img src="docs/screenshots/process-picker.png" alt="Tessel Ctrl+P Process Picker overlay" />
    </td>
  </tr>
</table>

<details>
  <summary><strong>MiniStrip Side-Monitor Mode (&lt; 380px width)</strong></summary>
  <p align="center">
    <img src="docs/screenshots/ministrip.png" alt="Tessel narrow MiniStrip layout" width="310" />
  </p>
</details>

> Screenshots are rendered directly from the live WPF application using the deterministic fixtures in [`shared/mock-snapshots/`](shared/mock-snapshots/).

---

## Download & Install

Prebuilt binaries and `SHA256SUMS.txt` are published on **[GitHub Releases](https://github.com/romand001/tessel/releases/latest)**.

### Windows 10 / 11 (`x64`)

1. **Installer (Recommended):** Download `Tessel-v<version>-Windows-x64-Setup.exe` and run it.
   - Self-contained (no separate `.NET 10` runtime required).
   - Automatically checks for the signed **[PawnIO](https://pawnio.eu/)** kernel driver and offers to install it if missing.
2. **Portable ZIP:** Download `Tessel-v<version>-Windows-x64-Portable.zip`, extract, and run `Tessel.exe`.
   - **PawnIO for Portable users:** To read CPU/motherboard temperatures, package/core wattage, and fan RPMs, install PawnIO once via:
     ```powershell
     winget install --id namazso.PawnIO --exact
     ```
     or download it from [pawnio.eu](https://pawnio.eu/). Without PawnIO, Tessel still runs normally and displays unavailable sensors as `—`.

> **Elevation & Security:** `Tessel.exe` requests Administrator elevation (`requireAdministrator`) on launch so `LibreHardwareMonitorLib` can query hardware sensors through the signed **PawnIO** driver (never `WinRing0`). Because GitHub Release binaries are not yet Authenticode-signed, Windows SmartScreen may prompt on first launch; verify `SHA256SUMS.txt` before running (see [SECURITY.md](SECURITY.md)).

### macOS 13+ (`Apple Silicon`)

1. Download `Tessel-v<version>-macOS-arm64.dmg` (drag **Tessel.app** to **Applications**) or `Tessel-v<version>-macOS-arm64.zip`.
2. Runs completely **unprivileged** — no `sudo`, no root helper daemon, and no kernel extensions.

> **macOS Gatekeeper Note:** Release bundles use ad-hoc signing (`codesign --sign -`). If macOS warns that `Tessel.app` is from an unidentified developer or damaged after downloading from a browser, verify `SHA256SUMS.txt` and clear the download quarantine attribute:
> ```bash
> xattr -cr /Applications/Tessel.app
> ```

---

## Keyboard Shortcuts

| Action | Windows | macOS |
| --- | --- | --- |
| Open / focus Process Picker | `Ctrl+P` | `Cmd+P` |
| Cycle Process Picker sort column | `Alt+Left` / `Alt+Right` | `Option+Left` / `Option+Right` |
| Select process row | `Up` / `Down` | `Up` / `Down` |
| Open read-only Process Detail modal | `Enter` | `Enter` |
| Close active modal | `Esc` or `Ctrl+W` | `Esc` or `Cmd+W` |
| Toggle Always-on-Top pin | `Ctrl+T` | `Cmd+T` |

---

## Hardware Compatibility & Known Limitations

Tessel degrades any missing or unsupported sensor cleanly to `—` without crashing. Current support and known gaps:

| Platform / Area | Current Support | Notes & Known Limitations |
| --- | --- | --- |
| **Windows CPU** | AMD Ryzen (including Ryzen AI / Strix Point) & Intel Core aggregate + per-core/thread load, clocks, temp, wattage | Requires Administrator + signed PawnIO for MSR/SMU temps & power. CPUs with >64 logical threads (multi-group Threadripper/EPYC/Xeon) and asymmetric Intel Hybrid core-to-thread grouping currently use simplified thread distribution. |
| **Windows GPU** | NVIDIA, AMD Radeon (discrete & integrated APU `Shared (APU)`), Intel UHD / Iris / Arc | Selects a single primary GPU automatically. On systems where LibreHardwareMonitor lacks GPU support, fallback metrics come from Windows GPU Engine / Adapter Memory counters. |
| **Windows Storage & Network** | PhysicalDisk read/write throughput, active %, NVMe/SMART temps, active NIC with hysteresis | **Known gap:** Storage and GPU PDH performance counters currently use English counter names, which may read `0 B/s` on non-English Windows display languages. |
| **Windows NPU** | Dynamic DXCore + Windows NPU / GPU Engine counter detection | Tile appears automatically only when live NPU counters are exposed. |
| **Windows Architecture** | `win-x64` (`Tessel-Setup.exe` and `Tessel-Portable.zip`) | `win-arm64` packaging is not yet provided. |
| **macOS Apple Silicon** | Unprivileged per-core E/P load, Activity Monitor-aligned memory, GPU utilization & unified memory, storage/network I/O, battery wattage, `AppleSMC` fans/power, `IOHID` temps, `IOReport` CPU/GPU/ANE energy | Prebuilt releases target `arm64` (Apple Silicon). Live Apple Silicon CPU/GPU clock MHz is not yet read from `IOReport` DVFS states and displays `—`. |
| **macOS Intel** | Can be built from source with Swift 5.9+ | Not included in prebuilt `arm64` releases yet; SMC CPU/GPU wattage keys (`PCPC`/`PCPG`) are not yet read. |

Seeing `—` for sensors on your hardware? Please file a **[Hardware Compatibility Report](https://github.com/romand001/tessel/issues/new?template=hardware_compatibility.yml)**!

---

## Building from Source

### Windows (PowerShell)

**Prerequisites:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Node.js 22+](https://nodejs.org/) (for OpenSpec validation).

```powershell
# Run full verification suite (build -warnaserror, unit/STA tests, OpenSpec validation)
powershell -ExecutionPolicy Bypass -File scripts/verify.ps1

# Run live elevated app
dotnet run --project src/Tessel.App

# Run sensor-free mock mode with a shared fixture (nominal-desktop, peak-npu-load, missing-sensors, apple-silicon-unified)
dotnet run --project src/Tessel.App -- --mock-snapshot peak-npu-load

# Package Tessel-Setup.exe and Tessel-Portable.zip into dist/
powershell -ExecutionPolicy Bypass -File scripts/package.ps1
```

### macOS (Terminal)

**Prerequisites:** macOS 13+ with Xcode Command Line Tools (`swift` 5.9+).

```bash
# Run full macOS verification suite (build + Core/Conformance/App smoke tests)
bash scripts/verify-macos.sh

# Run live unprivileged app
swift run --package-path macos Tessel

# Run sensor-free mock mode with a shared fixture
swift run --package-path macos Tessel --mock-snapshot peak-npu-load

# Package Tessel.app, Tessel-macOS.zip, and Tessel-macOS.dmg into dist-macos/
bash scripts/package-macos.sh --output-dir dist-macos
```

---

## Architecture

```text
tessel/
├── src/
│   ├── Tessel.Core/              # Pure C# domain logic (.NET 10, zero UI/Win32 deps)
│   └── Tessel.App/               # Native Windows WPF UI + Win32/DXCore/LHM providers
├── tests/
│   ├── Tessel.Core.Tests/        # Headless domain + shared conformance xUnit suite
│   └── Tessel.App.Tests/         # Non-elevated STA WPF, ViewModel, settings & smoke tests
├── macos/
│   ├── Sources/CTesselSensors/   # Unprivileged C/Obj-C Mach/sysctl/IOKit/SMC/IOReport bridge
│   ├── Sources/TesselCore/       # Pure Swift domain mirror of Tessel.Core
│   ├── Sources/TesselAppKit/     # Native SwiftUI/AppKit views, ViewModels & providers
│   ├── Sources/TesselApp/        # macOS executable entry point (--mock-snapshot supported)
│   └── Tests/                    # Swift Core conformance + App smoke tests
├── shared/
│   ├── design-tokens.json        # Canonical Obsidian Telemetry colors & thresholds
│   ├── conformance-tests/*.json  # Golden test vectors enforced on both C# and Swift
│   └── mock-snapshots/*.json     # Deterministic cross-platform visual test fixtures
├── packaging/                    # Inno Setup installer script (Tessel.iss)
├── scripts/                      # verify.ps1, package.ps1, verify-macos.sh, package-macos.sh
└── openspec/                     # Living capability specifications & change history
```

---

## Contributing, Security & License

- **Contributing:** See [CONTRIBUTING.md](CONTRIBUTING.md) for local verification commands, cross-platform parity rules, and the [OpenSpec governance workflow](docs/SPEC_PROCESS.md).
- **Security:** See [SECURITY.md](SECURITY.md) for vulnerability reporting, PawnIO & privilege details, and `SHA256SUMS.txt` verification.
- **Changelog:** See [CHANGELOG.md](CHANGELOG.md).
- **License:** Released under the [MIT License](LICENSE). Third-party Windows hardware sensor support uses [`LibreHardwareMonitorLib`](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0).
