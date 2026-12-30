import AppKit
import SwiftUI
import TesselCore

/// Searchable `Cmd+N` Device Selector, inline TLS TOFU pairing, and SSH install/update modal
/// mirroring Windows `DeviceSelectorModal.xaml`.
public struct DeviceSelectorModal: View {
    @ObservedObject public var viewModel: DeviceSelectorViewModel
    public let onActivateItem: (DeviceSelectorItem, Bool) -> Void
    public let onConfirmPairing: () -> Void
    public let onConfirmDeploy: () -> Void
    public let onCancelDeploy: (() -> Void)?
    public let onForgetDevice: (String) -> Void
    public let onRepairDevice: (String) -> Void
    public let onUpdateDevice: (String) -> Void
    public let onScanLan: () -> Void
    public let onClose: () -> Void
    @FocusState private var searchFocused: Bool
    @FocusState private var tokenFocused: Bool
    @FocusState private var deployUserFocused: Bool

    public init(
        viewModel: DeviceSelectorViewModel,
        onActivateItem: @escaping (DeviceSelectorItem, Bool) -> Void,
        onConfirmPairing: @escaping () -> Void,
        onConfirmDeploy: @escaping () -> Void = {},
        onCancelDeploy: (() -> Void)? = nil,
        onForgetDevice: @escaping (String) -> Void = { _ in },
        onRepairDevice: @escaping (String) -> Void = { _ in },
        onUpdateDevice: @escaping (String) -> Void = { _ in },
        onScanLan: @escaping () -> Void = {},
        onClose: @escaping () -> Void
    ) {
        self.viewModel = viewModel
        self.onActivateItem = onActivateItem
        self.onConfirmPairing = onConfirmPairing
        self.onConfirmDeploy = onConfirmDeploy
        self.onCancelDeploy = onCancelDeploy
        self.onForgetDevice = onForgetDevice
        self.onRepairDevice = onRepairDevice
        self.onUpdateDevice = onUpdateDevice
        self.onScanLan = onScanLan
        self.onClose = onClose
    }

    public var body: some View {
        ZStack(alignment: .top) {
            ObsidianTheme.modalScrim
                .ignoresSafeArea()
                .onTapGesture { onClose() }

            VStack(spacing: 0) {
                if viewModel.isPairingMode {
                    pairingView
                } else if viewModel.isDeployMode {
                    deployView
                } else {
                    listView
                }

                // Footer Hints
                HStack {
                    Text(footerLeftHint)
                        .font(ObsidianTheme.monoFont(size: 10.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer()
                    Text("Esc / ⌘W Close")
                        .font(ObsidianTheme.monoFont(size: 10.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 7)
                .background(ObsidianTheme.canvas)
                .overlay(alignment: .top) {
                    Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
                }
            }
            .frame(maxWidth: 640)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(ObsidianTheme.activeBorder, lineWidth: 1)
            )
            .padding(.top, 38)
            .padding(.horizontal, 16)
        }
        .onAppear { focusActiveField() }
        .onChange(of: viewModel.isPairingMode) { _ in focusActiveField() }
        .onChange(of: viewModel.isDeployMode) { _ in focusActiveField() }
    }

    private var footerLeftHint: String {
        if viewModel.isPairingMode { return "Enter Trust & Connect" }
        if viewModel.isDeployMode { return "Enter Deploy via SSH" }
        return "↑/↓ Select  •  Enter Open/Install  •  ⇧Enter Flip Axis  •  ⌫ Forget"
    }

    private func focusActiveField() {
        DispatchQueue.main.async {
            if viewModel.isPairingMode {
                tokenFocused = true
            } else if viewModel.isDeployMode {
                deployUserFocused = true
            } else {
                searchFocused = true
            }
        }
    }

    private var listView: some View {
        VStack(spacing: 0) {
            // Search Input + Scan LAN Action
            HStack(spacing: 8) {
                ZStack(alignment: .leading) {
                    if viewModel.searchQuery.isEmpty {
                        Text("Search devices, SSH aliases, or enter host[:port]...")
                            .font(ObsidianTheme.monoFont(size: 12))
                            .foregroundColor(ObsidianTheme.mutedText)
                            .padding(.leading, 8)
                    }
                    TextField("", text: $viewModel.searchQuery)
                        .textFieldStyle(.plain)
                        .font(ObsidianTheme.monoFont(size: 12))
                        .foregroundColor(ObsidianTheme.primaryText)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 6)
                        .focused($searchFocused)
                        .onSubmit {
                            if let item = viewModel.selectedItem {
                                let invert = NSEvent.modifierFlags.contains(.shift)
                                onActivateItem(item, invert)
                            }
                        }
                }
                .background(ObsidianTheme.canvas)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 4, style: .continuous)
                        .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                )

                Button(viewModel.scanLanButtonText) {
                    onScanLan()
                    focusActiveField()
                }
                .disabled(viewModel.isScanningLan)
                .buttonStyle(.plain)
                .font(ObsidianTheme.monoFont(size: 10.5))
                .foregroundColor(viewModel.isScanningLan ? ObsidianTheme.mutedText : ObsidianTheme.secondaryText)
                .padding(.horizontal, 10)
                .padding(.vertical, 5)
                .background(ObsidianTheme.secondarySurface)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 4, style: .continuous)
                        .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                )
                .help("Sweep local /24 network for SSH hosts and Tessel agents")
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 10)
            .overlay(alignment: .bottom) {
                Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
            }

