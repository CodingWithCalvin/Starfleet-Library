import XCTest
@testable import StarfleetLibrary

extension ShelfReference {
    static let fixture: ShelfReference = {
        let bundle = Bundle(for: LibraryProjectionTests.self)
        guard let url = bundle.url(forResource: "story-arcs", withExtension: "json") else {
            preconditionFailure("Missing story arc test fixture.")
        }
        let arcs = try! JSONDecoder().decode([StoryReference].self, from: Data(contentsOf: url))
        let series = [
            CatalogSeries(id: 0, name: "The Original Series", code: "TOS", version: 1),
            CatalogSeries(id: 1, name: "The Next Generation", code: "TNG", version: 1),
            CatalogSeries(id: 2, name: "Deep Space Nine", code: "DS9", version: 1),
            CatalogSeries(id: 3, name: "Voyager", code: "VOY", version: 1),
            CatalogSeries(id: 7, name: "Other / Crossover", code: "OTHER", version: 1),
            CatalogSeries(id: 15, name: "Lower Decks", code: "LD", version: 1)
        ]
        return ShelfReference(series: series, arcs: arcs)
    }()
}
