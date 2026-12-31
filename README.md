<p align="center">
  <img src="src/Tessel.App/Assets/Tessel.svg" alt="Tessel logo" width="68" height="68" />
</p>

<h1 align="center">Tessel</h1>

<p align="center">
  <strong>Pure native multi-machine hardware &amp; process monitor built for agentic development, CI runners, and remote dev fleets.</strong><br />
  Monitor your workstation alongside remote Linux, macOS, and Windows machines in one zero-scroll tiling workspace.
</p>

<p align="center">
  <a href="https://github.com/romand001/tessel/actions/workflows/ci.yml">
    <img src="https://github.com/romand001/tessel/actions/workflows/ci.yml/badge.svg" alt="Triple-Platform CI" />
  </a>
  <a href="https://github.com/romand001/tessel/releases/latest">
    <img src="https://img.shields.io/github/v/release/romand001/tessel?color=38BDF8&label=release" alt="Latest Release" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/license-MIT-38BDF8.svg" alt="MIT License" />
  </a>
  <img src="https://img.shields.io/badge/Desktop-Windows%2010%2F11%20%7C%20macOS%2013%2B%20%7C%20Linux-0E1014?logo=linux&logoColor=38BDF8" alt="Desktop: Windows 10/11, macOS 13+, and Linux" />
  <img src="https://img.shields.io/badge/Headless%20Agent-Linux%20(Rust)%20%7C%20macOS%20%7C%20Windows-0E1014?logo=rust&logoColor=818CF8" alt="Headless Agent: Linux, macOS, Windows" />
</p>

<p align="center">
  <img src="docs/screenshots/multi-pane-workspace.png" alt="Tessel multi-pane tiling workspace monitoring a local workstation alongside a remote Linux CI/agent box and an Apple Silicon macOS ML node" width="100%" />
  <br />
  <sub><em>Live 3-machine fleet view: Local Workstation + remote Linux build/agent node (1 ms) + remote Apple Silicon ML node (3 ms) — zero scrollbars, slim 22px pane headers, active focus border.</em></sub>
</p>

---

## Why Tessel?

When you run autonomous coding agents, parallel test suites, CI pipelines, Docker stacks, or local GPU/NPU inference across multiple machines, you need an at-a-glance flight deck—not four SSH tabs running `htop` or a bloated Electron dashboard eating a gigabyte of RAM.

**Tessel** is built specifically for **agentic development workflows**:

- **Watch every machine side-by-side:** Open your local workstation alongside remote Linux build servers, Mac mini/Studio CI nodes, and Windows GPU rigs in a VS Code / tiling-WM binary split-tree workspace (`Ctrl+N` / `Cmd+N`).
- **One-click SSH fleet deployment:** Tessel automatically discovers hosts from `~/.ssh/config`, multi-NIC mDNS (`_tessel._tcp` & `_ssh._tcp`), and on-demand LAN scans—and can push-install or update `tessel-agent` over OpenSSH with `SHA256SUMS.txt` verification in a single click.
- **Spot bottlenecks in one glance:** Instantly see when an agent swarm is pegging all cores, stalling on a single thread, leaking memory, saturating NVMe/network I/O, or thermally throttling—with zero scrollbars or hidden tabs.
- **Inspect remote processes on demand:** Focus any local or remote pane and press `Ctrl+P` / `Cmd+P` to filter running processes (`claude`, `codex`, `cargo`, `dotnet`, `node`, `python`, `docker`, etc.) and inspect a live read-only detail view.
- **Instant startup & near-zero overhead everywhere:** Native **C# / WPF (.NET 10)** on Windows (unprivileged `asInvoker`, zero UAC prompts), native **Swift / SwiftUI** on macOS, native **C# / Avalonia UI (.NET 10)** on Linux (X11 & Wayland), and lightweight **Rust / Swift / C#** headless agents that drop to **~0% idle CPU** when no viewer is connected.

