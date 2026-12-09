import SwiftUI

struct CatalogAuthor: Identifiable, Hashable {
    let id: String
    let name: String

    init(id: String, name: String) {
        self.id = id.lowercased()
        self.name = name
    }

    init(_ json: JSON) throws {
        guard UUID(uuidString: json["id"].text) != nil, !json["name"].text.isEmpty else { throw URLError(.cannotParseResponse) }
        self.init(id: json["id"].text, name: json["name"].text)
    }

    // Match directory identity without collapsing accents or meaningful punctuation.
    static func nameKey(_ text: String) -> String {
        text.precomposedStringWithCanonicalMapping.replacingOccurrences(of: "’", with: "'")
            .replacingOccurrences(of: #"(?<![\p{L}\p{N}])(\p{L})\."#, with: "$1 ", options: .regularExpression)
            .components(separatedBy: .whitespacesAndNewlines).filter { !$0.isEmpty }.joined(separator: " ")
            .uppercased(with: Locale(identifier: "en_US_POSIX"))
    }

    static func orderedIDs(_ metadata: JSON) -> [String]? {
        guard case let .array(items) = metadata["authorIds"] else { return nil }
        return items.map { $0.text.lowercased() }
    }

    static func directory(_ response: JSON) throws -> [Self] {
        guard case let .array(items) = response["authors"] else { throw URLError(.cannotParseResponse) }
        return try items.map { try Self($0) }.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }
}

struct AuthorSelectionSheet: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    let credit: String
    let requireCredit: Bool
    let save: ([CatalogAuthor]) -> Void
    @State private var ids: [String]
    @State private var directory: [CatalogAuthor]?
    @State private var query = ""
    @State private var error = ""
    @State private var creating = false

    init(ids: [String], credit: String, requireCredit: Bool, save: @escaping ([CatalogAuthor]) -> Void) {
        _ids = State(initialValue: ids)
        self.credit = credit
        self.requireCredit = requireCredit
        self.save = save
    }

    private var entered: String { query.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var key: String { ShelfText.searchable(entered) }
    private var selected: [CatalogAuthor] { ids.compactMap { id in directory?.first { $0.id == id } } }

    var body: some View {
        NavigationStack {
            List {
                if !credit.isEmpty {
                    Section("Credit on the edition") { Text(credit) }
                }
                if let directory {
                    if !ids.isEmpty {
                        Section("Selected authors in credit order") {
                            ForEach(ids, id: \.self) { id in
                                let name = directory.first { $0.id == id }?.name ?? "Author unavailable"
                                HStack {
                                    Text(name)
                                    Spacer()
                                    Menu {
                                        Button("Move earlier") { move(id, by: -1) }.disabled(id == ids.first)
                                        Button("Move later") { move(id, by: 1) }.disabled(id == ids.last)
                                        Button("Remove", role: .destructive) { ids.removeAll { $0 == id } }
                                    } label: { Image(systemName: "ellipsis.circle") }
                                    .accessibilityLabel("Options for " + name)
                                }
                            }
                        }
                    }
                    Section("Author directory") {
                        TextField("Find an author by name", text: $query)
                            .textInputAutocapitalization(.words)
                            .autocorrectionDisabled()
                        let matches = directory.filter { key.isEmpty || ShelfText.searchable($0.name).contains(key) }
                        if matches.isEmpty { Text("No matching authors.").foregroundStyle(.secondary) }
                        ForEach(matches) { author in
                            Button {
                                if !ids.contains(author.id) { ids.append(author.id) }
                                query = ""
                            } label: {
                                HStack {
                                    Text(author.name)
                                    Spacer()
                                    if ids.contains(author.id) { Image(systemName: "checkmark") }
                                }
                            }.disabled(ids.contains(author.id) || creating)
                        }
                        if !key.isEmpty && !matches.contains(where: { CatalogAuthor.nameKey($0.name) == CatalogAuthor.nameKey(entered) }) {
                            if entered.utf16.count <= 200 {
                                Button("Create and select “\(entered)”") { Task { await create(name: entered) } }.disabled(creating)
                            } else { Text("Use a name of 200 characters or fewer.").foregroundStyle(.secondary) }
                        }
                    }
                } else if error.isEmpty {
                    ProgressView("Loading authors")
                }
                if !error.isEmpty {
                    Section {
                        CurationNotice(message: error)
                        if directory == nil { Button("Retry") { Task { await load() } } }
                    }
                }
            }
            .navigationTitle("Choose Authors")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() }.disabled(creating) }
                ToolbarItem(placement: .confirmationAction) {
                    Button(selected.isEmpty && !credit.isEmpty ? "Clear credit" : "Use authors") {
                        save(selected)
                        dismiss()
                    }.disabled(directory == nil || creating || selected.count != ids.count || (requireCredit && ids.isEmpty))
                }
            }
            .interactiveDismissDisabled(creating)
            .task { await load() }
        }
    }

    private func move(_ id: String, by offset: Int) {
        guard let position = ids.firstIndex(of: id), ids.indices.contains(position + offset) else { return }
        ids.swapAt(position, position + offset)
    }

    private func load() async {
        error = ""
        do {
            directory = try await session.catalogAuthors()
        } catch {
            if !Task.isCancelled { self.error = error.localizedDescription }
        }
    }

    private func create(name: String) async {
        guard !creating else { return }
        creating = true
        error = ""
        defer { creating = false }
        do {
            let response = try await session.post("/api/catalog/authors", .object(["name": .string(name)]))
            let author = try CatalogAuthor(response)
            if directory?.contains(where: { $0.id == author.id }) == false {
                directory?.append(author)
                directory?.sort { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
            }
            if !ids.contains(author.id) { ids.append(author.id) }
            query = ""
        } catch { self.error = error.localizedDescription }
    }
}

