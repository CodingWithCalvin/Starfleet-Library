import SwiftUI

private extension JSON {
    var copyID: String { self["id"].text }
}

struct CatalogBookScreen: View {
    @EnvironmentObject private var session: LibrarySession
    let id: String
    var edition: JSON = .null
    var group: [ShelfRow] = []

    var body: some View {
        if session.isAdmin {
            CurationContent(path: "/api/admin/definitions/" + id) { response in
                let book = Self.managedEdition(response)
                EditionScreen(edition: book, group: group, catalog: true, knownWithdrawn: book["withdrawn"].flag, management: response)
            }
        } else if !edition.isNull && edition["withdrawn"].isNull {
            EditionScreen(edition: edition, group: group, catalog: true)
        } else {
            CurationContent(path: "/api/catalog/" + id) { published in
                EditionScreen(edition: published, catalog: true)
            }
        }
    }

    static func managedEdition(_ response: JSON) -> JSON {
        let definition = response["definition"]
        let proposals = response["proposals"].items
        let pending = proposals.first { $0["state"] == .number(0) && $0["baseVersion"] == definition["version"] }
        var metadata = CurationLabels.unpack(definition["approvedMetadata"])
        if metadata.isNull {
            metadata = CurationLabels.unpack((pending ?? proposals.first)?["metadata"] ?? .null)
        }
        if metadata.isNull { metadata = .object(["title": definition["title"], "isbn": definition["isbn13"]]) }
        return .object(["id": definition["id"], "workId": definition["workId"], "version": definition["version"],
                        "withdrawn": definition["withdrawn"], "metadata": metadata, "linkedEditionCount": response["linkedEditionCount"],
                        "pendingProposalId": pending?["id"] ?? .null])
    }
}

struct EditionScreen: View {
    let edition: JSON
    var group: [ShelfRow] = []
    var shared = false
    var catalog = false
    var knownWithdrawn = false
    var selectedCopy: JSON = .null
    let management: JSON

    @EnvironmentObject private var session: LibrarySession
    @State private var copies = [JSON]()
    @State private var withdrawn = false
    @State private var error = ""
    @State private var loadError = ""
    @State private var message = ""
    @State private var busy = false
    @State private var addIDs = [Int: String]()
    @State private var browsingAuthor: CatalogAuthor?
    init(edition: JSON, group: [ShelfRow] = [], shared: Bool = false, catalog: Bool = false, knownWithdrawn: Bool = false, selectedCopy: JSON = .null, management: JSON = .null) {
        self.edition = edition
        self.group = group
        self.shared = shared
        self.catalog = catalog
        self.knownWithdrawn = knownWithdrawn
        self.selectedCopy = selectedCopy
        self.management = management
    }

    private var id: String { edition["id"].text }
    private var m: JSON { edition["metadata"] }
    private var unpublished: Bool { !management.isNull && edition["version"].int == 0 }
    private var signed: Bool { session.isSignedIn && !shared }
    private var unique: [JSON] {
        var seen = Set<String>()
        return group.map(\.edition).filter { seen.insert($0["id"].text).inserted }
    }

