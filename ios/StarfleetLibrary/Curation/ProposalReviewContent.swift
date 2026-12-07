import SwiftUI

struct ProposalWorkReview {
    let source: JSON
    let link: JSON
    let cover: JSON

    init(_ proposal: JSON) {
        source = proposal["metadata"]
        link = proposal["workLink"]
        cover = proposal["workCover"]
    }

    var linksEditions: Bool { !link.isNull }
    var changesCover: Bool { !cover.isNull }
    var linkStale: Bool { linksEditions && (link["stale"].flag || link["targetEdition"]["metadata"].isNull) }
    var coverStale: Bool { changesCover && (cover["stale"].flag || cover["edition"]["metadata"]["coverAssetId"].text.isEmpty) }
    var summary: String? {
        switch (linksEditions, changesCover) {
        case (true, true): "Group these two editions as the same book and use the selected artwork in grouped cover views."
        case (true, false): "Group these two editions as the same book in cover views. Each edition keeps its own ISBN and format."
        case (false, true): "Use the selected artwork for this book in grouped cover views."
        case (false, false): nil
        }
    }

    func allowsApproval(linkConfirmed: Bool, coverConfirmed: Bool) -> Bool {
        !linkStale && !coverStale && (!linksEditions || linkConfirmed) && (!changesCover || coverConfirmed)
    }

    func confirmationFields(linkConfirmed: Bool, coverConfirmed: Bool) -> [String: JSON] {
        var fields: [String: JSON] = [:]
        if linksEditions { fields["confirmsWorkLink"] = .bool(linkConfirmed) }
        if changesCover { fields["confirmsWorkCover"] = .bool(coverConfirmed) }
        return fields
    }
}

struct ProposalMetadataReview {
    struct Field: Identifiable {
        let id: String
        let label: String
        let before: JSON?
        let after: JSON
    }

    let heading: String
    let fields: [Field]
    let hasComparison: Bool
    let missingBaseline: Bool

    init(proposal: JSON) {
        let base = proposal["baseVersion"].int
        let current = proposal["current"]
        let baseline = !proposal["baseMetadata"].isNull ? proposal["baseMetadata"] :
            (current["version"].int == base ? current["metadata"] : .null)
        self.init(metadata: proposal["metadata"], baseVersion: base, baseline: baseline.isNull ? nil : baseline)
    }

    init(metadata: JSON, baseVersion: Int, baseline: JSON?) {
        let previous = baseVersion > 0 ? baseline : nil
        hasComparison = previous != nil
        missingBaseline = baseVersion > 0 && previous == nil
        heading = baseVersion == 0 ? "New edition details" : "Metadata changes"
        if missingBaseline {
            fields = []
            return
        }
        let keys = ["title", "authors", "format", "isbn", "publisherIdentifier", "publicationType",
                    "series", "bookNumber", "storyArcId", "storyArcPart", "publisher", "publicationYear", "edition",
                    "pageCount", "coverAssetId", "officialSourceUrl", "eligibilityNotes"]
        fields = keys.compactMap { key in
            guard let label = CurationLabels.labels[key] else { return nil }
            let after = Self.value(key, metadata[key])
            let before = previous.map { Self.value(key, $0[key]) }
            if let before {
                guard before != after else { return nil }
            } else if after.isNull { return nil }
            return Field(id: key, label: label, before: before, after: after)
        }
    }

    private static func value(_ key: String, _ json: JSON) -> JSON {
        if key == "pageCount" && json.int == 0 { return .null }
        if case let .string(value) = json {
            let text = value.trimmingCharacters(in: .whitespacesAndNewlines)
            if text.isEmpty || (key == "storyArcId" && text == "auto") { return .null }
            return .string(text)
        }
        return json
    }

    static func display(_ key: String, _ value: JSON) -> String {
        if key == "storyArcId" {
            if value.isNull { return "Infer from references" }
            if value.text == "none" { return "No story arc" }
            return ShelfReference.shared.arcs.first { $0.id == value.text }?.name ?? "Unrecognized story arc"
        }
        if value.isNull { return key == "coverAssetId" ? "No cover" : "Not set" }
        if key == "storyArcPart" { return value.int == 0 ? "Omnibus" : "Part \(value.int)" }
        return CurationLabels.display(key, value)
    }
}

struct ProposalMetadataRows: View {
    let review: ProposalMetadataReview
    let title: String

    var body: some View {
        if review.missingBaseline {
            Text("The earlier revision is unavailable for comparison.").font(.footnote).foregroundStyle(.secondary)
        }
        if review.hasComparison && review.fields.isEmpty {
            Text("No metadata changes.").foregroundStyle(.secondary)
        }
        ForEach(review.fields) { field in
            VStack(alignment: .leading, spacing: 5) {
                Text(field.label).font(.headline)
                if let before = field.before {
                    Text("Before").font(.caption).foregroundStyle(.secondary)
                    fieldValue(field.id, before)
                    Text("After").font(.caption).foregroundStyle(.secondary)
                }
                fieldValue(field.id, field.after)
            }
        }
    }

    @ViewBuilder private func fieldValue(_ key: String, _ value: JSON) -> some View {
        if key == "coverAssetId" && !value.text.isEmpty {
            CoverImage(assetID: value.text, title: title).frame(height: 130)
        } else if key == "officialSourceUrl", let url = URL(string: value.text),
                  url.scheme?.lowercased() == "https", let host = url.host, url.user == nil, url.password == nil {
            Link(host + url.path, destination: url)
        } else {
            Text(ProposalMetadataReview.display(key, value))
        }
    }
}
