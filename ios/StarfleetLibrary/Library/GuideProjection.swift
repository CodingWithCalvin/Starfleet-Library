import Foundation

struct GuideFilter: Equatable {
    var shelf = ShelfFilter()
    var printOnly = true
    var first = 1
    var last = 97

    fileprivate func includes(_ row: ShelfRow) -> Bool {
        (shelf.kind < 0 || shelf.kind == row.metadata["kind"].int) && row.classification.matches(shelf.publication)
    }

    fileprivate func includesReference(_ key: String) -> Bool {
        guard shelf.kind != 1 else { return false }
        if shelf.publication == .all { return true }
        let numbered: [PublicationFilter] = [.allNovels, .numberedNovels, .type(.novel)]
        return key.hasPrefix("number:") && numbered.contains(shelf.publication)
    }
}

struct GuideSeries: Hashable {
    let id: Int
    let name: String
    let code: String

    static let other = GuideSeries(id: -1, name: "Other", code: "")
    static let multiple = GuideSeries(id: -2, name: "Multiple series", code: "")

    static func resolve(_ ids: [Int], in reference: ShelfReference) -> Self {
        // Other / Crossover is often listed alongside a specific series.
        let specific = Set(ids).subtracting([7])
        guard specific.count <= 1 else { return .multiple }
        guard let id = specific.first ?? ids.first, let series = reference.series(id: id) else { return .other }
        return Self(id: id, name: series.name, code: series.code)
    }
}

struct GuideItem: Identifiable {
    let id: String
    var title: String
    var series: GuideSeries = .other
    var edition: ShelfRow?
    var kind = 0
    var isbn = ""
    var referenceISBN = true
    var numberLabel: String?
    var preferredISBN: String?
    var numberedPublisher: GuidePublisher?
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
        if let numberLabel { lines.append(numberLabel) }
        if !isbn.isEmpty { lines.append(isbnLabel) }
        if let preferredISBN { lines.append(preferredISBN) }
        return lines
    }

    var isbnLabel: String {
        if let edition {
            let publisher = edition.metadata["publisher"].text
            let prefix = numberLabel != nil && !publisher.isEmpty ? publisher + " · " : ""
            return "\(prefix)\(edition.formatLabel) ISBN \(isbn)"
        }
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
        return ([title, isbn, series.name, series.code] + identityLines + explanationLines).contains { ShelfText.searchable($0).contains(key) }
    }
}

struct GuideSection: Identifiable {
    let series: GuideSeries
    let items: [GuideItem]
    var id: Int { series.id }
    var heading: String { "\(series.name) · \(items.count) \(items.count == 1 ? "title" : "titles")" }
    var sharedText: String { heading + "\n" + items.map { $0.lines.joined(separator: " · ") }.joined(separator: "\n\n") }

