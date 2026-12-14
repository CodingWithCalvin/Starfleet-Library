import Foundation

enum ShelfText {
    static let reading = ["Unread", "Reading", "Finished"]

    static func label(_ values: [String], _ index: Int) -> String {
        values.indices.contains(index) ? values[index] : "Unknown"
    }

    static func words(_ text: String) -> String {
        text.folding(options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive], locale: Locale(identifier: "en_US_POSIX"))
            .lowercased().components(separatedBy: CharacterSet.alphanumerics.inverted).filter { !$0.isEmpty }.joined(separator: " ")
    }

    static func searchable(_ text: String) -> String { words(text).replacingOccurrences(of: " ", with: "") }

    static func guideTitle(_ text: String, series: Int, stripRunAnnotation: Bool = true) -> String {
        let brands = #"(?:the )?(?:next generation|original series|animated series)|deep space (?:nine|9)|voyager|enterprise|discovery|picard|strange new worlds|titan|new frontier|vanguard|seekers|(?:starfleet )?corps of engineers|department of temporal investigations|lower decks|prodigy"#
        var original = text.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: nil).lowercased()
        original = original.replacingOccurrences(of: #"['’]"#, with: "", options: .regularExpression)
        // Some Pocket titles include an annotation such as "(The Lost Years, Book 2)".
        if stripRunAnnotation {
            original = original.replacingOccurrences(of: #"\s*\((?:[^()]+, book \d+|novelization)\)\s*$"#, with: "", options: .regularExpression)
        }
        if let suffix = original.range(of: #"\s*[\[(]([^\[\]()]+)[\])]\s*$"#, options: .regularExpression) {
            let label = words(String(original[suffix]))
            if label.range(of: "^(?:star trek(?: (?:\(brands)))?|(?:\(brands)))(?: (?:book )?[0-9]+)?$", options: .regularExpression) != nil {
                original.removeSubrange(suffix)
            }
        }
        var result = words(original)
        if result.hasPrefix("star trek ") {
            result.removeFirst(10)
            result = result.replacingOccurrences(of: "^(?:\(brands)) (?=.+)", with: "", options: .regularExpression)
        } else if original.range(of: "^\\s*(?:\(brands))\\s*[:—–-]\\s*\\S", options: .regularExpression) != nil {
            result = result.replacingOccurrences(of: "^(?:\(brands)) ", with: "", options: .regularExpression)
        }
        if result.hasPrefix("the ") { result = String(result.dropFirst(4)) }
        return "\(series):" + result.replacingOccurrences(of: " ", with: "")
    }

    static func isbn(_ raw: String) -> String? {
        let source = raw.uppercased().filter { !$0.isWhitespace && $0 != "-" }
        var digits = source.compactMap { $0.isASCII ? $0.wholeNumberValue : nil }
        if source.count == 10 {
            if source.last == "X" && digits.count == 9 { digits.append(10) }
            guard digits.count == 10, zip((1...10).reversed(), digits).reduce(0, { $0 + $1.0 * $1.1 }) % 11 == 0 else { return nil }
            digits = [9, 7, 8] + digits.dropLast()
            let check = digits.enumerated().reduce(0) { $0 + $1.element * ($1.offset.isMultiple(of: 2) ? 1 : 3) }
            digits.append((10 - check % 10) % 10)
        } else if source.count != 13 { return nil }
        guard digits.count == 13, digits.starts(with: [9,7,8]) || digits.starts(with: [9,7,9]) else { return nil }
        let sum = digits.enumerated().reduce(0) { $0 + $1.element * ($1.offset.isMultiple(of: 2) ? 1 : 3) }
        return sum.isMultiple(of: 10) ? digits.map(String.init).joined() : nil
    }

    static func number(_ raw: String) -> Int? {
        let digits = raw.trimmingCharacters(in: .whitespacesAndNewlines).drop(while: { $0 == "#" || $0.isWhitespace })
        guard !digits.isEmpty, digits.allSatisfy({ $0.isNumber }), let n = Int(digits), (1...1000).contains(n) else { return nil }
        return n
    }
}

struct CatalogSeries: Decodable, Identifiable, Equatable {
    let id: Int
    let name: String
    let code: String
    let version: Int
    let titlePrefixes: [String]

    init(id: Int, name: String, code: String, version: Int, titlePrefixes: [String] = []) {
        self.id = id
        self.name = name
        self.code = code
        self.version = version
        self.titlePrefixes = titlePrefixes
    }

    private enum CodingKeys: String, CodingKey { case id, name, code, version, titlePrefixes }

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        try self.init(id: values.decode(Int.self, forKey: .id), name: values.decode(String.self, forKey: .name),
                      code: values.decode(String.self, forKey: .code), version: values.decode(Int.self, forKey: .version),
                      titlePrefixes: values.decodeIfPresent([String].self, forKey: .titlePrefixes) ?? [])
    }
}

struct StoryReference: Decodable, Identifiable, Equatable {
    let version: Int?
    static func assignedID(_ value: String) -> String? {
        value.isEmpty || value == "none" || value == "auto" ? nil : value
    }

    let id: String
    let name: String
    let series: [Int]
    let parts: [Part]
    let omnibusTitles: [String]
    let omnibusIsbns: [String]

    struct Part: Decodable, Equatable {
        let number: Int
        let title: String
        let isbns: [String]
        let aliases: [String]
        let label: String?
        let series: [Int]?
        let formats: [Int]?
    }
}

struct RunBook {
    static func classic(_ series: Int) -> Bool { (0...3).contains(series) }
    let series: Int
    let number: Int
    let title: String
    let isbn: String
    var id: String { "number:\(series):\(number)" }
}

