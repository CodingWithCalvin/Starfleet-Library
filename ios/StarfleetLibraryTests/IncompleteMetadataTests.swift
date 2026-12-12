import XCTest
@testable import StarfleetLibrary

final class IncompleteMetadataTests: XCTestCase {
    func testChangingTheMissingFieldReturnsToFirstPageAndRespectsTotal() {
        var query = IncompleteMetadataQuery()
        XCTAssertEqual(query.parameters, ["skip": "0", "take": "50"])
        query.next(total: 51)
        XCTAssertEqual(query.offset, 50)
        query.next(total: 51)
        XCTAssertEqual(query.offset, 50)
        query.field = .pageCount
        XCTAssertEqual(query.parameters, ["reason": "pageCount", "skip": "0", "take": "50"])
        query.previous()
        XCTAssertEqual(query.offset, 0)
        query.field = nil
        XCTAssertNil(query.parameters["reason"])
    }

    func testRowKeepsEveryMissingFieldAndOriginalEditionForCorrection() throws {
        let edition: JSON = .object(["id": .string("edition-1"), "version": .number(4),
                                     "metadata": .object(["title": .string("A Time to Heal")])])
        let row = try XCTUnwrap(IncompleteEdition(.object([
            "edition": edition,
            "reasons": .array(["publicationYear", "cover", "identifier"].map(JSON.string))
        ])))
        XCTAssertEqual(row.id, "edition-1")
        XCTAssertEqual(row.missing, ["Cover image", "ISBN or publisher identifier", "Publication year"])
        let correction = DefinitionDraft(edition: row.edition, proposal: nil, related: nil, row: nil, reference: .fixture)
        XCTAssertEqual(correction.submission["editionId"], .string("edition-1"))
        XCTAssertEqual(correction.submission["baseVersion"], .number(4))
        XCTAssertNil(IncompleteEdition(.object(["edition": .null])))
    }
}
