import XCTest
@testable import StarfleetLibrary

final class CatalogReferencesTests: XCTestCase {
    private func directory() throws -> ShelfReference {
        let response = """
        {"series":[{"id":92,"name":"Zephyr","code":"ZPH","version":4,"titlePrefixes":["Zephyr"]},{"id":36,"name":"Academy","code":"ACA","version":2}],
         "arcs":[{"id":"crossing","name":"Crossing","version":3,"series":[92,36],"omnibusTitles":[],"omnibusIsbns":[],
         "parts":[{"number":1,"title":"First watch","series":[92],"isbns":[],"aliases":[]},
                  {"number":2,"title":"Second watch","series":[36],"label":"Finale","formats":[1],
                   "isbns":["9780743467662","9780743467667"],"aliases":["The second watch"]}]}]}
        """
        return try ShelfReference(response: JSONDecoder().decode(JSON.self, from: Data(response.utf8)))
    }

    func testNewSeriesUsesItsIDInLookupAndKeepsPartSpecificCredits() throws {
        let reference = try directory()
        XCTAssertEqual(reference.series.map(\.id), [36, 92])
        XCTAssertEqual(reference.displaySeries(for: .object(["series": .number(7), "title": .string("Star Trek: Zephyr: First Watch")])), 92)
        XCTAssertEqual(reference.displaySeries(for: .object(["series": .number(36), "title": .string("Zephyr: First Watch")])), 36)
        XCTAssertEqual(reference.arcs(for: 36).first?.parts.last?.aliases, ["The second watch"])
        XCTAssertEqual(ProposalMetadataReview.display("series", .number(92), reference: reference), "Zephyr")
        XCTAssertEqual(ProposalMetadataReview.display("storyArcId", .string("crossing"), reference: reference), "Crossing")

        var draft = DefinitionDraft(edition: nil, proposal: nil, related: nil, row: nil, reference: reference)
        draft.applyLookup(.object(["series": .number(92), "title": .string("First watch")]))
        XCTAssertEqual(draft["series"], "92")
        draft.edit("publisherIdentifier", "FW")
        draft.edit("publisher", "Test publisher")
        draft.edit("format", "1")
        draft.edit("storyArcId", "crossing")
        draft.edit("storyArcPart", "2")
        XCTAssertEqual(draft.issue?.0, "storyArcPart")
        draft.edit("series", "36")
        XCTAssertNil(draft.issue)
        XCTAssertEqual(draft.submission["metadata"]["series"], .number(36))

        let approved = JSON.object(["metadata": draft.submission["metadata"]])
        var edit = DefinitionDraft(edition: approved, proposal: nil, related: nil, row: nil, reference: reference)
        edit.reference = ShelfReference(series: reference.series, arcs: [])
        XCTAssertNil(edit.issue)
        edit.edit("storyArcPart", "7")
        XCTAssertNotNil(edit.issue)
    }

    func testShelvesAndBuyingGuideUseNewSeriesAndAssignedPartMetadata() throws {
        let reference = try directory()
        let book: JSON = .object(["id": .string("book"), "metadata": .object([
            "series": .number(92), "kind": .number(0), "format": .number(1),
            "title": .string("First watch"), "storyArcId": .string("crossing"), "storyArcPart": .number(1)])])
        let row = ShelfRow(edition: book, copy: .object(["id": .string("copy"), "ownership": .number(0)]), reference: reference)
        XCTAssertEqual(row.seriesLabel, "ZPH")
        XCTAssertEqual(ShelfFilter().apply([row], query: "Zephyr").count, 1)
        var filter = GuideFilter()
        filter.shelf.arc = "crossing"
        filter.shelf.selectSeries(36, reference: reference)
        filter.shelf.format = 1
        let guide = GuideProjection(rows: [row], reference: reference).report(filter)
        let missing = try XCTUnwrap(guide.items.first { $0.title == "Second watch" })
        XCTAssertEqual(missing.isbn, "9780743467667", "The guide should skip the invalid check digit and use the next ISBN.")
        XCTAssertTrue(missing.reasons.contains { $0.contains("Finale") })
        XCTAssertFalse(guide.items.contains { $0.title == "First watch" })
    }

    func testEmptyOrDuplicateDirectoryCannotBeUsedForSubmission() {
        XCTAssertThrowsError(try ShelfReference(response: .object(["series": .array([]), "arcs": .array([])])))
        let row: JSON = .object(["id": .number(20), "name": .string("One"), "code": .string("ONE"), "version": .number(1)])
        XCTAssertThrowsError(try ShelfReference(response: .object(["series": .array([row, row]), "arcs": .array([])])))
    }
}
