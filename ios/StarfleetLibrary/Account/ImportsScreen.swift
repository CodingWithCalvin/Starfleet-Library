import SwiftUI
import UniformTypeIdentifiers

extension UTType {
    static let libraryWorkbook = UTType(filenameExtension: "xlsx") ?? UTType(importedAs: "org.openxmlformats.spreadsheetml.sheet")
}

struct ImportsScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @StateObject private var feedback = AccountFeedback()
    @State private var history: [JSON] = []
    @State private var editions: [String: JSON] = [:]
    @State private var selecting = false
    @State private var filename = ""
    @State private var workbook: Data?
    @State private var exporting = false
    @State private var template: LibraryFile?
    private let statuses = ["added": "Added to library", "queued": "Needs validation",
                            "pending": "Awaiting approval", "rejected": "Declined"]
    private let formats = ["Paperback", "Hardcover", "E-book", "Audiobook"]

    var body: some View {
        List {
            Section {
                Button("Save Excel template") {
                    feedback.run("template") {
                        let data = try await session.download("/library-import-template.xlsx", accepting: LibraryFile.workbookMediaType)
                        template = LibraryFile(data: data)
                        exporting = true
                    }
                }
                feedback.feedback("template")
                Button { selecting = true } label: {
                    Label(filename.isEmpty ? "Choose Excel workbook" : filename, systemImage: "doc")
                }
                feedback.feedback("import-file")
                Button("Import workbook") {
                    feedback.run("import-file") {
                        guard let workbook else { return }
                        let result = try await session.upload("/api/spreadsheet-imports/", data: workbook,
                                                              contentType: LibraryFile.workbookMediaType)
                        self.workbook = nil
                        filename = ""
                        session.changed()
                        feedback.message("\(result["added"].int) added · \(result["queued"].int) queued · \(result["skipped"].int) already imported.", at: "import-file")
                        try await load()
                    }
                }.disabled(workbook == nil)
            } header: { Text("Import a workbook") } footer: {
                Text("Enter one copy per row with an ISBN or both title and author. Approved matches go to the collection or wishlist. Other editions enter community review. Use the first worksheet, up to 5,000 copies and 5 MB.")
            }
            Section("Import history") {
                feedback.feedback("history")
                if history.isEmpty && feedback.active != "history" {
                    if feedback.errorField == "history" { Button("Retry") { refresh() } }
                    else { Text("No workbook imports yet.").foregroundStyle(.secondary) }
                }
                ForEach(history, id: \.self) { item in
                    let metadata = editions[item["editionId"].text]?["metadata"] ?? .null
                    let title = item["title"].text.isEmpty ? metadata["title"].text : item["title"].text
                    let format = item["format"].isNull ? metadata["format"] : item["format"]
                    VStack(alignment: .leading, spacing: 4) {
                        Text(title.isEmpty ? "Title pending" : title).font(.headline)
                        let facts = [item["isbn"].text, !format.isNull && formats.indices.contains(format.int) ? formats[format.int] : ""]
                            .filter { !$0.isEmpty }
                        if !facts.isEmpty { Text(facts.joined(separator: " · ")).font(.caption) }
                        Text(statuses[item["status"].text] ?? item["status"].text).font(.subheadline)
                        if !item["reason"].text.isEmpty { Text(item["reason"].text).font(.footnote).foregroundStyle(.secondary) }
                    }
                }
            }
        }
        .navigationTitle("Import Collection")
        .task { refresh() }
        .disabled(feedback.active != nil)
        .refreshable {
            do { try await load() }
            catch { feedback.errorField = "history"; feedback.errorMessage = error.localizedDescription }
        }
        .fileImporter(isPresented: $selecting, allowedContentTypes: [.libraryWorkbook]) { result in
            switch result {
            case .success(let file):
                feedback.run("import-file") {
                    workbook = nil
                    filename = ""
                    let bytes = try await Task.detached { try LibraryFile.readWorkbook(file) }.value
                    workbook = bytes
                    filename = file.lastPathComponent
                }
            case .failure(let error):
                if (error as NSError).code != NSUserCancelledError {
                    feedback.errorField = "import-file"
                    feedback.errorMessage = error.localizedDescription
                }
            }
        }
        .fileExporter(isPresented: $exporting, document: template, contentType: .libraryWorkbook, defaultFilename: "library-import-template") { result in
            template = nil
            if case .failure(let error) = result {
                feedback.errorField = "template"
                feedback.errorMessage = error.localizedDescription
            }
        }
    }

    private func refresh() { feedback.run("history") { try await load() } }
    private func load() async throws {
        let rows = try await session.get("/api/spreadsheet-imports/").items
        if rows.contains(where: { !$0["editionId"].isNull && ($0["title"].text.isEmpty || $0["format"].isNull) }) {
            let library = try await session.get("/api/collection")
            editions = Dictionary(library["editions"].items.map { ($0["id"].text, $0) }, uniquingKeysWith: { first, _ in first })
        }
        history = rows
    }

}

extension LibraryFile {
    static let workbookMediaType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"

    nonisolated static func readWorkbook(_ url: URL) throws -> Data {
        let access = url.startAccessingSecurityScopedResource()
        defer { if access { url.stopAccessingSecurityScopedResource() } }
        guard url.pathExtension.lowercased() == "xlsx" else { throw AccountInputError("Choose an Excel workbook with an .xlsx extension.") }
        let limit = 5 * 1024 * 1024
        var coordinatorError: NSError?
        var result: Result<Data, Error>?
        NSFileCoordinator(filePresenter: nil).coordinate(readingItemAt: url, options: [], error: &coordinatorError) { location in
            result = Result {
                let handle = try FileHandle(forReadingFrom: location)
                defer { try? handle.close() }
                var data = Data()
                while let chunk = try handle.read(upToCount: 64 * 1024), !chunk.isEmpty {
                    guard data.count + chunk.count <= limit else { throw AccountInputError("Choose a workbook of 5 MB or less.") }
                    data.append(chunk)
                }
                guard !data.isEmpty else { throw AccountInputError("This workbook is empty.") }
                return data
            }
        }
        if let coordinatorError { throw coordinatorError }
        guard let result else { throw CocoaError(.fileReadUnknown) }
        return try result.get()
    }
}
