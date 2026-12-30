import Combine
import Foundation
import TesselCore

/// ViewModel item for a single core/thread tile inside the Silicon Die Core Matrix.
public struct CoreTileItem: Identifiable, Equatable, Sendable {
    public var id: Int { index }
    public let index: Int
    public let label: String
    public let loadPercent: Double
    public let loadText: String
    public let severity: MetricSeverity
    public let clockMHz: Double?
    public let temperatureC: Double?
    public let powerWatts: Double?
    public let clockText: String
    public let tempText: String
    public let powerText: String
    public let tooltipText: String
    public let history: [Double?]
    public let heatmapVisual: HeatmapCellVisual

    public init(
        sample: CoreSample,
        history: [Double?],
        temperatureUnit: TemperatureUnit = .celsius,
        warmLoadPercent: Double = ThermalThresholdClassifier.warmLoadPercent,
        hotLoadPercent: Double = ThermalThresholdClassifier.hotLoadPercent,
        showHeatmapGlow: Bool = true
    ) {
        let safeLoad = sample.loadPercent.isFinite ? min(max(sample.loadPercent, 0.0), 100.0) : 0.0
        self.index = sample.index
        self.label = sample.label
        self.loadPercent = safeLoad
        self.loadText = TelemetryFormatter.percent(safeLoad)
        self.severity = ThermalThresholdClassifier.classifyLoad(safeLoad, warmThreshold: warmLoadPercent, hotThreshold: hotLoadPercent)
        self.clockMHz = sample.clockMHz
        self.temperatureC = sample.temperatureC
        self.powerWatts = sample.powerWatts
        self.clockText = TelemetryFormatter.frequencyMHz(sample.clockMHz)
        self.tempText = TelemetryFormatter.temperature(sample.temperatureC, unit: temperatureUnit)
        self.powerText = TelemetryFormatter.watts(sample.powerWatts)
        let sanitized = CoreSample(
            index: sample.index,
            label: sample.label,
            loadPercent: safeLoad,
            clockMHz: sample.clockMHz,
            temperatureC: sample.temperatureC,
            powerWatts: sample.powerWatts
        )
        self.tooltipText = CoreTooltipFormatter.format(sanitized, temperatureUnit: temperatureUnit)
        self.history = history
        let visual = SiliconDieHeatmapMapper.map(safeLoad)
        self.heatmapVisual = showHeatmapGlow
            ? visual
            : HeatmapCellVisual(
                normalizedLoad: visual.normalizedLoad,
                relativeLuminance: visual.relativeLuminance,
                fillColor: visual.fillColor,
                borderColor: visual.borderColor,
                textColor: visual.textColor,
                glowOpacity: 0.0
            )
    }
}

/// Read-only display item for the unified Thermals & Power card.
public struct TemperatureDisplayItem: Identifiable, Equatable, Sendable {
    public let id: String
    public let source: String
    public let label: String
    public let temperatureC: Double
    public let tempText: String
    public let severity: MetricSeverity
    public let thermalBarRatio: Double

    public init(
        index: Int,
        reading: TemperatureReading,
        temperatureUnit: TemperatureUnit = .celsius,
        warmTempC: Double = ThermalThresholdClassifier.warmTempC,
        hotTempC: Double = ThermalThresholdClassifier.hotTempC
    ) {
        self.id = "\(index)-\(reading.source)-\(reading.label)"
        self.source = reading.source
        self.label = reading.label
        self.temperatureC = reading.temperatureC
        self.tempText = TelemetryFormatter.temperature(reading.temperatureC, unit: temperatureUnit)
        self.severity = ThermalThresholdClassifier.classifyTemperature(reading.temperatureC, warmThreshold: warmTempC, hotThreshold: hotTempC)
        self.thermalBarRatio = ThermalThresholdClassifier.computeThermalBarRatio(reading.temperatureC)
    }
}

/// Read-only display item for a physical storage drive.
public struct StorageDriveDisplayItem: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let tempText: String
    public let tempSeverity: MetricSeverity
    public let activeText: String

    public init(
        index: Int,
        drive: StorageDriveTelemetry,
        temperatureUnit: TemperatureUnit = .celsius,
        warmTempC: Double = ThermalThresholdClassifier.warmTempC,
        hotTempC: Double = ThermalThresholdClassifier.hotTempC
    ) {
        self.id = "\(index)-\(drive.name)"
        self.name = drive.name
        self.tempText = TelemetryFormatter.temperature(drive.temperatureC, unit: temperatureUnit)
        self.tempSeverity = ThermalThresholdClassifier.classifyTemperature(drive.temperatureC, warmThreshold: warmTempC, hotThreshold: hotTempC)
        self.activeText = TelemetryFormatter.percent(drive.activePercent)
    }
}

/// Read-only display item for a cooling fan tachometer.
public struct FanDisplayItem: Identifiable, Equatable, Sendable {
    public let id: String
    public let name: String
    public let rpmText: String

    public init(index: Int, fan: FanReading) {
        self.id = "\(index)-\(fan.name)"
        self.name = fan.name
        self.rpmText = TelemetryFormatter.rpm(fan.rpm)
    }
}

/// Formatted row item for the Process Picker list.
public struct ProcessRowItem: Identifiable, Equatable, Sendable {
    public var id: Int { pid }
    public let snapshot: ProcessMetricsSnapshot
    public var pid: Int { snapshot.pid }
    public var name: String { snapshot.name }
    public let pidText: String
    public let cpuText: String
    public let cpuSeverity: MetricSeverity
    public let memoryText: String
    public let diskText: String
    public let gpuText: String

