import XCTest
@testable import StarfleetLibrary

final class EditionLinkTests: XCTestCase {
    private func edition(id: String, work: String, version: Int, isbn: String, kind: Int = 0) -> JSON {
        .object(["id": .string(id), "workId": .string(work), "version": .number(Double(version)),
                 "metadata": .object(["title": .string("A Fury Scorned"), "kind": .number(Double(kind)), "isbn": .string(isbn)])])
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
}
