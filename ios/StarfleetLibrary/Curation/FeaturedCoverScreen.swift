import SwiftUI

struct EditionCoverRow: View {
    let edition: JSON
    var current = false

    var body: some View {
        let m = edition["metadata"]
        HStack(spacing: 14) {
            CoverImage(assetID: m["coverAssetId"].text, title: m["title"].text)
                .frame(width: 72).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 4) {
                Text(m["title"].text).font(.headline)
                Text(CurationLabels.display("format", m["format"]))
                Text(m["isbn"].text.isEmpty ? m["publisherIdentifier"].text : m["isbn"].text)
                    .font(.caption).foregroundStyle(.secondary)
                if current { Text("Current featured cover").font(.caption.bold()) }
            }
        }
    }
}

struct FeaturedCoverComparison: View {
    let change: JSON
    var approved = false

    var body: some View {
        Section(approved ? "Previous featured cover" : "Current featured cover") {
            if change["previousAssetId"].text.isEmpty {
                Text("No featured cover selected.").foregroundStyle(.secondary)
            } else {
                CoverImage(assetID: change["previousAssetId"].text, title: change["edition"]["metadata"]["title"].text)
                    .frame(width: 88)
            }
        }
        Section(approved ? "Approved featured cover" : "Proposed featured cover") { EditionCoverRow(edition: change["edition"]) }
    }
}

struct FeaturedCoverScreen: View {
    @EnvironmentObject private var session: LibrarySession
    let edition: JSON
    @State private var selected: JSON?
    @State private var submitted: String?

    var body: some View {
        if let submitted {
            ProposalScreen(id: submitted)
        } else {
            CurationContent(path: "/api/catalog/\(edition["id"].text)/cover-options") { page in
                let current = page["featuredCoverAssetId"].text
                let editions = page["editions"].items.filter { !$0["metadata"]["coverAssetId"].text.isEmpty }
                List {
                    Section {
                        if editions.isEmpty {
                            Text("These editions have no cover artwork yet.")
                                .foregroundStyle(.secondary)
                                .accessibilityIdentifier("featured-cover-empty")
                        }
                        ForEach(editions, id: \.recordID) { item in
                            let isCurrent = item["metadata"]["coverAssetId"].text == current
                            Button { selected = item } label: {
                                HStack {
                                    EditionCoverRow(edition: item, current: isCurrent)
                                    Spacer()
                                    if selected == item { Image(systemName: "checkmark") }
                                }
                            }
                            .disabled(isCurrent)
                            .accessibilityAddTraits(selected == item ? .isSelected : [])
                        }
                    } header: { Text("Cover artwork") } footer: {
                        Text("Approval sets the cover used for this work in grouped cover views.")
                    }
                    if let selected, editions.contains(selected), selected["metadata"]["coverAssetId"].text != current {
                        Section {
                            CurationAction(title: "Propose featured cover") {
                                let source = page["editions"].items.first { $0["id"] == edition["id"] } ?? edition
                                let response = try await session.post("/api/catalog/\(edition["id"].text)/cover-proposals", .object([
                                    "baseVersion": source["version"], "coverEditionId": selected["id"], "coverVersion": selected["version"]
                                ]))
                                guard !response["id"].text.isEmpty else { throw URLError(.cannotParseResponse) }
                                submitted = response["id"].text
                                session.changed()
                            }
                        }
                    }
                }
            }
            .navigationTitle("Choose featured cover")
        }
    }
}
