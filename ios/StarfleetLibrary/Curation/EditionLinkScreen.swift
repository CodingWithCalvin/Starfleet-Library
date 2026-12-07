import SwiftUI

struct EditionLinkSelection {
    let source: JSON
    var target: JSON?

    func accepts(_ candidate: JSON) -> Bool {
        !candidate["id"].text.isEmpty && candidate["id"] != source["id"] &&
        !candidate["workId"].text.isEmpty && candidate["workId"] != source["workId"] &&
        candidate["version"].int > 0 && candidate["metadata"]["kind"] == source["metadata"]["kind"]
    }

    var submission: JSON? {
        guard !source["id"].text.isEmpty, !source["workId"].text.isEmpty, source["version"].int > 0,
              let target, accepts(target) else { return nil }
        return .object(["baseVersion": source["version"], "targetEditionId": target["id"], "targetVersion": target["version"]])
    }
}

struct EditionLinkFacts: View {
    let metadata: JSON

    var body: some View {
        Text(metadata["title"].text).font(.headline)
        ForEach(["authors", "series", "format", "isbn"], id: \.self) { field in
            let value = CurationLabels.display(field, metadata[field])
            LabeledContent(CurationLabels.labels[field] ?? field, value: value.isEmpty ? "Unspecified" : value)
        }
        if !metadata["publisherIdentifier"].text.isEmpty {
            LabeledContent("Publisher / issue identifier", value: metadata["publisherIdentifier"].text)
        }
    }
}

struct EditionLinkScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @State private var selection: EditionLinkSelection
    @State private var query: String
    @State private var results: [JSON] = []
    @State private var offset = 0
    @State private var total: Int?
    @State private var busy = false
    @State private var searchError = ""
    @State private var submitError = ""
    @State private var proposalID: String?

    init(edition: JSON) {
        _selection = State(initialValue: EditionLinkSelection(source: edition))
        _query = State(initialValue: edition["metadata"]["title"].text)
    }

    var body: some View {
        if let proposalID {
            ProposalScreen(id: proposalID)
        } else {
            Form {
                Section("Edition to move") { EditionLinkFacts(metadata: selection.source["metadata"]) }
                Section {
                    TextField("Title or ISBN", text: $query).submitLabel(.search)
                        .onSubmit { Task { await search() } }
                    Button("Find editions") { Task { await search() } }
                        .disabled(query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    CurationNotice(message: searchError)
                    ForEach(results, id: \.recordID) { candidate in
                        Button {
                            selection.target = candidate
                            submitError = ""
                        } label: {
                            HStack {
                                VStack(alignment: .leading, spacing: 4) {
                                    let m = candidate["metadata"]
                                    Text(m["title"].text).font(.headline)
                                    Text([m["authors"].text, CurationLabels.display("format", m["format"]),
                                          m["isbn"].text.isEmpty ? m["publisherIdentifier"].text : m["isbn"].text]
                                        .filter { !$0.isEmpty }.joined(separator: " · ")).font(.caption)
                                }
                                Spacer()
                                if selection.target?["id"] == candidate["id"] { Image(systemName: "checkmark") }
                            }
                        }
                        .accessibilityAddTraits(selection.target?["id"] == candidate["id"] ? .isSelected : [])
                    }
                    if let total {
                        if offset < total { Button("More results") { Task { await search(more: true) } } }
                        else if results.isEmpty { Text("No matching editions in a different work.").foregroundStyle(.secondary) }
                    }
                } header: { Text("Find the other edition") }
                if let target = selection.target {
                    Section("Edition whose work this will join") { EditionLinkFacts(metadata: target["metadata"]) }
                    Section {
                        Button("Propose edition link") { Task { await submit() } }
                        CurationNotice(message: submitError)
                    } footer: { Text("Approval groups these editions as one work. Each edition keeps its ISBN and copies.") }
                }
                if busy { ProgressView() }
            }
            .navigationTitle("Link editions")
            .disabled(busy)
            .onChange(of: query) { _, _ in
                results = []; offset = 0; total = nil; selection.target = nil
                searchError = ""; submitError = ""
            }
        }
    }

    private func search(more: Bool = false) async {
        let term = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !busy, !term.isEmpty else { return }
        busy = true; searchError = ""
        defer { busy = false }
        if !more { results = []; offset = 0; total = nil; selection.target = nil; submitError = "" }
        do {
            let page = try await session.get("/api/catalog", query: ["q": term, "skip": String(offset)])
            let editions = page["editions"].items
            results += editions.filter(selection.accepts)
            offset += editions.count
            total = editions.isEmpty ? offset : page["total"].int
        } catch { searchError = error.localizedDescription }
    }

    private func submit() async {
        guard !busy, let payload = selection.submission else { return }
        busy = true; submitError = ""
        defer { busy = false }
        do {
            let proposal = try await session.post("/api/catalog/\(selection.source["id"].text)/link-proposals", payload)
            guard !proposal["id"].text.isEmpty else { throw URLError(.cannotParseResponse) }
            proposalID = proposal["id"].text
            session.changed()
        } catch { submitError = error.localizedDescription }
    }
}
