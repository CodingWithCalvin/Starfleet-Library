import Foundation

struct DefinitionDraft {
    static let textKeys = ["title", "authors", "isbn", "publisherIdentifier", "publisher", "publicationYear", "edition", "bookNumber", "storyArcId", "officialSourceUrl", "eligibilityNotes"]
    static let classificationFlags = ["isYoungAdult", "isRelaunch"]
    static let numericKeys = ["format", "publicationType", "series", "pageCount", "storyArcPart"]
    var values: [String: String] = [:]
    struct LookupSuggestion: Identifiable, Equatable {
        let id: String
        let label: String
        let current: String
        let suggested: String
        let value: String
    }

    private(set) var authorIDs: [String]?
    var lookupCandidate: JSON?
    private var manual = Set<String>()
    private var originalSuggestions: [String: String] = [:]
    var workID = ""
    var reference: ShelfReference
    var publishers: CatalogPublishers?
    let existing: JSON?
    let proposal: JSON?
    let row: JSON?
    var locked: Bool { existing != nil || proposal != nil }

    var selectedStoryArc: String {
        StoryReference.assignedID(self["storyArcId"]) ?? (locked || self["storyArcId"] == "none" ? "none" : "")
    }

    var storyArcChoices: [StoryReference] {
        guard let series = Int(self["series"]), reference.series(id: series) != nil else { return [] }
        return reference.arcs(for: series)
    }

    var unavailableStoryArcName: String? {
        guard let id = StoryReference.assignedID(selectedStoryArc),
              !storyArcChoices.contains(where: { $0.id == id }) else { return nil }
        return reference.arcs.first(where: { $0.id == id })?.name ?? "Unlisted story arc"
    }

    var arcSeriesIssue: String? {
        guard unavailableStoryArcName != nil else { return nil }
        if retainsApprovedAssignment { return nil }
        return "Choose a story arc for this series, choose No story arc, or change the series."
    }

    private var retainsApprovedAssignment: Bool {
        guard let approved = existing?["metadata"] ?? proposal?["current"]["metadata"] else { return false }
        return CurationLabels.value(approved["series"]) == self["series"]
            && approved["storyArcId"].text == selectedStoryArc
            && CurationLabels.value(approved["storyArcPart"]) == self["storyArcPart"]
    }

    var arcPartIssue: String? {
        guard !retainsApprovedAssignment, let id = StoryReference.assignedID(selectedStoryArc),
              let number = Int(self["storyArcPart"]), number > 0 else { return nil }
        guard let arc = reference.arcs.first(where: { $0.id == id }),
              let part = arc.parts.first(where: { $0.number == number }) else {
            return "Choose a numbered part listed for this story arc."
        }
        guard (part.series ?? arc.series).contains(Int(self["series"]) ?? -1) else {
            return "Choose a part that belongs to the selected series."
        }
        return nil
    }

    var coverSearchQuery: [String: String] {
        var query = [String: String]()
        let title = self["title"].trimmingCharacters(in: .whitespacesAndNewlines)
        if !title.isEmpty { query["title"] = title }
        let authors = CurationLabels.authorCredit(self["authors"])
        if !authors.isEmpty { query["authors"] = authors }
        let raw = self["officialSourceUrl"].trimmingCharacters(in: .whitespacesAndNewlines)
        if var page = URLComponents(string: raw),
           page.scheme?.lowercased() == "https", let host = page.host?.lowercased(),
           ["www.simonandschuster.com", "simonandschuster.com"].contains(host),
           page.user == nil, page.password == nil, page.port == nil || page.port == 443,
           page.percentEncodedPath.range(of: #"^/books/(?:[^/]+/)*[0-9]{13}/?$"#, options: .regularExpression) != nil {
            page.query = nil
            page.fragment = nil
            query["page"] = page.string
        }
        return query
    }

    init(edition: JSON?, proposal: JSON?, related: JSON?, row: JSON?, reference: ShelfReference) {
        self.reference = reference
        existing = edition
        self.proposal = proposal
        self.row = row
        values = ["publicationType":"0", "series":"7", "pageCount":"0"]
        let source = proposal?["metadata"] ?? edition?["metadata"] ?? related?["metadata"]
        if let source {
            authorIDs = CatalogAuthor.orderedIDs(source)
            for (key, value) in source.fields { values[key] = CurationLabels.value(value) }
        }
        if let related {
            for key in ["isbn", "publisherIdentifier", "edition", "format", "coverAssetId", "officialSourceUrl", "eligibilityNotes", "storyArcId", "storyArcPart"] {
                values[key] = ""
            }
            workID = related["workId"].text
        }
        if let row {
            for key in Self.textKeys + Self.numericKeys + Self.classificationFlags where !row[key].isNull {
                values[key] = CurationLabels.value(row[key])
            }
            if row["kind"] == .number(1) { values["publicationType"] = "1" }
            else if row["publicationType"].isNull { values["publicationType"] = "" }
        }
        finishAuthorEntry()
    }