```mermaid
flowchart LR
    subgraph Desk["Your Workstation (Windows / macOS / Linux)"]
        UI["Tessel Desktop App<br/>Multi-Pane Split Workspace<br/>Obsidian Telemetry UI"]
    end

    subgraph Fleet["Remote Agent & CI Fleet (LAN / Tailscale / VPN)"]
        L["Linux Build / Agent Box<br/>tessel-agent (Rust)"]
        M["macOS CI / ML Node<br/>tessel-agent (Swift)"]
        W["Windows GPU / Test Rig<br/>tessel-agent (C#)"]
    end

    UI <== "tessel-wire/1<br/>TLS 1.3 + CBOR + TOFU Pin" ==> L
    UI <== "tessel-wire/1<br/>TLS 1.3 + CBOR + TOFU Pin" ==> M
    UI <== "tessel-wire/1<br/>TLS 1.3 + CBOR + TOFU Pin" ==> W
```

---

## Feature Tour

### Visual Showcase

<table>
  <tr>
    <td width="50%" valign="top">
      <strong>Device Selector &amp; One-Click SSH Deploy (<code>Ctrl+N</code> / <code>Cmd+N</code>)</strong><br />
      <sub>Combines Local, paired remote agents, mDNS LAN discoveries, and <code>~/.ssh/config</code> hosts—with inline TLS 1.3 TOFU pairing, one-click SSH agent install/update, and on-demand <strong>Scan LAN</strong>.</sub><br /><br />
      <img src="docs/screenshots/device-selector.png" alt="Tessel Ctrl+N Device Selector showing paired remote agents, mDNS discovery, and ~/.ssh/config one-click SSH deploy" />
    </td>
    <td width="50%" valign="top">
      <strong>Focused-Pane Process Palette (<code>Ctrl+P</code> / <code>Cmd+P</code>)</strong><br />
      <sub>Code-editor-style live process filter scoped to whichever local or remote machine pane is currently focused—polled strictly on demand so agents stay lightweight.</sub><br /><br />
      <img src="docs/screenshots/process-picker.png" alt="Tessel Ctrl+P Process Picker overlay" />
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <strong>Fuzzy Command Palette (<code>Ctrl+K</code> / <code>Cmd+K</code>)</strong><br />
      <sub>Jump to any workspace split action, theme, cadence, or setting from the keyboard—plus a pressable <code>TESSEL</code> titlebar menu for mouse access.</sub><br /><br />
      <img src="docs/screenshots/command-palette.png" alt="Tessel Ctrl+K Command Palette with fuzzy search and keyboard shortcut badges" />
    </td>
    <td width="50%" valign="top">
      <strong>6-Tab Settings &amp; Live Theming (<code>Ctrl+,</code> / <code>Cmd+,</code>)</strong><br />
      <sub>4 built-in themes (Obsidian Dark, Midnight Slate, Daylight Light, High Contrast), 5 accent colors, UI scaling, tile visibility, alerts, customizable shortcuts, and update checker.</sub><br /><br />
      <img src="docs/screenshots/settings-appearance.png" alt="Tessel Ctrl+, Settings modal on Appearance tab showing themes, accents, UI scale, and modern pill toggles" />
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <strong>Single-Machine Zero-Chrome Desktop View</strong><br />
      <sub>When monitoring only your local machine, pane headers disappear completely—giving 100% of the canvas to the Silicon Die CPU heatmap, GPU, Memory, Thermals &amp; Power, Storage, and Network.</sub><br /><br />
      <img src="docs/screenshots/dashboard-wide.png" alt="Tessel Obsidian Telemetry single-machine wide desktop dashboard" />
    </td>
    <td width="50%" valign="top">
      <strong>Peak APU Load &amp; Dynamic NPU (7-Tile Layout)</strong><br />
      <sub>Detects shared APU package power, SSD thermals, and automatically surfaces the 7th <strong>NPU</strong> tile whenever Windows NPU, Apple Neural Engine, or Linux Intel VPU / AMD XDNA telemetry is active.</sub><br /><br />
      <img src="docs/screenshots/dashboard-npu-load.png" alt="Tessel peak APU load with active NPU tile" />
    </td>
  </tr>
