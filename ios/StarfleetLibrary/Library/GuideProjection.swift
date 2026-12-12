import Foundation

struct GuideFilter: Equatable {
    var shelf = ShelfFilter()
    var printOnly = true
    var first = 1
    var last = 97
}

struct GuideItem: Identifiable {
    let id: String
    var title: String
    var edition: ShelfRow?
    var kind = 0
    var isbn = ""
    var referenceISBN = true
    var wishes = Set<Int>()
    var targetFormats = Set<String>()
    var reasons = [String]()
    var gapContexts = [String: String]()
    var held = [String]()
    var hasPrintGap = false
    var formatExplanation: String?

    var why: [String] {
        let formats = wishes.sorted().map { ShelfText.label(CurationLabels.formats, $0) }.joined(separator: ", ")
        let gaps = reasons.map { reason in gapContexts[reason].map { "\(reason). \($0)" } ?? reason }
        return (wishes.isEmpty ? [] : ["On your wishlist (\(formats))"]) + gaps
    }

    var formats: [String] {
        var targets = targetFormats
        if targets.count > 1 { targets.remove("Any format") }
        if wishes.contains(0) || wishes.contains(1) { targets.remove("Print") }
        for w in wishes { targets.insert(ShelfText.label(CurationLabels.formats, w)) }
        if targets.count > 1 { targets.remove("Any format") }
        return targets.sorted()
    }

    var identityLines: [String] {
        var lines = ["Look for: " + formats.joined(separator: ", ")]
        if let edition, !edition.authors.isEmpty { lines.append(edition.authors) }
        if !isbn.isEmpty { lines.append(isbnLabel) }
        return lines
    }

    var isbnLabel: String {
        if let edition { return "\(edition.formatLabel) ISBN \(isbn)" }
        return (referenceISBN ? "Reference ISBN " : "ISBN ") + isbn
    }

    mutating func use(_ row: ShelfRow) {
        edition = row
        title = row.title
        isbn = ShelfText.isbn(row.metadata["isbn"].text) ?? ""
        referenceISBN = false
    }

    var explanationLines: [String] {
        var lines = why
        if let formatExplanation { lines.append(formatExplanation) }
        if !held.isEmpty { lines.append("Already owned as " + held.joined(separator: ", ")) }
        return lines
    }

    static let explanationHeading = "Why is this here?"
    var lines: [String] { ["☐ \(title)"] + identityLines + [Self.explanationHeading] + explanationLines }

    func matches(_ text: String, kind: Int) -> Bool {
        guard kind < 0 || self.kind == kind else { return false }
        if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return true }
        let key = ShelfText.searchable(text)
        guard !key.isEmpty else { return false }
        if edition?.searchTerms.contains(where: { $0.contains(key) }) == true { return true }
        return ([title, isbn] + explanationLines + formats).contains { ShelfText.searchable($0).contains(key) }
    }
}

struct ShoppingGuide {
    var items = [GuideItem]()
    var warnings = [String]()
}

private struct GuideScope {
    let format: Int
    // -2 covers both print formats; -1 covers every format.
    func contains(_ f: Int) -> Bool { format == -1 || (format == -2 && (f == 0 || f == 1)) || f == format }
    var label: String { format == -2 ? "Print" : format == -1 ? "Any format" : ShelfText.label(CurationLabels.formats, format) }
}

// Build once per refresh. A catalog slot can have several editions with different ISBNs.
private struct GuideCatalog {
    var editions = [String: [ShelfRow]]()
    var runs = [String: RunBook]()
    var numberedParts = [PartID: RunBook]()
    var ends = [Int: Int]()