    public init(snapshot: ProcessMetricsSnapshot) {
        self.snapshot = snapshot
        self.pidText = String(snapshot.pid)
        self.cpuText = TelemetryFormatter.percent(snapshot.cpuPercent, decimals: 1)
        self.cpuSeverity = ThermalThresholdClassifier.classifyLoad(snapshot.cpuPercent)
        self.memoryText = TelemetryFormatter.bytes(snapshot.workingSetBytes)
        self.diskText = TelemetryFormatter.bytesPerSec(snapshot.diskBytesPerSec)
        self.gpuText = snapshot.gpuPercent.map { TelemetryFormatter.percent($0, decimals: 1) } ?? TelemetryFormatter.unavailable
    }
}

/// ViewModel for the keyboard-first Process Picker modal (`Cmd+P`).
@MainActor
public final class ProcessPickerViewModel: ObservableObject {
    private var processProvider: ProcessTelemetryProviding
    private var allProcesses: [ProcessMetricsSnapshot] = []

    @Published public var targetDeviceName: String = ""
    public var hasTargetDeviceLabel: Bool { !targetDeviceName.isEmpty }
    public var targetDeviceBadgeText: String { hasTargetDeviceLabel ? "PROCESSES · \(targetDeviceName)" : "" }

    @Published public var searchQuery: String = "" {
        didSet {
            if oldValue != searchQuery {
                rebuildFilteredList()
            }
        }
    }
    @Published public private(set) var sortColumn: ProcessSortColumn = .name
    @Published public private(set) var filteredProcesses: [ProcessRowItem] = []
    @Published public var selectedPid: Int?
    @Published public private(set) var totalProcessCount: Int = 0
    @Published public private(set) var isLoading: Bool = false

    public var filteredCount: Int { filteredProcesses.count }

    public init(processProvider: ProcessTelemetryProviding) {
        self.processProvider = processProvider
    }

    public func setProcessSource(_ provider: ProcessTelemetryProviding, targetDeviceName: String?) {
        self.processProvider = provider
        self.targetDeviceName = targetDeviceName ?? ""
        self.allProcesses = []
        self.totalProcessCount = 0
        self.filteredProcesses = []
        self.selectedPid = nil
    }

    public func refresh() async {
        isLoading = allProcesses.isEmpty
        defer { isLoading = false }
        do {
            let sampled = try await processProvider.sampleProcesses()
            // Omit System Idle Process from both the visible list and total process count
            allProcesses = sampled.filter { !ProcessQueryEngine.isSystemIdleProcess($0) }
            totalProcessCount = allProcesses.count
            rebuildFilteredList()
        } catch {
            // Keep prior list cleanly on transient cancellation/sampling failure
        }
    }

    public func cycleSortLeft() {
        sortColumn = ProcessQueryEngine.cycleSort(sortColumn, delta: -1)
        rebuildFilteredList()
    }

    public func cycleSortRight() {
        sortColumn = ProcessQueryEngine.cycleSort(sortColumn, delta: 1)
        rebuildFilteredList()
    }

    public func setSortColumn(_ column: ProcessSortColumn) {
        sortColumn = column
        rebuildFilteredList()
    }

    public func selectNext() {
        guard !filteredProcesses.isEmpty else { return }
        if let currentPid = selectedPid,
           let idx = filteredProcesses.firstIndex(where: { $0.pid == currentPid }) {
            let nextIdx = min(idx + 1, filteredProcesses.count - 1)
            selectedPid = filteredProcesses[nextIdx].pid
        } else {
            selectedPid = filteredProcesses[0].pid
        }
    }

    public func selectPrevious() {
        guard !filteredProcesses.isEmpty else { return }
        if let currentPid = selectedPid,
           let idx = filteredProcesses.firstIndex(where: { $0.pid == currentPid }) {
            let prevIdx = max(idx - 1, 0)
            selectedPid = filteredProcesses[prevIdx].pid
        } else {
            selectedPid = filteredProcesses[0].pid
        }
    }

    public func snapshot(for pid: Int) -> ProcessMetricsSnapshot? {
        allProcesses.first(where: { $0.pid == pid })
    }

    private func rebuildFilteredList() {
        let sorted = ProcessQueryEngine.filterAndSort(
            processes: allProcesses,
            query: searchQuery,
            sortColumn: sortColumn
        )
        filteredProcesses = sorted.map(ProcessRowItem.init)

        if let current = selectedPid, filteredProcesses.contains(where: { $0.pid == current }) {
            return
        }
        selectedPid = filteredProcesses.first?.pid
    }
}

/// ViewModel for the read-only live Process Detail modal (`Enter`).
@MainActor
public final class ProcessDetailViewModel: ObservableObject {
    private var processProvider: ProcessTelemetryProviding
    private var targetPid: Int?
    private var lastKnown: ProcessMetricsSnapshot?

    @Published public private(set) var targetDeviceName: String = ""

