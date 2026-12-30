## MODIFIED Requirements

### Requirement: Process Picker Modal Activation and Live Filtering
Pressing `Ctrl+P` / `Cmd+P` MUST open (or refocus) the Process Picker scoped to the focused pane's device, focus search immediately, show the target device badge when remote/multi-pane, render the initial local process list progressively within `<= 50 ms` without prime-sleep or Perflib `Exists` stalls, update process rows in-place, and filter live while refreshing telemetry on demand.

#### Scenario: User opens Process Picker and types a query
- **WHEN** the user presses `Ctrl+P` (Windows/Linux) or `Cmd+P` (macOS) and types `"chrome"`
- **THEN** the Process Picker overlay opens with focus in the search box, renders live running processes within `<= 50 ms` from a single non-blocking OS snapshot (with Name, PID, Memory, and Threads immediately searchable and without calling `PerformanceCounterCategory.Exists("GPU Engine")` or sleeping `180 ms`), filters the list live in-place without `Clear() + N × Add()` thrash, and fills in CPU %, Disk I/O, and asynchronous GPU % measurements automatically via a fast `~250 ms` follow-up tick and subsequent live refreshes

#### Scenario: User presses Ctrl+P while Process Detail modal is open
- **WHEN** the Process Detail modal is currently open and the user presses `Ctrl+P` (Windows) or `Cmd+P` (macOS)
- **THEN** the application transitions immediately back to the Process Picker modal with the search input focused

#### Scenario: User opens Process Picker while a remote pane is focused
- **WHEN** a remote device pane (e.g., `"homelab-nas"`) is focused and the user presses `Ctrl+P` (Windows) or `Cmd+P` (macOS)
- **THEN** Tessel sends `ProcessSubscribe(All)` to that remote agent, displays the target device name in the Process Picker header, streams live read-only remote process telemetry, and sends `ProcessUnsubscribe` immediately when the modal closes
