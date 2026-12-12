import SwiftUI

struct EditionLinkLabels {
    let first: String
    let second: String
    private let publication: String
    private let editions: String

    init(_ firstMetadata: JSON, _ secondMetadata: JSON) {
        let firstFormat = CurationLabels.display("format", firstMetadata["format"])
        let secondFormat = CurationLabels.display("format", secondMetadata["format"])
        func heading(_ format: String, ordinal: String) -> String {
            if format == "Unspecified" { return "\(ordinal) edition" }
            return firstFormat == secondFormat ? "\(ordinal) \(format.lowercased())" : format
        }
        first = heading(firstFormat, ordinal: "First")
        second = heading(secondFormat, ordinal: "Second")
        let firstTitle = firstMetadata["title"].text
        let secondTitle = secondMetadata["title"].text
        if firstTitle != secondTitle, !firstTitle.isEmpty, !secondTitle.isEmpty {
            editions = "“\(firstTitle)” and “\(secondTitle)”"
        } else {
            let formats: String
            if firstFormat == "Unspecified" || secondFormat == "Unspecified" { formats = "the two editions" }
            else if firstFormat == secondFormat { formats = "the two \(firstFormat.lowercased()) editions" }
            else { formats = "the \(firstFormat.lowercased()) and \(secondFormat.lowercased()) editions" }
            let title = firstTitle.isEmpty ? secondTitle : firstTitle
            editions = title.isEmpty ? formats : "\(formats) of “\(title)”"
        }
        publication = firstMetadata["kind"] == .number(1) ? "comic" : "book"
    }

    static func heading(for state: Int) -> String {
        switch state {
        case 0: "Link These Editions"
        case 1: "Editions Linked"
        case 2: "Edition Link Rejected"
        case 3: "Edition Link Superseded"
        default: "Proposed Edition Link"
        }
    }

    static let groupingDescription = "Cover view groups linked editions under one cover. In the catalog table, expand their shared row to see each edition’s format and ISBN."

    func explanation(state: Int) -> String {
        let action = switch state {
        case 0: "Approval will link"
        case 1: "Approval linked"
        default: "This proposal requested a link between"
        }
        return "\(action) \(editions) as one \(publication). \(Self.groupingDescription) Members keep their individual copies."
    }

    var existingLinksNote: String {
        "Only the \(first.lowercased()) will join the \(second.lowercased())’s group. Other editions already linked to the \(first.lowercased()) will stay in their current group."
    }
}

struct ProposalWorkReview {
    let source: JSON
    let link: JSON
    let cover: JSON
    let state: Int
    let hasOtherEditions: Bool

    init(_ proposal: JSON) {
        source = proposal["metadata"]
        link = proposal["workLink"]
        cover = proposal["workCover"]
        state = proposal["state"].int
        hasOtherEditions = !proposal["relatedEditions"].items.isEmpty
    }

    var linksEditions: Bool { !link.isNull }
    var changesCover: Bool { !cover.isNull }
    var linkStale: Bool { linksEditions && (link["stale"].flag || link["targetEdition"]["metadata"].isNull) }
    var coverStale: Bool { changesCover && (cover["stale"].flag || cover["edition"]["metadata"]["coverAssetId"].text.isEmpty) }
    var editionLabels: EditionLinkLabels { EditionLinkLabels(source, link["targetEdition"]["metadata"]) }
    var heading: String { linksEditions ? EditionLinkLabels.heading(for: state) : "Review action" }
    var existingLinksNote: String? {
        linksEditions && state == 0 && hasOtherEditions && !linkStale && !coverStale ? editionLabels.existingLinksNote : nil
    }
    var summary: String? {
        if linksEditions { return editionLabels.explanation(state: state) }
        return changesCover ? "Use the selected artwork for this book in grouped cover views." : nil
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
        let keys = ["title", "authors", "format", "isbn", "publisherIdentifier", "publicationType", "isYoungAdult", "isRelaunch",
                    "series", "bookNumber", "storyArcId", "storyArcPart", "publisher", "publicationYear", "edition",
                    "pageCount", "coverAssetId", "officialSourceUrl", "eligibilityNotes"]
        fields = keys.compactMap { key in
            guard let label = CurationLabels.labels[key] else { return nil }
            let after = Self.value(key, metadata[key])
            let before = previous.map { Self.value(key, $0[key]) }
            if let before {
                if key == "authors", before == after, let previous {
                    let old = CatalogAuthor.orderedIDs(previous) ?? []
                    let new = CatalogAuthor.orderedIDs(metadata) ?? []
                    guard old != new else { return nil }
                    return Field(id: key, label: "Author credits", before: .string(old.isEmpty ? "Unlinked credit" : "Previously linked: " + before.text),
                                 after: .string(new.isEmpty ? "Unlinked credit" : "Linked: " + after.text))
                }
                guard before != after else { return nil }
            } else if after.isNull || (DefinitionDraft.classificationFlags.contains(key) && !after.flag) { return nil }
            return Field(id: key, label: label, before: before, after: after)
        }
    }

    private static func value(_ key: String, _ json: JSON) -> JSON {
        if DefinitionDraft.classificationFlags.contains(key) { return .bool(json.flag) }
        if key == "pageCount" && json.int == 0 { return .null }
        if case let .string(value) = json {
            let text = value.trimmingCharacters(in: .whitespacesAndNewlines)
            if text.isEmpty || (key == "storyArcId" && StoryReference.assignedID(text) == nil) { return .null }
            return .string(text)
        }
        return json
    }

    static func display(_ key: String, _ value: JSON, reference: ShelfReference = .empty) -> String {
        if key == "storyArcId" { return CurationLabels.display(key, value, reference: reference) }
        if value.isNull { return key == "coverAssetId" ? "No cover" : "Not set" }
        if key == "storyArcPart" { return value.int == 0 ? "Omnibus" : "Part \(value.int)" }
        return CurationLabels.display(key, value, reference: reference)
    }

    static func display(_ key: String, _ value: JSON, replacing previous: JSON?, reference: ShelfReference = .empty) -> String {
        if key == "bookNumber", value.isNull, let previous, !previous.isNull { return "Removed" }
        return display(key, value, reference: reference)
    }
}

struct ProposalMetadataRows: View {
    @EnvironmentObject private var session: LibrarySession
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
                fieldValue(field.id, field.after, replacing: field.before)
            }
        }
    }

    @ViewBuilder private func fieldValue(_ key: String, _ value: JSON, replacing previous: JSON? = nil) -> some View {
        if key == "coverAssetId" && !value.text.isEmpty {
            CoverImage(assetID: value.text, title: title).frame(height: 130)
        } else if key == "officialSourceUrl", let url = URL(string: value.text),
                  url.scheme?.lowercased() == "https", let host = url.host, url.user == nil, url.password == nil {
            Link(host + url.path, destination: url)
        } else {
            Text(ProposalMetadataReview.display(key, value, replacing: previous, reference: session.references))
        }
    }
}