    @Published public private(set) var name: String = TelemetryFormatter.unavailable
    @Published public private(set) var pidText: String = TelemetryFormatter.unavailable
    @Published public private(set) var parentPidText: String = TelemetryFormatter.unavailable
    @Published public private(set) var cpuText: String = TelemetryFormatter.unavailable
    @Published public private(set) var cpuSeverity: MetricSeverity = .unknown
    @Published public private(set) var gpuText: String = TelemetryFormatter.unavailable
    @Published public private(set) var workingSetText: String = TelemetryFormatter.unavailable
    @Published public private(set) var privateRamText: String = TelemetryFormatter.unavailable
    @Published public private(set) var diskIoText: String = TelemetryFormatter.unavailable
    @Published public private(set) var uptimeText: String = TelemetryFormatter.unavailable
    @Published public private(set) var threadCountText: String = TelemetryFormatter.unavailable
    @Published public private(set) var handleCountText: String = TelemetryFormatter.unavailable
    @Published public private(set) var isExited: Bool = false

    public var statusText: String { isExited ? "EXITED" : "RUNNING" }

    public init(processProvider: ProcessTelemetryProviding) {
        self.processProvider = processProvider
    }

    public func setProcessSource(_ provider: ProcessTelemetryProviding, targetDeviceName: String?) {
        self.processProvider = provider
        self.targetDeviceName = targetDeviceName ?? ""
    }

    public func load(pid: Int, known: ProcessMetricsSnapshot?) async {
        targetPid = pid
        lastKnown = known
        if let known {
            apply(snapshot: known)
        } else {
            pidText = String(pid)
        }
        await refresh()
    }

    public func refresh() async {
        guard let pid = targetPid else { return }
        do {
            if let sampled = try await processProvider.sampleSingleProcess(pid: pid, lastKnown: lastKnown) {
                lastKnown = sampled
                apply(snapshot: sampled)
            } else if let prior = lastKnown {
                let exited = prior.withExited(true)
                lastKnown = exited
                apply(snapshot: exited)
            } else {
                isExited = true
            }
        } catch {
            // Preserve last known metrics on transient error
        }
    }

    private func apply(snapshot: ProcessMetricsSnapshot) {
        name = snapshot.name
        pidText = String(snapshot.pid)
        parentPidText = snapshot.parentPid.map(String.init) ?? TelemetryFormatter.unavailable
        cpuText = TelemetryFormatter.percent(snapshot.cpuPercent, decimals: 1)
        cpuSeverity = ThermalThresholdClassifier.classifyLoad(snapshot.cpuPercent)
        gpuText = snapshot.gpuPercent.map { TelemetryFormatter.percent($0, decimals: 1) } ?? TelemetryFormatter.unavailable
        workingSetText = TelemetryFormatter.bytes(snapshot.workingSetBytes)
        privateRamText = TelemetryFormatter.bytes(snapshot.privateBytes)
        diskIoText = TelemetryFormatter.bytesPerSec(snapshot.diskBytesPerSec)
        uptimeText = TelemetryFormatter.uptime(snapshot.uptimeSeconds)
        threadCountText = String(snapshot.threadCount)
        handleCountText = String(snapshot.handleCount)
        isExited = snapshot.isExited
    }
}

/// Primary dashboard ViewModel matching Windows `DashboardViewModel` behavior identically.
@MainActor
public final class DashboardViewModel: ObservableObject {
    private let telemetryProvider: TelemetryProviding
    public let localProcessProvider: ProcessTelemetryProviding
    private let settingsStore: SettingsStoring
    private var pollingTask: Task<Void, Never>?
    private var latestSnapshot: SystemTelemetrySnapshot?
    private var viewportWidth: Double = 1240.0
    private var viewportHeight: Double = 720.0
    private var contentSurfaceWidth: Double = 1240.0
    private var contentSurfaceHeight: Double = 720.0

    public var settings: AppSettings
    public let historyStore: TelemetryHistoryStore
    public let processPicker: ProcessPickerViewModel
    public let processDetail: ProcessDetailViewModel

    // Window & Preferences
    @Published public private(set) var samplingIntervalMs: Int
    @Published public private(set) var alwaysOnTop: Bool
    @Published public private(set) var coreDisplayMode: CoreDisplayMode
    @Published public private(set) var layoutMode: DashboardLayoutMode = .wide
    @Published public private(set) var layoutDisposition: PackingDisposition = .leftAnchored
    @Published public private(set) var currentPackingPlan: BentoPackingPlan = BentoGridPackingSolver.solve(viewportWidth: 1240, viewportHeight: 720, includeNpu: false)
    @Published public private(set) var isPickerOpen: Bool = false
    @Published public private(set) var isDetailOpen: Bool = false

    // CPU
    @Published public private(set) var cpuName: String = "CPU"
    @Published public private(set) var coreCountSummary: String = TelemetryFormatter.unavailable
    @Published public private(set) var hasDistinctLogicalThreads: Bool = false
    @Published public private(set) var cpuLoadText: String = TelemetryFormatter.unavailable
    @Published public private(set) var cpuSeverity: MetricSeverity = .unknown
    @Published public private(set) var cpuClockText: String = TelemetryFormatter.unavailable
    @Published public private(set) var cpuTempText: String = TelemetryFormatter.unavailable
    @Published public private(set) var cpuTempSeverity: MetricSeverity = .unknown
    @Published public private(set) var cpuPowerText: String = TelemetryFormatter.unavailable
    @Published public private(set) var cpuHistory: [Double?] = []
    @Published public private(set) var coreTiles: [CoreTileItem] = []

