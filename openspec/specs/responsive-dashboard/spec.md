# responsive-dashboard Specification

## Purpose

Presents all live hardware telemetry on a single resizable, zero-scroll WPF page styled with the dark-first Obsidian Telemetry design system, using a Luminous Intensity Heatmap ("Silicon Die" grid) for CPU cores, an aspect-ratio-aware grid packing solver across all window proportions, a unified Thermals & Power tile, and adaptive inside-tile density tiers.

## Requirements

### Requirement: Obsidian Telemetry Visual System
The dashboard MUST use a dark-first Obsidian Telemetry theme featuring a deep matte charcoal canvas, subtly elevated card surfaces, 1px hairline borders, tabular monospace numeric readouts, and restrained functional accents that shift toward amber/coral only as load or temperature enters elevated ranges.

#### Scenario: Normal vs elevated thermal readout
- **WHEN** a hardware temperature transitions from nominal range into warm or hot thresholds
- **THEN** the numeric readout and accent indicator shift smoothly from neutral/cool cyan to amber (warm) or coral (hot) while maintaining high text contrast and tabular alignment

#### Scenario: Unavailable sensor rendering
- **WHEN** a metric in the live snapshot is unavailable (`null`)
- **THEN** the corresponding readout displays `"—"` cleanly without blank errors or layout jitter

### Requirement: Luminous Intensity Heatmap ("Silicon Die" Grid) for CPU Cores
The CPU card MUST render per-core and per-thread utilization as a tightly packed Luminous Intensity Heatmap ("Silicon Die" grid) that brightens smoothly along a continuous linear-RGB luminance curve (deep charcoal/slate -> crisp cyan -> warm amber -> hot coral glow), showing each cell's label and load percentage with `>= 4.5:1` WCAG text contrast, adaptive hover tooltips (load, clock, plus per-core temperature and/or per-core wattage when exposed), and Physical Core vs. Logical Thread toggling.

#### Scenario: Core load increases from idle to peak
- **WHEN** core utilization rises from `0%` through moderate (`40%`), elevated (`72%`), and peak (`100%`) ranges
- **THEN** the cell fill luminance increases strictly monotonically from deep charcoal/slate through cyan and warm amber to hot coral glow, text color maintains at least `4.5:1` WCAG contrast, and peak cells emit a luminous highlight

#### Scenario: Core hover tooltip on CPU without per-core thermal diodes
- **WHEN** the user hovers a core cell whose per-core temperature is `null` and whose per-core SMU power is available (such as on AMD Ryzen AI 300)
- **THEN** the tooltip displays core label, load percentage, clock frequency, and per-core wattage (`Power: X.X W`) while omitting `"Temp: —"`

#### Scenario: Core hover tooltip on CPU with per-core thermal diodes
- **WHEN** the user hovers a core cell whose per-core temperature is available
- **THEN** the tooltip includes `Temp: XX°C` alongside label, load percentage, clock frequency, and per-core wattage if present

#### Scenario: User toggles Physical Cores vs Logical Threads
- **WHEN** the user clicks the Physical/Logical toggle on the CPU card
- **THEN** the Silicon Die grid immediately recomputes balanced matrix rows and columns for the active core or thread count while preserving adaptive hover tooltips

### Requirement: Aspect-Ratio-Aware Zero-Scroll Dynamic Grid Packing
The dashboard MUST pack all visible tiles synchronously via `BentoGridPackingSolver` and `BentoPackingPanel` to fill `100%` of the viewport with zero scrollbars, zero overlap, zero orphan holes, and 1:1 resize tracking across `LeftAnchored` (wide), `TopAnchored` (square/tall), `HorizontalRibbon` (`height < 340px`, `width >= 380px`), and `MiniStrip` (`width < 380px`) layouts.

#### Scenario: Wide landscape viewport anchors CPU on the left
- **WHEN** the dashboard viewport has wide landscape proportions (`width >= 1080px` with `aspect >= 1.25`, or `width >= 760px` with `aspect >= 1.45`) and height `>= 340px`
- **THEN** `BentoPackingPanel` anchors the CPU + Silicon Die card full-height on the left and packs all remaining visible cards on the right with zero scrollbars and zero orphan holes

