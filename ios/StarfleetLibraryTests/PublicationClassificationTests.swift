import XCTest
@testable import StarfleetLibrary

final class PublicationClassificationTests: XCTestCase {
    private func metadata(_ fields: [String: JSON]) -> JSON {
        .object(["title": .string("Test edition"), "authors": .string("Test Author"), "series": .number(1),
                 "kind": .number(0), "publicationType": .number(0), "format": .number(0),
                 "publisher": .string("Pocket Books"), "publisherIdentifier": .string("P1"),
                 "storyArcId": .string("none")].merging(fields) { _, value in value })
    }

    func testEditAndReviewClassificationWithoutInventingChangesToLegacyEditions() {
        let legacy = metadata([:])
        let edition = JSON.object(["metadata": legacy])
        var draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil, reference: .fixture)
        XCTAssertEqual(draft.submission["metadata"]["isYoungAdult"], .bool(false))
        XCTAssertEqual(draft.submission["metadata"]["isRelaunch"], .bool(false))
        let unchanged = ProposalMetadataReview(metadata: draft.submission["metadata"], baseVersion: 1, baseline: legacy)
        XCTAssertFalse(unchanged.fields.contains { DefinitionDraft.classificationFlags.contains($0.id) })
        draft.edit("publicationType", "7")
        draft.edit("isYoungAdult", "Yes")
        draft.edit("isRelaunch", "Yes")
        let saved = draft.submission["metadata"]
        XCTAssertEqual(saved["publicationType"], .number(7))
        XCTAssertEqual(saved["isYoungAdult"], .bool(true))
        XCTAssertEqual(saved["isRelaunch"], .bool(true))
        let changes = ProposalMetadataReview(metadata: saved, baseVersion: 1, baseline: legacy)
        XCTAssertTrue(changes.fields.contains { $0.label == "Young adult audience" && $0.before == .bool(false) && $0.after == .bool(true) })
        XCTAssertEqual(ProposalMetadataReview.display("publicationType", saved["publicationType"]), "Film novelization")
        XCTAssertEqual(ProposalMetadataReview.display("isRelaunch", .bool(false)), "Unmarked")

        var reopened = DefinitionDraft(edition: .object(["metadata": saved]), proposal: nil, related: nil, row: nil, reference: .fixture)
        XCTAssertTrue(reopened.flag("isRelaunch"))
        reopened.edit("publicationType", "1")
        XCTAssertTrue(reopened.readOnly("isRelaunch"))
        reopened.edit("isRelaunch", "Yes")
        XCTAssertEqual(reopened.submission["metadata"]["isRelaunch"], .bool(false))
        XCTAssertEqual(reopened.submission["metadata"]["isYoungAdult"], .bool(true))
        XCTAssertEqual(reopened.submission["metadata"]["kind"], .number(1))
        reopened.edit("publicationType", "9")
        XCTAssertFalse(reopened.readOnly("isRelaunch"))
        XCTAssertEqual(reopened.submission["metadata"]["isRelaunch"], .bool(false))
    }

    func testCombinedClassificationsInShelfSearchAndFilter() {
        let film = metadata(["publicationType": .number(7), "isYoungAdult": .bool(true),
                             "bookNumber": .string("#12"), "storyArcId": .string("avatar"), "storyArcPart": .number(2)])
        let row = ShelfRow(edition: .object(["id": .string("film"), "metadata": film]), reference: .fixture)
        XCTAssertEqual(row.classification.label, "Young adult numbered film novelization")
        XCTAssertEqual(ShelfFilter().apply([row], query: "Miniseries").map(\.id), ["film"])
        let options: [PublicationFilter] = [.allNovels, .type(.filmNovelization), .youngAdult, .numberedNovels]
        for option in options {
            var filter = ShelfFilter()
            filter.publication = option
            XCTAssertEqual(filter.apply([row], query: "YA film novelization").map(\.id), ["film"])
            filter.kind = 1
            XCTAssertTrue(filter.apply([row], query: "").isEmpty)
        }
        XCTAssertFalse(row.classification.matches(.type(.novel)))
        XCTAssertFalse(row.classification.matches(.relaunch))
        let manual = PublicationClassification(metadata(["publicationType": .number(3), "bookNumber": .string("12")]))
        XCTAssertFalse(manual.matches(.numberedNovels))
        let missing = PublicationClassification(metadata(["publicationType": .null, "isbn": .string("9780743467667")]))
        XCTAssertFalse(missing.matches(.allNovels))
    }

    func testOmnibusMarkerRequiresAnExplicitArcAndWorksWithoutReclassifyingOtherTypes() {
        let wholeArc: [String: JSON] = ["storyArcId": .string("avatar"), "storyArcPart": .number(0), "bookNumber": .string("1")]
        let legacy = PublicationClassification(metadata(wholeArc))
        XCTAssertTrue(legacy.matches(.type(.omnibus)))
        XCTAssertFalse(legacy.matches(.type(.novel)))
        XCTAssertFalse(legacy.matches(.allNovels))
        XCTAssertFalse(legacy.matches(.numberedNovels))
        XCTAssertFalse(legacy.isMiniseriesPart)
        let anthology = PublicationClassification(metadata(wholeArc.merging(["publicationType": .number(9)]) { _, new in new }))
        XCTAssertTrue(anthology.matches(.type(.anthology)))
        XCTAssertTrue(anthology.matches(.type(.omnibus)))
        XCTAssertEqual(anthology.label, "Anthology omnibus")
        let standalone = PublicationClassification(metadata(["publicationType": .number(8)]))
        XCTAssertTrue(standalone.matches(.type(.omnibus)))
        let unassigned = PublicationClassification(metadata(["storyArcPart": .number(0)]))
        XCTAssertFalse(unassigned.matches(.type(.omnibus)))
    }

    func testShortFictionTypesSupportRelaunchAndRemainOutsideNovelFilters() {
        let types: [PublicationType] = [.novella, .shortStoryCollection, .shortStory]
        XCTAssertEqual(types.map(\.rawValue), [11, 12, 13])
        for type in types {
            let edition = JSON.object(["metadata": metadata(["publicationType": .number(Double(type.rawValue)),
                                                             "bookNumber": .string("3"), "isRelaunch": .bool(true)])])
            let draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil, reference: .fixture)
            XCTAssertFalse(draft.readOnly("isRelaunch"))
            let saved = draft.submission["metadata"]
            XCTAssertEqual(saved["isRelaunch"], .bool(true))
            let book = PublicationClassification(saved)
            XCTAssertTrue(book.matches(.type(type)))
            XCTAssertTrue(book.matches(.relaunch))
            XCTAssertFalse(book.matches(.allNovels))
            XCTAssertFalse(book.matches(.numberedNovels))
        }
    }

    func testStoredPublicationTypeIDsAndFilterOrdering() {
        XCTAssertEqual(PublicationType.allCases.map(\.label), ["Novel", "Comic", "Reference book", "Technical manual", "Guide",
            "Other licensed publication", "Episode novelization", "Film novelization", "Omnibus", "Anthology", "Original novel",
            "Novella", "Short story collection", "Short story"])
        XCTAssertEqual(PublicationFilter.choices.first, .all)
        let labels = PublicationFilter.choices.dropFirst().map(\.label)
        XCTAssertEqual(labels, labels.sorted { $0.localizedStandardCompare($1) == .orderedAscending })
    }
}