    // GPU
    @Published public private(set) var gpuName: String = "GPU"
    @Published public private(set) var gpuUtilText: String = TelemetryFormatter.unavailable
    @Published public private(set) var gpuSeverity: MetricSeverity = .unknown
    @Published public private(set) var gpuClockText: String = TelemetryFormatter.unavailable
    @Published public private(set) var gpuTempText: String = TelemetryFormatter.unavailable
    @Published public private(set) var gpuTempSeverity: MetricSeverity = .unknown
    @Published public private(set) var gpuHotspotTempText: String = TelemetryFormatter.unavailable
    @Published public private(set) var gpuPowerText: String = TelemetryFormatter.unavailable
    @Published public private(set) var gpuVramText: String = TelemetryFormatter.unavailable
    @Published public private(set) var gpuSharedMemText: String = TelemetryFormatter.unavailable
    @Published public private(set) var gpuHistory: [Double?] = []

    // Memory
    @Published public private(set) var memoryPercentText: String = TelemetryFormatter.unavailable
    @Published public private(set) var memorySeverity: MetricSeverity = .unknown
    @Published public private(set) var memoryUsedTotalText: String = TelemetryFormatter.unavailable
    @Published public private(set) var memoryAvailableText: String = TelemetryFormatter.unavailable
    @Published public private(set) var memoryCommittedText: String = TelemetryFormatter.unavailable
    @Published public private(set) var memoryCachedText: String = TelemetryFormatter.unavailable
    @Published public private(set) var memoryHistory: [Double?] = []

    // Thermals & Power
    @Published public private(set) var peakTempText: String = TelemetryFormatter.unavailable
    @Published public private(set) var peakTempSeverity: MetricSeverity = .unknown
    @Published public private(set) var peakTempBarRatio: Double = 0.0
    @Published public private(set) var temperatures: [TemperatureDisplayItem] = []
    @Published public private(set) var powerCpuText: String = TelemetryFormatter.unavailable
    @Published public private(set) var powerGpuText: String = TelemetryFormatter.unavailable
    @Published public private(set) var powerTotalText: String = TelemetryFormatter.unavailable
    @Published public private(set) var thermalsPowerMicroWattText: String = TelemetryFormatter.unavailable
    @Published public private(set) var fans: [FanDisplayItem] = []
    @Published public private(set) var fansSummaryText: String = TelemetryFormatter.unavailable
    @Published public private(set) var batterySummaryText: String = "AC / Desktop"
    @Published public private(set) var batteryPowerText: String = TelemetryFormatter.unavailable

    // Storage
    @Published public private(set) var storageReadText: String = TelemetryFormatter.unavailable
    @Published public private(set) var storageWriteText: String = TelemetryFormatter.unavailable
    @Published public private(set) var storageActiveText: String = TelemetryFormatter.unavailable
    @Published public private(set) var storageSeverity: MetricSeverity = .unknown
    @Published public private(set) var storageDrives: [StorageDriveDisplayItem] = []
    @Published public private(set) var storageReadHistory: [Double?] = []
    @Published public private(set) var storageWriteHistory: [Double?] = []

    // Network
    @Published public private(set) var networkAdapterName: String = TelemetryFormatter.unavailable
    @Published public private(set) var networkDownloadText: String = TelemetryFormatter.unavailable
    @Published public private(set) var networkUploadText: String = TelemetryFormatter.unavailable
    @Published public private(set) var networkLinkSpeedText: String = TelemetryFormatter.unavailable
    @Published public private(set) var networkStatusText: String = "Disconnected"
    @Published public private(set) var networkDownloadHistory: [Double?] = []
    @Published public private(set) var networkUploadHistory: [Double?] = []

    // NPU
    @Published public private(set) var hasNpu: Bool = false
    @Published public private(set) var npuName: String = "NPU / AI Accelerator"
    @Published public private(set) var npuUtilText: String = TelemetryFormatter.unavailable
    @Published public private(set) var npuSeverity: MetricSeverity = .unknown
    @Published public private(set) var npuHistory: [Double?] = []

    // Collapsed-tile hover tooltips
    @Published public private(set) var cpuTileTooltip: String = "CPU"
    @Published public private(set) var gpuTileTooltip: String = "GPU"
    @Published public private(set) var memoryTileTooltip: String = "Memory"
    @Published public private(set) var thermalsPowerTileTooltip: String = "Thermals & Power"
    @Published public private(set) var storageTileTooltip: String = "Storage"
    @Published public private(set) var networkTileTooltip: String = "Network"
    @Published public private(set) var npuTileTooltip: String = "NPU / AI"

    // Customization & live controls
    @Published public private(set) var showSparklineFill: Bool = true
    @Published public private(set) var showHeatmapGlow: Bool = true
    @Published public private(set) var isPollingPaused: Bool = false
    @Published public private(set) var visibleTiles: [DashboardTileId] = AppSettings.coreNonNpuTiles
    public private(set) var peakTemperatureC: Double?
    public var onSnapshotApplied: ((SystemTelemetrySnapshot) -> Void)?

    public var isMiniStrip: Bool { layoutMode == .miniStrip }
    public var isAnyModalOpen: Bool { isPickerOpen || isDetailOpen }
    public var isFastCadence: Bool { samplingIntervalMs == AppSettings.fastIntervalMs }
    public var isDefaultCadence: Bool { samplingIntervalMs == AppSettings.defaultIntervalMs }
    public var isSlowCadence: Bool { samplingIntervalMs == AppSettings.slowIntervalMs }

