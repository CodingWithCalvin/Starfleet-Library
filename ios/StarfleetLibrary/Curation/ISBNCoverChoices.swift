import SwiftUI

struct ISBNCoverChoices: Identifiable {
    let id = UUID()
    let isbn: String
    let currentCoverID: String
    let covers: [JSON]
    let incomplete: Bool

    init(response: JSON, isbn: String, currentCoverID: String) throws {
        guard case let .array(rows) = response["covers"] else { throw URLError(.cannotParseResponse) }
        self.isbn = isbn
        self.currentCoverID = currentCoverID
        self.incomplete = response["incomplete"].flag
        var ids = Set<String>()
        covers = rows.filter { !$0["id"].text.isEmpty && ids.insert($0["id"].text).inserted }
    }

    func choice(_ assetID: String, forISBN isbn: String, currentCoverID: String) -> JSON? {
        guard self.isbn == isbn, self.currentCoverID == currentCoverID else { return nil }
        return covers.first { $0["id"].text == assetID }
    }

    static func dimensions(of asset: JSON) -> String {
        let width = asset["width"].int, height = asset["height"].int
        return width > 0 && height > 0 ? "\(width) × \(height) px" : ""
    }
}

struct ISBNCoverChooser: View {
    let choices: ISBNCoverChoices
    let title: String
    let choose: (String) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            List {
                if !choices.currentCoverID.isEmpty {
                    Section("Current cover") {
                        CoverImage(assetID: choices.currentCoverID, title: title).frame(height: 100)
                    }
                }
                Section {
                    ForEach(choices.covers, id: \.recordID) { asset in
                        Button {
                            choose(asset["id"].text)
                            dismiss()
                        } label: {
                            HStack(spacing: 14) {
                                CoverImage(assetID: asset["id"].text, title: title).frame(width: 80).accessibilityHidden(true)
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(asset["source"].text.isEmpty ? "Cover image" : asset["source"].text).font(.headline)
                                    let size = ISBNCoverChoices.dimensions(of: asset)
                                    if !size.isEmpty { Text(size).font(.subheadline) }
                                    if asset["id"].text == choices.currentCoverID {
                                        Label("Current cover", systemImage: "checkmark").font(.caption)
                                    }
                                }
                            }
                        }
                        .accessibilityHint("Use this cover in the definition.")
                    }
                } header: { Text("Available covers") } footer: {
                    if choices.incomplete { Text("Some cover sources could not be reached. You can search again.") }
                }
            }
            .navigationTitle("Choose a cover")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button(choices.currentCoverID.isEmpty ? "Cancel" : "Keep current cover") { dismiss() }
                }
            }
        }
    }
}