    subscript(_ key: String) -> String {
        let value = values[key] ?? ""
        return key == "publisher" ? publishers?.preferredName(for: value) ?? CatalogPublishers.clean(value) : value
    }
    var publicationType: PublicationType? { Int(self["publicationType"]).flatMap(PublicationType.init(rawValue:)) }
    func flag(_ key: String) -> Bool { self[key] == "Yes" }

    func readOnly(_ key: String) -> Bool {
        if key == "isRelaunch" && publicationType?.allowsRelaunch != true { return true }
        if locked && ["format", "isbn"].contains(key) { return true }
        if key == "storyArcPart" && StoryReference.assignedID(self["storyArcId"]) == nil { return true }
        guard let row else { return false }
        switch key {
        case "format": return !row["format"].isNull
        case "publicationType": return !row["kind"].isNull && row["kind"].int == 1
        case "isbn": return !row["isbn"].text.isEmpty
        case "title", "authors": return row["isbn"].text.isEmpty
        default: return false
        }
    }

    private func conflictsWithArc(_ key: String, _ proposed: String) -> Bool {
        guard key == "series", let id = StoryReference.assignedID(selectedStoryArc) else { return false }
        guard let arc = reference.arcs.first(where: { $0.id == id }), let series = Int(proposed),
              arc.series.contains(series) else { return true }
        guard let number = Int(self["storyArcPart"]), number > 0,
              let part = arc.parts.first(where: { $0.number == number }) else { return false }
        return !(part.series ?? arc.series).contains(series)
    }

    mutating func clearSuggestions() {
        lookupCandidate = nil
        for (key, value) in originalSuggestions where !manual.contains(key) && !conflictsWithArc(key, value) {
            values[key] = value
        }
        originalSuggestions.removeAll()
    }

    mutating func edit(_ key: String, _ value: String) {
        guard !readOnly(key) else { return }
        if key == "isbn" { clearSuggestions() } else { manual.insert(key) }
        if key == "authors" { authorIDs = nil }
        if key == "publicationType", Int(value).flatMap(PublicationType.init(rawValue:))?.allowsRelaunch != true {
            values["isRelaunch"] = "No"
        }
        if key == "storyArcId" && value != selectedStoryArc { values["storyArcPart"] = "" }
        values[key] = value
    }

    mutating func selectAuthors(_ authors: [CatalogAuthor]) {
        var used = Set<String>()
        let selected = authors.filter { used.insert($0.id).inserted }
        let ids = selected.map(\.id)
        manual.insert("authors")
        let names = selected.map(\.name).joined(separator: ", ")
        if !readOnly("authors") {
            let approved = existing?["metadata"] ?? proposal?["current"]["metadata"]
            let printed = approved?["authors"].text ?? ""
            let originalIDs = approved.flatMap(CatalogAuthor.orderedIDs) ?? []
            if !ids.isEmpty && (originalIDs == ids || (originalIDs.isEmpty && CatalogAuthor.nameKey(printed) == CatalogAuthor.nameKey(names))) {
                values["authors"] = printed
            } else {
                values["authors"] = names
            }
        }
        authorIDs = ids
    }

    private var needsAuthorSelection: Bool {
        guard !self["authors"].isEmpty, authorIDs?.isEmpty != false else { return false }
        let approved = existing?["metadata"] ?? proposal?["current"]["metadata"]
        return approved.map { CurationLabels.authorCredit($0["authors"].text) } != self["authors"]
    }

    mutating func finishAuthorEntry() {
        values["authors"] = CurationLabels.authorCredit(self["authors"])
    }

    private func lookupValues(_ candidate: JSON) -> [(key: String, value: String)] {
        ["title", "authors", "publisher", "publicationYear", "pageCount", "series", "bookNumber", "format", "officialSourceUrl"].compactMap { key in
            guard !readOnly(key) else { return nil }
            let suggested = candidate[key == "format" ? "suggestedFormat" : key]
            let value = key == "authors" ? CurationLabels.display(key, suggested) : CurationLabels.value(suggested)
            guard !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                  key != "pageCount" || value != "0" else { return nil }
            if key == "series" && Int(value).flatMap({ reference.series(id: $0) }) == nil { return nil }
            return (key, value)
        }
    }