#### Scenario: Square or tall viewport reflows CPU to the top
- **WHEN** the dashboard viewport is square or tall (`width >= 380px`, `height >= 340px`, and outside wide landscape aspect thresholds, such as `1080x1080` or `500x800`)
- **THEN** the solver reflows the CPU card across the top and balances the remaining tiles below with zero vertical scrollbars and zero blank gaps

#### Scenario: Short-wide viewport packs into a horizontal ribbon
- **WHEN** the viewport height drops below `340px` while width remains `>= 380px`
- **THEN** all visible tiles pack into a single-row zero-scroll horizontal ribbon (`HorizontalRibbon`) across `100%` of the viewport

#### Scenario: Narrow viewport switches to zero-scroll Mini Strip
- **WHEN** the viewport width drops below `380px` (down to `240px`)
- **THEN** the dashboard switches to `MiniStrip` mode, partitioning `100%` of the available height across single-row telemetry strips (with CPU bar spectrum colored by the heatmap curve) and collapsing optional titlebar badges with zero vertical scrollbars or clipping

### Requirement: Unified Thermals & Power Tile and Compact NPU Sizing
The dashboard MUST combine temperature sensors and power/cooling telemetry into a single unified `"Thermals & Power"` tile displaying peak temperature, CPU/GPU/System wattage (with clear shared-APU labeling when integrated GPU power is rolled into CPU package power), fluid horizontal thermal intensity bars per sensor, cooling fans, and battery status, yielding `6` total tiles when NPU is unavailable and `7` total tiles when NPU is available with a compact proportional box assigned to NPU.

#### Scenario: NPU telemetry is unavailable vs available
- **WHEN** the telemetry snapshot toggles `Npu.IsAvailable` between `false` and `true`
- **THEN** the dashboard switches seamlessly between `6` tiles (without NPU) and `7` tiles (with NPU in a compact proportional box) while still filling `100%` of the viewport with zero orphan holes

#### Scenario: Integrated APU GPU shares CPU package power
- **WHEN** the snapshot has `Gpu.PowerWatts == null` and `Gpu.IsSharedPackagePower == true`
- **THEN** the GPU card power row displays `"Shared (APU)"`, the compact `Thermals & Power` GPU wattage cell displays `"APU"`, and hover tooltips clarify that GPU power is shared with the CPU package rail

#### Scenario: Unified Thermals & Power renders sensors and wattage
- **WHEN** temperature, wattage, fan, or battery readings update (including partial `null` sensors on non-APU hardware)
- **THEN** the unified `"Thermals & Power"` tile renders proportional horizontal thermal intensity bars alongside CPU/GPU/SYS wattage and cooling/battery status, degrading unavailable fields cleanly to `"—"`

### Requirement: Fluid Visual Stretching and Inside-Tile Adaptive Density Tiers
Primary charts, sparklines, thermal intensity bars, and the Silicon Die grid inside each tile MUST stretch fluidly (`Height="*"`) to eliminate dead bottom space, and each tile MUST adapt across `Full`, `Compact`, and `Micro` density tiers as its allocated box shrinks so secondary details collapse cleanly into hover tooltips without clipping or overlapping hero metrics.

#### Scenario: Tile shrinks into Compact or Micro density tier
- **WHEN** a tile's allocated width or height drops below `Compact` (`< 230px` wide or `< 200px` tall) or `Micro` (`< 175px` wide or `< 125px` tall, or `< 145px` tall for `Thermals & Power`) thresholds
- **THEN** secondary labels and extra sub-rows collapse cleanly while hero numbers and fluid visuals stay legible without clipping, and all collapsed details remain accessible in the tile's hover tooltip

### Requirement: Window Ergonomics and Local Preference Persistence
The application MUST support always-on-top (`Ctrl+T`/`Cmd+T`), global sampling cadence (`0.5s / 1s / 2s`), and local persistence of normal window bounds, always-on-top state, cadence, core view mode, saved remote device metadata (excluding plaintext tokens), and split-pane layout in `%LocalAppData%\Tessel\settings.json` (with one-time legacy `TaskMan` migration) on Windows and `~/Library/Application Support/Tessel/settings.json` on macOS.

