# process-palette Specification

## Purpose

Provides code-editor-style, keyboard-first live process inspection via a searchable Process Picker modal (`Ctrl+P`) and a read-only Process Detail modal (`Enter`), keeping the main single-page dashboard uncluttered.

## Requirements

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

### Requirement: Default Name Sorting, Clickable Headers, and Keyboard Sort Cycling
The Process Picker MUST default to sorting processes alphabetically by Name, support both clickable column headers and keyboard sort cycling via `Alt+Left` / `Alt+Right` (Windows) or `Option+Left` / `Option+Right` (macOS) across Name, CPU %, Memory, GPU %, Disk I/O, and PID with deterministic directions and tie-breakers, and preserve the highlighted `SelectedPid` across live refresh ticks.

#### Scenario: User cycles sort column with Alt+Right and Alt+Left or clicks a column header
- **WHEN** the Process Picker is open (sorted ascending by Name) and the user presses `Alt+Right` (`Option+Right`) or clicks a column header (`NAME`, `CPU`, `MEM`, `GPU`, `DISK`, `PID`)
- **THEN** visual column order matches the keyboard cycle order (`NAME | CPU | MEM | GPU | DISK | PID`), keyboard cycling wraps at both ends, header clicks select the clicked column directly, Name/PID sort ascending and CPU/Memory/GPU/Disk sort descending with deterministic tie-breakers, and the highlighted `SelectedPid` stays selected across live refresh ticks

### Requirement: Keyboard Navigation and Strictly Read-Only Process Detail Modal
The Process Picker MUST support `Up` / `Down` arrow selection and open a strictly read-only Process Detail modal (exposing zero kill, suspend, or priority mutation actions) when the user presses `Enter` or clicks a row, displaying target device context when remote/multi-pane alongside live CPU %, Working Set, Private memory, Disk I/O, GPU %, Threads, Handles, Uptime, PID, and Parent PID with creation-time PID-reuse protection.

#### Scenario: User inspects a process with Enter
- **WHEN** a process row is highlighted in the Process Picker and the user presses `Enter` (or clicks the row)
- **THEN** the read-only Process Detail modal opens showing the target device badge (when monitoring a remote device or multiple panes) and live-updating telemetry fields for that PID (CPU %, Working Set, Private Memory, Disk I/O, GPU %, Threads, Handles, Uptime, PID, Parent PID)

#### Scenario: Inspected process exits or its PID is reused while Process Detail modal is open
- **WHEN** the target process terminates or the OS recycles its PID with a different creation timestamp while its Process Detail modal is displayed
- **THEN** the modal updates its status indicator to `"EXITED"` and freezes the last known readings cleanly without showing metrics from a different process or throwing an error

### Requirement: Editor-Style Modal Dismissal
Pressing `Esc`, pressing the platform close shortcut (`Ctrl+W` on Windows; `Cmd+W` on macOS), or clicking the dimmed backdrop scrim MUST close the currently active modal (Process Picker, Process Detail, or Device Selector) before affecting open workspace panes and return keyboard focus cleanly to the dashboard.

#### Scenario: User closes active modal with Ctrl+W, Esc, or backdrop click
- **WHEN** either the Process Picker, Process Detail, or Device Selector modal is open and the user presses `Esc`, `Ctrl+W` (Windows), `Cmd+W` (macOS), or clicks outside the modal card on the dimmed scrim
- **THEN** the active modal closes immediately (or backs out of inline pairing first in Device Selector), any active remote process subscription is unsubscribed cleanly, and all open telemetry panes remain running uninterrupted
