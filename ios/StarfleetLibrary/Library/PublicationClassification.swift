import Foundation

enum PublicationType: Int, CaseIterable {
    case novel = 0, comic, referenceBook, technicalManual, guide, otherLicensedPublication
    case episodeNovelization, filmNovelization, omnibus, anthology, originalNovel
    case novella = 11, shortStoryCollection, shortStory

    var label: String {
        switch self {
        case .novel: "Novel"
        case .comic: "Comic"
        case .referenceBook: "Reference book"
        case .technicalManual: "Technical manual"
        case .guide: "Guide"
        case .otherLicensedPublication: "Other licensed publication"
        case .episodeNovelization: "Episode novelization"
        case .filmNovelization: "Film novelization"
        case .omnibus: "Omnibus"
        case .anthology: "Anthology"
        case .originalNovel: "Original novel"
        case .novella: "Novella"
        case .shortStoryCollection: "Short story collection"
        case .shortStory: "Short story"
        }
    }

    var isNovel: Bool {
        switch self {
        case .novel, .originalNovel, .filmNovelization, .episodeNovelization: true
        default: false
        }
    }

    var allowsRelaunch: Bool {
        switch self {
        case .omnibus, .anthology, .novella, .shortStoryCollection, .shortStory: true
        default: isNovel
        }
    }
}

enum PublicationFilter: Hashable {
    case all, allNovels, numberedNovels, youngAdult, relaunch
    case type(PublicationType)

    static let choices: [Self] = {
        let filters: [Self] = [.allNovels, .numberedNovels, .youngAdult, .relaunch] + PublicationType.allCases.map(Self.type)
        return [.all] + filters.sorted { $0.label.localizedStandardCompare($1.label) == .orderedAscending }
    }()

    var label: String {
        switch self {
        case .all: "All"
        case .allNovels: "All novels"
        case .numberedNovels: "Numbered novels"
        case .youngAdult: "Young adult"
        case .relaunch: "Relaunch"
        case .type(.novel): "Novel (unspecified)"
        case .type(let value): value.label
        }
    }
}

struct PublicationClassification {
    let type: PublicationType?
    let isOmnibus: Bool
    let isMiniseriesPart: Bool
    let isNumberedNovel: Bool
    let isYoungAdult: Bool
    let isRelaunch: Bool

    init(_ metadata: JSON) {
        let stored: PublicationType?
        if case .number(let value) = metadata["publicationType"], let id = Int(exactly: value) {
            stored = PublicationType(rawValue: id)
        } else {
            stored = metadata["kind"] == .number(1) ? .comic : nil
        }
        let arc = StoryReference.assignedID(metadata["storyArcId"].text)
        let part: Int? = if case .number(let value) = metadata["storyArcPart"] { Int(exactly: value) } else { nil }
        let completeArc = arc != nil && part == 0
        type = completeArc && stored == .novel ? .omnibus : stored
        isOmnibus = stored == .omnibus || completeArc
        isMiniseriesPart = arc != nil && (part ?? 0) > 0
        isNumberedNovel = type?.isNovel == true && !isOmnibus && ShelfText.number(metadata["bookNumber"].text) != nil
        isYoungAdult = metadata["isYoungAdult"].flag
        isRelaunch = type?.allowsRelaunch == true && metadata["isRelaunch"].flag
    }

    var label: String {
        var base = type?.label ?? ""
        if isOmnibus { base = (type == nil || type == .omnibus) ? "Omnibus" : base + " omnibus" }
        if isNumberedNovel { base = "Numbered " + base.lowercased() }
        if isYoungAdult { base = base.isEmpty ? "Young adult" : "Young adult " + base.lowercased() }
        return [base, isRelaunch ? "Relaunch" : ""].filter { !$0.isEmpty }.joined(separator: " · ")
    }

    var searchLabels: [String] {
        var labels = [label]
        if isNumberedNovel { labels.append("Numbered novel") }
        if isMiniseriesPart { labels.append("Miniseries") }
        if isYoungAdult {
            labels.append(label.replacingOccurrences(of: "Young adult", with: "YA"))
            if let type { labels += ["Young adult " + type.label, "YA " + type.label] }
        }
        return labels
    }

    func matches(_ filter: PublicationFilter) -> Bool {
        switch filter {
        case .all: true
        case .allNovels: type?.isNovel == true && !isOmnibus
        case .numberedNovels: isNumberedNovel
        case .youngAdult: isYoungAdult
        case .relaunch: isRelaunch
        case .type(.omnibus): isOmnibus
        case .type(let value): type == value
        }
    }
}
