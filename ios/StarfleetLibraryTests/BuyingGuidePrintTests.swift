import XCTest
import PDFKit
import UIKit
@testable import StarfleetLibrary

@MainActor
final class BuyingGuidePrintTests: XCTestCase {
    private final class TestRenderer: BuyingGuidePrintRenderer {
        override var paperRect: CGRect { CGRect(x: 0, y: 0, width: 612, height: 792) }
        // One hardware margin exceeds half an inch.
        override var printableRect: CGRect { CGRect(x: 52, y: 12, width: 532, height: 767) }
    }

    private func document(_ items: [GuideItem]) throws -> PDFDocument {
        let renderer = TestRenderer(items: items)
        let data = UIGraphicsPDFRenderer(bounds: renderer.paperRect).pdfData { pdf in
            for page in 0..<renderer.numberOfPages {
                pdf.beginPage()
                renderer.drawPage(at: page, in: renderer.paperRect)
            }
        }
        return try XCTUnwrap(PDFDocument(data: data))
    }

    private func position(_ token: String, in document: PDFDocument) throws -> (page: Int, bounds: CGRect) {
        let matches = document.findString(token, withOptions: [])
        XCTAssertEqual(matches.count, 1, token)
        let match = try XCTUnwrap(matches.first)
        let page = try XCTUnwrap(match.pages.first)
        return (document.index(for: page), match.bounds(for: page))
    }

    func testAirPrintPagesHaveThreeEntriesPerRowAndKeepFilteredOrderAndDetails() throws {
        let items = (0..<53).map { n in
            var item = GuideItem(id: String(n), title: String(format: "BOOK%03d", n))
            item.series = GuideSeries.resolve([1], in: .fixture)
            item.isbn = "9780671527037"
            item.targetFormats = ["Paperback"]
            item.held = ["E-book"]
            item.reasons = ["Missing TNG #43"]
            item.formatExplanation = "No paperback copy in your collection."
            return item
        }
        let pdf = try document(items)
        XCTAssertGreaterThan(pdf.pageCount, 1)
        XCTAssertEqual(pdf.findString("The Next Generation", withOptions: []).count, pdf.pageCount)
        let positions = try items.map { try position($0.title, in: pdf) }
        for i in positions.indices {
            let current = positions[i]
            XCTAssertGreaterThanOrEqual(current.bounds.minX, 52)
            XCTAssertLessThanOrEqual(current.bounds.maxX, 577)
            XCTAssertGreaterThanOrEqual(current.bounds.minY, 35)
            if i % 3 != 0 {
                let previous = positions[i - 1]
                XCTAssertEqual(previous.page, current.page)
                XCTAssertEqual(previous.bounds.midY, current.bounds.midY, accuracy: 1)
                XCTAssertGreaterThan(current.bounds.minX, previous.bounds.maxX)
            } else if i > 0 {
                let previous = positions[i - 3]
                XCTAssertEqual(previous.bounds.minX, current.bounds.minX, accuracy: 1)
                if previous.page == current.page { XCTAssertGreaterThan(previous.bounds.midY, current.bounds.midY) }
                else { XCTAssertEqual(current.page, previous.page + 1) }
            }
        }
        for text in ["Look for: Paperback", "Why is this here?", "Already owned as E-book", "Missing TNG #43",
                     "No paperback copy", "9780671527037"] {
            XCTAssertEqual(pdf.findString(text, withOptions: []).count, items.count, text)
        }
    }

    func testSeriesStartNewRowsAndHeadingsStayWithTheirFirstCard() throws {
        let voyager = GuideItem(id: "v", title: "VOYBOOK", series: .resolve([3], in: .fixture))
        let ds9 = GuideItem(id: "d", title: "DSBOOK", series: .resolve([2], in: .fixture))
        let pdf = try document([voyager, ds9])
        let first = try position("DSBOOK", in: pdf)
        let next = try position("VOYBOOK", in: pdf)
        let heading = try position("Voyager", in: pdf)
        XCTAssertEqual(first.page, next.page)
        XCTAssertEqual(first.bounds.minX, next.bounds.minX, accuracy: 1)
        XCTAssertGreaterThan(first.bounds.minY, heading.bounds.maxY)
        XCTAssertGreaterThan(heading.bounds.minY, next.bounds.maxY)

        var tall = voyager
        tall.reasons = (0..<100).map { "Long explanation \($0)" }
        let split = try document([ds9, tall])
        XCTAssertEqual(split.pageCount, 2)
        XCTAssertEqual(try position("Voyager", in: split).page, 1)
        XCTAssertEqual(try position("VOYBOOK", in: split).page, 1)
    }

    func testOversizeEntryWrapsIntactAndEmptyGuideCanPrint() throws {
        var item = GuideItem(id: "long", title: "LONGTITLE " + String(repeating: "multipart adventure ", count: 23))
        item.reasons = (0..<90).map { "Missing story arc volume \($0)" }
        item.held = ["LASTDETAIL"]
        let pdf = try document([item])
        let title = try position("LONGTITLE", in: pdf)
        let end = try position("LASTDETAIL", in: pdf)
        XCTAssertEqual(pdf.pageCount, 1)
        XCTAssertEqual(title.page, end.page)
        XCTAssertGreaterThanOrEqual(end.bounds.minY, 35)
        let empty = try document([])
        XCTAssertEqual(empty.pageCount, 1)
        XCTAssertTrue(empty.page(at: 0)?.string?.contains("No titles match this selection.") == true)
    }

    func testNextCardRowStartsAfterTheTallestCardAndRespectsPrinterInset() throws {
        var tall = GuideItem(id: "tall", title: "FIRSTCARD")
        tall.reasons = ["Part of a missing story arc", "Missing volume in a numbered series",
                        "This longer note wraps onto several lines on the printed shopping card. LASTREASON"]
        tall.isbn = "9780671527037"
        tall.referenceISBN = true
        let items = [tall, GuideItem(id: "second", title: "SECONDCARD"), GuideItem(id: "third", title: "THIRDCARD"),
                     GuideItem(id: "fourth", title: "NEXTROW")]
        let pdf = try document(items)
        let first = try position("FIRSTCARD", in: pdf)
        let third = try position("THIRDCARD", in: pdf)
        let lastDetail = try position("LASTREASON", in: pdf)
        let next = try position("NEXTROW", in: pdf)
        XCTAssertEqual(first.bounds.midY, third.bounds.midY, accuracy: 1)
        XCTAssertGreaterThanOrEqual(first.bounds.minX, 70)
        XCTAssertEqual(first.bounds.minX, next.bounds.minX, accuracy: 1)
        XCTAssertEqual(lastDetail.page, next.page)
        XCTAssertLessThan(next.bounds.maxY, lastDetail.bounds.minY - 6)
    }
}