</table>

<details>
  <summary><strong>Always-on-Top MiniStrip Side-Monitor Mode (&lt; 380px width, down to 240&times;320)</strong> — click to expand</summary>
  <p align="center">
    <br />
    <sub>Park Tessel vertically on a side display (<code>Ctrl+T</code> / <code>Cmd+T</code>) while coding or supervising long-running agent runs.</sub><br /><br />
    <img src="docs/screenshots/ministrip.png" alt="Tessel narrow MiniStrip layout" width="310" />
  </p>
</details>

> All screenshots are rendered directly from the live native WPF and Avalonia applications using deterministic fixtures in [`shared/mock-snapshots/`](shared/mock-snapshots/).

### Core Capabilities

- **Multi-Pane Split-Tree Workspace (`PaneWorkspaceEngine`):**
  - Open any local or remote machine from `Ctrl+N` / `Cmd+N`; Tessel automatically splits the focused pane along its longer axis (or press `Shift+Enter` to invert the split direction).
  - Navigate (`Alt+Arrows`), structurally reorganize splits (`Alt+Shift+Arrows`), resize (`Alt+=` / `Alt+-` or drag splitters), maximize a single machine (`Ctrl+E` / `Cmd+E` while background panes keep recording sparklines), and close panes (`Ctrl+W` / `Cmd+W`).
  - **Zero-Chrome Single-Machine Mode:** When only your local machine is open, pane headers disappear completely. With multiple panes or any remote machine, each pane gets a slim `22px` Obsidian header showing hostname, OS tag, connection status/latency, and active focus border.
  - **Resilient Auto-Reconnect:** If a remote CI box reboots mid-run, its pane stays in place with dimmed last-known readings, a `RECONNECTING` badge, and exponential-backoff reconnection—resuming live telemetry automatically when it comes back online.
- **Layered Discovery & One-Click SSH Agent Deployment:**
  - Automatically merges **`~/.ssh/config` host aliases**, multi-NIC mDNS (`_tessel._tcp`, `_ssh._tcp`, `_sftp-ssh._tcp`, `_workstation._tcp`), and on-demand **Scan LAN** probing.
  - Click **Install** (or **Update** when a newer SemVer release is available) on any SSH host to push-install/upgrade `tessel-agent` remotely with `SHA256SUMS.txt` verification, firewall checks, and automatic pairing.
- **Secure Headless `tessel-agent` & `tessel-wire/1` Protocol:**
  - **Native per OS:** Rust on Linux (`/proc`, `/sys`, `hwmon`, runtime `dlopen` NVIDIA NVML + per-PID GPU, AMD/Intel DRM, multi-socket RAPL/`amd_energy`, Raspberry Pi thermal zones, Intel/AMD NPU), Swift on macOS (unprivileged `Mach`, `sysctl`, `IOKit`, `AppleSMC`, `IOReport`, `IOHID`), and C# on Windows (`PawnIO`/LHM, WMI, PDH).
  - **Demand-Driven & Strictly Read-Only:** Agents suspend hardware polling when zero viewers are connected and only sample processes while a Process Picker/Detail modal is open. No remote kill, shell, or mutation endpoints exist.
  - **TLS 1.3 + SHA-256 TOFU Pinning:** Every agent generates a self-signed TLS identity and random pairing token on first boot. Tessel pins the agent's leaf certificate SHA-256 fingerprint on first connect, authenticates via constant-time token verification with per-IP auth throttling, and stores tokens in **Windows DPAPI**, **macOS Keychain**, or **Linux FreeDesktop Secret Service** (`0600` AES-256-GCM fallback) — never plaintext JSON.