            if viewModel.hasScanStatus {
                Text(viewModel.scanStatusText)
                    .font(ObsidianTheme.monoFont(size: 10.5))
                    .foregroundColor(ObsidianTheme.severityNominal)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 12)
                    .padding(.top, 8)
            }

            if viewModel.isProbingOrPairing {
                Text("Probing remote agent TLS certificate...")
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityNominal)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 12)
                    .padding(.top, 8)
            }

            if !viewModel.pairingError.isEmpty {
                Text(viewModel.pairingError)
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityHot)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 12)
                    .padding(.top, 8)
            }

            ScrollViewReader { proxy in
                ScrollView(.vertical) {
                    LazyVStack(spacing: 2) {
                        ForEach(viewModel.filteredItems) { item in
                            let selected = viewModel.selectedDeviceId == item.deviceId
                            HStack(spacing: 6) {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(item.displayName)
                                        .font(ObsidianTheme.uiFont(size: 12.5, weight: .semibold))
                                        .foregroundColor(ObsidianTheme.primaryText)
                                    Text(item.subtitle)
                                        .font(ObsidianTheme.monoFont(size: 10.5))
                                        .foregroundColor(ObsidianTheme.mutedText)
                                }
                                Spacer(minLength: 4)

                                if item.isSavedRemote {
                                    Button("Update") { onUpdateDevice(item.deviceId) }
                                        .buttonStyle(.plain)
                                        .font(ObsidianTheme.monoFont(size: 9.5, weight: item.hasUpdateAvailable ? .semibold : .regular))
                                        .foregroundColor(item.hasUpdateAvailable ? ObsidianTheme.severityWarm : ObsidianTheme.secondaryText)
                                        .padding(.horizontal, 5)
                                        .padding(.vertical, 2)
                                        .background(item.hasUpdateAvailable ? ObsidianTheme.severityWarm.opacity(0.16) : ObsidianTheme.canvas)
                                        .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                        .overlay(RoundedRectangle(cornerRadius: 3).stroke(item.hasUpdateAvailable ? ObsidianTheme.severityWarm : ObsidianTheme.hairlineBorder, lineWidth: 1))
                                        .help("Update tessel-agent on this device via SSH")

                                    Button("Re-pair") { onRepairDevice(item.deviceId) }
                                        .buttonStyle(.plain)
                                        .font(ObsidianTheme.monoFont(size: 9.5))
                                        .foregroundColor(ObsidianTheme.secondaryText)
                                        .padding(.horizontal, 5)
                                        .padding(.vertical, 2)
                                        .background(ObsidianTheme.canvas)
                                        .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                        .overlay(RoundedRectangle(cornerRadius: 3).stroke(ObsidianTheme.hairlineBorder, lineWidth: 1))
                                        .help("Re-verify TLS fingerprint and pairing token")

                                    Button(item.forgetButtonText) {
                                        if viewModel.requestOrConfirmForget(item.deviceId) {
                                            onForgetDevice(item.deviceId)
                                        }
                                    }
                                    .buttonStyle(.plain)
                                    .font(ObsidianTheme.monoFont(size: 9.5, weight: item.isPendingForget ? .semibold : .regular))
                                    .foregroundColor(item.isPendingForget ? ObsidianTheme.severityHot : ObsidianTheme.mutedText)
                                    .padding(.horizontal, 5)
                                    .padding(.vertical, 2)
                                    .background(item.isPendingForget ? ObsidianTheme.severityHot.opacity(0.16) : ObsidianTheme.canvas)
                                    .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                    .overlay(RoundedRectangle(cornerRadius: 3).stroke(item.isPendingForget ? ObsidianTheme.severityHot : ObsidianTheme.hairlineBorder, lineWidth: 1))
                                    .help("Click twice (or press Delete twice) to forget saved device and delete stored token")
                                }

                                Text(item.osTag)
                                    .font(ObsidianTheme.monoFont(size: 9.5))
                                    .foregroundColor(ObsidianTheme.mutedText)
                                    .padding(.horizontal, 5)
                                    .padding(.vertical, 2)
                                    .background(ObsidianTheme.canvas)
                                    .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                    .overlay(RoundedRectangle(cornerRadius: 3).stroke(ObsidianTheme.hairlineBorder, lineWidth: 1))

                                Text(item.statusBadge)
                                    .font(ObsidianTheme.monoFont(size: 9.5, weight: .semibold))
                                    .foregroundColor(ObsidianTheme.severityNominal)
                                    .padding(.horizontal, 6)
                                    .padding(.vertical, 2)
                                    .background(ObsidianTheme.severityNominal.opacity(0.14))
                                    .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                    .overlay(RoundedRectangle(cornerRadius: 3).stroke(ObsidianTheme.severityNominal, lineWidth: 1))
                            }
                            .padding(.horizontal, 10)
                            .padding(.vertical, 7)
                            .background(selected ? ObsidianTheme.elevatedSurface : Color.clear)
                            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                            .overlay(alignment: .leading) {
                                if selected {
                                    Rectangle().fill(ObsidianTheme.severityNominal).frame(width: 2)
                                }
                            }
                            .contentShape(Rectangle())
                            .id(item.deviceId)
                            .onTapGesture {
                                viewModel.selectedDeviceId = item.deviceId
                                let invert = NSEvent.modifierFlags.contains(.shift)
                                onActivateItem(item, invert)
                            }
                        }
                    }
                    .padding(6)
                }
                .frame(maxHeight: 360)
                .onChange(of: viewModel.selectedDeviceId) { newId in
                    if let id = newId {
                        proxy.scrollTo(id, anchor: .center)
                    }
                }
            }
        }
    }

    private var pairingView: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text("PAIR REMOTE AGENT (TLS TOFU)")
                    .font(ObsidianTheme.monoFont(size: 11, weight: .semibold))
                    .foregroundColor(ObsidianTheme.severityNominal)
                Text(viewModel.pairingEndpointText)
                    .font(ObsidianTheme.monoFont(size: 12))
                    .foregroundColor(ObsidianTheme.secondaryText)
            }
            .padding(.bottom, 4)

            Text("VERIFY AGENT SHA-256 CERTIFICATE FINGERPRINT")
                .font(ObsidianTheme.uiFont(size: 10, weight: .semibold))
                .foregroundColor(ObsidianTheme.mutedText)

            Text(viewModel.pairingFingerprintSha256)
                .font(ObsidianTheme.monoFont(size: 11))
                .foregroundColor(ObsidianTheme.primaryText)
                .padding(10)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(ObsidianTheme.canvas)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(ObsidianTheme.hairlineBorder, lineWidth: 1))

            Text("AGENT PAIRING TOKEN")
                .font(ObsidianTheme.uiFont(size: 10, weight: .semibold))
                .foregroundColor(ObsidianTheme.mutedText)

            TextField("TESL-XXXX-XXXX-XXXX-XXXX", text: $viewModel.pairingTokenInput)
                .textFieldStyle(.plain)
                .font(ObsidianTheme.monoFont(size: 12))
                .foregroundColor(ObsidianTheme.primaryText)
                .padding(.horizontal, 8)
                .padding(.vertical, 6)
                .background(ObsidianTheme.canvas)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(ObsidianTheme.hairlineBorder, lineWidth: 1))
                .focused($tokenFocused)
                .onSubmit { onConfirmPairing() }

            if viewModel.isProbingOrPairing {
                Text("Verifying token over pinned TLS...")
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityNominal)
            }

            if !viewModel.pairingError.isEmpty {
                Text(viewModel.pairingError)
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityHot)
            }

            HStack {
                Spacer()
                Button("Cancel") { viewModel.cancelPairingStep() }
                    .buttonStyle(.plain)
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.secondaryText)
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(ObsidianTheme.secondarySurface)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))

                Button("Trust & Connect (Enter)") { onConfirmPairing() }
                    .disabled(viewModel.isProbingOrPairing)
                    .buttonStyle(.plain)
                    .font(ObsidianTheme.monoFont(size: 11, weight: .semibold))
                    .foregroundColor(ObsidianTheme.severityNominal)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 5)
                    .background(ObsidianTheme.severityNominal.opacity(0.16))
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 4).stroke(ObsidianTheme.severityNominal, lineWidth: 1))
            }
            .padding(.top, 4)
        }
        .padding(14)
    }

    private var deployView: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(viewModel.deployTitleText)
                    .font(ObsidianTheme.monoFont(size: 11, weight: .semibold))
                    .foregroundColor(ObsidianTheme.severityNominal)
                Text("Deploys SHA-256 verified tessel-agent via SSH (keeps tessel-wire/1 strictly read-only)")
                    .font(ObsidianTheme.uiFont(size: 10.5))
                    .foregroundColor(ObsidianTheme.mutedText)
            }
            .padding(.bottom, 2)

            HStack(spacing: 8) {
                fieldBox(label: "TARGET HOST", text: $viewModel.deployHost)
                VStack(alignment: .leading, spacing: 3) {
                    Text("SSH USER")
                        .font(ObsidianTheme.uiFont(size: 9.5, weight: .semibold))
                        .foregroundColor(ObsidianTheme.mutedText)
                    TextField("", text: $viewModel.deployUsername)
                        .textFieldStyle(.plain)
                        .font(ObsidianTheme.monoFont(size: 11.5))
                        .foregroundColor(ObsidianTheme.primaryText)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 6)
                        .background(ObsidianTheme.canvas)
                        .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 4).stroke(ObsidianTheme.hairlineBorder, lineWidth: 1))
                        .focused($deployUserFocused)
                }
                fieldBox(label: "SSH PORT", text: $viewModel.deploySshPortText)
                    .frame(width: 74)
                fieldBox(label: "AGENT PORT", text: $viewModel.deployAgentPortText)
                    .frame(width: 82)
            }

            fieldBox(label: "LOCAL ARCHIVE PATH (OPTIONAL — BLANK DOWNLOADS GITHUB RELEASE)", text: $viewModel.deployLocalArchivePath)
                .onSubmit {
                    if !viewModel.isDeploying { onConfirmDeploy() }
                }

            if !viewModel.deployStatusMessage.isEmpty {
                Text(viewModel.deployStatusMessage)
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityNominal)
            }

            if !viewModel.deployError.isEmpty {
                Text(viewModel.deployError)
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityHot)
            }

            HStack {
                Button("Copy One-Liner (No SSH)") {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(viewModel.deployCopyableOneLiner, forType: .string)
                    viewModel.deployStatusMessage = "Copied install/update one-liner to clipboard."
                }
                .buttonStyle(.plain)
                .font(ObsidianTheme.monoFont(size: 10.5))
                .foregroundColor(ObsidianTheme.secondaryText)
                .padding(.horizontal, 10)
                .padding(.vertical, 5)
                .background(ObsidianTheme.secondarySurface)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))

                Spacer()

                Button("Cancel") {
                    if let onCancelDeploy { onCancelDeploy() }
                    else { viewModel.cancelDeployStep() }
                }
                    .buttonStyle(.plain)
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.secondaryText)
                    .padding(.horizontal, 10)
                    .padding(.vertical, 5)
                    .background(ObsidianTheme.secondarySurface)
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))

                Button(viewModel.deployConfirmButtonText) { onConfirmDeploy() }
                    .disabled(viewModel.isDeploying)
                    .buttonStyle(.plain)
                    .font(ObsidianTheme.monoFont(size: 11, weight: .semibold))
                    .foregroundColor(ObsidianTheme.severityNominal)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 5)
                    .background(ObsidianTheme.severityNominal.opacity(0.16))
                    .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 4).stroke(ObsidianTheme.severityNominal, lineWidth: 1))
            }
            .padding(.top, 4)
        }
        .padding(14)
    }

    private func fieldBox(label: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(label)
                .font(ObsidianTheme.uiFont(size: 9.5, weight: .semibold))
                .foregroundColor(ObsidianTheme.mutedText)
            TextField("", text: text)
                .textFieldStyle(.plain)
                .font(ObsidianTheme.monoFont(size: 11.5))
                .foregroundColor(ObsidianTheme.primaryText)
                .padding(.horizontal, 8)
                .padding(.vertical, 6)
                .background(ObsidianTheme.canvas)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(ObsidianTheme.hairlineBorder, lineWidth: 1))
        }
    }
}
