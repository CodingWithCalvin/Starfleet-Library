import Foundation

enum LibraryKind: String {
    case collection, wishlist, catalog, shared
    var title: String {
        switch self {
        case .collection: return "Collection"
        case .wishlist: return "Wishlist"
        case .catalog: return "Book Catalog"
        case .shared: return "Shared Collection"
        }
    }
}

enum CatalogStatus: String, CaseIterable {
    case all = "All statuses", approved = "Approved", awaitingReview = "Awaiting review",
         unpublished = "Unpublished", withdrawn = "Withdrawn"

    func includes(_ edition: JSON) -> Bool {
        if self == .all { return true }
        if edition["withdrawn"].flag { return self == .withdrawn }
        switch self {
        case .approved: return edition["version"].int > 0
        case .awaitingReview: return !edition["pendingProposalId"].isNull
        case .unpublished: return edition["version"].int == 0
        default: return false
        }
    }

    static func label(for edition: JSON) -> String {
        if edition["withdrawn"].flag { return withdrawn.rawValue }
        let status = edition["version"].int > 0 ? approved : unpublished
        return edition["pendingProposalId"].isNull ? status.rawValue : status.rawValue + " · " + awaitingReview.rawValue
    }
}

enum CopyCondition: Int, CaseIterable {
    case poor = 0, fair, good, veryGood, nearMint, mint

    var label: String {
        switch self {
        case .poor: return "Poor"
        case .fair: return "Fair"
        case .good: return "Good"
        case .veryGood: return "Very Good"
        case .nearMint: return "Near Mint"
        case .mint: return "Mint"
        }
    }

    static func applies(to format: JSON, ownership: JSON) -> Bool {
        ownership == .number(0) && (format == .number(0) || format == .number(1))
    }

    static func saved(on copy: JSON, format: JSON) -> Self? {
        guard applies(to: format, ownership: copy["ownership"]),
              case let .number(value) = copy["condition"], let grade = Int(exactly: value) else { return nil }
        return Self(rawValue: grade)
    }
}

struct ShelfRow: Identifiable {
    let edition: JSON
    let copy: JSON
    let series: Int
    let classification: PublicationClassification
    let membership: ArcMembership
    let arcLabel: String
    let searchTerms: [String]
    let count: Int
    var metadata: JSON { edition["metadata"] }
    var id: String { copy.isNull ? edition["id"].text : copy["id"].text }
    var work: String { edition["workId"].text.isEmpty ? edition["id"].text : edition["workId"].text }
    var title: String { metadata["title"].text }
    var authors: String { metadata["authors"].text }
    var shoppingCover: String {
        let cover = metadata["coverAssetId"].text
        return cover.isEmpty ? edition["featuredCoverAssetId"].text : cover
    }
    var format: Int { metadata["format"].isNull ? -1 : metadata["format"].int }
    var formatLabel: String { ShelfText.label(CurationLabels.formats, format) }
    var condition: CopyCondition? { CopyCondition.saved(on: copy, format: metadata["format"]) }
    let seriesName: String
    let seriesCode: String
    var seriesLabel: String {
        let number = metadata["bookNumber"].text
        return seriesCode + (number.isEmpty ? "" : " #\(number)")
    }
    var typeLabel: String {
        let publication = classification.type == .comic ? classification.label.replacingOccurrences(of: "comic", with: "COMIC", options: .caseInsensitive) : classification.label
        return [publication, seriesLabel].filter { !$0.isEmpty }.joined(separator: " · ")
    }

    init(edition: JSON, copy: JSON = .null, reference: ShelfReference) {
        self.edition = edition
        self.copy = copy
        let m = edition["metadata"]
        classification = PublicationClassification(m)
        let mainSeries = reference.displaySeries(for: m)
        seriesName = reference.series(id: mainSeries)?.name ?? "Unknown"
        seriesCode = reference.series(id: mainSeries)?.code ?? "Unknown"
        series = mainSeries
        let membership = reference.memberships(m)
        self.membership = membership
        count = max(1, edition["count"].int)
        if let id = membership.arcs.first {
            let arc = reference.arcs.first { $0.id == id }
            let name = arc?.name ?? "Unlisted story arc"
            if case let .number(value) = m["storyArcPart"], let number = Int(exactly: value) {
                let part = arc?.parts.first { $0.number == number }
                let label = number == 0 ? "Omnibus" : (part?.label ?? "Part \(number)")
                arcLabel = name + " · " + label
            } else {
                arcLabel = name
            }
        } else {
            arcLabel = ""
        }
        let fields = ["title","authors","isbn","publisherIdentifier","bookNumber"].map { m[$0].text }
        let labels = [seriesName, seriesCode, m["kind"].int == 1 ? "COMIC" : "", arcLabel]
        searchTerms = (fields + labels + classification.searchLabels).map(ShelfText.searchable)
    }

