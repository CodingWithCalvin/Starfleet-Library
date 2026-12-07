import SwiftUI

extension JSON {
    var linkedEditionLabel: String? {
        let count = self["linkedEditionCount"].int
        return count > 1 ? "\(count) linked editions" : nil
    }
}

struct LinkedEditionBadge: View {
    let text: String

    var body: some View {
        Label(text, systemImage: "link")
            .font(.caption.weight(.semibold))
            .foregroundStyle(.tint)
    }
}

struct LinkedEditionsScreen<Destination: View>: View {
    let editionID: String
    @ViewBuilder let destination: (JSON) -> Destination

    var body: some View {
        CurationContent(path: "/api/catalog/\(editionID)/linked-editions") { group in
            List {
                if group["editions"].items.count < 2 {
                    Text("This edition currently has no linked editions.").foregroundStyle(.secondary)
                } else {
                    ForEach(group["editions"].items, id: \.recordID) { edition in
                        if edition["id"].text == editionID {
                            editionSummary(edition, current: true)
                        } else {
                            NavigationLink { destination(edition) } label: { editionSummary(edition) }
                        }
                    }
                }
            }
        }
        .navigationTitle("Linked editions").navigationBarTitleDisplayMode(.inline)
    }

    private func editionSummary(_ edition: JSON, current: Bool = false) -> some View {
        let metadata = edition["metadata"]
        return VStack(alignment: .leading, spacing: 4) {
            Text(metadata["title"].text).font(.headline)
            let format = CurationLabels.choice(CurationLabels.formats, metadata["format"])
            Text(format).font(.subheadline)
            if !metadata["isbn"].text.isEmpty {
                Text("ISBN \(metadata["isbn"].text)").font(.caption)
            } else if !metadata["publisherIdentifier"].text.isEmpty {
                Text("Publisher identifier \(metadata["publisherIdentifier"].text)").font(.caption)
            }
            if current { Text("This edition").font(.caption.weight(.semibold)).foregroundStyle(.secondary) }
        }
    }
}
