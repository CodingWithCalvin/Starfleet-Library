import XCTest
@testable import StarfleetLibrary

final class LibraryProjectionTests: XCTestCase {
    private func row(_ title: String, series: Int = 1, format: Int = 0, wish: Bool = false,
                     isbn: String = "", work: String = "work", count: Int = 1) -> ShelfRow {
        let m: JSON = .object(["title": .string(title), "series": .number(Double(series)),
                               "format": .number(Double(format)), "isbn": .string(isbn)])
        let edition: JSON = .object(["id": .string(UUID().uuidString), "workId": .string(work),
                                     "count": .number(Double(count)), "metadata": m])
        return ShelfRow(edition: edition, copy: .object(["id": .string(UUID().uuidString), "ownership": .number(wish ? 1 : 0)]))
    }

    func testBundledReferenceAndEquivalentISBNs() throws {
        XCTAssertEqual(ShelfReference.shared.numbers.count, 208)
        XCTAssertTrue(ShelfReference.shared.arcs.contains { $0.id == "dominion-war" })
        XCTAssertEqual(ShelfText.isbn("0-306-40615-2"), "9780306406157")
        XCTAssertNil(ShelfText.isbn("9781234567890"))
        XCTAssertNil(ShelfText.isbn("12345678900"))
    }

    func testSearchIgnoresPunctuationAndGroupedCoversCountEachFormat() throws {
        let books = [row("Q-Space", count: 2), row("Q Space", format: 2), row("Elsewhere", work: "other")]
        let result = ShelfFilter().apply(books, query: "Q Space")
        XCTAssertEqual(result.count, 2)
        let group = try XCTUnwrap(ShelfGroup.group(result).first)
        XCTAssertEqual(group.formatBadges, ["Paperback ×2", "E-book"])
    }

    func testDoubleHelixCombinesMissingPartNumberAndWishlist() throws {
        let arc = try XCTUnwrap(ShelfReference.shared.arcs.first { $0.id == "double-helix" })
        let shelf = arc.parts.map { p in row(p.title, wish: p.number == 6, isbn: p.isbns[0]) }
        var filter = GuideFilter()
        filter.shelf.series = 1; filter.first = 51; filter.last = 56
        let report = GuideProjection(rows: shelf).report(filter)
        XCTAssertEqual(report.items.count, 1)
        let item = try XCTUnwrap(report.items.first)
        XCTAssertEqual(item.title, "The First Virtue")
        XCTAssertEqual(item.why, ["On your wishlist (Paperback)", "Missing TNG #56", "Missing Double Helix · part 6 of 6"])
        XCTAssertEqual(item.formats, ["Paperback"])
        XCTAssertFalse(item.referenceISBN)
    }

    func testBroadGuideKeepsUnfilledPrintRunEvenWhenAnEbookIsOwned() throws {
        let book = try XCTUnwrap(ShelfReference.shared.numbers["number:1:1"])
        let owned = row(book.title, format: 2, isbn: book.isbn)
        var filter = GuideFilter()
        filter.shelf.series = 1; filter.first = 1; filter.last = 1
        let projection = GuideProjection(rows: [owned])
        let print = projection.report(filter)
        filter.printOnly = false
        let broad = projection.report(filter)
        let missing = try XCTUnwrap(broad.items.first)
        XCTAssertEqual(print.items.map(\.id), broad.items.map(\.id))
        XCTAssertEqual(missing.formats, ["Print"])
        XCTAssertEqual(missing.held, ["E-book"])
        filter.shelf.format = 2
        XCTAssertTrue(projection.report(filter).items.isEmpty)
    }
}
