## MODIFIED Requirements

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