struct TitanNumber {
    let edition: RunBook
    let work: RunBook
}

struct PartID: Hashable {
    let arc: String
    let number: Int
}

struct ArcMembership {
    var parts = Set<PartID>()
    var arcs = Set<String>()
    var omnibus = Set<String>()
}

struct ShelfReference {
    static let empty = ShelfReference(series: [], arcs: [])
    let series: [CatalogSeries]
    let arcs: [StoryReference]
    private let seriesByID: [Int: CatalogSeries]
    private let prefixes: [(words: String, series: Int)]

    init(series: [CatalogSeries], arcs: [StoryReference]) {
        self.series = series.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        self.arcs = arcs.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        self.seriesByID = Dictionary(series.map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        prefixes = series.flatMap { entry in
            entry.titlePrefixes.map { (words: ShelfText.words($0), series: entry.id) }
        }.filter { !$0.words.isEmpty }.sorted { $0.words.count > $1.words.count }
    }

    init(response: JSON) throws {
        struct Directory: Decodable {
            let series: [CatalogSeries]
            let arcs: [StoryReference]
        }
        let directory = try JSONDecoder().decode(Directory.self, from: JSONEncoder().encode(response))
        guard !directory.series.isEmpty,
              Set(directory.series.map(\.id)).count == directory.series.count,
              Set(directory.arcs.map(\.id)).count == directory.arcs.count else {
            throw APIError(status: 0, message: "The series and story arc directory could not be read.", field: nil)
        }
        self.init(series: directory.series, arcs: directory.arcs)
    }

    func series(id: Int) -> CatalogSeries? { seriesByID[id] }

    func displaySeries(for metadata: JSON) -> Int {
        guard !metadata["series"].isNull else { return -1 }
        let stored = metadata["series"].int
        guard stored == 7 else { return stored }
        var title = ShelfText.words(metadata["title"].text)
        if title.hasPrefix("star trek ") { title.removeFirst(10) }
        return prefixes.first { title == $0.words || title.hasPrefix($0.words + " ") }?.series ?? stored
    }

    private static let numbered = NumberedNovels(bundle: .main)
    var numbers: [String: RunBook] { Self.numbered.numbers }
    var numberedISBN: [String: RunBook] { Self.numbered.numberedISBN }
    var numberedTitle: [String: [RunBook]] { Self.numbered.numberedTitle }
    var titanRuns: [Int: [Int: TitanNumber]] { Self.numbered.titanRuns }
    var titanByWork: [String: RunBook] { Self.numbered.titanByWork }

    private struct NumberedNovels {
        let numbers: [String: RunBook]
        let numberedISBN: [String: RunBook]
        let numberedTitle: [String: [RunBook]]
        let titanRuns: [Int: [Int: TitanNumber]]
        let titanByWork: [String: RunBook]
        init(bundle: Bundle) {
            func rows(_ file: String) -> [[String]] {
                let tsv = bundle.url(forResource: file, withExtension: "tsv").flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? ""
                return tsv.split(whereSeparator: \.isNewline).map { $0.split(separator: "\t", omittingEmptySubsequences: false).map(String.init) }
            }
            let novels: [RunBook] = rows("numbered-novels").compactMap { f in
                guard f.count == 4, let s = Int(f[0]), let n = Int(f[1]), let isbn = ShelfText.isbn(f[3]) else { return nil }
                return RunBook(series: s, number: n, title: f[2], isbn: isbn)
            }
            let pocket = Dictionary(novels.map { ($0.id, $0) }, uniquingKeysWith: { $1 })
            var byISBN = Dictionary(novels.map { ($0.isbn, $0) }, uniquingKeysWith: { $1 })
            var byTitle = Dictionary(grouping: novels) { ShelfText.guideTitle($0.title, series: $0.series) }
            var bySpine = [Int: [Int: TitanNumber]]()
            var byWork = [String: RunBook]()
            // A work keeps the same identity in both guides. The two spines
            // supply different display numbers and different reference ISBNs.
            for f in rows("titan-novels") {
                guard f.count == 5, let s = Int(f[0]), let n = Int(f[1]), let isbn = ShelfText.isbn(f[3]),
                      let work = pocket["number:\(s):\(f[4])"] else { continue }
                let uk = RunBook(series: s, number: n, title: f[2], isbn: isbn)
                bySpine[s, default: [:]][n] = TitanNumber(edition: uk, work: work)
                byWork[work.id] = uk
                byISBN[uk.isbn] = work
                byTitle[ShelfText.guideTitle(uk.title, series: s), default: []].append(work)
            }
            numbers = pocket
            numberedISBN = byISBN
            numberedTitle = byTitle
            titanRuns = bySpine
            titanByWork = byWork
        }
    }

    func arcs(for series: Int) -> [StoryReference] {
        arcs.filter { series == -1 || $0.series.contains(series) }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    func memberships(_ metadata: JSON) -> ArcMembership {
        var membership = ArcMembership()
        guard let id = StoryReference.assignedID(metadata["storyArcId"].text) else { return membership }
        membership.arcs.insert(id)
        guard metadata["kind"].int == 0, case let .number(value) = metadata["storyArcPart"],
              let number = Int(exactly: value), let arc = arcs.first(where: { $0.id == id }) else { return membership }
        if number == 0 {
            membership.omnibus.insert(id)
            membership.parts = Set(arc.parts.map { PartID(arc: id, number: $0.number) })
        } else if arc.parts.contains(where: { $0.number == number }) {
            membership.parts.insert(PartID(arc: id, number: number))
        }
        return membership
    }
}
