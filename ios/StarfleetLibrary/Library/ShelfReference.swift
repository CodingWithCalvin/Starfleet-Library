import Foundation

enum ShelfText {
    static let seriesCodes = ["TOS","TNG","DS9","VOY","ENT","DIS","PIC","OTHER","SNW","TITAN","NF","VAN","SEEK","SCE","DTI","LD","PRO","TAS"]
    static let reading = ["Unread", "Reading", "Finished"]

    static func label(_ values: [String], _ index: Int) -> String {
        values.indices.contains(index) ? values[index] : "Unknown"
    }

    static func words(_ text: String) -> String {
        text.folding(options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive], locale: Locale(identifier: "en_US_POSIX"))
            .lowercased().components(separatedBy: CharacterSet.alphanumerics.inverted).filter { !$0.isEmpty }.joined(separator: " ")
    }

    static func searchable(_ text: String) -> String { words(text).replacingOccurrences(of: " ", with: "") }

    static func arcTitle(_ text: String) -> String {
        var result = words(text)
        for prefix in ["star trek ", "the next generation ", "next generation ", "the original series ", "original series ", "deep space nine ", "deep space 9 ", "voyager ", "enterprise ", "the "] {
            if result.hasPrefix(prefix) { result.removeFirst(prefix.count) }
        }
        return result
    }

    static func workTitle(_ text: String) -> String {
        // The guide uses the title only when neither a numbered entry nor a story part identifies the work.
        let brands = #"(?:the )?(?:next generation|original series|animated series)|deep space (?:nine|9)|voyager|enterprise|discovery|picard|strange new worlds|titan|new frontier|vanguard|seekers|(?:starfleet )?corps of engineers|department of temporal investigations|lower decks|prodigy"#
        var original = text.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: nil).lowercased()
        original = original.replacingOccurrences(of: #"['’]"#, with: "", options: .regularExpression)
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
        return result.hasPrefix("the ") ? String(result.dropFirst(4)) : result
    }

    static func series(_ m: JSON) -> Int {
        let series = m["series"].int
        guard series == 7 else { return series }
        var title = words(m["title"].text)
        if title.hasPrefix("star trek ") { title.removeFirst(10) }
        let aliases = [("department of temporal investigations",14),("starfleet corps of engineers",13),
                       ("corps of engineers",13),("new frontier",10),("lower decks",15),("vanguard",11),
                       ("titan",9),("seekers",12),("prodigy",16),("the animated series",17)]
        return aliases.first { title == $0.0 || title.hasPrefix($0.0 + " ") }?.1 ?? series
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

struct StoryReference: Decodable {
    let id: String
    let name: String
    let series: [Int]
    let parts: [Part]
    let omnibusTitles: [String]
    let omnibusIsbns: [String]

    struct Part: Decodable {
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
    let series: Int
    let number: Int
    let title: String
    let isbn: String
    var id: String { "number:\(series):\(number)" }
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
    static let shared = ShelfReference(bundle: .main)

    let arcs: [StoryReference]
    let numbers: [String: RunBook]
    let numberedISBN: [String: RunBook]
    let numberedTitle: [String: [RunBook]]
    private var titleIndex = [String: Set<PartID>]()
    private var isbnIndex = [String: PartID]()
    private var omnibusTitle = [String: [String]]()
    private var arcTitles = [String: String]()

    init(bundle: Bundle) {
        let data = bundle.url(forResource: "story-arcs", withExtension: "json").flatMap { try? Data(contentsOf: $0) }
        arcs = data.flatMap { try? JSONDecoder().decode([StoryReference].self, from: $0) } ?? []
        let tsv = bundle.url(forResource: "numbered-novels", withExtension: "tsv").flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? ""
        let novels: [RunBook] = tsv.split(whereSeparator: \.isNewline).compactMap { line in
            let f = line.split(separator: "\t").map(String.init)
            guard f.count == 4, let s = Int(f[0]), let n = Int(f[1]), let isbn = ShelfText.isbn(f[3]) else { return nil }
            return RunBook(series: s, number: n, title: f[2], isbn: isbn)
        }
        numbers = Dictionary(novels.map { ($0.id, $0) }, uniquingKeysWith: { $1 })
        numberedISBN = Dictionary(novels.map { ($0.isbn, $0) }, uniquingKeysWith: { $1 })
        numberedTitle = Dictionary(grouping: novels) { "\($0.series):\(ShelfText.workTitle($0.title))" }
        let words = ["","one","two","three","four","five","six","seven","eight","nine"]
        let roman = ["","i","ii","iii","iv","v","vi","vii","viii","ix"]
        for arc in arcs {
            arcTitles[arc.id] = " " + ShelfText.arcTitle(arc.name) + " "
            omnibusTitle[arc.id] = arc.omnibusTitles.map(ShelfText.arcTitle)
            for part in arc.parts {
                let id = PartID(arc: arc.id, number: part.number)
                var titles = [part.title, "\(arc.name) \(part.title)", "\(part.title) \(arc.name)"] + part.aliases
                var ordinals = [String(part.number)]
                if words.indices.contains(part.number) { ordinals += [words[part.number], roman[part.number]] }
                for number in ordinals {
                    for tag in ["", "book ", "part "] {
                        titles += ["\(arc.name) \(tag)\(number) \(part.title)", "\(arc.name) \(part.title) \(tag)\(number)", "\(part.title) \(arc.name) \(tag)\(number)"]
                    }
                }
                for title in titles { titleIndex[ShelfText.arcTitle(title), default: []].insert(id) }
                for isbn in part.isbns.compactMap(ShelfText.isbn) { isbnIndex[isbn] = id }
            }
            for isbn in arc.omnibusIsbns.compactMap(ShelfText.isbn) { isbnIndex[isbn] = PartID(arc: arc.id, number: 0) }
        }
    }

    func memberships(_ m: JSON, series: Int) -> ArcMembership {
        let explicit = m["storyArcId"].text
        var result = ArcMembership()
        if !explicit.isEmpty { result.arcs.insert(explicit) }
        guard m["kind"].int == 0, explicit != "none" else { return result }
        let title = ShelfText.arcTitle(m["title"].text)
        let explicitPart = m["storyArcPart"]
        let known = ShelfText.isbn(m["isbn"].text).flatMap { isbnIndex[$0] }
        let candidates = titleIndex[title] ?? []
        for arc in arcs where explicit.isEmpty || explicit == arc.id {
            let isOmnibus: Bool
            if !explicit.isEmpty && !explicitPart.isNull { isOmnibus = explicitPart.int == 0 }
            else if let known { isOmnibus = known.arc == arc.id && known.number == 0 }
            else { isOmnibus = arc.series.contains(series) && omnibusTitle[arc.id]?.contains(title) == true }
            if isOmnibus { result.omnibus.insert(arc.id) }
            for part in arc.parts {
                let id = PartID(arc: arc.id, number: part.number)
                let matches: Bool
                if !explicit.isEmpty && !explicitPart.isNull { matches = isOmnibus || explicitPart.int == part.number }
                else if let known { matches = known.arc == arc.id && (known.number == 0 || known == id) }
                else if isOmnibus { matches = true }
                else if explicit.isEmpty && series != 7 && !(part.series ?? arc.series).contains(series) { matches = false }
                else { matches = candidates.contains(id) && (series != 7 || candidates.count == 1) }
                if matches { result.parts.insert(id); result.arcs.insert(arc.id) }
            }
        }
        if result.arcs.isEmpty {
            let padded = " " + title + " "
            let names = arcTitles.filter { padded.contains($0.value) }
            // A longer reference name can rule out a nested name even if the saved series is wrong.
            for arc in arcs where arc.series.contains(series) {
                guard let name = names[arc.id],
                      !names.values.contains(where: { $0 != name && $0.contains(name) }) else { continue }
                result.arcs.insert(arc.id)
            }
        }
        return result
    }

    func runBook(_ metadata: JSON, series: Int) -> RunBook? {
        guard metadata["kind"].int == 0 else { return nil }
        let isbn = ShelfText.isbn(metadata["isbn"].text) ?? ""
        if let known = numberedISBN[isbn] { return known }
        if let number = ShelfText.number(metadata["bookNumber"].text) {
            return numbers["number:\(series):\(number)"] ?? RunBook(series: series, number: number, title: metadata["title"].text, isbn: isbn)
        }
        let matches = numberedTitle["\(series):\(ShelfText.workTitle(metadata["title"].text))"] ?? []
        return matches.count == 1 ? matches.first : nil
    }
}