    private func lookupLabel(_ key: String, _ value: String) -> String {
        let text = value.trimmingCharacters(in: .whitespacesAndNewlines)
        if text.isEmpty || (key == "pageCount" && text == "0") { return "Not set" }
        if key == "format", let index = Int(text), CurationLabels.formats.indices.contains(index) {
            return CurationLabels.formats[index]
        }
        if key == "series", let id = Int(text) {
            return reference.series(id: id)?.name ?? "Unlisted series"
        }
        if key == "publisher" { return publishers?.displayName(for: text) ?? CatalogPublishers.clean(text) }
        if key == "authors" { return CurationLabels.authorCredit(text) }
        return text
    }

    var lookupSuggestions: [LookupSuggestion] {
        guard let lookupCandidate else { return [] }
        return lookupValues(lookupCandidate).compactMap { key, value in
            guard locked || manual.contains(key) || (key == "authors" && authorIDs?.isEmpty == false)
                    || conflictsWithArc(key, value) else { return nil }
            let current = lookupLabel(key, self[key])
            let suggested = lookupLabel(key, value)
            guard current != suggested, let label = CurationLabels.labels[key] else { return nil }
            return LookupSuggestion(id: key, label: label, current: current, suggested: suggested, value: value)
        }
    }

    mutating func useSuggestion(_ suggestion: LookupSuggestion) {
        guard suggestion.id != "authors", lookupSuggestions.contains(suggestion) else { return }
        edit(suggestion.id, suggestion.value)
    }

    mutating func applyLookup(_ candidate: JSON) {
        if locked {
            lookupCandidate = candidate
            return
        }
        clearSuggestions()
        for (key, value) in lookupValues(candidate) {
            guard !manual.contains(key) && !conflictsWithArc(key, value) else { continue }
            if key == "authors" && authorIDs?.isEmpty == false { continue }
            if (key == "format" || key == "officialSourceUrl") && !self[key].isEmpty { continue }
            originalSuggestions[key] = self[key]
            values[key] = value
        }
        if !readOnly("isbn") { values["isbn"] = candidate["isbn"].text }
        lookupCandidate = candidate
        if lookupSuggestions.isEmpty { lookupCandidate = nil }
    }

    var issue: (String, String)? {
        for (key, message) in [("title", "Enter a title."), ("format", "Choose the format of your copy."), ("publicationType", "Choose a publication type."), ("publisher", "Enter the publisher.")] where self[key].trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return (key, message)
        }
        guard publicationType != nil else { return ("publicationType", "Choose a publication type.") }
        if self["isbn"].isEmpty && self["publisherIdentifier"].isEmpty { return ("isbn", "Enter an ISBN or a publisher / issue identifier.") }
        if needsAuthorSelection { return ("authors", "Choose the credited authors from the directory, or add a missing author.") }
        guard let series = Int(self["series"]), reference.series(id: series) != nil else { return ("series", "Choose a series from the catalog.") }
        if selectedStoryArc.isEmpty { return ("storyArcId", "Choose a story arc or No story arc.") }
        if let arcSeriesIssue { return ("storyArcId", arcSeriesIssue) }
        if let arcPartIssue { return ("storyArcPart", arcPartIssue) }
        for key in ["pageCount", "storyArcPart"] where !self[key].isEmpty {
            if Int32(self[key]).map({ $0 >= 0 }) != true { return (key, "Enter a nonnegative whole number.") }
        }
        return nil
    }

    var submission: JSON {
        var fields: [String: JSON] = [:]
        for key in Self.textKeys { fields[key] = .string(self[key]) }
        fields["authors"] = .string(CurationLabels.authorCredit(self["authors"]))
        if let authorIDs { fields["authorIds"] = .array(authorIDs.map(JSON.string)) }
        else if self["authors"].isEmpty { fields["authorIds"] = .array([]) }
        for key in Self.numericKeys {
            if let number = Int(self[key]) { fields[key] = .number(Double(number)) }
            else { fields[key] = key == "pageCount" ? .number(0) : .null }
        }
        fields["kind"] = .number(publicationType == .comic ? 1 : 0)
        fields["isYoungAdult"] = .bool(flag("isYoungAdult"))
        fields["isRelaunch"] = .bool(publicationType?.allowsRelaunch == true && flag("isRelaunch"))
        fields["coverAssetId"] = self["coverAssetId"].isEmpty ? .null : .string(self["coverAssetId"])
        return .object([
            "metadata": .object(fields),
            "editionId": existing?["id"] ?? proposal?["editionId"] ?? .null,
            "baseVersion": existing?["version"] ?? proposal?["baseVersion"] ?? .number(0),
            "supersedes": proposal?["id"] ?? .null,
            "workId": workID.isEmpty ? .null : .string(workID)
        ])
    }
}
