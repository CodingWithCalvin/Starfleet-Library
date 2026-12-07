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
            CoverSearchContext(isbn: context.isbn, query: ["title": "A Time to Heal", "authors": "Changed author"], currentCoverID: context.currentCoverID),
            CoverSearchContext(isbn: context.isbn, query: ["title": "Changed title"], currentCoverID: context.currentCoverID),
            CoverSearchContext(isbn: context.isbn, query: ["page": "https://www.simonandschuster.com/books/9780743499927"], currentCoverID: context.currentCoverID),
            CoverSearchContext(isbn: context.isbn, query: context.query, currentCoverID: "new-upload")
        ]
        for draft in changedDrafts { XCTAssertNil(options.choice("alternate", for: draft)) }
        XCTAssertEqual(options.choice("alternate", for: context), cover)
        XCTAssertEqual(ISBNCoverChoices.dimensions(of: cover), "900 × 1400 px")
    }

    func testCanSearchByTitleWithOrWithoutAuthorsAndRejectsAnInvalidSuppliedISBN() throws {
        let title = ["title": "Full Circle"]
        let titlesOnly = CoverSearchContext(isbn: "  ", query: ["title": "Full Circle", "page": "https://www.simonandschuster.com/books/9780743499927"], currentCoverID: "")
        XCTAssertEqual(try titlesOnly.requestBody(), .object(["isbn": .string(""), "title": .string("Full Circle"), "authors": .string("")]))
        let authors = ["title": "Full Circle", "authors": "Kirsten Beyer"]
        let withAuthors = CoverSearchContext(isbn: "", query: authors, currentCoverID: "")
        XCTAssertEqual(try withAuthors.requestBody(), .object(["isbn": .string(""), "title": .string("Full Circle"), "authors": .string("Kirsten Beyer")]))
        let exact = CoverSearchContext(isbn: "0-306-40615-2", query: [:], currentCoverID: "")
        XCTAssertEqual(try exact.requestBody(), .object(["isbn": .string("9780306406157"), "title": .string(""), "authors": .string("")]))
        XCTAssertThrowsError(try CoverSearchContext(isbn: "9781234567890", query: title, currentCoverID: "").requestBody()) {
            XCTAssertEqual(($0 as? APIError)?.field, "isbn")
        }
        XCTAssertThrowsError(try CoverSearchContext(isbn: "", query: ["authors": "Kirsten Beyer"], currentCoverID: "").requestBody()) {
            XCTAssertEqual(($0 as? APIError)?.field, "title")
        }
    }

    func testEditingEitherMissingInputClearsTheCoverPromptButTitleEditsKeepISBNOnlyErrors() {
        let empty = CoverSearchContext(isbn: "", query: [:], currentCoverID: "")
        let titled = CoverSearchContext(isbn: "", query: ["title": "Full Circle"], currentCoverID: "")
        let numbered = CoverSearchContext(isbn: "9780743499927", query: [:], currentCoverID: "")
        XCTAssertTrue(titled.changedInput(for: "title", since: empty))
        XCTAssertTrue(numbered.changedInput(for: "title", since: empty))
        XCTAssertFalse(titled.changedInput(for: "isbn", since: empty))
    }

    func testPickerLabelsShowTheMatchAndIdentifyThePossibleEdition() {
        let match: JSON = .object(["matchType": .string("titleAuthor"), "title": .string("Full Circle"), "authors": .string("Kirsten Beyer"), "year": .number(2009)])
        XCTAssertEqual(ISBNCoverChoices.matchLabel(for: match), "Title and author match")
        XCTAssertEqual(ISBNCoverChoices.bookAttribution(for: match), "Full Circle · Kirsten Beyer · First published 2009")
        XCTAssertEqual(ISBNCoverChoices.matchLabel(for: .object(["matchType": .string("title")])), "Title match")
        XCTAssertEqual(ISBNCoverChoices.matchLabel(for: .object(["matchType": .string("isbn")])), "ISBN match")
        XCTAssertEqual(ISBNCoverChoices.bookAttribution(for: .null), "")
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