    var body: some View {
        List {
            Section {
                HStack(alignment: .top, spacing: 16) {
                    CoverImage(assetID: m["coverAssetId"].text, title: m["title"].text).frame(width: 94)
                    VStack(alignment: .leading, spacing: 6) {
                        Text(m["title"].text).font(.title2.bold())
                        EditionAuthorByline(metadata: m) { browsingAuthor = $0 }
                        Text(CurationLabels.choice(CurationLabels.formats, m["format"])).font(.caption.bold())
                    }
                    Spacer(minLength: 0)
                }
                if catalog, let label = edition.linkedEditionLabel {
                    NavigationLink {
                        LinkedEditionsScreen(editionID: id) { linked in CatalogBookScreen(id: linked["id"].text, edition: linked) }
                    } label: { Label(label, systemImage: "link") }
                }
                let row = ShelfRow(edition: edition)
                fact("Series", ShelfText.label(CurationLabels.series, row.series))
                fact("Series number", m["bookNumber"].text)
                fact("Story / arc", row.arcLabel)
                if !m["publicationType"].isNull { fact("Publication type", ShelfText.label(CurationLabels.types, m["publicationType"].int)) }
                else if m["kind"].int == 1 { fact("Type", "Comic") }
                fact("ISBN", m["isbn"].text)
                fact("Publisher identifier", m["publisherIdentifier"].text)
                fact("Publisher", m["publisher"].text)
                fact("Publication year", m["publicationYear"].text)
                fact("Edition", m["edition"].text)
                if m["pageCount"].int > 0 { fact("Pages", String(m["pageCount"].int)) }
                if let url = URL(string: m["officialSourceUrl"].text), url.scheme == "https" { Link("Publisher or license-holder page", destination: url) }
                fact("Source note", m["eligibilityNotes"].text)
                if edition["version"].int > 0 { fact("Approved revision", String(edition["version"].int)) }
            }
            if session.isAdmin && !management.isNull {
                CatalogManagementSections(response: management, edition: edition)
            }
            if knownWithdrawn || withdrawn {
                Section { Label("This definition has been withdrawn. Existing copies are still in your library.", systemImage: "info.circle") }
            }
            if shared {
                Section("Editions in this collection") {
                    ForEach(unique.isEmpty ? [edition] : unique, id: \.self) { e in
                        let book = e["metadata"]
                        VStack(alignment: .leading) {
                            Text("\(ShelfText.label(CurationLabels.formats, book["format"].int)) ×\(max(1, e["count"].int))")
                            Text([book["publisher"].text, book["publicationYear"].text, book["isbn"].text].filter { !$0.isEmpty }.joined(separator: " · ")).font(.caption)
                        }
                    }
                }
            } else if !unpublished {
                if unique.count > 1 && (!catalog || edition.linkedEditionLabel == nil) {
                    Section("Other editions") {
                        ForEach(unique.filter { $0["id"].text != id }, id: \.self) { e in
                            NavigationLink {
                                if catalog { CatalogBookScreen(id: e["id"].text, edition: e) }
                                else { EditionScreen(edition: e) }
                            } label: {
                                Text([ShelfText.label(CurationLabels.formats, e["metadata"]["format"].int), e["metadata"]["isbn"].text].filter { !$0.isEmpty }.joined(separator: " · "))
                            }
                        }
                    }
                }
                if signed { memberActions }
                else {
                    NavigationLink("Sign In To Add This Book") { AccountScreen() }
                    NavigationLink("Definition History") { HistoryScreen(editionID: id) }
                }
            }
        }
        .navigationTitle("Book Details").navigationBarTitleDisplayMode(.inline)
        .navigationDestination(item: $browsingAuthor) { author in LibraryScreen(kind: .catalog, author: author) }
        .task(id: "\(id)|\(session.member["id"].text)|\(session.generation)") { await loadCopies() }
    }