    public init(
        telemetryProvider: TelemetryProviding,
        processProvider: ProcessTelemetryProviding,
        settingsStore: SettingsStoring,
        autoStartPolling: Bool = true
    ) {
        self.telemetryProvider = telemetryProvider
        self.localProcessProvider = processProvider
        self.settingsStore = settingsStore

        var loaded = settingsStore.load()
        loaded.samplingIntervalMs = AppSettings.normalizeSamplingIntervalMs(loaded.samplingIntervalMs)
        self.settings = loaded
        self.samplingIntervalMs = loaded.samplingIntervalMs
        self.alwaysOnTop = loaded.alwaysOnTop
        self.coreDisplayMode = loaded.coreDisplayMode
        self.showSparklineFill = loaded.showSparklineFill
        self.showHeatmapGlow = loaded.showHeatmapGlow
        self.visibleTiles = loaded.resolveVisibleTiles(includeNpu: false)

        self.historyStore = TelemetryHistoryStore(
            samplingIntervalMs: loaded.samplingIntervalMs,
            historyWindowSeconds: loaded.historyWindowSeconds
        )
        self.processPicker = ProcessPickerViewModel(processProvider: processProvider)
        self.processDetail = ProcessDetailViewModel(processProvider: processProvider)

        updateViewportSize(width: loaded.windowWidth, height: max(1.0, loaded.windowHeight - 34.0))

        if autoStartPolling {
            startPolling()
        }
    }

    public func startPolling() {
        guard pollingTask == nil else { return }
        pollingTask = Task { [weak self] in
            while !Task.isCancelled {
                guard let self else { break }
                await self.sampleOnce()
                let intervalMs = self.samplingIntervalMs
                try? await Task.sleep(nanoseconds: UInt64(intervalMs) * 1_000_000)
            }
        }
    }

    public func stopPolling() {
        pollingTask?.cancel()
        pollingTask = nil
        pickerFollowUpTask?.cancel()
        pickerFollowUpTask = nil
    }

    public func sampleOnce() async {
        do {
            let snapshot = try await telemetryProvider.sample()
            applyTelemetrySnapshot(snapshot)

            if isPickerOpen {
                await processPicker.refresh()
            } else if isDetailOpen {
                await processDetail.refresh()
            }
        } catch {
            // Keep prior snapshot intact on transient errors
        }
    }

    public func setSamplingInterval(_ ms: Int) {
        let normalized = AppSettings.normalizeSamplingIntervalMs(ms)
        let changed = normalized != samplingIntervalMs
        samplingIntervalMs = normalized
        settings.samplingIntervalMs = normalized
        historyStore.resizeForInterval(normalized)
        refreshHistoriesFromStore()
        settingsStore.save(settings)

        if changed && pollingTask != nil {
            stopPolling()
            startPolling()
        }
    }

    public func syncCadenceFromWorkspace(_ ms: Int) {
        let normalized = AppSettings.normalizeSamplingIntervalMs(ms)
        samplingIntervalMs = normalized
        settings.samplingIntervalMs = normalized
        historyStore.resizeForInterval(normalized)
        refreshHistoriesFromStore()
    }

    public func toggleAlwaysOnTop() {
        alwaysOnTop.toggle()
        settings.alwaysOnTop = alwaysOnTop
        settingsStore.save(settings)
    }

    public func setCoreDisplayMode(_ mode: CoreDisplayMode) {
        coreDisplayMode = mode
        settings.coreDisplayMode = mode
        settingsStore.save(settings)
        if let latest = latestSnapshot {
            refreshCoreTiles(latest)
        }
    }

    private var pickerFollowUpTask: Task<Void, Never>?

