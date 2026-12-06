import XCTest
@testable import StarfleetLibrary

final class LibraryAPITests: XCTestCase {
    func testEndpointsStayOnLibraryOriginAndPreserveSearch() throws {
        for unsafe in ["//example.com/api", "/\\example.com", "https://example.com/api", "/#x"] {
            XCTAssertThrowsError(try LibraryAPI.endpoint(unsafe, base: LibraryAPI.production))
        }
        let url = try LibraryAPI.endpoint("/api/lookup/title", base: LibraryAPI.production, query: ["title": "Q + A & B"])
        XCTAssertEqual(URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems?.first?.value, "Q + A & B")
        XCTAssertTrue(url.absoluteString.contains("%2B"))
    }

    func testMetadataSurvivesRoundTripIncludingUnknownFields() throws {
        let data = Data(#"{"id":"abc","metadata":{"future":[12,true,null,"unknown"]}}"#.utf8)
        let value = try JSONDecoder().decode(JSON.self, from: data)
        XCTAssertEqual(value["metadata"]["future"].items, [.number(12), .bool(true), .null, .string("unknown")])
        XCTAssertEqual(try JSONDecoder().decode(JSON.self, from: JSONEncoder().encode(value)), value)
    }

    func testComicAddOnAndISBN() {
        let comic = ScanCode(raw: " 0759606082025 + 00111 ")
        XCTAssertEqual(comic.query, ["code": "0759606082025", "supplement": "00111"])
        XCTAssertEqual(ScanCode(raw: comic.display), comic)
        var compressed = ScanCode(raw: "01234565")
        compressed.format = "upc_e"
        XCTAssertEqual(compressed.query["format"], "upc_e")
        XCTAssertEqual(ScanCode(raw: "9798217305872").query, ["code": "9798217305872"])
    }

    @MainActor func testPublicShelfLookupResolvesOnlyLibraryRoutes() {
        XCTAssertEqual(PublicShelfLookup.apiPath("CalvinAllen"), "/api/public/collections/by-handle/calvinallen")
        XCTAssertEqual(PublicShelfLookup.apiPath("https://starfleetlibrary.app/u/Captain-Pike"), "/api/public/collections/by-handle/captain-pike")
        XCTAssertNil(PublicShelfLookup.apiPath("https://example.com/u/somebody"))
    }
}