    @ViewBuilder private var memberActions: some View {
        if !knownWithdrawn && !withdrawn {
            Section("My library") {
                Button { Task { await add(0) } } label: { Label("Add owned copy", systemImage: "plus.circle") }
                Button { Task { await add(1) } } label: { Label("Add to wishlist", systemImage: "bookmark") }
                if busy { ProgressView() }
                if !message.isEmpty { Text(message).font(.footnote).foregroundStyle(.secondary) }
                if !error.isEmpty { CurationNotice(message: error) }
            }.disabled(busy)
        }
        if !loadError.isEmpty {
            Section {
                CurationNotice(message: loadError)
                Button("Reload your copies") { Task { await loadCopies() } }
            }
        }
        if !copies.isEmpty {
            Section("Your copies") {
                ForEach(copies, id: \.copyID) { copy in
                    NavigationLink {
                        ShelfCopyEditor(copy: copy, title: m["title"].text, format: m["format"], onSaved: updateCopy)
                    } label: {
                        VStack(alignment: .leading, spacing: 3) {
                            let state = copy["ownership"].int == 1 ? "Wishlist" : ShelfText.label(ShelfText.reading, copy["readingStatus"].int)
                            let condition = CopyCondition.saved(on: copy, format: m["format"])
                            Text([state, condition?.label].compactMap { $0 }.joined(separator: " · "))
                            if !copy["notes"].text.isEmpty { Text(copy["notes"].text).font(.caption).foregroundStyle(.secondary).lineLimit(2) }
                        }
                    }
                    .accessibilityIdentifier("copy-\(copy.copyID)")
                }
            }
        }
        Section("Community catalog") {
            if !knownWithdrawn && !withdrawn {
                NavigationLink("Propose A Correction") { DefinitionEditor(edition: edition) }
                NavigationLink("Submit Another Format") { DefinitionEditor(related: edition) }
                NavigationLink("Link Editions") { EditionLinkScreen(edition: edition) }
                NavigationLink("Choose Featured Cover") { FeaturedCoverScreen(edition: edition) }
            }
            NavigationLink("Definition History") { HistoryScreen(editionID: id) }
            NavigationLink("Report A Problem") { ReportScreen(subjectID: id, isProposal: false) }
        }
    }

    @ViewBuilder private func fact(_ label: String, _ value: String) -> some View {
        if !value.isEmpty { LabeledContent(label) { Text(value).textSelection(.enabled) } }
    }

    @MainActor private func add(_ ownership: Int) async {
        guard !busy else { return }
        busy = true; error = ""; message = ""
        defer { busy = false }
        let copyID = addIDs[ownership] ?? UUID().uuidString
        addIDs[ownership] = copyID
        let copy: JSON = .object(["id": .string(copyID), "editionId": .string(id), "revision": .number(0),
            "ownership": .number(Double(ownership)), "readingStatus": .number(0), "currentPage": .number(0),
            "rating": .number(0), "notes": .string(""), "addedAt": .string(Date().ISO8601Format()), "deleted": .bool(false)])
        do {
            _ = try await session.post("/api/collection", copy)
            addIDs[ownership] = nil
            message = ownership == 0 ? "Added an owned copy." : "Added to your wishlist."
            session.changed()
        } catch { self.error = error.localizedDescription }
    }

    private func updateCopy(_ saved: JSON) {
        guard let index = copies.firstIndex(where: { $0.copyID == saved.copyID }) else { return }
        if saved["deleted"].flag { copies.remove(at: index) }
        else { copies[index] = saved }
    }

    @MainActor private func loadCopies() async {
        guard signed && !unpublished else { copies = []; return }
        do {
            let data = try await session.get("/api/collection")
            try Task.checkCancellation()
            withdrawn = data["withdrawn"].items.contains(.string(id))
            let mine = data["copies"].items.filter { !$0["deleted"].flag && $0["editionId"].text == id }
            copies = mine.sorted {
                if $0["id"] == selectedCopy["id"] { return $1["id"] != selectedCopy["id"] }
                if $1["id"] == selectedCopy["id"] { return false }
                return $0["addedAt"].text < $1["addedAt"].text
            }
            loadError = ""
        } catch { if !Task.isCancelled { loadError = error.localizedDescription } }
    }
}

struct ShelfCopyEditor: View {
    let copy: JSON
    let title: String
    let format: JSON
    let onSaved: (JSON) -> Void
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    @State private var ownership: Int
    @State private var condition: CopyCondition?
    @State private var reading: Int
    @State private var page: String
    @State private var rating: Int
    @State private var notes: String
    @State private var confirmDelete = false
    @State private var busy = false
    @State private var error = ""
    @State private var errorField = ""

