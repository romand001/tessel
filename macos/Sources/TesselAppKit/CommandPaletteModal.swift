import SwiftUI
import TesselCore

/// VS Code-style fuzzy-searchable Command Palette modal (`⌘⇧P`) mirroring Windows `CommandPaletteModal.xaml`.
public struct CommandPaletteModal: View {
    @ObservedObject public var viewModel: CommandPaletteViewModel
    public let onActivate: (String) -> Void
    public let onClose: () -> Void
    @FocusState private var searchFocused: Bool

    public init(
        viewModel: CommandPaletteViewModel,
        onActivate: @escaping (String) -> Void,
        onClose: @escaping () -> Void
    ) {
        self.viewModel = viewModel
        self.onActivate = onActivate
        self.onClose = onClose
    }

    public var body: some View {
        ZStack(alignment: .top) {
            ObsidianTheme.modalScrim
                .ignoresSafeArea()
                .onTapGesture { onClose() }

            VStack(spacing: 0) {
                // Search Header
                HStack(spacing: 8) {
                    Text(">")
                        .font(ObsidianTheme.monoFont(size: 13, weight: .bold))
                        .foregroundColor(ObsidianTheme.severityNominal)

                    TextField("Type a command or search settings…", text: $viewModel.searchText)
                        .textFieldStyle(.plain)
                        .font(ObsidianTheme.uiFont(size: 13))
                        .foregroundColor(ObsidianTheme.primaryText)
                        .focused($searchFocused)
                        .onSubmit {
                            if let item = viewModel.selectedItem {
                                onActivate(item.id)
                            }
                        }

                    Text("ESC")
                        .font(ObsidianTheme.monoFont(size: 10))
                        .foregroundColor(ObsidianTheme.mutedText)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 10)
                .background(ObsidianTheme.secondarySurface)

                Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)

                // Results
                if viewModel.filteredCommands.isEmpty {
                    Text("No matching commands")
                        .font(ObsidianTheme.uiFont(size: 12.5))
                        .foregroundColor(ObsidianTheme.mutedText)
                        .frame(maxWidth: .infinity, minHeight: 80)
                } else {
                    ScrollViewReader { proxy in
                        ScrollView {
                            LazyVStack(spacing: 2) {
                                ForEach(viewModel.filteredCommands) { item in
                                    let isSelected = item.id == viewModel.selectedItem?.id
                                    Button(action: { onActivate(item.id) }) {
                                        HStack(spacing: 8) {
                                            Text(item.title)
                                                .font(ObsidianTheme.uiFont(size: 12.5, weight: .medium))
                                                .foregroundColor(ObsidianTheme.primaryText)
                                                .lineLimit(1)

                                            if item.isRecent {
                                                Text("RECENT")
                                                    .font(ObsidianTheme.monoFont(size: 9, weight: .semibold))
                                                    .foregroundColor(ObsidianTheme.severityNominal)
                                                    .padding(.horizontal, 5)
                                                    .padding(.vertical, 1)
                                                    .background(ObsidianTheme.nominalFill)
                                                    .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                            }

                                            Spacer(minLength: 8)

                                            Text(item.category)
                                                .font(ObsidianTheme.uiFont(size: 10))
                                                .foregroundColor(ObsidianTheme.mutedText)
                                                .padding(.horizontal, 6)
                                                .padding(.vertical, 2)
                                                .background(ObsidianTheme.secondarySurface)
                                                .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))

                                            if !item.shortcutDisplay.isEmpty {
                                                Text(item.shortcutDisplay)
                                                    .font(ObsidianTheme.monoFont(size: 10, weight: .semibold))
                                                    .foregroundColor(ObsidianTheme.severityNominal)
                                                    .padding(.horizontal, 6)
                                                    .padding(.vertical, 2)
                                                    .background(ObsidianTheme.canvas)
                                                    .clipShape(RoundedRectangle(cornerRadius: 3, style: .continuous))
                                                    .overlay(
                                                        RoundedRectangle(cornerRadius: 3, style: .continuous)
                                                            .stroke(ObsidianTheme.hairlineBorder, lineWidth: 1)
                                                    )
                                            }
                                        }
                                        .padding(.horizontal, 10)
                                        .padding(.vertical, 7)
                                        .background(isSelected ? ObsidianTheme.elevatedSurface : Color.clear)
                                        .clipShape(RoundedRectangle(cornerRadius: 5, style: .continuous))
                                    }
                                    .buttonStyle(.plain)
                                    .id(item.id)
                                }
                            }
                            .padding(6)
                        }
                        .frame(maxHeight: 340)
                        .onChange(of: viewModel.selectedCommandId) { newId in
                            if let id = newId {
                                proxy.scrollTo(id, anchor: .center)
                            }
                        }
                    }
                }

                Rectangle().fill(ObsidianTheme.hairlineBorder).frame(height: 1)

                HStack {
                    Text("↑↓ Navigate  •  Enter Execute  •  Esc Close")
                        .font(ObsidianTheme.monoFont(size: 10))
                        .foregroundColor(ObsidianTheme.mutedText)
                    Spacer()
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(ObsidianTheme.secondarySurface)
            }
            .frame(maxWidth: 580)
            .background(ObsidianTheme.cardSurface)
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(ObsidianTheme.activeBorder, lineWidth: 1)
            )
            .padding(.top, 42)
            .padding(.horizontal, 16)
        }
        .onAppear {
            DispatchQueue.main.async { searchFocused = true }
        }
    }
}