- **Silicon Die CPU Heatmap & Adaptive Bento Packing:**
  - Per-core and per-thread utilization mapped along a monotonic linear-RGB luminance ramp (deep slate &rarr; cyan &rarr; amber &rarr; hot coral) with `>= 4.5:1` WCAG text contrast, instant **Physical / Logical** toggling, and hover tooltips for clock, per-core temperature, and SMU wattage.
  - Zero-scroll `BentoGridPackingSolver` (`LeftAnchored`, `TopAnchored`, `HorizontalRibbon`, `MiniStrip`) with `Full` / `Compact` / `Micro` inside-tile density tiers down to `240×320`.
- **Command Palette, 6-Tab Settings & Full Customization:**
  - Fuzzy **Command Palette (`Ctrl+K` / `Cmd+K`)** and pressable **`TESSEL` menu** for instant access to every action.
  - **6-Tab Settings (`Ctrl+,` / `Cmd+,`):** **General** (startup, minimize/close-to-tray, cadence, Windows Sensor Service status), **Appearance** (4 themes, 5 accents, 90%/100%/110% UI scale, sparkline/glow toggles), **Telemetry** (°C/°F, Mbps/MB/s, history window, thermal/load thresholds, tile visibility chips), **Notifications** (thermal, disconnect, and update alerts with cooldowns), **Shortcuts** (rebind any shortcut with conflict detection), and **Updates & About** (in-app GitHub Release checker).
- **100% Native Performance & Shared Cross-Platform Truth Pack:**
  - Zero Electron, zero WebView, zero analytics or usage tracking.
  - Shared design tokens ([`shared/design-tokens.json`](shared/design-tokens.json)) and 15 golden conformance suites ([`shared/conformance-tests/`](shared/conformance-tests/)) enforce byte-identical CBOR wire frames, grid packing, theme palettes, discovery parsing, and shortcut behavior across C#, Swift, and Rust.

---

## Download & Install (Desktop App)