    init(_ catalog: [ShelfRow], reference: ShelfReference) {
        let approved = catalog.filter {
            CatalogStatus.approved.includes($0.edition) && !$0.classification.isOmnibus &&
                $0.metadata["kind"].int == 0 && !$0.title.isEmpty
        }
        var conflicts = Set<PartID>()
        for group in Dictionary(grouping: approved, by: \.work).values {
            // A linked edition may omit its number. Share it only when the work is unambiguous.
            var direct = [String: RunBook]()
            for row in group where row.classification.type?.isNovel != false {
                let isbn = ShelfText.isbn(row.metadata["isbn"].text) ?? ""
                if let n = ShelfText.number(row.metadata["bookNumber"].text) {
                    direct[row.id] = RunBook(series: row.series, number: n, title: row.title, isbn: isbn)
                } else if let known = reference.numberedISBN[isbn], known.series == row.series {
                    direct[row.id] = known
                }
            }
            let common = Set(direct.values.map(\.id)).count == 1 ? direct.values.first : nil
            let parts = Set(group.flatMap { $0.membership.parts })
            for row in group {
                if row.classification.type?.isNovel != false, let run = direct[row.id] ?? common, run.series == row.series {
                    runs[row.id] = run
                    ends[run.series] = max(ends[run.series] ?? 0, run.number)
                    editions[run.id, default: []].append(row)
                    for part in row.membership.parts {
                        if let existing = numberedParts[part], existing.id != run.id { conflicts.insert(part) }
                        numberedParts[part] = run
                    }
                }
                // Only an explicit assignment can establish a part. A linked edition
                // can supply another format without changing its owner's arc membership.
                let candidates = row.membership.arcs.isEmpty && parts.count == 1 ? parts : row.membership.parts
                for part in candidates {
                    editions["arc:\(part.arc):\(part.number)", default: []].append(row)
                }
            }
        }
        for part in conflicts { numberedParts.removeValue(forKey: part) }
    }

    func match(key: String, part: PartID?, scope: GuideScope, formats: [Int]?, series: Int) -> (row: ShelfRow, exact: Bool)? {
        let slot = part.map { "arc:\($0.arc):\($0.number)" } ?? key
        guard let options = editions[slot] else { return nil }
        let rows = options.filter { series < 0 || $0.series == series }
        let matches = rows.filter { scope.contains($0.format) && (formats?.contains($0.format) ?? true) }
        let preferred = (matches.isEmpty ? rows : matches).min { lhs, rhs in
            if lhs.format != rhs.format { return lhs.format < rhs.format }
            let left = lhs.metadata["coverAssetId"].text.isEmpty, right = rhs.metadata["coverAssetId"].text.isEmpty
            if left != right { return !left }
            return lhs.id < rhs.id
        }
        return preferred.map { ($0, !matches.isEmpty) }
    }
}

struct GuideProjection {
    private struct Owned { var individual = Set<Int>(); var omnibus = Set<Int>() }
    private struct Entry {
        let row: ShelfRow
        let id: String
        let numbered: RunBook?
    }
    private struct Slot {
        let id: String
        let isbn: String
        let number: RunBook?
    }

    private var owned = [String: Owned]()
    private var ownedParts = [PartID: Owned]()
    private var entries = [Entry]()
    private var slots = [PartID: Slot]()
    private let reference: ShelfReference
    private let rows: [ShelfRow]
    private let catalog: GuideCatalog

    init(rows: [ShelfRow], reference: ShelfReference, catalog editions: [ShelfRow] = []) {
        self.rows = rows
        self.reference = reference
        let catalog = GuideCatalog(editions, reference: reference)
        self.catalog = catalog
        for arc in reference.arcs {
            for part in arc.parts {
                let isbns = part.isbns.compactMap(ShelfText.isbn)
                let s = (part.series ?? arc.series).first ?? 7
                let titles = reference.numberedTitle["\(s):\(ShelfText.workTitle(part.title))"] ?? []
                let pid = PartID(arc: arc.id, number: part.number)
                let number = catalog.numberedParts[pid] ?? isbns.compactMap { reference.numberedISBN[$0] }.first ?? (titles.count == 1 ? titles.first : nil)
                slots[pid] = Slot(id: number?.id ?? "arc:\(arc.id):\(part.number)", isbn: isbns.first ?? "", number: number)
            }
        }
        for row in rows {
            let ownedCopy = row.copy["ownership"].int == 0
            var firstSlot: Slot?
            for arc in reference.arcs where row.membership.arcs.contains(arc.id) {
                let omnibus = row.membership.omnibus.contains(arc.id)
                for part in arc.parts {
                    let pid = PartID(arc: arc.id, number: part.number)
                    guard row.membership.parts.contains(pid), let slot = slots[pid] else { continue }
                    if !omnibus && firstSlot == nil { firstSlot = slot }
                    if ownedCopy {
                        if omnibus {
                            ownedParts[pid, default: Owned()].omnibus.insert(row.format)
                            owned[slot.id, default: Owned()].omnibus.insert(row.format)
                        } else {
                            ownedParts[pid, default: Owned()].individual.insert(row.format)
                            owned[slot.id, default: Owned()].individual.insert(row.format)
                        }
                    }
                }
            }
            let isNovel = row.classification.type?.isNovel != false && !row.classification.isOmnibus
            let number = isNovel ? catalog.runs[row.edition["id"].text] ?? reference.runBook(row.metadata, series: row.series) ?? firstSlot?.number : nil
            let id = number?.id ?? firstSlot?.id ?? "work:" + row.work
            entries.append(Entry(row: row, id: id, numbered: number))
            if ownedCopy { owned[id, default: Owned()].individual.insert(row.format) }
        }
    }