    // Group after filtering. Dictionary(grouping:) preserves the guide's
    // wishlist-first title order within each series.
    static func grouped(_ items: [GuideItem]) -> [Self] {
        Dictionary(grouping: items, by: \.series).map { Self(series: $0.key, items: $0.value) }.sorted {
            let order = $0.series.name.localizedStandardCompare($1.series.name)
            return order == .orderedSame ? $0.id < $1.id : order == .orderedAscending
        }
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

private extension ShelfRow {
    var guideNovel: Bool { metadata["kind"].int == 0 && classification.type?.isNovel != false && !classification.isOmnibus }
    var guidePublisher: String { metadata["publisher"].text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
    func published(by publisher: GuidePublisher) -> Bool { guidePublisher == publisher.name.lowercased() }
    var reprint: Bool { RunBook.classic(series) && !guidePublisher.isEmpty && !published(by: .pocket) }
    var guideCredits: Set<String> {
        Set(authors.components(separatedBy: ",").map(ShelfText.searchable).filter { !$0.isEmpty })
    }
}

// Only the guide translates publisher-specific spine numbers. The selected
// edition keeps its original identifier, author credits and catalog number.
private struct GuideNumbering {
    let reference: ShelfReference
    private var byWork = [String: [RunBook]]()
    private var byTitle: [String: [RunBook]]
    private var authors = [String: Set<String>]()

    init(_ approved: [ShelfRow], reference: ShelfReference) {
        self.reference = reference
        byTitle = reference.numberedTitle
        for row in approved where row.guideNovel {
            guard let run = direct(row) else { continue }
            byWork[row.work, default: []].append(run)
            if RunBook.classic(row.series) && row.published(by: .pocket) {
                byTitle[ShelfText.guideTitle(row.title, series: row.series), default: []].append(run)
                authors[run.id, default: []].formUnion(row.guideCredits)
            }
        }
    }

    private func direct(_ row: ShelfRow) -> RunBook? {
        let isbn = ShelfText.isbn(row.metadata["isbn"].text) ?? ""
        if let book = reference.numberedISBN[isbn], book.series == row.series { return book }
        if row.reprint { return nil }
        guard let n = ShelfText.number(row.metadata["bookNumber"].text) else { return nil }
        return RunBook(series: row.series, number: n, title: row.title, isbn: isbn)
    }

    private func unique(_ matches: [RunBook]) -> RunBook? {
        guard let first = matches.first, matches.allSatisfy({ $0.id == first.id }) else { return nil }
        return first
    }

    func titleMatch(_ title: String, series: Int) -> RunBook? {
        unique(byTitle[ShelfText.guideTitle(title, series: series)] ?? [])
    }

    func number(for row: ShelfRow) -> RunBook? {
        guard row.guideNovel else { return nil }
        if let book = direct(row) { return book }
        // Conflicting numbers on linked editions must not fall through to a title guess.
        let linked = byWork[row.work]?.filter { $0.series == row.series } ?? []
        if !linked.isEmpty { return unique(linked) }
        guard let book = titleMatch(row.title, series: row.series) else { return nil }
        if let credits = authors[book.id], !credits.isEmpty {
            let names = row.guideCredits
            if !names.isEmpty && names.isDisjoint(with: credits) { return nil }
        }
        return book
    }
}

// Build once per refresh. A catalog slot can have several editions with different ISBNs.
private struct GuideCatalog {
    var editions = [String: [ShelfRow]]()
    var runs = [String: RunBook]()
    var numberedParts = [PartID: RunBook]()
    var linkedParts = [String: PartID]()
    var ends = [Int: Int]()

    init(_ approved: [ShelfRow], numbering: GuideNumbering) {
        var conflicts = Set<PartID>()
        for group in Dictionary(grouping: approved, by: \.work).values {
            let parts = Set(group.flatMap { $0.membership.parts })
            if parts.count == 1, let work = group.first?.work { linkedParts[work] = parts.first }
            for row in group {
                if let run = numbering.number(for: row) {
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

    static func best(_ rows: [ShelfRow], preferred: GuidePublisher?) -> ShelfRow? {
        rows.min { lhs, rhs in
            if let preferred, lhs.published(by: preferred) != rhs.published(by: preferred) {
                return lhs.published(by: preferred)
            }
            if lhs.format != rhs.format { return lhs.format < rhs.format }
            let left = lhs.metadata["coverAssetId"].text.isEmpty, right = rhs.metadata["coverAssetId"].text.isEmpty
            if left != right { return !left }
            return lhs.id < rhs.id
        }
    }
}

// Build a separate index for completion goals. Omnibuses and comics are
// collectible titles even when they do not fill a numbered or story arc gap.
private struct GuideCompletion {
    struct Group {
        let number: RunBook?
        var editions: [ShelfRow] = []
    }

    var groups = [Int: [String: Group]]()
    private var works = [String: String]()
    private var aliases = [String: String]()

    private func alias(_ row: ShelfRow) -> String? {
        let m = row.metadata
        guard m["kind"].int == 0, ShelfText.number(m["bookNumber"].text) == nil,
              m["storyArcPart"].int <= 0, !row.guideCredits.isEmpty else { return nil }
        let title = ShelfText.guideTitle(row.title, series: row.series, stripRunAnnotation: false)
        let authors = row.guideCredits.sorted().joined(separator: ",")
        return "\(title)|\(authors)|\(m["publicationType"].int)|\(m["isYoungAdult"].flag)"
    }

    mutating func add(_ row: ShelfRow, number: RunBook?, slot: String?) {
        let work = "\(row.series):\(row.work)"
        let signature = slot == nil && number == nil ? alias(row) : nil
        let alternate = signature.flatMap { aliases[$0] }
        let existing = works[work] ?? alternate ?? ("work:" + row.work)
        let key = number?.id ?? slot ?? existing
        // A linked edition can bridge two groups already seen in the catalog.
        if let alternate, alternate != key,
           let prior = groups[row.series]?.removeValue(forKey: alternate) {
            for edition in prior.editions {
                works["\(edition.series):\(edition.work)"] = key
                if let old = alias(edition) { aliases[old] = key }
            }
            groups[row.series, default: [:]][key, default: Group(number: number)].editions += prior.editions
        }
        works[work] = key
        if let signature { aliases[signature] = key }
        groups[row.series, default: [:]][key, default: Group(number: number)].editions.append(row)
    }

    func key(for row: ShelfRow) -> String? {
        works["\(row.series):\(row.work)"] ?? alias(row).flatMap { aliases[$0] }
    }
}

struct GuideProjection {
    private struct Owned {
        var individual = Set<Int>()
        var omnibus = Set<Int>()
        var editionIDs = Set<String>()
        var copiesByPublisher = [String: Set<Int>]()

        mutating func record(_ row: ShelfRow, collected: Bool = false) {
            copiesByPublisher[row.guidePublisher, default: []].insert(row.format)
            if collected {
                omnibus.insert(row.format)
            } else {
                individual.insert(row.format)
                editionIDs.insert(row.edition["id"].text)
            }
        }
    }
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
    private var completion = GuideCompletion()
    private let reference: ShelfReference
    private let catalog: GuideCatalog

    init(rows: [ShelfRow], reference: ShelfReference, catalog editions: [ShelfRow] = []) {
        self.reference = reference
        let available = editions.filter { CatalogStatus.approved.includes($0.edition) && !$0.title.isEmpty }
        let approved = available.filter { !$0.classification.isOmnibus && $0.metadata["kind"].int == 0 }
        let numbering = GuideNumbering(approved, reference: reference)
        let catalog = GuideCatalog(approved, numbering: numbering)
        self.catalog = catalog
        for arc in reference.arcs {
            for part in arc.parts {
                let isbns = part.isbns.compactMap(ShelfText.isbn)
                let s = (part.series ?? arc.series).first ?? 7
                let pid = PartID(arc: arc.id, number: part.number)
                let number = catalog.numberedParts[pid] ?? isbns.compactMap { reference.numberedISBN[$0] }.first
                    ?? numbering.titleMatch(part.title, series: s)
                slots[pid] = Slot(id: number?.id ?? "arc:\(arc.id):\(part.number)", isbn: isbns.first ?? "", number: number)
            }
        }
        for row in available {
            let part = row.classification.isOmnibus || row.metadata["kind"].int == 1 ? nil
                : row.membership.parts.first ?? catalog.linkedParts[row.work]
            let slot = part.flatMap { slots[$0] }
            completion.add(row, number: catalog.runs[row.id] ?? slot?.number, slot: slot?.id)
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
                        ownedParts[pid, default: Owned()].record(row, collected: omnibus)
                        owned[slot.id, default: Owned()].record(row, collected: omnibus)
                    }
                }
            }
            let number = row.guideNovel ? catalog.runs[row.edition["id"].text] ?? numbering.number(for: row) ?? firstSlot?.number : nil
            let id = number?.id ?? firstSlot?.id ?? "work:" + row.work
            entries.append(Entry(row: row, id: id, numbered: number))
            if ownedCopy { owned[id, default: Owned()].record(row) }
        }
    }

    func suggestedLast(_ series: Int, preferences: GuidePreferences = GuidePreferences()) -> Int {
        if preferences.usesTitan(series) { return reference.titanRuns[series]?.keys.max() ?? 0 }
        let lastReference = reference.numbers.values.filter { $0.series == series }.map(\.number).max() ?? 0
        let start = max(lastReference, catalog.ends[series] ?? 0)
        return entries.compactMap(\.numbered).filter { $0.series == series }.map(\.number).reduce(start, max)
    }

    func report(_ f: GuideFilter, preferences: GuidePreferences = GuidePreferences()) -> ShoppingGuide {
        let series = f.shelf.series
        let arcFilter = f.shelf.arc
        let selected = GuideScope(format: f.shelf.format >= 0 ? f.shelf.format : f.printOnly ? -2 : -1)
        let scopes = selected.format == -1 ? [GuideScope(format: -2), selected] : [selected]
        var results = [String: GuideItem]()
        var warnings = Set<String>()
        var arcGapOwnership = [String: Owned]()
        let selectedRunSlots = Set(slots.compactMap { $0.key.arc == arcFilter ? $0.value.number?.id : nil })
        let goals = preferences.completeSeries.filter { series < 0 || $0 == series }
        var owned = self.owned
        func completionKey(_ entry: Entry) -> String {
            guard goals.contains(entry.row.series), entry.id.hasPrefix("work:") else { return entry.id }
            return completion.key(for: entry.row) ?? entry.id
        }
        let collection = entries.filter { $0.row.copy["ownership"].int == 0 }
        for entry in collection where goals.contains(entry.row.series) {
            let key = completionKey(entry)
            if key != entry.id { owned[key, default: Owned()].record(entry.row) }
        }

        func addGap(_ key: String, title: String, isbn: String, reason: String, context: String, started: Bool,
                    run: Int?, partSeries: [Int] = [],
                    scope: GuideScope, formats: [Int]? = nil, part: PartID? = nil, publisher: GuidePublisher? = nil) {
            let present = part.map { ownedParts[$0] ?? Owned() } ?? owned[key] ?? Owned()
            if let publisher, preferences.preferredPublisherOnly {
                if present.copiesByPublisher[publisher.name.lowercased()]?.contains(where: scope.contains) == true { return }
            } else if present.individual.union(present.omnibus).contains(where: scope.contains) { return }
            let slot = part.map { "arc:\($0.arc):\($0.number)" } ?? key
            let candidates = (catalog.editions[slot] ?? []).filter { series < 0 || $0.series == series }
            let eligible = candidates.filter(f.includes)
            if eligible.isEmpty && (!candidates.isEmpty || !f.includesReference(key)) { return }
            if part != nil {
                arcGapOwnership[key, default: Owned()].individual.formUnion(present.individual)
                arcGapOwnership[key, default: Owned()].omnibus.formUnion(present.omnibus)
            }
            var item = results[key] ?? GuideItem(id: key, title: title)
            if let publisher { item.numberedPublisher = publisher }
            if scope.format == -2 { item.hasPrintGap = true }
            var catalogSeries = item.edition?.series
            if item.edition == nil {
                // The all-format pass can add reasons, but must preserve an existing print target.
                let target = item.hasPrintGap && scope.format == -1 ? GuideScope(format: -2) : scope
                let rows = eligible.filter { row in
                    guard let publisher = item.numberedPublisher, preferences.preferredPublisherOnly else { return true }
                    return row.published(by: publisher)
                }
                let matches = rows.filter { target.contains($0.format) && (formats?.contains($0.format) ?? true) }
                if let match = GuideCatalog.best(matches.isEmpty ? rows : matches, preferred: item.numberedPublisher) {
                    catalogSeries = match.series
                    if !matches.isEmpty {
                        item.use(match)
                    } else {
                        // An ebook can identify the title but cannot supply the print ISBN.
                        item.title = match.title
                        item.isbn = ""
                    }
                } else if item.isbn.isEmpty && (part == nil || item.numberedPublisher == nil) {
                    item.isbn = isbn
                }
            }
            if item.wishes.isEmpty {
                let source: Int? = series >= 0 ? series : (run ?? catalogSeries)
                item.series = GuideSeries.resolve(source.map { [$0] } ?? partSeries, in: reference)
            }
            // Preserve the reference when a wishlist entry or the only available
            // catalog match is a printing from the other publisher.
            if let publisher, let edition = item.edition, !edition.published(by: publisher),
               scope.contains(0), !isbn.isEmpty, isbn != item.isbn {
                item.preferredISBN = "\(publisher.name) ISBN \(isbn)"
            }
            if !item.reasons.contains(reason) { item.reasons.append(reason) }
            if started || item.gapContexts[reason] == nil { item.gapContexts[reason] = context }
            if let formats, !formats.isEmpty {
                for format in formats where scope.contains(format) { item.targetFormats.insert(ShelfText.label(CurationLabels.formats, format)) }
            } else { item.targetFormats.insert(scope.label) }
            results[key] = item
        }

        for e in entries where e.row.copy["ownership"].int == 1 {
            guard series < 0 || e.row.series == series, selected.contains(e.row.format),
                  arcFilter.isEmpty || e.row.membership.arcs.contains(arcFilter), f.includes(e.row) else { continue }
            let key = completionKey(e)
            // A tentative title match must never satisfy a wish for a different work.
            if let have = self.owned[e.id], have.individual.contains(e.row.format) {
                let exactID = e.row.edition["id"].text
                if e.numbered == nil || !RunBook.classic(e.row.series) || exactID.isEmpty || have.editionIDs.contains(exactID) { continue }
            }
            var item = results[key] ?? GuideItem(id: key, title: e.row.title, kind: e.row.metadata["kind"].int)
            item.wishes.insert(e.row.format)
            if e.row.format < (item.edition?.format ?? Int.max) {
                item.use(e.row)
                item.series = GuideSeries.resolve([e.row.series], in: reference)
            }
            results[key] = item
        }
        for scope in scopes {
            let startedRuns = Set(collection.filter { scope.contains($0.row.format) }.compactMap { $0.numbered?.series })
            let runs: Set<Int> = series < 0 ? startedRuns : [series]
            for run in runs.sorted() {
                let code = reference.series(id: run)?.code ?? "Unknown"
                let started = startedRuns.contains(run)
                let publisher = RunBook.classic(run) ? preferences.numbering : nil
                var context = started ? "You own other numbered \(code) books." : "You selected the \(code) numbered range."
                if let publisher, preferences.preferredPublisherOnly { context = "Only \(publisher.name) editions count toward this run." }
                let titan = preferences.usesTitan(run)
                let end = suggestedLast(run, preferences: preferences)
                if titan && end == 0 {
                    warnings.insert("No numbered Titan Books run is documented for \(code). Wishlist and story arc entries still apply.")
                    continue
                }
                let from = series < 0 ? 1 : f.first, to = series < 0 ? end : f.last
                guard from >= 1 && from <= to && to <= 1000 else {
                    if arcFilter.isEmpty { warnings.insert("Choose a valid first and last number to include numbered gaps. Some series have no numbered run.") }
                    continue
                }
                for n in from...to {
                    let uk = titan ? reference.titanRuns[run]?[n] : nil
                    if titan && uk == nil { continue }
                    let key = uk?.work.id ?? "number:\(run):\(n)"
                    let novel = uk?.edition ?? reference.numbers[key]
                    if !arcFilter.isEmpty && !selectedRunSlots.contains(key) { continue }
                    let label = "\(code) #\(n)"
                    let isbn = titan && !scope.contains(0) ? "" : (novel?.isbn ?? "")
                    addGap(key, title: novel?.title ?? "\(label) (title unknown)", isbn: isbn,
                           reason: "Missing \(label)", context: context, started: started, run: run, scope: scope, publisher: publisher)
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
                           started: started, run: slot.number?.series, partSeries: p.series ?? arc.series,
                           scope: scope, formats: p.formats, part: part)
                }
            }
        }
        for goal in goals {
            addCatalogGaps(goal, filter: f, preferences: preferences, scopes: scopes, owned: owned, results: &results)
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
            if let uk = reference.titanByWork[item.id], let us = reference.numbers[item.id] {
                let pocket = "Pocket Books #\(us.number)"
                let titan = "Titan Books #\(uk.number)"
                item.numberLabel = preferences.numbering == .titan ? "\(titan) · \(pocket)" : "\(pocket) · \(titan)"
            } else if let publisher = item.numberedPublisher, preferences.preferredPublisherOnly {
                item.numberLabel = publisher.name
            }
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

    private func addCatalogGaps(_ series: Int, filter: GuideFilter, preferences: GuidePreferences,
                                scopes: [GuideScope], owned: [String: Owned], results: inout [String: GuideItem]) {
        guard let groups = completion.groups[series], let name = reference.series(id: series)?.name else { return }
        for (key, group) in groups {
            let publisher = group.number != nil && RunBook.classic(series) ? preferences.numbering : nil
            if let number = group.number {
                let position = publisher == .titan ? reference.titanByWork[key]?.number : number.number
                guard let position, filter.shelf.series < 0 || (position >= filter.first && position <= filter.last) else { continue }
            }
            let strict = preferences.preferredPublisherOnly ? publisher : nil
            let candidates = group.editions.filter { row in
                filter.includes(row) && (filter.shelf.arc.isEmpty || row.membership.arcs.contains(filter.shelf.arc))
                    && (strict.map { row.published(by: $0) } ?? true)
            }
            let held = owned[key] ?? Owned()
            let formats = strict.map { held.copiesByPublisher[$0.name.lowercased()] ?? [] } ?? held.individual.union(held.omnibus)
            // The broad guide keeps a print gap when only a digital copy is owned.
            for scope in scopes where !formats.contains(where: scope.contains) {
                let options = candidates.filter { scope.contains($0.format) }
                guard let best = GuideCatalog.best(options, preferred: publisher) else { continue }
                var item = results[key] ?? GuideItem(id: key, title: best.title, kind: best.metadata["kind"].int)
                if item.edition == nil && (!item.hasPrintGap || scope.format != -1) { item.use(best) }
                if item.wishes.isEmpty && item.reasons.isEmpty {
                    item.series = GuideSeries.resolve([series], in: reference)
                    item.reasons.append("Complete Series")
                    item.gapContexts["Complete Series"] = "You’re collecting every title in \(name)."
                }
                if let publisher { item.numberedPublisher = publisher }
                if scope.format == -2 { item.hasPrintGap = true }
                item.targetFormats.insert(scope.label)
                results[key] = item
                break
            }
        }
    }
}