    init(copy: JSON, title: String, format: JSON, onSaved: @escaping (JSON) -> Void) {
        self.copy = copy; self.title = title; self.format = format
        self.onSaved = onSaved
        _ownership = State(initialValue: copy["ownership"].int)
        _condition = State(initialValue: CopyCondition.saved(on: copy, format: format))
        _reading = State(initialValue: copy["readingStatus"].int)
        _page = State(initialValue: String(copy["currentPage"].int))
        _rating = State(initialValue: copy["rating"].int)
        _notes = State(initialValue: copy["notes"].text)
    }
    private var canGrade: Bool { CopyCondition.applies(to: format, ownership: .number(Double(ownership))) }

    var body: some View {
        Form {
            Section(title) {
                ShelfPicker(title: "Shelf", choices: ["Owned","Wishlist"], selection: $ownership, any: false)
                if canGrade {
                    Picker("Condition", selection: $condition) {
                        Text("Not graded").tag(nil as CopyCondition?)
                        ForEach(CopyCondition.allCases.sorted { $0.label < $1.label }, id: \.self) { grade in
                            Text(grade.label).tag(Optional(grade))
                        }
                    }
                    .pickerStyle(.menu)
                    .accessibilityIdentifier("copy-condition")
                    if errorField == "condition" { CurationNotice(message: error) }
                }
                ShelfPicker(title: "Reading status", choices: ShelfText.reading, selection: $reading, any: false)
                TextField("Current page", text: $page).keyboardType(.numberPad)
                if errorField == "currentPage" { CurationNotice(message: error) }
                Picker("Rating", selection: $rating) {
                    Text("Unrated").tag(0)
                    ForEach(1...5, id: \.self) { Text("\($0) \($0 == 1 ? "star" : "stars")").tag($0) }
                }
                TextField("Notes", text: $notes, axis: .vertical).lineLimit(3...10)
                if errorField == "notes" { CurationNotice(message: error) }
            }
            Section {
                Button("Save changes") { Task { await save(deleting: false) } }
                if errorField != "currentPage" && errorField != "notes" && errorField != "condition" { CurationNotice(message: error) }
            }
            Section {
                Button("Remove this copy", role: .destructive) { confirmDelete = true }
            }
        }
        .disabled(busy)
        .navigationTitle("Edit Copy")
        .onChange(of: ownership) { _, _ in
            if !canGrade { condition = nil }
            if errorField == "condition" { error = "" }
        }
        .onChange(of: condition) { _, _ in if errorField == "condition" { error = "" } }
        .onChange(of: page) { _, _ in if errorField == "currentPage" { error = "" } }
        .onChange(of: notes) { _, _ in if errorField == "notes" { error = "" } }
        .alert("Remove this copy?", isPresented: $confirmDelete) {
            Button("Remove copy", role: .destructive) { Task { await save(deleting: true) } }
            Button("Cancel", role: .cancel) { }
        } message: { Text("Only this copy and its personal notes will be removed from your library.") }
    }
    @MainActor private func save(deleting: Bool) async {
        guard !busy else { return }
        error = ""; errorField = ""
        var fields = copy.fields
        if deleting { fields["deleted"] = .bool(true) }
        else {
            guard let current = Int(page), current >= 0 else { errorField = "currentPage"; error = "Enter a nonnegative page number."; return }
            guard notes.utf16.count <= 20000 else { errorField = "notes"; error = "Use 20,000 characters or fewer."; return }
            fields["ownership"] = .number(Double(ownership))
            if canGrade, let condition {
                fields["condition"] = .number(Double(condition.rawValue))
            } else {
                fields["condition"] = .null
            }
            fields["readingStatus"] = .number(Double(reading))
            fields["currentPage"] = .number(Double(current))
            fields["rating"] = .number(Double(rating))
            fields["notes"] = .string(notes)
            fields["finishedAt"] = reading == 2 ? (copy["finishedAt"].isNull ? .string(Date().ISO8601Format()) : copy["finishedAt"]) : .null
        }
        busy = true
        defer { busy = false }
        do {
            let saved = try await session.post("/api/collection", .object(fields))
            dismiss()
            onSaved(saved)
            session.changed()
        } catch {
            errorField = (error as? APIError)?.field ?? ""
            self.error = error.localizedDescription
        }
    }
}
