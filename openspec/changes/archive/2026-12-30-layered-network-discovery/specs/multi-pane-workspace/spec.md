# multi-pane-workspace Delta Specification

## MODIFIED Requirements

### Requirement: Searchable Device Selector (`Ctrl+N` / `Cmd+N`) and Inline Pairing Modal
Pressing `Ctrl+N` / `Cmd+N` MUST open a searchable Device Selector listing Local, saved remotes, discovered agents, merged SSH-installable hosts (`~/.ssh/config`, mDNS, on-demand LAN probes), and manual `host[:port]` or bare-alias SSH install entries, MUST trigger fast discovery on open with an explicit `Scan LAN` button and scan status, and MUST support `Shift+Enter`, backdrop/two-step dismissal, and inline TOFU pairing.

#### Scenario: User types a manual Tailscale/LAN host in Ctrl+N and pairs inline
- **WHEN** the user opens `Ctrl+N` / `Cmd+N`, types `"100.64.1.12"` (or `"nas.local:7483"`), presses `Enter` (or `Shift+Enter` to invert the split axis), verifies the displayed SHA-256 certificate fingerprint, enters the agent's pairing token, and confirms
- **THEN** Tessel verifies the token over TLS, pins the fingerprint in persisted device metadata, stores the token in the OS credential store (`ICredentialStore`), opens a live split pane for that device, and reconnects automatically on future sessions without re-prompting

#### Scenario: User cancels inline pairing before closing Device Selector
- **WHEN** the Device Selector is in inline pairing mode and the user presses `Esc` or `Ctrl+W`/`Cmd+W` (or clicks Cancel)
- **THEN** the first dismissal cancels pairing and returns focus to the searchable device list, and a second `Esc`/`Ctrl+W`/`Cmd+W` (or clicking the backdrop scrim) closes the Device Selector modal

#### Scenario: User opens Device Selector and sees SSH config and nearby LAN hosts or clicks Scan LAN
- **WHEN** the user opens `Ctrl+N` / `Cmd+N` with `~/.ssh/config` hosts or nearby SSH-reachable LAN machines (or clicks `Scan LAN`, or types a bare alias like `"pve"` or `"admin@nas:2222"`)
- **THEN** Tessel triggers a fast non-blocking neighbor/config discovery refresh on open, merges SSH config aliases/usernames/ports with probed LAN OS tags into deduplicated `INSTALL` rows that pre-fill `SSH USER` and `SSH PORT` when activated, runs a bounded `/24` subnet sweep only when `Scan LAN` is clicked while showing scanning status, and offers a manual SSH install row for bare aliases or `user@host[:port]` inputs without altering `host[:port]` endpoint parsing
