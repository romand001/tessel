# Design: Network Remote Telemetry Protocol, Headless Agents, and Multi-Pane Workspace

## Context

Tessel is a dual-platform pure native hardware and process monitor: **Windows 10/11** (C# / WPF / .NET 10 in `src/`) and **macOS 13+** (Swift / SwiftUI in `macos/`), synchronized via `shared/design-tokens.json`, `shared/conformance-tests/*.json`, and `shared/mock-snapshots/*.json`. Neither `Tessel.Core` nor `macos/Package.swift` relies on external third-party packages.

Adding networked multi-device monitoring introduces three tightly coupled subsystems:
1. A compact, encrypted, cross-language wire protocol (`tessel-wire/1`) shared identically by C#, Swift, and Rust.
2. Three lightweight, platform-native headless agents (`agent/linux` in Rust, `src/Tessel.Agent` in C#, `macos/Sources/TesselAgent` in Swift) that preserve Tessel's deep native hardware telemetry while staying idle near `0%` CPU when unobserved.
3. A VS Code / tiling-WM binary split-pane workspace inside both Windows WPF and macOS SwiftUI apps that embeds Tessel's zero-scroll `BentoGridPackingSolver` inside every pane without disturbing the single-device experience.

## Goals / Non-Goals

### Goals
- Keep `tessel-wire/1` fast, minimal (~250–400 bytes per hardware tick, ~0.3 KB/s at 1 Hz), zero-dependency in `Tessel.Core` and `TesselCore`, and strictly verified across C#, Swift, and Rust via golden CBOR/frame conformance vectors.
- Secure every LAN/VPN connection with **TLS 1.3**, auto-generated self-signed agent certificates with **SHA-256 fingerprint pinning (TOFU)**, and a constant-time checked **pre-shared pairing token** stored via OS credential storage (Windows DPAPI / macOS Keychain).
- Achieve **zero idle polling** on agents when no client is connected, and **strictly on-demand read-only process sampling** only while a connected client has `Ctrl+P` / Process Detail open on that device.
- Provide a pure, deterministic binary split-tree layout engine (`PaneWorkspaceEngine`) shared between C# and Swift, verified against `shared/conformance-tests/pane-workspace.json`, supporting spatial focus (`Alt+Arrows` / `Option+Arrows`), structural tiling move (`Alt+Shift+Arrows` / `Option+Shift+Arrows`), ratio resize (`Alt+=` / `Alt+-`, `Option+=` / `Option+-`, plus mouse splitter drag), maximize toggle (`Ctrl+E` / `Cmd+E`), close (`Ctrl+W` / `Cmd+W`), and `Ctrl+N` / `Cmd+N` Device Selector while preserving `Ctrl+T` / `Cmd+T` Always-on-Top untouched.
- Persist saved remote devices and the split-pane tree layout cleanly across restarts, and handle network drops gracefully via dimmed last readings, a `RECONNECTING` indicator, and exponential backoff auto-reconnect.

### Non-Goals
- No remote process kill/control commands, no central hub/relay server, no historical TSDB on disk, no tabs inside panes, and no third-party serialization frameworks (Protobuf/MessagePack NuGet or SPM packages) in `Tessel.Core` or `TesselCore`.

---

## Architectural Decisions

### Decision 1: Wire Protocol (`tessel-wire/1`) — Length-Prefixed Binary Frames + Zero-Dep Integer-Keyed CBOR

#### Transport & Framing
- **Transport:** Raw TCP (default port `7483`) upgraded immediately to **TLS 1.3** (accepting TLS 1.2+ fallback only if an OS TLS stack requires it during loopback tests; TLS 1.3 preferred on all platforms).
- **Frame Envelope:** Every message on the TLS stream uses a 5-byte header:
  - Bytes `0..3`: `uint32` big-endian payload length `L` (strictly `L <= 4_194_304` bytes / 4 MiB; frames exceeding the cap MUST close the connection with a protocol error).
  - Byte `4`: `uint8` message type (`MsgType`).
  - Bytes `5..(5+L-1)`: Canonical CBOR (RFC 8949) map payload using **small unsigned integer keys (`0, 1, 2, ...`)**. Unknown integer keys MUST be ignored cleanly by decoders for forward compatibility.
- **Why Zero-Dep Canonical CBOR?**
  - Keeps `src/Tessel.Core` and `macos/Sources/TesselCore` at **zero external dependencies** (matching existing `Tessel.Core.csproj` and `macos/Package.swift`).
  - Canonical CBOR encoding is ~250 lines of clean, auditable code in C#, Swift, and Rust, supports exact integers, `float64` (IEEE-754 double), `bool`, `null`, UTF-8 strings, byte strings, arrays, and integer-keyed maps, and lets us assert **byte-for-byte identical wire frames** across C#, Swift, and Rust via `shared/conformance-tests/remote-protocol.json`.

#### Message Types (`MsgType`)
| Code | Name | Direction | Integer-Keyed CBOR Payload |
|---|---|---|---|
| `0x01` | `ClientHello` | Host → Agent | `{0: protocolVersion (uint=1), 1: token (text), 2: clientName (text), 3: intervalMs (uint: 500/1000/2000)}` |
| `0x02` | `ServerManifest` | Agent → Host | `{0: protocolVersion (1), 1: agentId (text), 2: hostname (text), 3: osKind (text: "linux"/"windows"/"macos"), 4: osVersion (text), 5: arch (text), 6: agentVersion (text), 7: cpuName (text), 8: physicalCoreCount (uint), 9: logicalThreadCount (uint), 10: physicalCoreLabels ([text]), 11: logicalThreadLabels ([text]), 12: gpuName (text), 13: gpuVramTotalMB (float?), 14: memoryTotalGB (float), 15: driveNames ([text]), 16: fanNames ([text]), 17: npuName (text?), 18: hasBattery (bool), 19: isElevated (bool), 20: hasHardwareSensors (bool)}` |
| `0x03` | `SetCadence` | Host → Agent | `{0: intervalMs (uint: 500/1000/2000)}` |
| `0x04` | `TelemetryTick` | Agent → Host | `{0: timestampUnixMs (int64), 1: uptimeSec (float), 2: processCount (uint), 3: threadCount (uint), 4: cpuTotalLoad (float), 5: cpuClockMHz (float?), 6: cpuPackageTempC (float?), 7: cpuPowerWatts (float?), 8: physicalCoreMetrics ([[load, clock?, temp?, watts?], ...]), 9: logicalThreadMetrics ([[load, clock?, temp?, watts?], ...]), 10: gpuMetrics ([util?, clock?, temp?, hotspot?, watts?, vramUsedMB?, sharedMemMB?, isSharedPackagePowerBool]), 11: memoryMetrics ([usedGB, availableGB, committedGB?, commitLimitGB?, cachedGB?, usedPercent]), 12: temperatures ([[source, label, tempC], ...]), 13: powerMetrics ([cpuW?, gpuW?, totalW?, fanRpms([float]), battery([presentBool, chargePct?, watts?, chargingBool?, statusText?])]), 14: storageMetrics ([readBps, writeBps, maxActivePct?, drives([[tempC?, readBps?, writeBps?, activePct?], ...])]), 15: networkMetrics ([adapterName, downBps, upBps, linkSpeedText?, isConnectedBool]), 16: npuMetrics ([isAvailableBool, utilPct?])}` |
| `0x05` | `ProcessSubscribe` | Host → Agent | `{0: mode (uint: 1=All, 2=Single), 1: pid (int? when mode=2)}` |
| `0x06` | `ProcessUnsubscribe` | Host → Agent | `{}` (empty map) |
| `0x07` | `ProcessListTick` | Agent → Host | `{0: timestampUnixMs (int64), 1: processes ([[pid, parentPid?, name, cpuPct, wsBytes, privBytes, diskBps, gpuPct?, threads, handles, uptimeSec?, isExitedBool, createTimeUnixMs?], ...])}` |
| `0x08` | `SingleProcessTick` | Agent → Host | `{0: timestampUnixMs (int64), 1: process ([pid, parentPid?, name, cpuPct, wsBytes, privBytes, diskBps, gpuPct?, threads, handles, uptimeSec?, isExitedBool, createTimeUnixMs?] or null)}` |
| `0x09` | `Ping` | Either | `{0: seq (uint64), 1: sentUnixMs (int64)}` |
| `0x0A` | `Pong` | Either | `{0: seq (uint64), 1: sentUnixMs (int64)}` |
| `0x7F` | `Error` | Agent → Host | `{0: code (uint: 1=AuthFailed, 2=UnsupportedVersion, 3=BadFrame, 4=RateLimited, 5=Internal), 1: message (text)}` |

#### Static Manifest + Dynamic Tick Reassembly
- `RemoteSnapshotReassembler` (in `Tessel.Core` and `TesselCore`) combines the connection's `ServerManifest` with each incoming `TelemetryTick` to produce an exact immutable `SystemTelemetrySnapshot` — so 100% of Tessel's existing `DashboardViewModel`, `TelemetryHistoryStore`, `SiliconDieHeatmapMapper`, `BentoGridPackingSolver`, and UI views work identically for both local and remote devices!
- On reconnect or hot-plug hardware changes (e.g., drive added/removed), the agent may emit a fresh `ServerManifest` at any time before subsequent `TelemetryTick` frames.
- **Process Streaming Optimization:** Agents sample processes **only** when at least one authenticated connection has an active `ProcessSubscribe` state (`All` or `Single(pid)`). Closing `Ctrl+P` / Process Detail immediately sends `ProcessUnsubscribe`, dropping agent process overhead back to zero.

---

### Decision 2: Security, TOFU Fingerprint Pinning, Pairing & Discovery

- **Agent First-Run Credential Bootstrap:**
  - On first startup, `tessel-agent` checks its config directory (`/var/lib/tessel-agent` or `~/.config/tessel-agent` on Linux; `%ProgramData%\TesselAgent` or `%LocalAppData%\TesselAgent` on Windows; `~/Library/Application Support/TesselAgent` on macOS — overridable via `--config-dir`):
    - Generates a 2048-bit RSA or ECDSA P-256 self-signed X.509 certificate (`cert.pem` + `key.pem`, 10-year validity, SAN matching hostname/localhost) with `0600` / owner-only ACLs.
    - Generates a cryptographically random 32-character base32/hex pairing token (formatted visually with dashes e.g. `TESL-XXXX-XXXX-XXXX-XXXX` or 32-char URL-safe token) stored in `config.json` (owner-only permissions) unless `--token` / `TESSEL_AGENT_TOKEN` is explicitly supplied.
    - Computes the certificate's SHA-256 DER fingerprint (`AA:BB:CC:...`, 64 uppercase hex chars) and prints the concise pairing details (listen address, SHA-256 fingerprint, token) on startup / `tessel-agent status`.
- **Constant-Time Authentication & TOFU Pinning:**
  - During the TLS handshake, the Tessel host inspects the server leaf certificate's SHA-256 DER fingerprint:
    - If connecting to a **paired device**, the fingerprint MUST strictly match the pinned `CertificateFingerprintSha256`. A mismatch aborts the handshake immediately with a clear `Certificate Mismatch` warning (preventing MITM).
    - If pairing a **new device**, Tessel displays the observed SHA-256 fingerprint in the inline pairing confirmation inside the `Ctrl+N` modal alongside the token input. Upon user confirmation and successful `ClientHello` → `ServerManifest`, Tessel pins the fingerprint in `AppSettings.SavedRemoteDevices` and stores the token in `ICredentialStore` (Windows `ProtectedData` DPAPI / macOS Keychain).
  - Agents compare the received token against the configured token using constant-time byte comparison and apply simple per-IP failed-auth backoff (e.g., 5 failures → temporary delay) to deter brute-force attempts.
- **LAN Auto-Discovery (`_tessel._tcp.local.`):**
  - Agents optionally advertise `_tessel._tcp.local.` via mDNS/DNS-SD (TXT records: `v=1`, `os=linux|windows|macos`, `id=<agentId>`, `fp=<first16hex>`, `host=<hostname>` — **never** broadcasting the auth token!).
  - Tessel desktop apps browse `_tessel._tcp.local.` (using a lightweight RFC 6762 UDP multicast `224.0.0.251:5353` browser in C# and `NWBrowser` `.bonjour(type: "_tessel._tcp", domain: nil)` in Swift), gracefully falling back to saved/manual `host[:port]` when mDNS is unavailable or disabled.

---

### Decision 3: Platform-Native Headless Agents (`tessel-agent`)

1. **Linux Agent (`agent/linux/`, Rust):**
   - Cargo binary crate `tessel-agent` targeting both `x86_64-unknown-linux-gnu/musl` and `aarch64-unknown-linux-gnu/musl`.
   - Crates: `tokio` (async TCP/timers), `tokio-rustls` + `rustls` + `rcgen` (TLS 1.3 + self-signed cert generation), `sha2`, `rand`, `serde`/`serde_json` (config file only; wire protocol uses our dedicated zero-dep canonical CBOR module matching `shared/conformance-tests/remote-protocol.json`). Lightweight UDP mDNS responder for `_tessel._tcp.local.` (with `--no-mdns` flag).
   - **Native Linux Telemetry Collectors (`src/telemetry.rs`, `src/processes.rs`):**
     - **CPU:** `/proc/cpuinfo` (model name, physical core mapping via `physical id` + `core id`), `/proc/stat` (aggregate + per-logical-CPU jiffies delta, physical core aggregation), `/sys/devices/system/cpu/cpu*/cpufreq/scaling_cur_freq`, `/sys/class/hwmon` (`coretemp`, `k10temp`, `zenpower`, `amdgpu`, `acpitz`, `nouveau`, `nvme`, `drivetemp`) for package/core temps, `/sys/class/powercap/intel-rapl*` (when readable) for CPU package power.
     - **GPU:** `/sys/class/drm/card*/device` (AMD `amdgpu` `gpu_busy_percent`, `mem_info_vram_used/total`, `hwmon` temp/power/sclk; Intel `i915`/`xe` clocks/name) + optional runtime `dlopen("libnvidia-ml.so.1")` / fallback `nvidia-smi` probe when NVIDIA GPU is present, degrading cleanly to `null` when unavailable.
     - **Memory:** `/proc/meminfo` (`MemTotal`, `MemAvailable`, `Cached`/`Buffers`, `Committed_AS`, `CommitLimit`).
     - **Storage:** `/proc/diskstats` (sector read/write throughput + busy time % across non-loop physical block devices) + NVMe/SATA hwmon temperatures.
     - **Network:** `/proc/net/dev` (active non-loopback/non-virtual up interface Rx/Tx bytes/sec + `/sys/class/net/<if>/speed`).
     - **Power/Cooling/Battery:** `/sys/class/hwmon/*/fan*_input`, `/sys/class/power_supply/BAT*` (`capacity`, `status`, `power_now` / `current_now * voltage_now`).
     - **Processes (demand-driven, read-only):** `/proc/<pid>/stat`, `/proc/<pid>/status` (`VmRSS`, `RssAnon`), `/proc/<pid>/io` (when readable, else 0), `/proc/<pid>/fd` count, `/proc/uptime` + `CLK_TCK`, guarding `(pid, startTimeTicks)` against PID reuse.
   - **Deployment:** `packaging/linux/tessel-agent.service` (`systemd` hardened unit) + `scripts/install-linux-agent.sh` + `scripts/verify-linux-agent.sh`.

2. **Windows Agent (`src/Tessel.Agent/`, C# / .NET 10):**
   - Dedicated headless console / Windows Service executable (`Tessel.Agent.csproj`) referencing `Tessel.Core` and reusing `CompositeTelemetryProvider` (PawnIO / `LibreHardwareMonitorLib` + WMI/PDH) and `ProcessTelemetryProvider` (via shared telemetry library or linked Windows services project `src/Tessel.Windows.Telemetry` — Wait: extracting `src/Tessel.Windows.Telemetry` or referencing cleanly avoids duplicating Windows sensor code while keeping `Tessel.App` and `Tessel.Agent` completely decoupled from WPF!).
   - Uses `.NET 10` `SslStream` (TLS 1.3), `CertificateRequest` (`System.Security.Cryptography.X509Certificates`, zero external deps) for self-signed cert generation, `TesselWireCodec` from `Tessel.Core`, UDP multicast `_tessel._tcp.local.` mDNS responder, and `packaging/windows/install-agent.ps1` (optional Scheduled Task / Windows Service install with `--install-service` / `--console`).

3. **macOS Agent (`macos/Sources/TesselAgent/`, Swift):**
   - Dedicated executable target `tessel-agent` inside `macos/Package.swift` linking `TesselCore`, `CTesselSensors`, and a shared `TesselMacSensors` / `TesselAppKit` telemetry module (or moving `MacOsTelemetryProvider` + `MacOsProcessTelemetryProvider` into a UI-free `TesselMacTelemetry` target so `TesselAgent` has **zero AppKit/SwiftUI dependency**!).
   - Uses `Network.framework` (`NWListener` with TLS 1.3 identity + native Bonjour `NWListener.Service(type: "_tessel._tcp")` announcement), `TesselWireCodec` from `TesselCore`, and `packaging/macos/com.tessel.agent.plist` + `scripts/install-macos-agent.sh`.

---

### Decision 4: Binary Split-Tree Workspace Engine (`PaneWorkspaceEngine`)

The workspace layout lives as 100% pure, deterministic logic in `src/Tessel.Core/PaneWorkspaceEngine.cs` and `macos/Sources/TesselCore/PaneWorkspaceEngine.swift`, validated identically by `shared/conformance-tests/pane-workspace.json`:

- **Tree Model:**
  - `PaneNode` is a discriminated tree:
    - `PaneLeaf(PaneId, DeviceId)` — represents one live device dashboard (`DeviceId == "local"` for the host machine, or `"remote:<agentId-or-endpoint>"`).
    - `PaneSplit(SplitId, SplitAxis (Horizontal | Vertical), double Ratio in [0.15, 0.85], PaneNode First, PaneNode Second)`.
      - `Horizontal` = side-by-side (`First` on left, `Second` on right).
      - `Vertical` = stacked (`First` on top, `Second` on bottom).
  - `WorkspaceState(PaneNode Root, string FocusedPaneId, string? MaximizedPaneId)`.
- **Rect Solving (`ComputeLayout`):**
  - Recursively partitions `(0, 0, width, height)` accounting for a `4px` splitter gutter between siblings, returning `IReadOnlyList<PaneRect>` and `IReadOnlyList<SplitterRect>`.
  - When `MaximizedPaneId` is non-null and exists in `Root`, `ComputeLayout` returns a single `PaneRect` covering `100%` of `(0, 0, width, height)` for that pane (and zero splitters), while keeping all other leaves alive in `Root` so their ViewModels keep ingesting ticks!
- **Invariants & Operations:**
  1. **`OpenOrFocusDevice(deviceId, viewportWidth, viewportHeight, invertAxis = false)`:**
     - If `deviceId` already exists in `Root`, sets `FocusedPaneId` to that leaf and clears `MaximizedPaneId` (never creates duplicates).
     - Otherwise, clears `MaximizedPaneId`, computes the focused leaf's current rectangle `(w, h)`, chooses `axis = (w >= h) ? Horizontal : Vertical` (flipped if `invertAxis` via `Shift+Enter`), and replaces the focused leaf with `PaneSplit(axis, 0.5, existingFocusedLeaf, newLeaf)` focusing `newLeaf`.
  2. **`FocusDirection(direction, viewportWidth, viewportHeight)` (`Alt+Arrows` / `Option+Arrows`):**
     - If maximized, first restores (`MaximizedPaneId = null`) and computes full layout rects.
     - Finds the nearest candidate leaf strictly in `direction` (`Left`: `cand.Right <= cur.Left + eps`, etc.) scoring by perpendicular overlap first, then minimum edge distance, then center-to-center distance (deterministic tie-break by `PaneId`).
  3. **`MoveStructural(direction, viewportWidth, viewportHeight)` (`Alt+Shift+Arrows` / `Option+Shift+Arrows`):**
     - If maximized, unmaximizes first. If only 1 pane exists, no-op.
     - Let `parent` be the immediate `PaneSplit` containing the focused leaf:
       - **Case A (Same-axis swap with sibling):** If `direction` aligns with `parent.Axis` and points toward the sibling (`Right`/`Down` when focused is `First`; `Left`/`Up` when focused is `Second`), swap `First` and `Second` (preserving ratio `1 - Ratio` or `Ratio` consistently — keeping focused leaf's size proportional by inverting `Ratio = 1.0 - parent.Ratio`).
       - **Case B (Reparent / cross-axis or outer-edge lift):** Remove the focused leaf from `Root` (collapsing its former parent split to its remaining sibling) and wrap either the target neighbor in `direction` (if one exists across another branch) or the root node into a new `PaneSplit` matching `direction`'s axis (`Left`/`Right` → `Horizontal`, `Up`/`Down` → `Vertical`) placing the focused leaf on the `direction` side (`First` for `Left`/`Up`, `Second` for `Right`/`Down`).
       - Example: `[A | B]` with `B` focused → `Alt+Shift+Up` extracts `B` and wraps `A` into vertical `[B / A]`! Pressing `Alt+Shift+Left` on `[A | B]` swaps to `[B | A]`.
  4. **`ResizeFocused(deltaRatio)` (`Alt+=` → `+0.05`, `Alt+-` → `-0.05`):**
     - Finds the focused leaf's immediate parent split. If focused is `First`, updates `Ratio = Clamp(Ratio + deltaRatio, 0.15, 0.85)`; if focused is `Second`, updates `Ratio = Clamp(Ratio - deltaRatio, 0.15, 0.85)` so `Alt+=` ALWAYS grows the focused pane and `Alt+-` ALWAYS shrinks it!
  5. **`SetSplitRatio(splitId, newRatio)` (Mouse Splitter Drag):** Clamps `newRatio` to `[0.15, 0.85]` deterministically.
  6. **`ToggleMaximize()` (`Ctrl+E` / `Cmd+E`):** Toggles `MaximizedPaneId` between `null` and `FocusedPaneId` (no-op if only 1 leaf exists).
  7. **`CloseFocusedPane()` (`Ctrl+W` / `Cmd+W` when no modal is open):**
     - If >1 leaf exists: removes focused leaf, collapses its parent split to the remaining sibling, focuses the first leaf of that sibling, and clears `MaximizedPaneId`.
     - If only 1 leaf exists: if `DeviceId != "local"`, replaces it with `PaneLeaf(newId, "local")`; if `DeviceId == "local"`, returns unchanged (no-op).
- **Single-Local-Pane Visual Invariance:**
  - `ShowPaneHeaders = !(Root is PaneLeaf leaf && leaf.DeviceId == "local")`.
  - When `ShowPaneHeaders == false`, zero pane header chrome is rendered — the window renders byte-for-byte identically to single-device Tessel!
  - When `ShowPaneHeaders == true`, each pane renders a `22px`/`22pt` Obsidian header bar (`Canvas`/`SecondarySurface`, 1px active cyan hairline accent on the focused pane, device name + OS badge + green/amber/coral status dot + RTT ms or `RECONNECTING`, maximize toggle icon, and close `×` button) above its `BentoGridView`/`MiniStripView`.

---

### Decision 5: Shortcut Routing, Device Selector (`Ctrl+N`), and Process Palette Scoping (`Ctrl+P`)

- **Windows (`MainWindow.xaml.cs`) & macOS (`MainWindowView.swift` `NSEvent` local monitor):**
  - `Ctrl+T` / `Cmd+T` → Toggle Always-on-Top (`PIN`) — **preserved unchanged**.
  - `Ctrl+N` / `Cmd+N` → Open/refocus `DeviceSelectorModal` (closes Process Picker/Detail if open).
  - `Ctrl+P` / `Cmd+P` → Open/refocus `ProcessPickerModal` bound dynamically to the **currently focused pane's** `IProcessTelemetryProvider` / `ProcessTelemetryProviding`, displaying the focused device name in the modal header when multi-pane or remote (`PROCESSES · <deviceName>`).
  - `Ctrl+W` / `Cmd+W` → If any modal (`DeviceSelector`, `ProcessPicker`, `ProcessDetail`) is open, close active modal (and send `ProcessUnsubscribe` if remote); otherwise call `CloseFocusedPane()`.
  - `Esc` → Close active modal (including cancelling inline pairing step inside `DeviceSelector`).
  - When **no modal is open**:
    - `Alt+Left/Right/Up/Down` (`Option+Arrows`) → `FocusDirection`
    - `Alt+Shift+Left/Right/Up/Down` (`Option+Shift+Arrows`) → `MoveStructural`
    - `Alt+=` (`OemPlus`/`Add`) / `Alt+-` (`OemMinus`/`Subtract`) (`Option+=` / `Option+-`) → `ResizeFocused(+0.05)` / `ResizeFocused(-0.05)`
    - `Ctrl+E` / `Cmd+E` → `ToggleMaximize()`
  - When **`ProcessPickerModal` is open**: `Alt+Left` / `Alt+Right` (`Option+Left` / `Option+Right`) continue cycling process sort columns without changing pane focus.
  - When **`DeviceSelectorModal` is open**:
    - Lists `This Device (Local)`, mDNS-discovered LAN agents (deduplicated against saved devices by `agentId` or `host:port`), and saved remote devices (showing status badges: `OPEN`, `ONLINE`, `NEW`, `OFFLINE`).
    - Typing filters the list live; if the query parses as an endpoint (`host` or `host:port`, default port `7483`) not already matching a saved device, an inline `"Connect to <host>:<port>..."` action row appears.
    - Selecting a paired device (or Local) with `Enter` (or `Shift+Enter` to invert split axis) opens/focuses its pane immediately.
    - Selecting an unpaired discovered/manual endpoint probes TLS to fetch its SHA-256 certificate fingerprint and transitions the modal inline to a pairing prompt (showing hostname, endpoint, SHA-256 fingerprint for TOFU approval, and password-masked token input) before persisting credentials and opening the pane.

---

## Risks / Trade-offs

- **Risk: Self-signed certificate validation across `.NET SslStream` (Windows), `Network.framework` (`SecTrust` on macOS), and `rustls` (Linux).**
  - *Mitigation:* Use explicit custom leaf-certificate SHA-256 DER fingerprint verification callbacks (`RemoteCertificateValidationCallback` in C#, `sec_protocol_options_set_verify_block` in Swift) rather than OS CA chain validation, and test end-to-end TLS 1.3 handshake + fingerprint pin rejection + bad-token rejection in automated loopback tests on all three platforms.
- **Risk: Windows WPF `MainWindow` / `DashboardViewModel` backward compatibility with existing tests (`tests/Tessel.App.Tests`).**
  - *Mitigation:* Keep `DashboardViewModel` API intact for single-device unit/STA tests (where each pane wraps a `DevicePaneViewModel` / `DashboardViewModel` instance) and introduce `WorkspaceViewModel` coordinating panes, modals, discovery, and remote connections while `MainWindow` continues supporting both default multi-pane startup and existing `MainWindow(DashboardViewModel)` test constructors!
- **Risk: Linux virtualized CI runner (`ubuntu-latest`) lacks bare-metal `hwmon` thermal diodes, fans, battery, or discrete GPU.**
  - *Mitigation:* `agent/linux` wraps every `/sys/class/hwmon`, `/sys/class/drm`, `/sys/class/power_supply`, and `/proc/<pid>/io` read defensively, degrading unavailable sensors cleanly to `None` (`null` on wire → `"—"` in Tessel UI). `cargo test` validates real `/proc` CPU/memory/process/loopback TLS telemetry plus synthetic sysfs fixtures without requiring root or bare-metal GPUs.
- **Risk: mDNS multicast (`224.0.0.251:5353`) blocked on corporate/CI virtual networks.**
  - *Mitigation:* Treat mDNS listener/browser errors as strictly non-fatal (log/ignore and fall back cleanly to manual `host[:port]` and saved devices); disable mDNS in unit/loopback tests via `--no-mdns` and injected `IDeviceDiscoveryService` doubles.

---

## Test Strategy & Design Decisions

### Tier 1 — Shared Truth Pack & Core Unit Tests (`tests/Tessel.Core.Tests`, `net10.0` + `macos/Tests/TesselCoreTests` + `agent/linux` `cargo test`)
- **`shared/conformance-tests/remote-protocol.json`**: Golden CBOR primitive encodings, canonical map ordering, framed `tessel-wire/1` packets for all 11 `MsgType` messages, oversized/malformed frame rejection cases, and `ServerManifest + TelemetryTick -> SystemTelemetrySnapshot` reassembly assertions executed identically by C# (`SharedConformanceTests`), Swift (`SharedConformanceTests`), and Rust (`agent/linux` protocol conformance test).
- **`shared/conformance-tests/pane-workspace.json`**: Golden binary split-tree state transitions (`OpenOrFocusDevice` horizontal/vertical auto-split + `invertAxis` + duplicate focus, `FocusDirection` across nested trees + auto-unmaximize, `MoveStructural` sibling swap + cross-axis extraction/re-split, `ResizeFocused` clamping `[0.15, 0.85]`, `ToggleMaximize`, `CloseFocusedPane` multi-pane + last-remote-to-local + last-local-no-op, `ShowPaneHeaders` invariance, and JSON serialization round-trip) executed identically by C# and Swift.

### Tier 2 — Linux Rust Agent Unit, TLS Loopback & Live `/proc` Smoke (`agent/linux`, `scripts/verify-linux-agent.sh`)
- `cargo test` covering:
  - 100% of `shared/conformance-tests/remote-protocol.json`.
  - Ephemeral TLS 1.3 cert generation + SHA-256 fingerprint + constant-time token verification.
  - End-to-end async TLS loopback server/client test: valid `ClientHello` → `ServerManifest` → `TelemetryTick` stream, `SetCadence`, on-demand `ProcessSubscribe(All)` / `ProcessSubscribe(Single)` / `ProcessUnsubscribe`, `Ping`/`Pong`, bad-token `Error(AuthFailed)` rejection, and idle-zero-polling verification.
  - Live non-root Linux `/proc` & sysfs telemetry/process collector smoke test verifying valid CPU/memory/process counts and clean `None` degradation for absent sensors.

### Tier 3 — Windows STA WPF, Workspace, Remote Loopback & Agent Tests (`tests/Tessel.App.Tests`, `net10.0-windows10.0.19041.0`)
- All existing 63 STA WPF tests MUST remain green with zero regressions (confirming single-local-pane visual invariance and `Ctrl+T` Always-on-Top preservation).
- New test suites using DI seams (`IRemoteAgentClient`, `IDeviceDiscoveryService`, `ICredentialStore`, `ISettingsStore`, `ITelemetryProvider`, `IProcessTelemetryProvider`):
  - Multi-pane `WorkspaceViewModel` & `MainWindow` STA tests: `Ctrl+N` Device Selector filtering, inline endpoint parsing, pairing confirmation, duplicate focus, `Alt+Arrows`, `Alt+Shift+Arrows`, `Alt+=`/`Alt+-`, `Ctrl+E` maximize/restore (with background tick continuity), `Ctrl+W` modal-first & last-pane fallback, `Ctrl+P` focused-pane scoping, single-local-pane hidden headers vs multi-pane 22px headers, zero-scroll packing across split panes, workspace persistence round-trip, and dimmed `RECONNECTING` backoff recovery.
  - Live TLS 1.3 loopback test between `Tessel.Agent` server (`TesselAgentServer`) and `Tessel.App` `RemoteAgentClient` verifying TOFU fingerprint pinning, mismatch rejection, token auth, live `TelemetryTick`, and on-demand `ProcessListTick`.

### Tier 4 — macOS Swift Core, AppKit/SwiftUI Workspace, TLS Loopback & Agent Tests (`macos/Tests/TesselCoreTests`, `macos/Tests/TesselAppTests`)
- `TesselCoreTests` executes 100% of existing conformance suites plus `remote-protocol.json` and `pane-workspace.json`.
- `TesselAppTests` verifies `WorkspaceViewModel`, `DeviceSelectorViewModel`, `CredentialStore` test double, settings persistence of saved devices & pane tree, `Cmd+N` / `Option+Arrows` / `Option+Shift+Arrows` / `Option+=/-` / `Cmd+E` / `Cmd+W` / `Cmd+P` focused-pane routing, `RECONNECTING` state handling, and macOS agent framing/loopback smoke.

### Tier 5 — Triple-Platform CI & Independent Verification Gate
- `.github/workflows/ci.yml` executes:
  - `windows-verify` (`windows-latest`): `scripts/verify.ps1` (builds `Tessel.Core`, `Tessel.App`, `Tessel.Agent`, runs all tests, `openspec validate --all --strict`, and Spec Process Gate).
  - `macos-verify` (`macos-15`): `scripts/verify-macos.sh` (builds `TesselCore`, `TesselAppKit`, `Tessel`, and `tessel-agent`, runs all conformance & app tests) + `scripts/package-macos.sh`.
  - `linux-agent-verify` (`ubuntu-latest`): `bash scripts/verify-linux-agent.sh` (`cargo test --locked`/release build + conformance + TLS loopback + Linux telemetry smoke).
- Hardware-limited checks (physical multi-machine LAN mDNS across real Windows/macOS/Linux boxes, bare-metal PawnIO/AppleSMC/NVML sensors) are recorded honestly per `docs/SPEC_PROCESS.md` without fabricating bare-metal results.
