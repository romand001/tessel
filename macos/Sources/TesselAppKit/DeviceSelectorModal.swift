import SwiftUI
import TesselCore

/// Searchable `Cmd+N` Device Selector and inline TLS 1.3 TOFU pairing modal mirroring Windows `DeviceSelectorModal.xaml`.
public struct DeviceSelectorModal: View {
    @ObservedObject public var viewModel: DeviceSelectorViewModel
    public let onActivateItem: (DeviceSelectorItem, Bool) -> Void
    public let onConfirmPairing: () -> Void
    public let onClose: () -> Void
    @FocusState private var searchFocused: Bool
    @FocusState private var tokenFocused: Bool

    public init(
        viewModel: DeviceSelectorViewModel,
        onActivateItem: @escaping (DeviceSelectorItem, Bool) -> Void,
        onConfirmPairing: @escaping () -> Void,
        onClose: @escaping () -> Void
    ) {
        self.viewModel = viewModel
        self.onActivateItem = onActivateItem
        self.onConfirmPairing = onConfirmPairing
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
                } else {
                    listView
                }

                // Footer Hints
                HStack {
                    Text(viewModel.isPairingMode
                         ? "Enter Trust & Connect"
                         : "↑/↓ Select  •  Enter Open/Split  •  ⇧Enter Flip Axis")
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
        .onAppear {
            DispatchQueue.main.async {
                if viewModel.isPairingMode { tokenFocused = true } else { searchFocused = true }
            }
        }
        .onChange(of: viewModel.isPairingMode) { pairing in
            DispatchQueue.main.async {
                if pairing { tokenFocused = true } else { searchFocused = true }
            }
        }
    }

    private var listView: some View {
        VStack(spacing: 0) {
            // Search Input
            HStack(spacing: 8) {
                ZStack(alignment: .leading) {
                    if viewModel.searchQuery.isEmpty {
                        Text("Search devices or enter host[:port] (e.g. 100.64.1.12)...")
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
                                onActivateItem(item, false)
                            }
                        }
                }
                .background(ObsidianTheme.canvas)
                .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 4, style: .continuous)
                        .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                )
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 10)
            .overlay(alignment: .bottom) {
                Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)
            }

            if !viewModel.pairingError.isEmpty {
                Text(viewModel.pairingError)
                    .font(ObsidianTheme.monoFont(size: 11))
                    .foregroundColor(ObsidianTheme.severityHot)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 12)
                    .padding(.top, 8)
            }

            ScrollView(.vertical) {
                LazyVStack(spacing: 2) {
                    ForEach(viewModel.filteredItems) { item in
                        let selected = viewModel.selectedDeviceId == item.deviceId
                        HStack(spacing: 8) {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(item.displayName)
                                    .font(ObsidianTheme.uiFont(size: 12.5, weight: .semibold))
                                    .foregroundColor(ObsidianTheme.primaryText)
                                Text(item.subtitle)
                                    .font(ObsidianTheme.monoFont(size: 10.5))
                                    .foregroundColor(ObsidianTheme.mutedText)
                            }
                            Spacer()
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
                        .onTapGesture {
                            viewModel.selectedDeviceId = item.deviceId
                            onActivateItem(item, false)
                        }
                    }
                }
                .padding(6)
            }
            .frame(maxHeight: 360)
        }
    }

    private var pairingView: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text("PAIR REMOTE AGENT (TLS 1.3 TOFU)")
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
}