    public func openProcessPicker() async {
        pickerFollowUpTask?.cancel()
        pickerFollowUpTask = nil
        isDetailOpen = false
        isPickerOpen = true
        await processPicker.refresh()

        // If progressive first snapshot returned baseline zeroes, schedule a fast ~250ms delta follow-up
        let allZero = !processPicker.filteredProcesses.isEmpty &&
            processPicker.filteredProcesses.allSatisfy { $0.snapshot.cpuPercent <= 0.0 && $0.snapshot.diskBytesPerSec <= 0.0 }
        if allZero && isPickerOpen {
            pickerFollowUpTask = Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: 250_000_000)
                guard let self, !Task.isCancelled, self.isPickerOpen else { return }
                await self.processPicker.refresh()
            }
        }
    }

    public func openProcessDetail(pid: Int) async {
        pickerFollowUpTask?.cancel()
        pickerFollowUpTask = nil
        let known = processPicker.snapshot(for: pid)
        isPickerOpen = false
        isDetailOpen = true
        await processDetail.load(pid: pid, known: known)
    }

    public func closeActiveModal() {
        pickerFollowUpTask?.cancel()
        pickerFollowUpTask = nil
        if isDetailOpen {
            isDetailOpen = false
        } else if isPickerOpen {
            isPickerOpen = false
        }
    }

    public func updateViewportSize(width: Double, height: Double) {
        viewportWidth = (width.isFinite && width > 0) ? width : 1240.0
        viewportHeight = (height.isFinite && height > 0) ? height : 720.0
        contentSurfaceWidth = viewportWidth
        contentSurfaceHeight = viewportHeight
        layoutMode = LayoutModeResolver.resolve(width: viewportWidth)
        updatePackingPlan()
    }

    public func updateContentSurfaceSize(width: Double, height: Double) {
        contentSurfaceWidth = (width.isFinite && width > 0) ? width : viewportWidth
        contentSurfaceHeight = (height.isFinite && height > 0) ? height : viewportHeight
        updatePackingPlan()
    }

    public func saveWindowBounds(left: Double, top: Double, width: Double, height: Double) {
        guard left.isFinite, top.isFinite, width.isFinite, height.isFinite else { return }
        settings.windowLeft = left
        settings.windowTop = top
        settings.windowWidth = max(WindowBoundsClamper.minWidth, width)
        settings.windowHeight = max(WindowBoundsClamper.minHeight, height)
        settingsStore.save(settings)
    }

    public func applyPreferences(_ source: AppSettings) {
        settings.temperatureUnit = source.temperatureUnit
        settings.networkUnit = source.networkUnit
        settings.historyWindowSeconds = AppSettings.normalizeHistoryWindowSeconds(source.historyWindowSeconds)
        settings.warmTempC = source.warmTempC
        settings.hotTempC = source.hotTempC
        settings.warmLoadPercent = source.warmLoadPercent
        settings.hotLoadPercent = source.hotLoadPercent
        settings.hiddenTiles = AppSettings.normalizeHiddenTiles(source.hiddenTiles)
        settings.showSparklineFill = source.showSparklineFill
        settings.showHeatmapGlow = source.showHeatmapGlow
        settings.coreDisplayMode = source.coreDisplayMode

        showSparklineFill = settings.showSparklineFill
        showHeatmapGlow = settings.showHeatmapGlow
        coreDisplayMode = settings.coreDisplayMode

        historyStore.resizeForWindow(historyWindowSeconds: settings.historyWindowSeconds, samplingIntervalMs: samplingIntervalMs)
        refreshHistoriesFromStore()
        visibleTiles = settings.resolveVisibleTiles(includeNpu: hasNpu)

        if let latest = latestSnapshot {
            applyTelemetrySnapshot(latest, recordHistory: false)
        } else {
            updatePackingPlan()
        }
    }

    public func clearHistory() {
        historyStore.clear()
        refreshHistoriesFromStore()
    }

    public func togglePausePolling() {
        if isPollingPaused {
            isPollingPaused = false
            startPolling()
        } else {
            isPollingPaused = true
            stopPolling()
        }
    }

    public func applyTelemetrySnapshot(_ snapshot: SystemTelemetrySnapshot, recordHistory: Bool = true) {
        if recordHistory && isPollingPaused { return }
        latestSnapshot = snapshot
        if recordHistory {
            historyStore.recordSnapshot(snapshot)
        }

        let tempUnit = settings.temperatureUnit
        let netUnit = settings.networkUnit
        let warmTemp = settings.warmTempC
        let hotTemp = settings.hotTempC
        let warmLoad = settings.warmLoadPercent
        let hotLoad = settings.hotLoadPercent

        // CPU
        let cpu = snapshot.cpu
        cpuName = cpu.name
        hasDistinctLogicalThreads = cpu.logicalThreadCount > cpu.physicalCoreCount && cpu.physicalCoreCount > 0
        coreCountSummary = cpu.physicalCoreCount == cpu.logicalThreadCount
            ? "\(cpu.physicalCoreCount)C"
            : "\(cpu.physicalCoreCount)C / \(cpu.logicalThreadCount)T"
        cpuLoadText = TelemetryFormatter.percent(cpu.totalLoadPercent)
        cpuSeverity = ThermalThresholdClassifier.classifyLoad(cpu.totalLoadPercent, warmThreshold: warmLoad, hotThreshold: hotLoad)
        cpuClockText = TelemetryFormatter.frequencyMHz(cpu.clockMHz)
        cpuTempText = TelemetryFormatter.temperature(cpu.packageTempC, unit: tempUnit)
        cpuTempSeverity = ThermalThresholdClassifier.classifyTemperature(cpu.packageTempC, warmThreshold: warmTemp, hotThreshold: hotTemp)
        cpuPowerText = TelemetryFormatter.watts(cpu.powerWatts)
        refreshCoreTiles(snapshot)

        // GPU
        let gpu = snapshot.gpu
        gpuName = gpu.name
        gpuUtilText = TelemetryFormatter.percent(gpu.utilizationPercent)
        gpuSeverity = ThermalThresholdClassifier.classifyLoad(gpu.utilizationPercent, warmThreshold: warmLoad, hotThreshold: hotLoad)
        gpuClockText = TelemetryFormatter.frequencyMHz(gpu.coreClockMHz)
        gpuTempText = TelemetryFormatter.temperature(gpu.temperatureC, unit: tempUnit)
        gpuTempSeverity = ThermalThresholdClassifier.classifyTemperature(gpu.temperatureC, warmThreshold: warmTemp, hotThreshold: hotTemp)
        gpuHotspotTempText = TelemetryFormatter.temperature(gpu.hotspotTempC, unit: tempUnit)
        gpuPowerText = TelemetryFormatter.gpuPower(gpu.powerWatts, isSharedPackagePower: gpu.isSharedPackagePower, compact: false)
        gpuVramText = Self.formatVram(usedMb: gpu.vramUsedMB, totalMb: gpu.vramTotalMB)
        gpuSharedMemText = TelemetryFormatter.megabytes(gpu.sharedMemoryUsedMB)

        // Memory
        let mem = snapshot.memory
        memoryPercentText = TelemetryFormatter.percent(mem.usedPercent)
        memorySeverity = ThermalThresholdClassifier.classifyLoad(mem.usedPercent, warmThreshold: warmLoad, hotThreshold: hotLoad)
        memoryUsedTotalText = "\(TelemetryFormatter.formatFixedAwayFromZero(mem.usedGB, decimals: 1)) / \(TelemetryFormatter.formatFixedAwayFromZero(mem.totalGB, decimals: 1)) GB"
        memoryAvailableText = "\(TelemetryFormatter.formatFixedAwayFromZero(mem.availableGB, decimals: 1)) GB"
        memoryCommittedText = Self.formatCommitted(committedGb: mem.committedGB, limitGb: mem.commitLimitGB)
        memoryCachedText = mem.cachedGB.map { "\(TelemetryFormatter.formatFixedAwayFromZero($0, decimals: 1)) GB" } ?? TelemetryFormatter.unavailable

        // Thermals & Power
        temperatures = snapshot.temperatures.enumerated().map {
            TemperatureDisplayItem(index: $0.offset, reading: $0.element, temperatureUnit: tempUnit, warmTempC: warmTemp, hotTempC: hotTemp)
        }
        var peakCandidates: [Double] = snapshot.temperatures.map(\.temperatureC).filter(\.isFinite)
        if let ct = cpu.packageTempC, ct.isFinite { peakCandidates.append(ct) }
        if let gt = gpu.temperatureC, gt.isFinite { peakCandidates.append(gt) }
        let peakTemp = peakCandidates.max()
        peakTemperatureC = peakTemp
        peakTempText = TelemetryFormatter.temperature(peakTemp, unit: tempUnit)
        peakTempSeverity = ThermalThresholdClassifier.classifyTemperature(peakTemp, warmThreshold: warmTemp, hotThreshold: hotTemp)
        peakTempBarRatio = ThermalThresholdClassifier.computeThermalBarRatio(peakTemp)

        let power = snapshot.powerCooling
        powerCpuText = TelemetryFormatter.watts(power.cpuPowerWatts)
        powerGpuText = TelemetryFormatter.gpuPower(power.gpuPowerWatts ?? gpu.powerWatts, isSharedPackagePower: gpu.isSharedPackagePower, compact: true)
        powerTotalText = TelemetryFormatter.watts(power.totalSystemWatts)
        let microWattValue = power.totalSystemWatts ?? power.cpuPowerWatts ?? power.gpuPowerWatts
        thermalsPowerMicroWattText = TelemetryFormatter.watts(microWattValue)

        fans = power.fans.enumerated().map { FanDisplayItem(index: $0.offset, fan: $0.element) }
        fansSummaryText = fans.first?.rpmText ?? TelemetryFormatter.unavailable

        let bat = power.battery
        let batChargeText = bat.isPresent ? TelemetryFormatter.percent(bat.chargePercent) : TelemetryFormatter.unavailable
        let batStatusText: String
        if bat.isPresent, let status = bat.statusText, !status.trimmingCharacters(in: .whitespaces).isEmpty {
            batStatusText = status
        } else if bat.isPresent {
            batStatusText = (bat.isCharging == true) ? "Charging" : "Discharging"
        } else {
            batStatusText = "AC Power"
        }
        batteryPowerText = (bat.isPresent && bat.powerWatts != nil) ? TelemetryFormatter.watts(abs(bat.powerWatts!)) : TelemetryFormatter.unavailable
        batterySummaryText = bat.isPresent ? "\(batChargeText) (\(batStatusText))" : "AC / Desktop"

        // Storage
        let sto = snapshot.storage
        storageReadText = TelemetryFormatter.bytesPerSec(sto.totalReadBytesPerSec)
        storageWriteText = TelemetryFormatter.bytesPerSec(sto.totalWriteBytesPerSec)
        storageActiveText = TelemetryFormatter.percent(sto.maxActivePercent)
        storageSeverity = ThermalThresholdClassifier.classifyLoad(sto.maxActivePercent, warmThreshold: warmLoad, hotThreshold: hotLoad)
        storageDrives = sto.drives.enumerated().map {
            StorageDriveDisplayItem(index: $0.offset, drive: $0.element, temperatureUnit: tempUnit, warmTempC: warmTemp, hotTempC: hotTemp)
        }

        // Network
        let net = snapshot.network
        networkAdapterName = net.adapterName
        networkDownloadText = TelemetryFormatter.networkRate(net.downloadBytesPerSec, unit: netUnit)
        networkUploadText = TelemetryFormatter.networkRate(net.uploadBytesPerSec, unit: netUnit)
        networkLinkSpeedText = net.linkSpeedText ?? TelemetryFormatter.unavailable
        networkStatusText = net.isConnected ? "Connected" : "Disconnected"

        // NPU
        let npu = snapshot.npu
        hasNpu = npu.isAvailable
        npuName = (npu.isAvailable && !(npu.name ?? "").isEmpty) ? npu.name! : "NPU / AI Accelerator"
        npuUtilText = npu.isAvailable ? TelemetryFormatter.percent(npu.utilizationPercent) : TelemetryFormatter.unavailable
        npuSeverity = npu.isAvailable ? ThermalThresholdClassifier.classifyLoad(npu.utilizationPercent, warmThreshold: warmLoad, hotThreshold: hotLoad) : .unknown

        visibleTiles = settings.resolveVisibleTiles(includeNpu: hasNpu)
        refreshHistoriesFromStore()
        updatePackingPlan()
        updateTileTooltips()

        if recordHistory {
            onSnapshotApplied?(snapshot)
        }
    }

    private func refreshCoreTiles(_ snapshot: SystemTelemetrySnapshot) {
        let sourceCores: [CoreSample]
        if coreDisplayMode == .physical {
            sourceCores = !snapshot.cpu.physicalCores.isEmpty
                ? snapshot.cpu.physicalCores
                : CoreAggregator.aggregatePhysicalCores(logicalThreads: snapshot.cpu.logicalThreads, physicalCoreCount: snapshot.cpu.physicalCoreCount)
        } else {
            sourceCores = snapshot.cpu.logicalThreads
        }

        coreTiles = sourceCores.map { sample in
            CoreTileItem(
                sample: sample,
                history: historyStore.getCoreHistory(mode: coreDisplayMode, coreIndex: sample.index),
                temperatureUnit: settings.temperatureUnit,
                warmLoadPercent: settings.warmLoadPercent,
                hotLoadPercent: settings.hotLoadPercent,
                showHeatmapGlow: settings.showHeatmapGlow
            )
        }
    }

    private func refreshHistoriesFromStore() {
        cpuHistory = historyStore.getCpuHistory()
        gpuHistory = historyStore.getGpuHistory()
        memoryHistory = historyStore.getMemoryHistory()
        storageReadHistory = historyStore.getStorageReadHistory()
        storageWriteHistory = historyStore.getStorageWriteHistory()
        networkDownloadHistory = historyStore.getNetworkDownloadHistory()
        networkUploadHistory = historyStore.getNetworkUploadHistory()
        npuHistory = historyStore.getNpuHistory()
    }

    private func updatePackingPlan() {
        let allowMini = layoutMode == .miniStrip
        let tiles = settings.resolveVisibleTiles(includeNpu: hasNpu)
        visibleTiles = tiles
        let plan = BentoGridPackingSolver.solveVisible(
            viewportWidth: contentSurfaceWidth,
            viewportHeight: contentSurfaceHeight,
            visibleTiles: tiles,
            allowMiniStrip: allowMini
        )
        currentPackingPlan = plan
        layoutDisposition = plan.disposition
    }

    private func updateTileTooltips() {
        let isSharedApu = latestSnapshot.map {
            ($0.powerCooling.gpuPowerWatts ?? $0.gpu.powerWatts) == nil && $0.gpu.isSharedPackagePower
        } ?? false

        let gpuPowerTip = isSharedApu ? "Shared with CPU Package (\(powerCpuText))" : gpuPowerText

        cpuTileTooltip = "\(cpuName) (\(coreCountSummary))\nLoad: \(cpuLoadText)  •  Clock: \(cpuClockText)  •  Temp: \(cpuTempText)  •  Power: \(cpuPowerText)"
        gpuTileTooltip = "\(gpuName)\nUtil: \(gpuUtilText)  •  Temp: \(gpuTempText) (Hotspot: \(gpuHotspotTempText))\nClock: \(gpuClockText)  •  Power: \(gpuPowerTip)\nVRAM: \(gpuVramText)  •  Shared: \(gpuSharedMemText)"
        memoryTileTooltip = "Memory: \(memoryPercentText) (\(memoryUsedTotalText))\nAvailable: \(memoryAvailableText)  •  Committed: \(memoryCommittedText)  •  Cached: \(memoryCachedText)"

        let tempLines = temperatures.isEmpty
            ? "  No thermal sensors exposed (—)"
            : temperatures.map { "  \($0.source) • \($0.label): \($0.tempText)" }.joined(separator: "\n")
        let fanLines = fans.isEmpty
            ? TelemetryFormatter.unavailable
            : fans.map { "\($0.name): \($0.rpmText)" }.joined(separator: ", ")
        thermalsPowerTileTooltip = "Thermals & Power (Peak \(peakTempText))\nCPU: \(powerCpuText)  •  GPU: \(gpuPowerTip)  •  System: \(powerTotalText)\nSensors:\n\(tempLines)\nFans: \(fanLines)\nBattery: \(batterySummaryText) (\(batteryPowerText))"

        let driveLines = storageDrives.isEmpty
            ? ""
            : "\n" + storageDrives.map { "  \($0.name): Active \($0.activeText) • \($0.tempText)" }.joined(separator: "\n")
        storageTileTooltip = "Storage (Active \(storageActiveText))\nRead: \(storageReadText)  •  Write: \(storageWriteText)\(driveLines)"

        networkTileTooltip = "Network (\(networkStatusText))\nDown: \(networkDownloadText)  •  Up: \(networkUploadText)\nAdapter: \(networkAdapterName)  •  Link: \(networkLinkSpeedText)"
        npuTileTooltip = "\(npuName)\nUtilization: \(npuUtilText)"
    }

    private static func formatVram(usedMb: Double?, totalMb: Double?) -> String {
        let used = TelemetryFormatter.megabytes(usedMb)
        if used == TelemetryFormatter.unavailable { return TelemetryFormatter.unavailable }
        let total = TelemetryFormatter.megabytes(totalMb)
        return total == TelemetryFormatter.unavailable ? used : "\(used) / \(total)"
    }

    private static func formatCommitted(committedGb: Double?, limitGb: Double?) -> String {
        guard let c = committedGb, c.isFinite, c >= 0 else { return TelemetryFormatter.unavailable }
        if let l = limitGb, l.isFinite, l > 0 {
            return "\(TelemetryFormatter.formatFixedAwayFromZero(c, decimals: 1)) / \(TelemetryFormatter.formatFixedAwayFromZero(l, decimals: 1)) GB"
        }
        return "\(TelemetryFormatter.formatFixedAwayFromZero(c, decimals: 1)) GB"
    }
}
