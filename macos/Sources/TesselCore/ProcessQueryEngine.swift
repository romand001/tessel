import Foundation

/// Sortable columns cycled via Option+Left/Right (macOS) or Alt+Left/Right (Windows) in the Process Picker.
public enum ProcessSortColumn: String, Codable, Equatable, Sendable, CaseIterable {
    case name = "Name"
    case cpu = "Cpu"
    case memory = "Memory"
    case gpu = "Gpu"
    case disk = "Disk"
    case pid = "Pid"
}

/// Pure filtering and sorting engine for the live Process Picker.
public enum ProcessQueryEngine {
    private static let sortOrder: [ProcessSortColumn] = [
        .name,
        .cpu,
        .memory,
        .gpu,
        .disk,
        .pid
    ]

    /// Steps forward (+1) or backward (-1) with wrap-around.
    public static func cycleSort(_ current: ProcessSortColumn, delta: Int) -> ProcessSortColumn {
        let idx = sortOrder.firstIndex(of: current) ?? 0
        let len = sortOrder.count
        let next = ((idx + delta) % len + len) % len
        return sortOrder[next]
    }

    /// Returns true when a column naturally sorts highest-first (resource metrics),
    /// and false when it sorts ascending (Name, PID).
    public static func isDescendingByDefault(_ column: ProcessSortColumn) -> Bool {
        switch column {
        case .name, .pid:
            return false
        default:
            return true
        }
    }

    /// Human-readable short column label for the active sort indicator.
    public static func columnLabel(_ column: ProcessSortColumn) -> String {
        switch column {
        case .name: return "NAME"
        case .cpu: return "CPU"
        case .memory: return "MEM"
        case .gpu: return "GPU"
        case .disk: return "DISK"
        case .pid: return "PID"
        }
    }

    /// Returns true for non-inspectable kernel idle placeholder entries
    /// (such as Windows PID 0 "System Idle Process") that should be omitted from the process list.
    public static func isSystemIdleProcess(_ process: ProcessMetricsSnapshot) -> Bool {
        if process.pid <= 0 {
            return true
        }
        let trimmedName = process.name.trimmingCharacters(in: .whitespacesAndNewlines)
        return ordinalCaseInsensitiveCompare(trimmedName, "System Idle Process") == .orderedSame
    }

    /// Filters processes by ordinal case-insensitive name substring or PID substring and sorts deterministically.
    public static func filterAndSort(
        processes: [ProcessMetricsSnapshot],
        query: String?,
        sortColumn: ProcessSortColumn
    ) -> [ProcessMetricsSnapshot] {
        let trimmed = (query ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let upperQuery = trimmed.uppercased()

        // Always omit non-inspectable System Idle Process entries
        let visible = processes.filter { !isSystemIdleProcess($0) }

        let filtered: [ProcessMetricsSnapshot]
        if trimmed.isEmpty {
            filtered = visible
        } else {
            filtered = visible.filter { proc in
                proc.name.uppercased().contains(upperQuery) || String(proc.pid).contains(trimmed)
            }
        }

        return filtered.sorted { a, b in
            switch sortColumn {
            case .name:
                return compareNameThenPid(a, b)
            case .cpu:
                if a.cpuPercent != b.cpuPercent { return a.cpuPercent > b.cpuPercent }
                return compareNameThenPid(a, b)
            case .memory:
                if a.workingSetBytes != b.workingSetBytes { return a.workingSetBytes > b.workingSetBytes }
                return compareNameThenPid(a, b)
            case .gpu:
                let ga = a.gpuPercent ?? -1.0
                let gb = b.gpuPercent ?? -1.0
                if ga != gb { return ga > gb }
                if a.cpuPercent != b.cpuPercent { return a.cpuPercent > b.cpuPercent }
                return compareNameThenPid(a, b)
            case .disk:
                if a.diskBytesPerSec != b.diskBytesPerSec { return a.diskBytesPerSec > b.diskBytesPerSec }
                return compareNameThenPid(a, b)
            case .pid:
                return a.pid < b.pid
            }
        }
    }

    private static func compareNameThenPid(_ a: ProcessMetricsSnapshot, _ b: ProcessMetricsSnapshot) -> Bool {
        let cmp = ordinalCaseInsensitiveCompare(a.name, b.name)
        if cmp != .orderedSame {
            return cmp == .orderedAscending
        }
        return a.pid < b.pid
    }

    /// Ordinal case-insensitive comparison matching .NET StringComparer.OrdinalIgnoreCase
    /// (compares uppercased Unicode scalar code points rather than locale-dependent ICU rules).
    public static func ordinalCaseInsensitiveCompare(_ lhs: String, _ rhs: String) -> ComparisonResult {
        var itA = lhs.uppercased().unicodeScalars.makeIterator()
        var itB = rhs.uppercased().unicodeScalars.makeIterator()

        while true {
            switch (itA.next(), itB.next()) {
            case (nil, nil):
                return .orderedSame
            case (nil, .some):
                return .orderedAscending
            case (.some, nil):
                return .orderedDescending
            case let (.some(a), .some(b)):
                if a.value < b.value { return .orderedAscending }
                if a.value > b.value { return .orderedDescending }
            }
        }
    }
}
