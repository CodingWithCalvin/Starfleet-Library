import XCTest
@testable import StarfleetLibrary

final class DefinitionDraftTests: XCTestCase {
    private let paperback: JSON = .object([
        "title": .string("A Time to Die"), "format": .number(0), "publicationType": .number(0),
        "isbn": .string("9780743467662"), "publisher": .string("Pocket Books"), "series": .number(1),
        "storyArcId": .string("a-time-to"), "storyArcPart": .number(2), "coverAssetId": .string("test-cover")
    ])

    func testPublisherCoverQueryOnlySharesTheOfficialBookPath() {
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil)
        XCTAssertEqual(draft.publisherCoverQuery, ["source": "publisher"])
        draft.edit("title", "  A Time to Heal ")
        let path = "/books/A-Time-to-Heal/David-Mack/9780743499927"
        let product = "https://www.simonandschuster.com" + path
        draft.edit("officialSourceUrl", product + "?campaign=abc#reviews")
        XCTAssertEqual(draft.publisherCoverQuery, ["source": "publisher", "title": "A Time to Heal", "page": product])
        for unrelated in ["https://example.org" + path, "https://www.simonandschuster.com/account",
                          "http://www.simonandschuster.com" + path, "https://reading@www.simonandschuster.com" + path] {
            draft.edit("officialSourceUrl", unrelated)
            XCTAssertNil(draft.publisherCoverQuery["page"])
        }
    }

    func testLookupKeepsHumanEditsAndClearsOnlyOldSuggestions() {
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil)
        draft.edit("format", "2")
        draft.applyLookup(.object([
            "title": .string("First suggestion"), "suggestedFormat": .number(0),
            "publisher": .string("Pocket"), "officialSourceUrl": .string("https://example.org/source")
        ]))
        XCTAssertEqual(draft["format"], "2")
        draft.edit("publisher", "Pocket Books")
        draft.edit("isbn", "9798217305872")
        XCTAssertEqual(draft["title"], "")
        XCTAssertEqual(draft["officialSourceUrl"], "")
        XCTAssertEqual(draft["publisher"], "Pocket Books")
        draft.applyLookup(.object(["isbn": .string("9798217305872"), "title": .string("Star Trek Timelines"), "suggestedFormat": .number(1)]))
        XCTAssertEqual(draft["title"], "Star Trek Timelines")
        XCTAssertEqual(draft["format"], "2")
    }

    func testRevisionCarriesBaseAndLocksIdentifierAndFormat() {
        let edition: JSON = .object(["id": .string("edition"), "version": .number(3), "metadata": paperback])
        var draft = DefinitionDraft(edition: edition, proposal: nil, related: nil, row: nil)
        draft.edit("isbn", "other")
        draft.edit("format", "3")
        draft.edit("title", "Updated title")
        XCTAssertEqual(draft.submission["editionId"], .string("edition"))
        XCTAssertEqual(draft.submission["baseVersion"], .number(3))
        XCTAssertEqual(draft.submission["metadata"]["isbn"], paperback["isbn"])
        XCTAssertEqual(draft.submission["metadata"]["format"], paperback["format"])
        XCTAssertEqual(draft.submission["metadata"]["title"], .string("Updated title"))
    }

    func testUnknownFormatAndRelatedEditionStayUnselected() {
        let related: JSON = .object(["metadata": paperback, "workId": .string("work")])
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: related, row: nil)
        XCTAssertEqual(draft.issue?.0, "format")
        XCTAssertEqual(draft["isbn"], "")
        XCTAssertEqual(draft["coverAssetId"], "")
        XCTAssertEqual(draft.submission["workId"], .string("work"))
        draft.edit("format", "2")
        draft.edit("publisherIdentifier", "digital-edition")
        XCTAssertNil(draft.issue)
    }

    func testSpreadsheetRulesAndSupersedingSubmission() {
        let row: JSON = .object(["title": .string("Comic title"), "authors": .string("Author"), "format": .number(0), "kind": .number(1)])
        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: row)
        draft.edit("title", "Different title")
        XCTAssertEqual(draft["title"], "Comic title")
        XCTAssertTrue(draft.readOnly("publicationType"))
        XCTAssertEqual(draft.submission["metadata"]["kind"], .number(1))
        let proposal: JSON = .object(["id": .string("proposal"), "editionId": .string("edition"), "baseVersion": .number(3), "metadata": paperback])
        let replacement = DefinitionDraft(edition: nil, proposal: proposal, related: nil, row: nil)
        XCTAssertEqual(replacement.submission["supersedes"], proposal["id"])
        XCTAssertEqual(replacement.submission["baseVersion"], proposal["baseVersion"])
    }
}
