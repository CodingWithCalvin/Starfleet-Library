import XCTest
@testable import StarfleetLibrary

final class EditionLinkTests: XCTestCase {
    private func edition(id: String, work: String, version: Int, isbn: String, kind: Int = 0, cover: String = "") -> JSON {
        .object(["id": .string(id), "workId": .string(work), "version": .number(Double(version)),
                 "metadata": .object(["title": .string("A Fury Scorned"), "kind": .number(Double(kind)),
                                      "isbn": .string(isbn), "coverAssetId": .string(cover)])])
    }

    func testMatchingTitlesAndDifferentISBNsRequireChoosingAnEdition() {
        let source = edition(id: "print", work: "print-work", version: 2, isbn: "9780671527037")
        let target = edition(id: "digital", work: "digital-work", version: 4, isbn: "9780743421218")
        var selection = EditionLinkSelection(source: source)
        XCTAssertTrue(selection.accepts(target))
        XCTAssertNil(selection.submission)
        selection.target = target
        XCTAssertEqual(selection.submission, .object(["baseVersion": .number(2), "targetEditionId": .string("digital"), "targetVersion": .number(4)]))
    }

    func testIneligibleTargetsCannotBeSubmitted() {
        let source = edition(id: "one", work: "work", version: 1, isbn: "")
        let excluded = [source, edition(id: "two", work: "work", version: 1, isbn: ""),
                        edition(id: "comic", work: "new-work", version: 1, isbn: "", kind: 1),
                        edition(id: "pending", work: "new-work", version: 0, isbn: "")]
        for candidate in excluded {
            let selection = EditionLinkSelection(source: source, target: candidate)
            XCTAssertFalse(selection.accepts(candidate))
            XCTAssertNil(selection.submission)
        }
    }

    func testLinkKeepsTheCurrentCoverUntilAnEditionWithArtworkIsChosen() {
        let source = edition(id: "print", work: "source", version: 3, isbn: "9780671527037", cover: "paperback-art")
        let target = edition(id: "digital", work: "target", version: 2, isbn: "9780743421218", cover: "ebook-art")
        var selection = EditionLinkSelection(source: source, target: target)
        XCTAssertEqual(selection.coverChoices.map { $0["id"].text }, ["print", "digital"])
        XCTAssertNil(selection.submission?.fields["coverEditionId"])
        selection.coverEditionID = "print"
        XCTAssertEqual(selection.submission?["coverEditionId"], .string("print"))
        selection.coverEditionID = "digital"
        XCTAssertEqual(selection.submission?["coverEditionId"], .string("digital"))
        selection.target = edition(id: "unillustrated", work: "other", version: 1, isbn: "")
        XCTAssertNil(selection.coverEditionID)
        XCTAssertEqual(selection.coverChoices.map { $0["id"].text }, ["print"])
        selection.coverEditionID = "unillustrated"
        XCTAssertNil(selection.submission)
    }

    func testGroupedCoverCanComeFromAnEditionOutsideTheShelf() throws {
        let owned = edition(id: "owned", work: "work", version: 1, isbn: "9780671527037", cover: "owned-art")
        var fields = owned.fields
        fields["featuredCoverAssetId"] = .string("art-from-another-edition")
        let row = ShelfRow(edition: .object(fields))
        let group = try XCTUnwrap(ShelfGroup.group([row]).first)
        XCTAssertEqual(group.coverAssetID, "art-from-another-edition")
        XCTAssertEqual(group.representative.metadata["coverAssetId"], .string("owned-art"))
        XCTAssertEqual(group.rows.count, 1)
        XCTAssertEqual(group.formatBadges, ["Paperback"])
        XCTAssertEqual(ShelfGroup.group([ShelfRow(edition: owned)]).first?.coverAssetID, "owned-art")
    }
}
