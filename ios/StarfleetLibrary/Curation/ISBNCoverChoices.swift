import SwiftUI

struct CoverSearchContext: Equatable {
    let isbn: String
    let query: [String: String]
    let currentCoverID: String

    func changedInput(for errorField: String, since previous: Self) -> Bool {
        switch errorField {
        case "isbn": return isbn != previous.isbn
        case "title":
            let previouslyMissingBoth = previous.isbn.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && previous.query["title"] == nil
            return query["title"] != previous.query["title"] || (previouslyMissingBoth && isbn != previous.isbn)
        case "authors": return query["authors"] != previous.query["authors"]
        default: return self != previous
        }
    }

    func requestBody() throws -> JSON {
        let title = query["title", default: ""]
        var fields: [String: JSON] = ["isbn": .string(""), "title": .string(title), "authors": .string(query["authors", default: ""])]
        if !isbn.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            guard let validISBN = ShelfText.isbn(isbn) else {
                throw APIError(status: 400, message: "Enter a valid ISBN.", field: "isbn")
            }
            fields["isbn"] = .string(validISBN)
            if let page = query["page"] { fields["page"] = .string(page) }
        } else if title.isEmpty {
            throw APIError(status: 400, message: "Enter an ISBN or a book title to find covers.", field: "title")
        }
        return .object(fields)
    }
}

struct ISBNCoverChoices: Identifiable {
    let id = UUID()
    let context: CoverSearchContext
    let covers: [JSON]
    let incomplete: Bool

    init(response: JSON, context: CoverSearchContext) throws {
        guard case let .array(rows) = response["covers"] else { throw URLError(.cannotParseResponse) }
        self.context = context
        self.incomplete = response["incomplete"].flag
        var ids = Set<String>()
        covers = rows.filter { !$0["id"].text.isEmpty && ids.insert($0["id"].text).inserted }
    }

    func choice(_ assetID: String, for draft: CoverSearchContext) -> JSON? {
        guard context == draft else { return nil }
        return covers.first { $0["id"].text == assetID }
    }

    static func matchLabel(for asset: JSON) -> String {
        switch asset["matchType"].text {
        case "isbn": "ISBN match"
        case "titleAuthor": "Title and author match"
        case "title": "Title match"
        default: "Cover candidate"
        }
    }

    static func bookAttribution(for asset: JSON) -> String {
        let year = CurationLabels.value(asset["year"])
        return [asset["title"].text, asset["authors"].text, year.isEmpty ? "" : "First published " + year]
            .filter { !$0.isEmpty }.joined(separator: " · ")
    }

    static func dimensions(of asset: JSON) -> String {
        let width = asset["width"].int, height = asset["height"].int
        return width > 0 && height > 0 ? "\(width) × \(height) px" : ""
    }
}

struct ISBNCoverChooser: View {
    let choices: ISBNCoverChoices
    let title: String
    let choose: (String) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            List {
                if !choices.context.currentCoverID.isEmpty {
                    Section("Current cover") {
                        CoverImage(assetID: choices.context.currentCoverID, title: title).frame(height: 100)
                    }
                }
                Section {
                    ForEach(choices.covers, id: \.recordID) { asset in
                        Button {
                            choose(asset["id"].text)
                            dismiss()
                        } label: {
                            HStack(spacing: 14) {
                                CoverImage(assetID: asset["id"].text, title: title).frame(width: 80).accessibilityHidden(true)
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(asset["source"].text.isEmpty ? "Cover image" : asset["source"].text).font(.headline)
                                    Text(ISBNCoverChoices.matchLabel(for: asset)).font(.subheadline.weight(.semibold))
                                    let credit = ISBNCoverChoices.bookAttribution(for: asset)
                                    if !credit.isEmpty { Text(credit).font(.subheadline) }
                                    let size = ISBNCoverChoices.dimensions(of: asset)
                                    if !size.isEmpty { Text(size).font(.subheadline) }
                                    if asset["id"].text == choices.context.currentCoverID {
                                        Label("Current cover", systemImage: "checkmark").font(.caption)
                                    }
                                }
                            }
                        }
                        .accessibilityIdentifier("cover-choice-" + asset["id"].text)
                        .accessibilityHint("Use this cover in the definition.")
                    }
                } header: { Text("Available covers") } footer: {
                    if choices.covers.contains(where: { ["titleAuthor", "title"].contains($0["matchType"].text) }) {
                        Text("Title matches can show another edition. Compare the artwork with your book.")
                    }
                    if choices.incomplete { Text("Some cover sources could not be reached. You can search again.") }
                }
            }
            .navigationTitle("Choose A Cover")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button(choices.context.currentCoverID.isEmpty ? "Cancel" : "Keep current cover") { dismiss() }
                }
            }
        }
    }
}