// Browsing uses the same author IDs as the picker, independent of the printed byline.
struct ShelfAuthorChoices: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    @Binding var selection: CatalogAuthor?
    let available: Set<String>
    @State private var authors: [CatalogAuthor]?
    @State private var query = ""
    @State private var error = ""

    var body: some View {
        List {
            Button("All authors") { selection = nil; dismiss() }
            if let authors {
                let key = ShelfText.searchable(query)
                let matches = authors.filter { available.contains($0.id) && (key.isEmpty || ShelfText.searchable($0.name).contains(key)) }
                ForEach(matches) { author in
                    Button {
                        selection = author
                        dismiss()
                    } label: {
                        HStack {
                            Text(author.name)
                            Spacer()
                            if selection?.id == author.id { Image(systemName: "checkmark") }
                        }
                    }
                }
                if matches.isEmpty { Text("No matching authors.").foregroundStyle(.secondary) }
            } else if !error.isEmpty {
                CurationNotice(message: error)
                Button("Retry") { Task { await load() } }
            } else { ProgressView("Loading authors") }
        }
        .navigationTitle("Filter by Author")
        .searchable(text: $query, prompt: "Find an author")
        .task { await load() }
    }

    private func load() async {
        error = ""
        do { authors = try await session.catalogAuthors() }
        catch { if !Task.isCancelled { self.error = error.localizedDescription } }
    }
}

struct EditionAuthorByline: View {
    @EnvironmentObject private var session: LibrarySession
    let metadata: JSON
    @State private var authors: [CatalogAuthor] = []
    let browse: (CatalogAuthor) -> Void

    private var ids: [String] { CatalogAuthor.orderedIDs(metadata) ?? [] }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            let credit = metadata["authors"].text
            if !credit.isEmpty && credit != authors.map(\.name).joined(separator: ", ") { Text(credit).foregroundStyle(.secondary) }
            ForEach(authors) { author in
                Button(author.name) { browse(author) }
                    .buttonStyle(.borderless)
                    .accessibilityHint("Browse this author's books")
            }
        }
        .task(id: ids) {
            authors = []
            guard !ids.isEmpty else { return }
            do {
                let linked = try await session.linkedAuthors(ids)
                try Task.checkCancellation()
                authors = linked
            } catch { /* The edition's printed credit remains available. */ }
        }
    }
}