    static func copies(_ data: JSON, ownership: Int? = nil, reference: ShelfReference) -> [ShelfRow] {
        let editions = Dictionary(data["editions"].items.map { ($0["id"].text, $0) }, uniquingKeysWith: { $1 })
        return data["copies"].items.compactMap { c in
            guard !c["deleted"].flag, ownership == nil || ownership == c["ownership"].int,
                  let e = editions[c["editionId"].text] else { return nil }
            return ShelfRow(edition: e, copy: c, reference: reference)
        }
    }
}

enum ShelfSort: String, CaseIterable {
    case author = "Author", newest = "Newest", series = "Series / number", title = "Title"
}

struct ShelfFilter: Equatable {
    var author: CatalogAuthor? = nil
    var series = -1
    mutating func selectSeries(_ id: Int, reference: ShelfReference) {
        series = id
        if !arc.isEmpty && !reference.arcs(for: id).contains(where: { $0.id == arc }) { arc = "" }
    }
    var arc = ""
    var format = -1
    var kind = -1
    var publication: PublicationFilter = .all
    var reading = -1
    var sort: ShelfSort = .title

    func apply(_ rows: [ShelfRow], query: String) -> [ShelfRow] {
        let key = ShelfText.searchable(query)
        return rows.filter { r in
            (author.map { (CatalogAuthor.orderedIDs(r.metadata) ?? []).contains($0.id) } ?? true)
            && (series < 0 || series == r.series) && (arc.isEmpty || r.membership.arcs.contains(arc))
            && (format < 0 || format == r.format) && (kind < 0 || kind == r.metadata["kind"].int)
            && r.classification.matches(publication)
            && (reading < 0 || r.copy["readingStatus"].int == reading)
            && (query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || (!key.isEmpty && r.searchTerms.contains { $0.contains(key) }))
        }.sorted { a, b in
            switch sort {
            case .author:
                let c = a.authors.localizedStandardCompare(b.authors)
                if c != .orderedSame { return c == .orderedAscending }
            case .newest:
                let c = a.copy["addedAt"].text.compare(b.copy["addedAt"].text)
                if c != .orderedSame { return c == .orderedDescending }
            case .series:
                let c = a.seriesName.localizedStandardCompare(b.seriesName)
                if c != .orderedSame { return c == .orderedAscending }
                let n = a.metadata["bookNumber"].text.localizedStandardCompare(b.metadata["bookNumber"].text)
                if n != .orderedSame { return n == .orderedAscending }
            case .title: break
            }
            let title = a.title.localizedStandardCompare(b.title)
            if title != .orderedSame { return title == .orderedAscending }
            return a.format == b.format ? a.id < b.id : a.format < b.format
        }
    }
}

struct ShelfGroup: Identifiable {
    let id: String
    let rows: [ShelfRow]
    var representative: ShelfRow { rows.first { !$0.metadata["coverAssetId"].text.isEmpty } ?? rows[0] }
    var managementRepresentative: ShelfRow {
        rows.first { CatalogStatus.awaitingReview.includes($0.edition) } ?? representative
    }
    var coverAssetID: String {
        rows.first { !$0.edition["featuredCoverAssetId"].text.isEmpty }?.edition["featuredCoverAssetId"].text
            ?? representative.metadata["coverAssetId"].text
    }
    var formatBadges: [String] {
        let counts = Dictionary(grouping: rows, by: \.format).mapValues { $0.reduce(0) { $0 + $1.count } }
        return counts.keys.sorted().map { n in
            let count = counts[n] ?? 1
            return ShelfText.label(CurationLabels.formats, n) + (count > 1 ? " ×\(count)" : "")
        }
    }
    static func group(_ rows: [ShelfRow], separateUnavailable: Bool = false) -> [Self] {
        var order = [String](), works = [String: [ShelfRow]]()
        for row in rows {
            let key = separateUnavailable && !CatalogStatus.approved.includes(row.edition) ? "edition/" + row.id : row.work
            if works[key] == nil { order.append(key) }
            works[key, default: []].append(row)
        }
        return order.compactMap { key in works[key].map { Self(id: key, rows: $0) } }
    }
}

struct ShelfSnapshot {
    let rows: [ShelfRow]
    let profile: JSON
    let displayName: String
    let friendToken: String?
    let withdrawn: Set<String>
    static let empty = ShelfSnapshot(rows: [], profile: .null, displayName: "", friendToken: nil, withdrawn: [])
}
