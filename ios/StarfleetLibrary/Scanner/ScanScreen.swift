import SwiftUI

private extension JSON {
    var scanEditionID: String { self["edition"]["id"].text }
}

struct ScanScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @State private var entry = ""
    @State private var capturedCode: ScanCode?
    @State private var showCamera = false
    @State private var answer: JSON?
    @State private var related: JSON?
    @State private var pending = false
    @State private var issue = ""
    @State private var otherIssue = ""
    @State private var checkingOthers = false
    @State private var revision = UUID()

    var body: some View {
        Form {
            Section {
                Button { showCamera = true } label: { Label("Scan with camera", systemImage: "barcode.viewfinder") }
                TextField("ISBN or retail barcode", text: Binding(get: { entry }, set: { entry = $0; capturedCode = nil; reset() }))
                    .textInputAutocapitalization(.characters).autocorrectionDisabled().keyboardType(.asciiCapable)
                    .onSubmit { Task { await check() } }
                if !issue.isEmpty { Text(issue).foregroundStyle(.red) }
                Button("Check code") { Task { await check() } }.disabled(pending)
                if pending { ProgressView() }
            } footer: { Text("For a comic, you can enter its UPC followed by + and the small issue barcode.") }
            if let answer {
                let matches = answer["matches"].items
                Section(matches.isEmpty ? "No approved edition found" : (answer["kind"].text == "retail" ? "Check the issue and edition" : "Edition found")) {
                    ForEach(matches, id: \.scanEditionID) { match in
                        shelfRow(match)
                        ForEach(match["related"].items, id: \.scanEditionID) { shelfRow($0) }
                    }
                    if matches.isEmpty {
                        Text(answer["kind"].text == "retail" ? "This retail code has no approved match. Look inside for an ISBN or search the catalog by title." : "Search by title or check another edition.")
                        if session.isSignedIn {
                            NavigationLink("Submit this edition") { DefinitionEditor(scannedCode: capturedCode ?? ScanCode(raw: entry)) }
                            if answer["kind"].text == "isbn" {
                                Button("Check other editions") { Task { await checkOthers() } }.disabled(checkingOthers)
                            }
                        }
                    }
                    NavigationLink("Search catalog by title") { LibraryScreen(kind: .catalog) }
                    if !session.isSignedIn { NavigationLink("Sign in to check your copies") { AccountScreen() } }
                }
            }
            if !otherIssue.isEmpty { Text(otherIssue).foregroundStyle(.red) }
            if let related {
                Section("Possible matches in your library") {
                    Text([related["title"].text, related["authors"].text].filter { !$0.isEmpty }.joined(separator: " · "))
                    ForEach(related["related"].items, id: \.scanEditionID) { shelfRow($0) }
                    if related["related"].items.isEmpty { Text("No copies matched these details.") }
                }
            }
        }
        .navigationTitle("Scan a book")
        .sheet(isPresented: $showCamera) {
            LookupScanner { code in
                entry = code.display
                capturedCode = code
                Task { await check() }
            }
        }
        .onChange(of: session.generation) { _, _ in
            if !entry.isEmpty { Task { await check(refreshing: true) } }
        }
    }

    private func shelfRow(_ item: JSON) -> some View {
        let edition = item["edition"]
        let metadata = edition["metadata"]
        return NavigationLink {
            CatalogBookScreen(id: edition["id"].text, edition: edition)
        } label: {
            VStack(alignment: .leading, spacing: 4) {
                Text(metadata["title"].text).font(.headline)
                Text(metadata["authors"].text).font(.subheadline).foregroundStyle(.secondary)
                Text([ShelfText.label(CurationLabels.formats, metadata["format"].int), metadata["isbn"].text,
                      metadata["publisherIdentifier"].text].filter { !$0.isEmpty }.joined(separator: " · "))
                    .font(.caption).foregroundStyle(.secondary)
                if session.isSignedIn {
                    Text("Owned \(item["owned"].int) · Wishlist \(item["wishlist"].int)").font(.caption)
                }
            }
        }
    }

    private func reset() {
        revision = UUID()
        issue = ""; otherIssue = ""; answer = nil; related = nil; pending = false; checkingOthers = false
    }
    private func check(refreshing: Bool = false) async {
        if refreshing {
            // Retain the navigation links while refreshing the counts for the same scan.
            revision = UUID()
            checkingOthers = false
            issue = ""
        } else {
            reset()
        }
        let code = capturedCode ?? ScanCode(raw: entry)
        guard !code.value.isEmpty else { issue = "Enter an ISBN or retail barcode."; return }
        let request = revision
        pending = true
        defer { if revision == request { pending = false } }
        do {
            let result = try await session.get("/api/scan", query: code.query)
            guard revision == request else { return }
            answer = result
            if refreshing && related != nil {
                if result["matches"].items.isEmpty { await checkOthers() }
                else { related = nil }
            }
        } catch { if revision == request { issue = error.localizedDescription } }
    }
    private func checkOthers() async {
        let request = revision
        checkingOthers = true; otherIssue = ""
        defer { if revision == request { checkingOthers = false } }
        do {
            let result = try await session.get("/api/scan/other-editions", query: ["code": ScanCode(raw: entry).value])
            if revision == request { related = result }
        } catch { if revision == request { otherIssue = error.localizedDescription } }
    }
}