#### Scenario: User pins window always-on-top and restarts
- **WHEN** the user presses `Ctrl+T` (Windows) or `Cmd+T` (macOS) to enable always-on-top, resizes the window to a side-monitor strip, closes the app (even while minimized or maximized), and relaunches it
- **THEN** the app restores the last normal window position and size (clamped to visible screen bounds), always-on-top state, core view mode, sampling cadence, saved remote devices, and open split-pane layout from the platform settings file

#### Scenario: First launch migrates legacy TaskMan settings one time non-destructively
- **WHEN** `%LocalAppData%\Tessel\settings.json` does not exist on Windows and a valid `%LocalAppData%\TaskMan\settings.json` exists on load
- **THEN** `SettingsStore` loads and clamps the legacy preferences, writes `%LocalAppData%\Tessel\settings.json` once, leaves `%LocalAppData%\TaskMan\settings.json` unmodified and intact, and uses `%LocalAppData%\Tessel\settings.json` exclusively on subsequent loads

#### Scenario: Legacy TaskMan settings file is corrupt or primary file already exists
- **WHEN** `%LocalAppData%\Tessel\settings.json` already exists (ignoring legacy) or `%LocalAppData%\TaskMan\settings.json` contains invalid JSON when primary is absent
- **THEN** an existing primary file takes strict precedence without consulting legacy, and a corrupt legacy file degrades safely to default `AppSettings` without throwing or overwriting primary

### Requirement: Tessel Brand Identity, Titlebar Wordmark, and Embedded Icon
The application MUST present the **Tessel** identity across window title (`"Tessel"`), a slim 32px/32pt Obsidian titlebar (`TesselLogoMark` + `"TESSEL"` wordmark collapsing in `MiniStrip`, with top-right controls on Windows and top-left traffic lights on macOS), and embedded multi-size icons (`Tessel.ico` on Windows; `AppIcon.icns` on macOS).

#### Scenario: Titlebar displays Tessel vector logo and wordmark at standard width
- **WHEN** the main window is rendered at standard or wide widths (`width >= 380`) on Windows or macOS
- **THEN** the window title is `"Tessel"`, the platform icon is embedded, and the 32px/32pt titlebar displays the `16×16` `TesselLogoMark` vector emblem next to the `"TESSEL"` wordmark

#### Scenario: Narrow MiniStrip collapses titlebar brand group cleanly
- **WHEN** the window width drops below `380` (`IsMiniStrip == true`)
- **THEN** the titlebar brand group containing `TesselLogoMark` and `"TESSEL"` collapses without clipping or horizontal overflow

### Requirement: Dynamic Titlebar Shortcut Button Hiding and Unclipped Window Controls
The 32px/32pt titlebar MUST always preserve unclipped space for essential window controls (`PIN` and `Minimize`/`Maximize`/`Close` on Windows; traffic-light clearance and `PIN` on macOS) across all valid widths down to `240px`/`240pt`, and MUST dynamically hide the **Devices** (`Ctrl+N`/`⌘N`) and **Processes** (`Ctrl+P`/`⌘P`) shortcut buttons whenever remaining horizontal space cannot fit both or in `MiniStrip` mode, restoring them when widened while keeping keyboard shortcuts active.

#### Scenario: Narrow non-MiniStrip window hides Devices and Processes to keep caption buttons unclipped
- **WHEN** the main window is opened or resized to a narrow non-MiniStrip width where the remaining titlebar space is smaller than the combined width of the **Devices** and **Processes** buttons (such as `460px` or `380px`)
- **THEN** both the **Devices** and **Processes** titlebar buttons collapse cleanly, the `PIN` toggle and `Minimize` / `Maximize` / `Close` window caption buttons remain fully visible and unclipped within window bounds, and `Ctrl+N`/`⌘N` and `Ctrl+P`/`⌘P` keyboard shortcuts continue to open their respective modals

#### Scenario: Widening the window restores Devices and Processes buttons dynamically
- **WHEN** the main window widens from a narrow width (such as `240px` or `460px`) to a width with sufficient horizontal space for both shortcut buttons (such as `620px` or `800px`)
- **THEN** both the **Devices** and **Processes** titlebar buttons reappear cleanly next to `PIN` without overlapping the left cadence pill or clipping the right window controls

