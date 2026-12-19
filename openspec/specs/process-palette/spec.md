# process-palette Specification

## Purpose

Provides code-editor-style, keyboard-first live process inspection via a searchable Process Picker modal (`Ctrl+P`) and a read-only Process Detail modal (`Enter`), keeping the main single-page dashboard uncluttered.

## Requirements

### Requirement: Process Picker Modal Activation and Live Filtering
Pressing the platform Process Picker shortcut (`Ctrl+P` on Windows; `Cmd+P` on macOS) from anywhere in the application MUST open (or refocus) the Process Picker modal, immediately focus the search input, and filter running processes in real time by name or PID while continuing to refresh live per-process telemetry.

#### Scenario: User opens Process Picker and types a query
- **WHEN** the user presses `Ctrl+P` (Windows) or `Cmd+P` (macOS) and types `"chrome"`
- **THEN** the Process Picker overlay opens with focus in the search box, filters the list live to matching processes, and updates CPU %, Memory, Disk I/O, and GPU % measurements on each tick

#### Scenario: User presses Ctrl+P while Process Detail modal is open
- **WHEN** the Process Detail modal is currently open and the user presses `Ctrl+P` (Windows) or `Cmd+P` (macOS)
- **THEN** the application transitions immediately back to the Process Picker modal with the search input focused

### Requirement: Default Name Sorting and Keyboard Sort Cycling
The Process Picker MUST default to sorting processes alphabetically by Name and allow cycling sort columns via `Alt+Left` / `Alt+Right` (Windows) or `Option+Left` / `Option+Right` (macOS) across Name, CPU %, Memory, GPU %, Disk I/O, and PID.

#### Scenario: User cycles sort column with Alt+Right and Alt+Left
- **WHEN** the Process Picker is open (sorted by Name) and the user presses `Alt+Right` (Windows) or `Option+Right` (macOS)
- **THEN** the active sort column advances to CPU % (descending), visibly highlights the active sort indicator, and re-orders the process list immediately; pressing `Alt+Left` / `Option+Left` steps back to Name (ascending)

### Requirement: Keyboard Navigation and Process Detail Modal
The Process Picker MUST support `Up` / `Down` arrow selection and open a live, read-only Process Detail modal when the user presses `Enter` (or clicks a process row), displaying live CPU %, Working Set memory, Private memory, Disk I/O, GPU %, Thread count, Handle count, Uptime, PID, and Parent PID.

#### Scenario: User inspects a process with Enter
- **WHEN** a process row is highlighted in the Process Picker and the user presses `Enter`
- **THEN** the Process Detail modal opens showing live-updating telemetry fields for that PID (CPU %, Working Set, Private Memory, Disk I/O, GPU %, Threads, Handles, Uptime, PID, Parent PID)

#### Scenario: Inspected process exits while Process Detail modal is open
- **WHEN** the target process terminates while its Process Detail modal is displayed
- **THEN** the modal updates its status indicator to `"EXITED"` and freezes the last known readings cleanly without throwing an error

### Requirement: Editor-Style Modal Dismissal
Pressing `Esc` or the platform close shortcut (`Ctrl+W` on Windows; `Cmd+W` on macOS) MUST close the currently active modal (either the Process Picker or the Process Detail modal) and return keyboard focus cleanly to the main dashboard.

#### Scenario: User closes active modal with Ctrl+W or Esc
- **WHEN** either the Process Picker or Process Detail modal is open and the user presses `Esc`, `Ctrl+W` (Windows), or `Cmd+W` (macOS)
- **THEN** the active modal closes immediately and the main telemetry dashboard remains running uninterrupted
