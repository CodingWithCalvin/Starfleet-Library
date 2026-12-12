import XCTest
@testable import StarfleetLibrary

extension ShelfReference {
    static let fixture: ShelfReference = {
        let bundle = Bundle(for: LibraryProjectionTests.self)
        func seed(_ name: String) throws -> JSON {
            let url = try XCTUnwrap(bundle.url(forResource: name, withExtension: "json"))
            return try JSONDecoder().decode(JSON.self, from: Data(contentsOf: url))
        }
        do {
            let series = try seed("series").items.map { row in
                JSON.object(row.fields.merging(["version": .number(1)]) { _, version in version })
            }
            return try ShelfReference(response: .object(["series": .array(series), "arcs": seed("story-arcs")]))
        } catch { preconditionFailure("Invalid reference test fixture: \(error)") }
    }()
}