#### Scenario: MiniStrip window keeps Devices and Processes hidden down to minimum width
- **WHEN** the window width drops below `380` (`MiniStrip`, down to `240`) so the `TESSEL` brand wordmark collapses
- **THEN** the **Devices** and **Processes** buttons remain hidden instead of popping back in, and the cadence pill, `PIN`, and window controls fit without clipping or horizontal overflow

### Requirement: Complete Telemetry Tile Suite, Auto-Scaling Dual Sparklines, and Null-Gap Alignment
Alongside CPU, Thermals & Power, and NPU, the dashboard MUST render dedicated GPU, Memory, Storage, and Network tiles with live rolling sparklines, auto-scaling dual-series throughput sparklines for Storage (minimum scale floor `1 MiB/s`) and Network (minimum scale floor `128 KiB/s`), and strict null-gap time-axis alignment across every sparkline.

#### Scenario: Storage and Network tiles render dual auto-scaling sparklines
- **WHEN** Storage read/write rates or Network download/upload rates update over the `60s` history window
- **THEN** Storage plots Read and Write series against an auto-scaled range floored at `1 MiB/s` (alongside active % and per-drive details), and Network plots Download and Upload series against an auto-scaled range floored at `128 KiB/s` (alongside connection status, active adapter name, and link speed)

#### Scenario: Sparkline history contains unavailable (`null`) samples
- **WHEN** a metric series contains `null` or non-finite gaps between valid points
- **THEN** the sparkline breaks the stroke cleanly across each gap without compressing horizontal time positions, and renders isolated single valid points as dots

### Requirement: Canonical Metric Formatting (`TelemetryFormatter`)
Both C# and Swift dashboards MUST format all displayed telemetry values using `InvariantCulture` via `TelemetryFormatter` so units, decimals, and `"—"` fallbacks match `shared/conformance-tests/telemetry-formatter.json` identically across Windows and macOS.

#### Scenario: Dashboard and process modals format heterogeneous hardware units
- **WHEN** telemetry snapshots contain percentages, temperatures, wattage, clocks, byte counts, throughput rates, fan RPMs, uptimes, or `null` values
- **THEN** percentages format to `0` decimals on tiles (`1` decimal in process modals), temperatures to rounded `°C`, wattage to `0.0 W` (or `"Shared (APU)"`/`"APU"`), clocks to `0.00 GHz` (`>= 1000 MHz`) or `0 MHz`, memory/storage bytes and rates using binary `1024` units, network throughput using decimal `1000`-based `bps/Kbps/Mbps/Gbps` (`bytes × 8`), fan speeds to comma-grouped `RPM`, uptimes to `[d ]HH:mm:ss`, and unavailable values to `"—"`

### Requirement: High-DPI Framing and Platform Window Chrome Ergonomics
The Windows app MUST declare `PerMonitorV2` DPI awareness, re-measure dynamic titlebar buttons on DPI changes, and apply maximized border padding (`7px`) under frameless `WindowChrome` to avoid off-screen clipping; the macOS app MUST provide native Menu Bar commands under a `Tessel` menu mirroring core titlebar and pane actions.

#### Scenario: Windows frameless window maximizes or moves between monitors with different DPI scaling
- **WHEN** the Windows `MainWindow` transitions to `Maximized` state or moves to a display with a different DPI scale factor
- **THEN** maximized state applies `7px` inner border padding so outer edges are not clipped by the monitor frame, and `OnDpiChanged` invalidates cached titlebar button measurements to re-evaluate shortcut visibility accurately

#### Scenario: macOS user invokes actions from the native Tessel Menu Bar
- **WHEN** the user opens the `Tessel` menu in the macOS Menu Bar
- **THEN** the menu exposes Device Selector (`⌘N`), Process Picker (`⌘P`), Always-on-Top toggle (`⌘T`), Toggle Maximize Focused Pane (`⌘E`), Close Focused Pane (`⌘W`), and Sampling cadence options (`0.5s`, `1s`, `2s`)
