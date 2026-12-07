import SwiftUI
import UniformTypeIdentifiers

struct CatalogWorkbookScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @StateObject private var feedback = AccountFeedback()
    @State private var selecting = false
    @State private var workbook: Data?
    @State private var filename = ""
    @State private var exporting = false
    @State private var exportFile: LibraryFile?
    @State private var exportFilename = ""
    @State private var exportAction = ""
    @State private var result: JSON?

    var body: some View {
        Group {
            if session.isAdmin { workbookForm }
            else { ContentUnavailableView("Administrator access required", systemImage: "person.badge.key") }
        }
        .navigationTitle("Catalog workbook")
    }

    private var workbookForm: some View {
        List {
            Section("Download") {
                Button("Export book definitions") { download("export", filename: "starfleet-catalog") }
                feedback.feedback("export")
                Button("Save blank Excel template") { download("template", filename: "starfleet-catalog-template") }
                feedback.feedback("template")
            }
            Section {
                Button { selecting = true } label: {
                    Label(filename.isEmpty ? "Choose Excel workbook" : filename, systemImage: "doc")
                }
                Button("Submit for review") { submit() }.disabled(workbook == nil)
                feedback.feedback("workbook")
                if let field = feedback.errorField, !["export", "template", "workbook"].contains(field) {
                    CurationNotice(message: feedback.errorMessage)
                }
            } header: { Text("Import definitions") } footer: {
                Text("New editions and edits to existing definitions go to the review queue. Choose an .xlsx file with up to 5,000 books and a maximum size of 5 MB.")
            }
            if let result {
                Section("Import results") {
                    LabeledContent("New submissions", value: String(result["added"].int))
                    LabeledContent("Proposed revisions", value: String(result["revisions"].int))
                    LabeledContent("Unchanged", value: String(result["unchanged"].int))
                    LabeledContent("Skipped", value: String(result["skipped"].int))
                }
                let issues = result["issues"].items
                if !issues.isEmpty {
                    Section("Rows to check") {
                        ForEach(issues.indices, id: \.self) { index in
                            let issue = issues[index]
                            VStack(alignment: .leading, spacing: 4) {
                                Text("Row \(issue["row"].int)").font(.headline)
                                Text(issue["message"].text)
                            }
                        }
                    }
                }
            }
        }
        .disabled(feedback.active != nil)
        .fileImporter(isPresented: $selecting, allowedContentTypes: [.libraryWorkbook]) { selection in
            switch selection {
            case let .success(url):
                feedback.run("workbook") {
                    workbook = nil
                    filename = ""
                    result = nil
                    workbook = try await Task.detached { try LibraryFile.readWorkbook(url) }.value
                    filename = url.lastPathComponent
                }
            case let .failure(error):
                showFileError(error, at: "workbook")
            }
        }
        .fileExporter(isPresented: $exporting, document: exportFile, contentType: .libraryWorkbook,
                      defaultFilename: exportFilename) { outcome in
            exportFile = nil
            if case let .failure(error) = outcome { showFileError(error, at: exportAction) }
        }
    }

    private func download(_ action: String, filename: String) {
        feedback.run(action) {
            let bytes = try await session.download("/api/admin/catalog-workbook/" + action, accepting: LibraryFile.workbookMediaType)
            exportFile = LibraryFile(data: bytes)
            exportFilename = filename
            exportAction = action
            exporting = true
        }
    }

    private func submit() {
        guard let workbook else { return }
        feedback.run("workbook") {
            result = try await session.upload("/api/admin/catalog-workbook/import", data: workbook, contentType: LibraryFile.workbookMediaType)
            self.workbook = nil
            filename = ""
            session.changed()
        }
    }

    private func showFileError(_ error: Error, at field: String) {
        guard (error as NSError).code != NSUserCancelledError else { return }
        feedback.errorField = field
        feedback.errorMessage = error.localizedDescription
    }
}
