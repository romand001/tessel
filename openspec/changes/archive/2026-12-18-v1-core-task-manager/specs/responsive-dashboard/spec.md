## Purpose

Presents all live hardware telemetry on a single resizable, zero-scroll WPF page styled with the dark-first Obsidian Telemetry design system, using a Luminous Intensity Heatmap ("Silicon Die" grid) for CPU cores, an aspect-ratio-aware grid packing solver across all window proportions, a unified Thermals & Power tile, and adaptive inside-tile density tiers.

## ADDED Requirements

### Requirement: Obsidian Telemetry Visual System
The dashboard MUST use a dark-first Obsidian Telemetry theme featuring a deep matte charcoal canvas, subtly elevated card surfaces, 1px hairline borders, tabular monospace numeric readouts, and restrained functional accents that shift toward amber/coral only as load or temperature enters elevated ranges.

#### Scenario: Normal vs elevated thermal readout
- **WHEN** a hardware temperature transitions from nominal range into warm or hot thresholds
- **THEN** the numeric readout and accent indicator shift smoothly from neutral/cool cyan to amber (warm) or coral (hot) while maintaining high text contrast and tabular alignment

#### Scenario: Unavailable sensor rendering
- **WHEN** a metric in the live snapshot is unavailable (`null`)
- **THEN** the corresponding readout displays `"—"` cleanly without blank errors or layout jitter

### Requirement: Luminous Intensity Heatmap ("Silicon Die" Grid) for CPU Cores
The CPU card MUST render per-core and per-thread utilization as a tightly packed Luminous Intensity Heatmap ("Silicon Die" grid) that brightens smoothly along a continuous linear-RGB luminance curve (deep charcoal/slate -> crisp cyan -> warm amber -> hot coral glow), showing each cell's label and load percentage with `>= 4.5:1` WCAG text contrast, hover clock/temperature tooltips, and Physical Core vs. Logical Thread toggling.

#### Scenario: Core load increases from idle to peak
- **WHEN** core utilization rises from `0%` through moderate (`40%`), elevated (`72%`), and peak (`100%`) ranges
- **THEN** the cell fill luminance increases strictly monotonically from deep charcoal/slate through cyan and warm amber to hot coral glow, text color maintains at least `4.5:1` WCAG contrast, and peak cells emit a luminous highlight

#### Scenario: User toggles Physical Cores vs Logical Threads
- **WHEN** the user clicks the Physical/Logical toggle on the CPU card
- **THEN** the Silicon Die grid immediately recomputes balanced matrix rows and columns for the active core or thread count while preserving hover clock/temperature tooltips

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
The dashboard MUST combine temperature sensors and power/cooling telemetry into a single unified `"Thermals & Power"` tile displaying peak temperature, CPU/GPU/System wattage, fluid horizontal thermal intensity bars per sensor, cooling fans, and battery status, yielding `6` total tiles when NPU is unavailable and `7` total tiles when NPU is available with a compact proportional box assigned to NPU.

#### Scenario: NPU telemetry is unavailable vs available
- **WHEN** the telemetry snapshot toggles `Npu.IsAvailable` between `false` and `true`
- **THEN** the dashboard switches seamlessly between `6` tiles (without NPU) and `7` tiles (with NPU in a compact proportional box) while still filling `100%` of the viewport with zero orphan holes

#### Scenario: Unified Thermals & Power renders sensors and wattage
- **WHEN** temperature, wattage, fan, or battery readings update (including partial `null` sensors)
- **THEN** the unified `"Thermals & Power"` tile renders proportional horizontal thermal intensity bars alongside CPU/GPU/SYS wattage and cooling/battery status, degrading unavailable fields cleanly to `"—"`

### Requirement: Fluid Visual Stretching and Inside-Tile Adaptive Density Tiers
Primary charts, sparklines, thermal intensity bars, and the Silicon Die grid inside each tile MUST stretch fluidly (`Height="*"`) to eliminate dead bottom space, and each tile MUST adapt across `Full`, `Compact`, and `Micro` density tiers as its allocated box shrinks so secondary details collapse cleanly into hover tooltips without clipping or overlapping hero metrics.

#### Scenario: Tile shrinks into Compact or Micro density tier
- **WHEN** a tile's allocated width or height drops below `Compact` (`< 230px` wide or `< 200px` tall) or `Micro` (`< 175px` wide or `< 125px` tall, or `< 145px` tall for `Thermals & Power`) thresholds
- **THEN** secondary labels and extra sub-rows collapse cleanly while hero numbers and fluid visuals stay legible without clipping, and all collapsed details remain accessible in the tile's hover tooltip

### Requirement: Window Ergonomics and Local Preference Persistence
The application MUST support an always-on-top toggle (`Ctrl+T`), sampling rate switching (`0.5s / 1s / 2s`), and automatic persistence of normal window bounds (`RestoreBounds`), always-on-top state, sampling interval, and core view mode across restarts without overwriting saved bounds with minimized geometry.

#### Scenario: User pins window always-on-top and restarts
- **WHEN** the user presses `Ctrl+T` to enable always-on-top, resizes the window to a side-monitor strip, closes the app (even while minimized or maximized), and relaunches it
- **THEN** the app restores the last normal window position and size (clamped to visible screen bounds), always-on-top state, core view mode, and sampling cadence
