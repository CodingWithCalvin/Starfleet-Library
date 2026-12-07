import XCTest
@testable import StarfleetLibrary

final class ISBNCoverChoiceTests: XCTestCase {
    let cover: JSON = .object(["id": .string("alternate"), "width": .number(900),
                               "height": .number(1400), "source": .string("Publisher")])

    func testSingleCoverRequiresExplicitSelectionAndMatchingDraft() throws {
        let options = try ISBNCoverChoices(response: .object(["covers": .array([cover])]),
                                           isbn: "9780743499927", currentCoverID: "manual")
        XCTAssertEqual(options.currentCoverID, "manual")
        XCTAssertEqual(options.covers, [cover])
        XCTAssertNil(options.choice("", forISBN: options.isbn, currentCoverID: "manual"))
        XCTAssertNil(options.choice("alternate", forISBN: "different", currentCoverID: "manual"))
        XCTAssertNil(options.choice("alternate", forISBN: options.isbn, currentCoverID: "new-upload"))
        XCTAssertEqual(options.choice("alternate", forISBN: options.isbn, currentCoverID: "manual"), cover)
        XCTAssertEqual(ISBNCoverChoices.dimensions(of: cover), "900 × 1400 px")
    }

    func testUsableCoverChoicesPreserveSourceOrderEvenIfAnotherSourceFailed() throws {
        let other: JSON = .object(["id": .string("other"), "source": .string("Library")])
        let options = try ISBNCoverChoices(response: .object([
            "covers": .array([other, .null, cover, other]), "incomplete": .bool(true)
        ]), isbn: "test", currentCoverID: "")
        XCTAssertTrue(options.incomplete)
        XCTAssertEqual(options.covers, [other, cover])
        XCTAssertEqual(ISBNCoverChoices.dimensions(of: other), "")
        XCTAssertTrue(try ISBNCoverChoices(response: .object(["covers": .array([])]), isbn: "test", currentCoverID: "").covers.isEmpty)
        XCTAssertThrowsError(try ISBNCoverChoices(response: .null, isbn: "test", currentCoverID: ""))
    }
}
