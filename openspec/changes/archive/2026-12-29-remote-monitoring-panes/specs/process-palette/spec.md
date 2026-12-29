## MODIFIED Requirements

### Requirement: Process Picker Modal Activation and Live Filtering
Pressing the platform Process Picker shortcut (`Ctrl+P` on Windows; `Cmd+P` on macOS) from anywhere in the application MUST open (or refocus) the Process Picker modal scoped to the **currently focused pane's device** (local or remote), immediately focus the search input, display the target device name when monitoring a remote device or multiple panes, and filter running processes in real time by name or PID while continuing to refresh live per-process telemetry on demand.

#### Scenario: User opens Process Picker and types a query
- **WHEN** the user presses `Ctrl+P` (Windows) or `Cmd+P` (macOS) and types `"chrome"`
- **THEN** the Process Picker overlay opens with focus in the search box, filters the list live to matching processes on the focused device, and updates CPU %, Memory, Disk I/O, and GPU % measurements on each tick

#### Scenario: User presses Ctrl+P while Process Detail modal is open
- **WHEN** the Process Detail modal is currently open and the user presses `Ctrl+P` (Windows) or `Cmd+P` (macOS)
- **THEN** the application transitions immediately back to the Process Picker modal with the search input focused

#### Scenario: User opens Process Picker while a remote pane is focused
- **WHEN** a remote device pane (e.g., `"homelab-nas"`) is focused and the user presses `Ctrl+P` (Windows) or `Cmd+P` (macOS)
- **THEN** Tessel sends `ProcessSubscribe(All)` to that remote agent, displays the target device name in the Process Picker header, streams live read-only remote process telemetry, and sends `ProcessUnsubscribe` immediately when the modal closes

### Requirement: Editor-Style Modal Dismissal
Pressing `Esc` or the platform close shortcut (`Ctrl+W` on Windows; `Cmd+W` on macOS) MUST close the currently active modal (Process Picker, Process Detail, or Device Selector) before affecting open workspace panes and return keyboard focus cleanly to the dashboard.

#### Scenario: User closes active modal with Ctrl+W or Esc
- **WHEN** either the Process Picker, Process Detail, or Device Selector modal is open and the user presses `Esc`, `Ctrl+W` (Windows), or `Cmd+W` (macOS)
- **THEN** the active modal closes immediately, any active remote process subscription is unsubscribed cleanly, and all open telemetry panes remain running uninterrupted