Prebuilt desktop installers, standalone `tessel-agent` archives, and `SHA256SUMS.txt` are published on **[GitHub Releases](https://github.com/romand001/tessel/releases/latest)**.

### Windows 10 / 11 (`x64`)

1. **Installer (Recommended):** Download `Tessel-v<version>-Windows-x64-Setup.exe` (~6.5 MB) and run it.
   - Lean framework-dependent bundle (automatically installs the `.NET 10 Desktop Runtime` via `winget` if missing).
   - Installs the optional zero-idle **`TesselSensorService`** local Windows Service and offers to install the signed **[PawnIO](https://pawnio.eu/)** kernel driver so Tessel launches **completely unprivileged (`asInvoker`, zero UAC prompts)** with instant CPU/GPU/SSD temperatures, wattage, and fan speeds.
   - Supports per-user single-instance instant wake (`<= 50 ms`) when reopened from Start/tray.
2. **Portable ZIP:** Download `Tessel-v<version>-Windows-x64-Portable.zip`, extract, and run `Tessel.exe`.
   - Self-contained (no `.NET 10` runtime required) and runs unprivileged out of the box.
   - To enable full MSR/SMU temperatures, package/core wattage, and fan RPMs in portable mode, install PawnIO (`winget install --id namazso.PawnIO --exact`) and enable `TesselSensorService` from `Settings → General` (or run elevated). Without PawnIO, unavailable sensors degrade cleanly to `—`.

> **SmartScreen Note:** Because GitHub Release binaries are not yet Authenticode-signed, Windows SmartScreen may prompt on first launch; verify `SHA256SUMS.txt` before running (see [SECURITY.md](SECURITY.md)).

### macOS 13+ (`Apple Silicon`)

1. Download `Tessel-v<version>-macOS-arm64.dmg` (drag **Tessel.app** to **Applications**) or `Tessel-v<version>-macOS-arm64.zip`.
2. Runs completely **unprivileged** — no `sudo`, no root helper daemon, and no kernel extensions.

> **macOS Gatekeeper Note:** Release bundles use ad-hoc signing (`codesign --sign -`). If macOS warns that `Tessel.app` is from an unidentified developer or damaged after downloading from a browser, verify `SHA256SUMS.txt` and clear the download quarantine attribute:
> ```bash
> xattr -cr /Applications/Tessel.app
> ```

### Linux (`x86_64` & `aarch64`, X11 & Wayland)

1. **AppImage (Portable, Recommended):** Download `Tessel-v<version>-Linux-x86_64.AppImage` (or `aarch64`), verify `SHA256SUMS.txt`, and run:
   ```bash
   chmod +x Tessel-v<version>-Linux-x86_64.AppImage
   ./Tessel-v<version>-Linux-x86_64.AppImage
   ```
2. **Debian / Ubuntu (`.deb`):** Download `Tessel-v<version>-Linux-x86_64.deb` (or `aarch64`) and install:
   ```bash
   sudo apt install ./Tessel-v<version>-Linux-x86_64.deb
   ```
3. **Portable Tarball (`.tar.gz`):** Extract `Tessel-v<version>-Linux-x86_64.tar.gz` and run `./Tessel`.

> **Unprivileged Native Linux Telemetry:** Tessel for Linux runs completely **unprivileged** — no `sudo` or kernel modules required. It reads `/proc`, `/sys` (`cpufreq`, `hwmon`, `thermal_zone`, `powercap/intel-rapl`, `power_supply`, `drm`, `accel`), and dynamically loads NVIDIA NVML (`libnvidia-ml.so.1`) at runtime when installed. Settings persist in `~/.config/tessel/settings.json` (`$XDG_CONFIG_HOME/tessel/settings.json`), and remote pairing tokens use FreeDesktop Secret Service (`secret-tool`) with an AES-256-GCM `0600` encrypted fallback.

---

## Monitoring Remote Machines (`tessel-agent`)

You have **three** easy ways to deploy `tessel-agent` on remote Linux, macOS, or Windows machines (default TCP port `7483`, TLS 1.3):

### Option A — One-Click SSH Deploy from Inside Tessel (Fastest)

1. Press **`Ctrl+N`** (Windows / Linux) or **`Cmd+N`** (macOS) to open the **Device Selector**.
2. Pick any machine discovered via **`~/.ssh/config`**, LAN mDNS (`_ssh._tcp`), or **Scan LAN** (or type `user@host` directly).
3. Click **Install** — Tessel downloads the matching prebuilt release archive, verifies `SHA256SUMS.txt`, configures the OS service (`systemd` / `launchd` / Windows Scheduled Task), checks firewall reachability, and pairs the machine over TLS 1.3 automatically.

### Option B — Prebuilt Standalone Agent Binaries (No Compiler Needed)

Download the prebuilt `tessel-agent` archive directly from **[GitHub Releases](https://github.com/romand001/tessel/releases/latest)**:
- **Linux (`x86_64` / `aarch64`, glibc 2.31+):** `tessel-agent-v<version>-Linux-x86_64.tar.gz` / `tessel-agent-v<version>-Linux-aarch64.tar.gz`
- **macOS (`Apple Silicon`):** `tessel-agent-v<version>-macOS-arm64.tar.gz`
- **Windows (`x64`):** `tessel-agent-v<version>-Windows-x64.zip`

```bash
# Run directly on any remote Linux CI/cloud box (prints SHA-256 fingerprint & pairing token on first run)
tar -xzf tessel-agent-v<version>-Linux-x86_64.tar.gz
./tessel-agent --bind 0.0.0.0 --port 7483

# Print existing TLS SHA-256 fingerprint & pairing token at any time
./tessel-agent status
```

### Option C — Build & Install as an OS Service from Source

| Remote OS | Build & Install Service | Notes |
| --- | --- | --- |
| **Linux** (`systemd`, Rust) | `bash scripts/install-linux-agent.sh` | Builds release binary, installs hardened `tessel-agent.service` running as unprivileged `tessel-agent` user, and prints your SHA-256 fingerprint & token. |
| **macOS** (`launchd`, Swift) | `bash scripts/install-macos-agent.sh` | Builds release binary, installs unprivileged `com.tessel.agent.plist` LaunchAgent, and prints your SHA-256 fingerprint & token. |
| **Windows** (Scheduled Task, C#) | `powershell -ExecutionPolicy Bypass -File packaging/windows/install-agent.ps1` | Publishes self-contained `tessel-agent.exe`, registers elevated startup task `TesselHeadlessAgent`, and prints your SHA-256 fingerprint & token. |

Supported CLI flags & environment overrides on all three platforms:
- `--bind <ip>` (default `0.0.0.0`), `--port <port>` (`TESSEL_AGENT_PORT`, default `7483`)
- `--token <token>` (`TESSEL_AGENT_TOKEN`), `--config-dir <path>` (`TESSEL_AGENT_CONFIG_DIR`)
- `--no-mdns` (disable LAN `_tessel._tcp` mDNS announcements, e.g., for Tailscale-only hosts)

---

## Keyboard Shortcuts

Every shortcut below can be customized in **`Settings → Shortcuts`** (`Ctrl+,` / `Cmd+,`):

### Navigation, Workspace & Multi-Pane Controls

| Action | Windows / Linux | macOS |
| --- | --- | --- |
| Open Command Palette | `Ctrl+K` | `Cmd+K` |
| Open Settings (6 tabs) | `Ctrl+,` | `Cmd+,` |
| Open Device Selector (connect / split / SSH deploy) | `Ctrl+N` | `Cmd+N` |
| Open / split selected device (flip split axis) | `Enter` (`Shift+Enter`) | `Enter` (`Shift+Enter`) |
| Move focus between panes | `Alt+Arrow` | `Option+Arrow` |
| Structurally move / re-split focused pane | `Alt+Shift+Arrow` | `Option+Shift+Arrow` |
| Resize focused pane split ratio (`[15%, 85%]`) | `Alt+=` / `Alt+-` | `Option+=` / `Option+-` |
| Maximize / restore focused pane | `Ctrl+E` | `Cmd+E` |
| Close active modal, or close focused pane | `Ctrl+W` | `Cmd+W` |
| Toggle Always-on-Top pin | `Ctrl+T` | `Cmd+T` |

### Process Palette (Scoped to Focused Pane)

| Action | Windows / Linux | macOS |
| --- | --- | --- |
| Open / focus Process Picker | `Ctrl+P` | `Cmd+P` |
| Cycle Process Picker sort column | `Alt+Left` / `Alt+Right` | `Option+Left` / `Option+Right` |
| Select process row | `Up` / `Down` | `Up` / `Down` |
| Open read-only Process Detail modal | `Enter` | `Enter` |
| Close active modal | `Esc` or `Ctrl+W` | `Esc` or `Cmd+W` |

---

## Hardware Compatibility & Known Limitations

Tessel degrades any missing or unsupported sensor cleanly to `—` without crashing. Current support and known gaps:

| Platform / Area | Current Support | Notes & Known Limitations |
| --- | --- | --- |
| **Windows Desktop & Agent (`x64`)** | AMD Ryzen (including Ryzen AI / Strix Point) & Intel Core aggregate + per-core/thread load, clocks, temp, wattage; NVIDIA / AMD (`Shared (APU)`) / Intel GPU; dynamic DXCore NPU; storage & network I/O | Desktop launches unprivileged (`asInvoker`) using the optional `TesselSensorService` local Named Pipe + signed PawnIO for MSR/SMU temps & power (degrades cleanly to `—` if not installed). CPUs with >64 logical threads and asymmetric Intel Hybrid core grouping use simplified thread distribution. Storage/GPU PDH counters currently use English counter names (may read `0 B/s` on non-English Windows locales). `win-arm64` packaging is not yet provided. |
| **macOS Desktop & Agent (`Apple Silicon`)** | Unprivileged per-core E/P load, Activity Monitor-aligned memory, GPU utilization & unified memory, storage/network I/O, battery wattage, `AppleSMC` fans/power, `IOHID` temps, `IOReport` CPU/GPU/ANE energy | Prebuilt releases target `arm64` (Apple Silicon). Live Apple Silicon CPU/GPU clock MHz from `IOReport` DVFS states is not yet implemented (`—`). Intel Macs can build from source, though SMC CPU/GPU wattage keys (`PCPC`/`PCPG`) are not yet read. |
| **Linux Desktop Host & Headless Agent (`x86_64` / `aarch64`)** | Unprivileged `/proc` & `/sys` CPU topology/per-core loads/clocks, memory, disk I/O & active %, active NIC & link speed, `hwmon` & `thermal_zone` (incl. Raspberry Pi) temperatures & fans, Intel/AMD multi-socket RAPL & `amd_energy` power, battery, NVIDIA GPUs via runtime `dlopen` `libnvidia-ml.so.1` (including per-PID GPU %), AMD/Intel DRM sysfs GPUs (including shared APU power), Intel VPU / AMD XDNA NPU (`/sys/class/accel`), and on-demand `/proc` processes | Desktop host supports X11 and Wayland (note: strict Wayland compositors may restrict programmatic window coordinates or global Always-on-Top). Virtualized/cloud VMs without `hwmon`/RAPL/GPUs expose available CPU/RAM/Disk/Net/Process telemetry and degrade missing hardware sensors cleanly to `—`. |

Seeing `—` for sensors on your hardware? Please file a **[Hardware Compatibility Report](https://github.com/romand001/tessel/issues/new?template=hardware_compatibility.yml)**!

---

## Building from Source

### Windows (PowerShell)

**Prerequisites:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Node.js 22+](https://nodejs.org/) (for OpenSpec validation).

```powershell
# Run full verification suite (build -warnaserror, Core/App/Remote tests, OpenSpec validation, version parity)
powershell -ExecutionPolicy Bypass -File scripts/verify.ps1

# Run live desktop app (unprivileged; connects to TesselSensorService if installed)
dotnet run --project src/Tessel.App

# Run sensor-free mock mode with a shared fixture (nominal-desktop, peak-npu-load, missing-sensors, apple-silicon-unified)
dotnet run --project src/Tessel.App -- --mock-snapshot peak-npu-load

# Run Windows headless agent locally
dotnet run --project src/Tessel.Agent -- --port 7483

# Package Tessel-Setup.exe and Tessel-Portable.zip into dist/
powershell -ExecutionPolicy Bypass -File scripts/package.ps1
```

### macOS (Terminal)

**Prerequisites:** macOS 13+ with Xcode Command Line Tools (`swift` 5.9+).

```bash
# Run full macOS verification suite (Swift build + Core/Conformance/TLS loopback/App smoke tests)
bash scripts/verify-macos.sh

# Run live unprivileged desktop app
swift run --package-path macos Tessel

# Run sensor-free mock mode with a shared fixture
swift run --package-path macos Tessel --mock-snapshot peak-npu-load

# Run macOS headless agent locally
swift run --package-path macos tessel-agent --port 7483

# Package Tessel.app, Tessel-macOS.zip, and Tessel-macOS.dmg into dist-macos/
bash scripts/package-macos.sh --output-dir dist-macos
```

### Linux Desktop Host & Headless Agent (Terminal)

**Prerequisites:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (Desktop Host), [Node.js 22+](https://nodejs.org/) (OpenSpec validation), and Rust toolchain (`rustc` / `cargo`, edition 2021, for Headless Agent).

```bash
# Run full Linux verification suite (Desktop build -warnaserror, Core + Avalonia Headless UI + /proc tests, OpenSpec, and Rust agent)
bash scripts/verify-linux.sh

# Run live unprivileged Linux desktop host
dotnet run --project src/Tessel.Linux.App

# Run sensor-free mock mode with a shared fixture
dotnet run --project src/Tessel.Linux.App -- --mock-snapshot peak-npu-load

# Package Linux .tar.gz, .deb, and .AppImage into dist-linux/
bash scripts/package-linux.sh --arch x86_64 --output-dir dist-linux

# Run Rust headless agent verification only
bash scripts/verify-linux-agent.sh

# Build optimized Rust headless agent binary
cargo build --manifest-path agent/linux/Cargo.toml --release
```

---

## Architecture

```text
tessel/
├── src/
│   ├── Tessel.Core/               # Pure C# domain logic, Bento packing, PaneWorkspaceEngine, CBOR & tessel-wire/1
│   ├── Tessel.App.Shared/         # Shared pure-C# MVVM ViewModels & services reused by Windows and Linux hosts
│   ├── Tessel.Windows.Telemetry/  # Shared Windows PawnIO/LHM, Named Pipe, WMI, PDH & process telemetry providers
│   ├── Tessel.App/                # Native Windows WPF multi-pane desktop UI (unprivileged asInvoker)
│   ├── Tessel.SensorService/      # Local zero-idle Windows Named Pipe sensor service for PawnIO hardware access
│   ├── Tessel.Agent/              # Native Windows headless tessel-agent daemon
│   ├── Tessel.Linux.Telemetry/    # Native unprivileged Linux /proc, /sys, hwmon, RAPL, DRM & runtime NVML providers
│   └── Tessel.Linux.App/          # Native Linux Avalonia UI multi-pane desktop host (X11 & Wayland)
├── tests/
│   ├── Tessel.Core.Tests/         # Headless domain, shared conformance & TLS 1.3 loopback xUnit suite
│   ├── Tessel.App.Tests/          # Non-elevated STA WPF, multi-pane workspace, settings & smoke tests
│   └── Tessel.Linux.Tests/        # Avalonia Headless UI, synthetic & live /proc telemetry, and Linux service tests
├── macos/
│   ├── Sources/CTesselSensors/    # Unprivileged C/Obj-C Mach/sysctl/IOKit/SMC/IOReport/IOHID bridge
│   ├── Sources/TesselCore/        # Pure Swift mirror of Tessel.Core (packing, workspace, CBOR, wire)
│   ├── Sources/TesselMacTelemetry/# Shared unprivileged macOS hardware & process providers
│   ├── Sources/TesselAppKit/      # Native SwiftUI/AppKit views, ViewModels & Keychain/mDNS services
│   ├── Sources/TesselApp/         # macOS desktop app entry point (--mock-snapshot supported)
│   ├── Sources/TesselAgent/       # Native macOS headless tessel-agent daemon
│   └── Tests/                     # Swift Core conformance, TLS loopback & App smoke tests
├── agent/
│   └── linux/                     # Lightweight Rust Linux headless tessel-agent (CBOR, TLS 1.3, mDNS, /proc & /sys)
├── shared/
│   ├── design-tokens.json         # Canonical Obsidian Telemetry colors, themes & control geometry tokens
│   ├── conformance-tests/*.json   # 15 golden test suites enforced identically on C#, Swift, and Rust
│   └── mock-snapshots/*.json      # Deterministic cross-platform visual test fixtures
├── packaging/                     # Inno Setup installer (Tessel.iss) + systemd, launchd, .desktop & Windows agent scripts
├── scripts/                       # Verification, packaging, SemVer version bump & agent install scripts
└── openspec/                      # Living capability specifications & change history
```

---

## Contributing, Security & License

- **Contributing:** See [CONTRIBUTING.md](CONTRIBUTING.md) for local verification commands, cross-platform parity rules, and the [OpenSpec governance workflow](docs/SPEC_PROCESS.md).
- **Security:** See [SECURITY.md](SECURITY.md) for vulnerability reporting, `tessel-wire/1` TLS 1.3 / TOFU security model, `TesselSensorService` & PawnIO privilege details, and `SHA256SUMS.txt` verification.
- **Changelog:** See [CHANGELOG.md](CHANGELOG.md).
- **License:** Released under the [MIT License](LICENSE). Third-party Windows hardware sensor support uses [`LibreHardwareMonitorLib`](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0).
