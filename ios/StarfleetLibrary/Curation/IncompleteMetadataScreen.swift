import SwiftUI

enum IncompleteMetadataField: String, CaseIterable {
    case authors, cover, identifier, pageCount, publicationYear, publisher, authorCredits

    var label: String {
        switch self {
        case .authors: "Authors"
        case .authorCredits: "Unlinked author credits"
        case .cover: "Cover image"
        case .identifier: "ISBN or publisher identifier"
        case .pageCount: "Page count (print editions)"
        case .publicationYear: "Publication year"
        case .publisher: "Publisher"
        }
    }
}

struct IncompleteMetadataQuery {
    static let pageSize = 50
    var field: IncompleteMetadataField? { didSet { offset = 0 } }
    private(set) var offset = 0

    var parameters: [String: String] {
        var query = ["skip": String(offset), "take": String(Self.pageSize)]
        query["reason"] = field?.rawValue
        return query
    }

    mutating func previous() { offset = max(0, offset - Self.pageSize) }
    mutating func next(total: Int) {
        if offset + Self.pageSize < total { offset += Self.pageSize }
    }
}

struct IncompleteEdition: Identifiable {
    let edition: JSON
    let missing: [String]
    var id: String { edition.recordID }

    init?(_ row: JSON) {
        let edition = row["edition"]
        guard !edition.recordID.isEmpty else { return nil }
        self.edition = edition
        missing = row["reasons"].items.map(\.text).filter { !$0.isEmpty }
            .map { IncompleteMetadataField(rawValue: $0)?.label ?? $0 }
            .sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }
}

struct IncompleteMetadataScreen: View {
    @State private var query = IncompleteMetadataQuery()

    var body: some View {
        List {
            Section {
                Picker("Missing field", selection: $query.field) {
                    Text("All fields").tag(nil as IncompleteMetadataField?)
                    ForEach(IncompleteMetadataField.allCases.sorted { $0.label.localizedStandardCompare($1.label) == .orderedAscending }, id: \.self) { field in
                        Text(field.label).tag(Optional(field))
                    }
                }
            } footer: {
                Text("Select an approved edition to propose a correction for community review.")
            }
            CurationContent(path: "/api/catalog/incomplete", query: query.parameters) { page in
                let total = page["total"].int
                let editions = page["items"].items.compactMap(IncompleteEdition.init)
                Section {
                    if editions.isEmpty {
                        Text(query.field == nil ? "No editions have missing metadata." : "No editions match this filter.")
                            .foregroundStyle(.secondary)
                    }
                    ForEach(editions) { item in
                        NavigationLink { DefinitionEditor(edition: item.edition) } label: {
                            let m = item.edition["metadata"]
                            VStack(alignment: .leading, spacing: 5) {
                                Text(m["title"].text).font(.headline)
                                Text([CurationLabels.display("format", m["format"]),
                                      m["isbn"].text.isEmpty ? m["publisherIdentifier"].text : m["isbn"].text]
                                    .filter { !$0.isEmpty }.joined(separator: " · "))
                                    .font(.subheadline).foregroundStyle(.secondary)
                                Text("Missing fields").font(.caption.bold())
                                Text(item.missing.joined(separator: ", ")).font(.caption)
                            }
                        }.accessibilityHint("Propose a correction")
                    }
                } header: { Text(total == 1 ? "1 edition" : "\(total) editions") }
                if query.offset > 0 || query.offset + IncompleteMetadataQuery.pageSize < total {
                    HStack {
                        Button("Previous") { query.previous() }.disabled(query.offset == 0)
                        Spacer()
                        Text("Page \(query.offset / IncompleteMetadataQuery.pageSize + 1)").font(.caption)
                        Spacer()
                        Button("Next") { query.next(total: total) }
                            .disabled(query.offset + IncompleteMetadataQuery.pageSize >= total)
                    }.buttonStyle(.borderless)
                }
            }
        }
        .navigationTitle("Incomplete Metadata")
        .navigationBarTitleDisplayMode(.inline)
    }
}