    func suggestedLast(_ series: Int) -> Int {
        let lastReference = reference.numbers.values.filter { $0.series == series }.map(\.number).max() ?? 0
        let start = max(lastReference, catalog.ends[series] ?? 0)
        return rows.filter { $0.series == series && $0.classification.type?.isNovel != false && !$0.classification.isOmnibus }
            .compactMap { ShelfText.number($0.metadata["bookNumber"].text) }.reduce(start, max)
    }

    func report(_ f: GuideFilter) -> ShoppingGuide {
        let series = f.shelf.series
        let arcFilter = f.shelf.arc
        let selected = GuideScope(format: f.shelf.format >= 0 ? f.shelf.format : f.printOnly ? -2 : -1)
        let scopes = selected.format == -1 ? [GuideScope(format: -2), selected] : [selected]
        var results = [String: GuideItem]()
        var warnings = Set<String>()
        var arcGapOwnership = [String: Owned]()
        let selectedRunSlots = Set(slots.compactMap { $0.key.arc == arcFilter ? $0.value.number?.id : nil })

        func addGap(_ key: String, title: String, isbn: String, reason: String, context: String, started: Bool,
                    scope: GuideScope, formats: [Int]? = nil, part: PartID? = nil) {
            let present = part.map { ownedParts[$0] ?? Owned() } ?? owned[key] ?? Owned()
            if present.individual.union(present.omnibus).contains(where: scope.contains) { return }
            if part != nil {
                arcGapOwnership[key, default: Owned()].individual.formUnion(present.individual)
                arcGapOwnership[key, default: Owned()].omnibus.formUnion(present.omnibus)
            }
            var item = results[key] ?? GuideItem(id: key, title: title)
            if scope.format == -2 { item.hasPrintGap = true }
            if item.edition == nil {
                // The all-format pass can add reasons, but must preserve an existing print target.
                let target = item.hasPrintGap && scope.format == -1 ? GuideScope(format: -2) : scope
                if let match = catalog.match(key: key, part: part, scope: target, formats: formats, series: series) {
                    if match.exact {
                        item.use(match.row)
                    } else {
                        // An ebook can identify the title but cannot supply the print ISBN.
                        item.title = match.row.title
                        item.isbn = ""
                    }
                } else if item.isbn.isEmpty { item.isbn = isbn }
            }
            if !item.reasons.contains(reason) { item.reasons.append(reason) }
            if started || item.gapContexts[reason] == nil { item.gapContexts[reason] = context }
            if let formats, !formats.isEmpty {
                for format in formats where scope.contains(format) { item.targetFormats.insert(ShelfText.label(CurationLabels.formats, format)) }
            } else { item.targetFormats.insert(scope.label) }
            results[key] = item
        }

        for e in entries where e.row.copy["ownership"].int == 1 && (series < 0 || e.row.series == series) && selected.contains(e.row.format) && (arcFilter.isEmpty || e.row.membership.arcs.contains(arcFilter)) {
            if owned[e.id]?.individual.contains(e.row.format) == true { continue }
            var item = results[e.id] ?? GuideItem(id: e.id, title: e.row.title, kind: e.row.metadata["kind"].int)
            item.wishes.insert(e.row.format)
            if e.row.format < (item.edition?.format ?? Int.max) {
                item.use(e.row)
            }
            results[e.id] = item
        }
        let collection = entries.filter { $0.row.copy["ownership"].int == 0 }
        for scope in scopes {
            let startedRuns = Set(collection.filter { scope.contains($0.row.format) }.compactMap { $0.numbered?.series })
            let runs: Set<Int> = series < 0 ? startedRuns : [series]
            for run in runs.sorted() {
                let code = reference.series(id: run)?.code ?? "Unknown"
                let started = startedRuns.contains(run)
                let context = started ? "You own other numbered \(code) books." : "You selected the \(code) numbered range."
                let from = series < 0 ? 1 : f.first, to = series < 0 ? suggestedLast(run) : f.last
                guard from >= 1 && from <= to && to <= 1000 else {
                    if arcFilter.isEmpty { warnings.insert("Choose a valid first and last number to include numbered gaps. Some series have no numbered run.") }
                    continue
                }
                for n in from...to {
                    let key = "number:\(run):\(n)"
                    let novel = reference.numbers[key]
                    if !arcFilter.isEmpty && !selectedRunSlots.contains(key) { continue }
                    let label = "\(code) #\(n)"
                    addGap(key, title: novel?.title ?? "\(label) (title unknown)", isbn: novel?.isbn ?? "",
                           reason: "Missing \(label)", context: context, started: started, scope: scope)
                }
            }
            for arc in reference.arcs where (series < 0 || arc.series.contains(series)) && (arcFilter.isEmpty || arcFilter == arc.id) {
                let inFormat = arc.parts.filter { $0.formats?.contains(where: scope.contains) ?? true }
                let inFormatIDs = Set(inFormat.map { PartID(arc: arc.id, number: $0.number) })
                let started = collection.contains { e in
                    let membership = e.row.membership
                    guard scope.contains(e.row.format) && membership.arcs.contains(arc.id) else { return false }
                    return !membership.parts.isDisjoint(with: inFormatIDs) || !membership.parts.contains(where: { $0.arc == arc.id })
                }
                if arcFilter.isEmpty && !started { continue }
                for p in inFormat where series < 0 || (p.series ?? arc.series).contains(series) {
                    let part = PartID(arc: arc.id, number: p.number)
                    guard let slot = slots[part] else { continue }
                    let detail = p.label ?? "part \(p.number) of \(arc.parts.count)"
                    addGap(slot.id, title: p.title, isbn: slot.isbn, reason: "Missing \(arc.name) · \(detail)",
                           context: started ? "You started this arc." : "You selected this arc.",
                           started: started, scope: scope, formats: p.formats, part: part)
                }
            }
        }
        let selectedOwned = collection.filter { (series < 0 || $0.row.series == series) && selected.contains($0.row.format) }
        for arc in reference.arcs where (series < 0 || arc.series.contains(series)) && (arcFilter.isEmpty || arcFilter == arc.id) {
            let count = selectedOwned.filter { e in
                e.row.membership.arcs.contains(arc.id) && !e.row.membership.parts.contains(where: { $0.arc == arc.id })
            }.count
            if count > 0 { warnings.insert("\(arc.name): review \(count) unmatched owned titles.") }
        }
        let uncertain = selectedOwned.filter { $0.numbered == nil && $0.row.metadata["kind"].int == 0 }.count
        if uncertain > 0 && arcFilter.isEmpty { warnings.insert("\(uncertain) owned editions have no recognized series number. Some may be unnumbered releases.") }
        let items = results.values.map { value -> GuideItem in
            var item = value
            if let have = arcGapOwnership[item.id] ?? owned[item.id] {
                item.held = CurationLabels.formats.indices.compactMap { n in
                    have.individual.contains(n) ? CurationLabels.formats[n] : have.omnibus.contains(n) ? CurationLabels.formats[n] + " (omnibus)" : nil
                }
                let heldFormats = have.individual.union(have.omnibus)
                let ownsPrint = heldFormats.contains(0) || heldFormats.contains(1)
                if selected.format >= 0 && !heldFormats.contains(selected.format) {
                    item.formatExplanation = "No \(selected.label.lowercased()) copy in your collection."
                } else if !ownsPrint && selected.format == -2 {
                    item.formatExplanation = "Print editions only is on. You have no print copy."
                } else if !ownsPrint && item.hasPrintGap && selected.format == -1 {
                    item.formatExplanation = "Missing a print copy for this run."
                }
            }
            return item
        }.sorted {
            if $0.wishes.isEmpty != $1.wishes.isEmpty { return !$0.wishes.isEmpty }
            return $0.title.localizedStandardCompare($1.title) == .orderedAscending
        }
        return ShoppingGuide(items: items, warnings: warnings.sorted())
    }
}
