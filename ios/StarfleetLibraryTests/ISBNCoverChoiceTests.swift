import XCTest
@testable import StarfleetLibrary

final class ISBNCoverChoiceTests: XCTestCase {
    let cover: JSON = .object(["id": .string("alternate"), "width": .number(900),
                               "height": .number(1400), "source": .string("Publisher")])

    func testSingleCoverRequiresExplicitSelectionAndMatchingDraft() throws {
        let context = CoverSearchContext(isbn: "9780743499927", query: ["title": "A Time to Heal"], currentCoverID: "manual")
        let options = try ISBNCoverChoices(response: .object(["covers": .array([cover])]), context: context)
        XCTAssertEqual(options.context.currentCoverID, "manual")
        XCTAssertEqual(options.covers, [cover])
        XCTAssertNil(options.choice("", for: context))
        let changedDrafts = [
            CoverSearchContext(isbn: "different", query: context.query, currentCoverID: context.currentCoverID),
            CoverSearchContext(isbn: context.isbn, query: ["title": "Changed title"], currentCoverID: context.currentCoverID),
            CoverSearchContext(isbn: context.isbn, query: ["page": "https://www.simonandschuster.com/books/9780743499927"], currentCoverID: context.currentCoverID),
            CoverSearchContext(isbn: context.isbn, query: context.query, currentCoverID: "new-upload")
        ]
        for draft in changedDrafts { XCTAssertNil(options.choice("alternate", for: draft)) }
        XCTAssertEqual(options.choice("alternate", for: context), cover)
        XCTAssertEqual(ISBNCoverChoices.dimensions(of: cover), "900 × 1400 px")
    }

    func testUsableCoverChoicesPreserveSourceOrderEvenIfAnotherSourceFailed() throws {
        let context = CoverSearchContext(isbn: "9780743499927", query: [:], currentCoverID: "")
        let other: JSON = .object(["id": .string("other"), "source": .string("Library")])
        let options = try ISBNCoverChoices(response: .object([
            "covers": .array([other, .null, cover, other]), "incomplete": .bool(true)
        ]), context: context)
        XCTAssertTrue(options.incomplete)
        XCTAssertEqual(options.covers, [other, cover])
        XCTAssertEqual(ISBNCoverChoices.dimensions(of: other), "")
        XCTAssertTrue(try ISBNCoverChoices(response: .object(["covers": .array([])]), context: context).covers.isEmpty)
        XCTAssertThrowsError(try ISBNCoverChoices(response: .null, context: context))
    }
}
