import SwiftUI
import PhotosUI
import ImageIO
import UniformTypeIdentifiers

struct DefinitionEditor: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    @State private var draft: DefinitionDraft
    @FocusState private var focusedField: String?
    let scannedCode: ScanCode?
    @State private var showingScanner = false
    @State private var authorPickerCredit: String?
    @State private var choosingPublisher = false
    @State private var loadingPublishers = false
    @State private var referenceError = ""
    @State private var publisherLoadError = ""
    @State private var choosingUploadSource = false
    @State private var photoPicker = false
    @State private var filePicker = false
    @State private var photo: PhotosPickerItem?
    @State private var titleQuery: String
    @State private var authorQuery: String
    @State private var workQuery: String
    @State private var searchResults: [JSON] = []
    @State private var works: [JSON]
    @State private var fieldErrors: [String: (value: String, message: String)] = [:]
    @State private var status = ""
    @State private var titleStatus = ""
    @State private var workStatus = ""
    @State private var coverError: (field: String, message: String, context: CoverSearchContext)?
    @State private var coverCaption = ""
    @State private var coverActivity = ""
    @State private var coverSearch: Task<Void, Never>?
    @State private var coverChoices: ISBNCoverChoices?
    @State private var showSelectedCover = false
    @State private var busy = false
    @State private var loading = ""
    @State private var lookupRevision = 0
    @State private var scrollRequest = 0
    @State private var scrollField = ""
    @State private var knownEditions: [JSON] = []
    @State private var matchedRetailCode: ScanCode?
    @State private var scannedOnEntry = false

    init(edition: JSON? = nil, scannedCode: ScanCode? = nil, related: JSON? = nil, proposal: JSON? = nil, validationRow: JSON? = nil) {
        self.scannedCode = scannedCode
        let initial = DefinitionDraft(edition: edition, proposal: proposal, related: related, row: validationRow, reference: .empty)
        _draft = State(initialValue: initial)
        _workQuery = State(initialValue: initial["title"])
        _titleQuery = State(initialValue: initial["title"])
        _authorQuery = State(initialValue: initial["authors"])
        _works = State(initialValue: related.map { [$0] } ?? [])
    }

    var body: some View {
        ScrollViewReader { proxy in
            Form {
                findSection
                if draft.lookupCandidate != nil { lookupSuggestionsSection }
                metadataSection
                if !draft.locked { relatedSection }
                coverSection
                Section("Publication source") {
                    field("officialSourceUrl", keyboard: .URL)
                    field("eligibilityNotes", multiline: true)
                }
                Section {
                    Button("Submit for review") { Task { await submit() } }.disabled(busy)
                    if loading == "submit" { ProgressView() }
                    errorLine("submit")
                } footer: {
                    Text("Three other members or an administrator can approve this definition.")
                }.id("submit")
            }
            .onChange(of: scrollRequest) { _, _ in
                withAnimation { proxy.scrollTo(scrollField, anchor: .center) }
            }
        }
        .navigationTitle(draft.locked ? "Revise Definition" : "Submit A Book")
        .navigationBarTitleDisplayMode(.inline)
        .onReceive(session.$references) { draft.reference = $0 }
        .task { await loadPublishers() }
        .task { await refreshDirectory() }
        .sheet(isPresented: Binding(get: { authorPickerCredit != nil }, set: { if !$0 { authorPickerCredit = nil } })) {
            AuthorSelectionSheet(ids: draft.authorIDs ?? [], credit: authorPickerCredit ?? draft["authors"],
                                 requireCredit: draft.readOnly("authors") && !draft["authors"].isEmpty) { authors in
                draft.selectAuthors(authors)
                fieldErrors.removeValue(forKey: "authors")
            }
        }
        .sheet(isPresented: $choosingPublisher) {
            PublisherSelectionSheet(value: binding("publisher"), directory: draft.publishers,
                                    loadError: publisherLoadError, retry: loadPublishers)
        }
        .onChange(of: coverSearchContext) { _, _ in
            endCoverLookup()
            clearChangedCoverError()
        }
        .onDisappear {
            if coverSearch != nil { endCoverLookup() }
        }
        .sheet(item: $coverChoices, onDismiss: {
            if showSelectedCover {
                showSelectedCover = false
                scrollField = "selected-cover"
                scrollRequest += 1
            }
        }) { choices in
            ISBNCoverChooser(choices: choices, title: draft["title"], cancel: { coverChoices = nil }) { id in
                guard let asset = choices.choice(id, for: coverSearchContext) else { return }
                selectCover(asset)
                showSelectedCover = true
                coverChoices = nil
            }
        }
        .photosPicker(isPresented: $photoPicker, selection: $photo, matching: .images)
        .sheet(isPresented: $showingScanner) {
            LookupScanner { raw in
                showingScanner = false
                Task { await acceptScan(raw) }
            }
        }
        .sheet(isPresented: Binding(get: { !knownEditions.isEmpty }, set: { if !$0 { knownEditions = [] } })) {
            NavigationStack {
                Group {
                    if knownEditions.count == 1, let edition = knownEditions.first {
                        CatalogBookScreen(id: edition["id"].text, edition: edition)
                    } else {
                        List(knownEditions, id: \.recordID) { edition in
                            NavigationLink {
                                CatalogBookScreen(id: edition["id"].text, edition: edition)
                            } label: {
                                VStack(alignment: .leading) {
                                    Text(edition["metadata"]["title"].text)
                                    Text(edition["metadata"]["publisherIdentifier"].text).font(.caption)
                                }
                            }
                        }.navigationTitle("Matching Editions")
                    }
                }
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) { Button("Done") { knownEditions = [] } }
                    if let retail = matchedRetailCode {
                        ToolbarItem(placement: .bottomBar) {
                            Button("Use barcode for a different issue") {
                                draft.edit("publisherIdentifier", [retail.value, retail.supplement].compactMap { $0 }.joined(separator: " "))
                                knownEditions = []
                                matchedRetailCode = nil
                            }
                        }
                    }
                }
            }
        }
        .fileImporter(isPresented: $filePicker, allowedContentTypes: [.jpeg, .png, .webP]) { result in
            switch result {
            case .success(let url):
                Task { await run("coverAssetId") {
                    let data = try await Task.detached(priority: .userInitiated) {
                        let scoped = url.startAccessingSecurityScopedResource()
                        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
                        let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
                        guard size <= 5 * 1024 * 1024 else { throw CoverIssue.tooLarge }
                        return try Data(contentsOf: url)
                    }.value
                    try await uploadCover(data)
                } }
            case .failure(let error): setError("coverAssetId", error.localizedDescription)
            }
        }
        .onChange(of: photo) { _, item in
            guard let item else { return }
            Task { await run("coverAssetId") {
                defer { photo = nil }
                guard let data = try await item.loadTransferable(type: Data.self) else { throw CoverIssue.unreadable }
                try await uploadCover(data)
            } }
        }
        .task {
            if !scannedOnEntry, let scannedCode {
                scannedOnEntry = true
                await acceptScan(scannedCode)
            }
        }
    }

    private var findSection: some View {
        Section("Find an edition") {
            field("isbn", keyboard: .asciiCapable)
            Button("Look up ISBN") { Task { await lookupISBN() } }.disabled(busy)
            if !draft.readOnly("isbn") {
                Button("Scan barcode", systemImage: "barcode.viewfinder") { showingScanner = true }.disabled(busy)
            }
            if loading == "isbn" { ProgressView("Looking up ISBN") }
            if !status.isEmpty { Text(status).font(.footnote).foregroundStyle(.secondary) }
            if !draft.locked && !draft.readOnly("isbn") {
                DisclosureGroup("Search by title") {
                    TextField("Book title to search", text: $titleQuery)
                        .onChange(of: titleQuery) { _, _ in resetLookup(for: "title-query") }.id("title-query")
                    errorLine("title-query")
                    TextField("Author (optional)", text: $authorQuery)
                        .onChange(of: authorQuery) { _, _ in resetLookup(for: "author-query") }.id("author-query")
                    errorLine("author-query")
                    Button("Find editions") { Task { await lookupTitle() } }.disabled(busy)
                    if loading == "title-query" { ProgressView("Searching editions") }
                    if !titleStatus.isEmpty { Text(titleStatus).font(.footnote).foregroundStyle(.secondary) }
                    ForEach(Array(searchResults.enumerated()), id: \.offset) { _, result in
                        Button { Task { await choose(result) } } label: {
                            VStack(alignment: .leading) {
                                Text(result["title"].text)
                                Text([CurationLabels.display("authors", result["authors"]), CurationLabels.choice(CurationLabels.formats, result["suggestedFormat"]), result["publisher"].text, result["isbn"].text].filter { !$0.isEmpty }.joined(separator: " · "))
                                    .font(.caption).foregroundStyle(.secondary)
                            }
                        }.disabled(busy)
                    }
                }
            }
        }
    }

    private var lookupSuggestionsSection: some View {
        Section("ISBN lookup suggestions") {
            let suggestions = draft.lookupSuggestions
            if suggestions.isEmpty {
                Text("No differences from the current form.").foregroundStyle(.secondary)
            }
            ForEach(suggestions) { suggestion in
                VStack(alignment: .leading, spacing: 6) {
                    Text(suggestion.label).font(.headline)
                    LabeledContent("Current", value: suggestion.current)
                    LabeledContent("Lookup", value: suggestion.suggested)
                    Button("Use suggestion") {
                        if suggestion.id == "authors" {
                            authorPickerCredit = suggestion.value
                        } else {
                            draft.useSuggestion(suggestion)
                            fieldErrors.removeValue(forKey: suggestion.id)
                        }
                    }
                    .buttonStyle(.bordered)
                    .accessibilityLabel("Use suggestion for " + suggestion.label)
                }
            }
            Button("Dismiss suggestions") { draft.lookupCandidate = nil }
        }
    }

    private var metadataSection: some View {
        Section("Edition details") {
            field("title", multiline: true)
            DisclosureGroup("Catalog title convention") {
                Text("Use the title page or cover wording. Use a colon before a subtitle and a comma before a numbered volume. Put the series, story arc, and binding in their own fields. Keep issue and omnibus identifiers.")
                    .font(.footnote)
            }
            VStack(alignment: .leading, spacing: 4) {
                Button {
                    authorPickerCredit = draft["authors"]
                } label: {
                    LabeledContent("Authors", value: draft["authors"].isEmpty ? "Choose authors" : draft["authors"])
                }.accessibilityIdentifier("definition-authors")
                errorLine("authors")
            }.id("authors")
            picker("format", CurationLabels.formats)
            picker("publicationType", CurationLabels.types)
            classificationToggle("isYoungAdult")
            if draft.publicationType?.allowsRelaunch == true { classificationToggle("isRelaunch") }
            VStack(alignment: .leading) {
                Picker("Series", selection: binding("series")) {
                    if Int(draft["series"]).flatMap({ draft.reference.series(id: $0) }) == nil {
                        Text("Choose a series").tag(draft["series"])
                    }
                    ForEach(draft.reference.series) { series in Text(series.name).tag(String(series.id)) }
                }.accessibilityIdentifier("definition-series")
                if !referenceError.isEmpty {
                    CurationNotice(message: referenceError)
                    Button("Retry loading series and story arcs") { Task { await refreshDirectory() } }
                }
                errorLine("series")
            }.id("series")
            field("bookNumber")
            VStack(alignment: .leading) {
                Picker("Story / arc collection", selection: Binding(get: { draft.selectedStoryArc }, set: { binding("storyArcId").wrappedValue = $0 })) {
                    if draft.selectedStoryArc.isEmpty { Text("Choose a story arc").tag("") }
                    Text("No story arc").tag("none")
                    if let name = draft.unavailableStoryArcName {
                        Text("\(name) (outside selected series)").tag(draft.selectedStoryArc).disabled(true)
                    }
                    ForEach(draft.storyArcChoices, id: \.id) { arc in Text(arc.name).tag(arc.id) }
                }.accessibilityIdentifier("definition-story-arc")
                if let message = draft.arcSeriesIssue {
                    CurationNotice(message: message)
                } else {
                    errorLine("storyArcId")
                }
            }
            .onChange(of: draft["series"]) { fieldErrors.removeValue(forKey: "storyArcId") }
            .id("storyArcId")
            field("storyArcPart", label: "Part number (0 for omnibus)", keyboard: .numberPad)
            VStack(alignment: .leading, spacing: 5) {
                Button { choosingPublisher = true } label: {
                    let display = draft.publishers?.displayName(for: draft["publisher"]) ?? draft["publisher"]
                    LabeledContent("Publisher", value: display.isEmpty ? "Choose publisher" : display)
                }.accessibilityIdentifier("definition-publisher")
                if let directory = draft.publishers, !draft["publisher"].isEmpty, !directory.isApproved(draft["publisher"]) {
                    Text("This new publisher will be reviewed with the book definition.").font(.footnote).foregroundStyle(.secondary)
                }
                if !publisherLoadError.isEmpty { CurationNotice(message: publisherLoadError) }
                errorLine("publisher")
            }.id("publisher")
            field("publicationYear", keyboard: .numberPad)
            field("edition")
            field("pageCount", keyboard: .numberPad)
            field("publisherIdentifier", keyboard: .asciiCapable)
        }
    }

    private func refreshDirectory() async {
        do { try await session.refreshReferences(); referenceError = "" }
        catch { if !Task.isCancelled { referenceError = error.localizedDescription } }
    }

    private func loadPublishers() async {
        guard draft.publishers == nil, !loadingPublishers else { return }
        loadingPublishers = true
        publisherLoadError = ""
        defer { loadingPublishers = false }
        do {
            let response = try await session.get("/api/catalog/publishers")
            try Task.checkCancellation()
            draft.publishers = try CatalogPublishers(response)
        } catch {
            if !Task.isCancelled { publisherLoadError = "Couldn’t load the approved publisher list. " + error.localizedDescription }
        }
    }

    private var relatedSection: some View {
        Section("Other editions of this work") {
            TextField("Title, author or ISBN", text: $workQuery)
            Button("Find matching books") { Task { await run("workId") {
                let query = workQuery
                let result = try await session.get("/api/catalog", query: ["q": query])
                guard query == workQuery else { return }
                var seen = Set<String>()
                let kind = draft["publicationType"] == "1" ? 1 : 0
                works = result["editions"].items.filter { $0["metadata"]["kind"].int == kind && seen.insert($0["workId"].text).inserted }
                if !works.contains(where: { $0["workId"].text == draft.workID }) { draft.workID = "" }
                workStatus = works.isEmpty ? "No matching works." : "Choose the same story across formats."
            } } }.disabled(busy)
            Picker("Work / story", selection: $draft.workID) {
                Text("Create a separate work").tag("")
                ForEach(works.sorted { $0["metadata"]["title"].text.localizedStandardCompare($1["metadata"]["title"].text) == .orderedAscending }, id: \.recordID) { edition in
                    Text([edition["metadata"]["title"].text, CurationLabels.display("authors", edition["metadata"]["authors"])].filter { !$0.isEmpty }.joined(separator: " — ")).tag(edition["workId"].text)
                }
            }
            if !workStatus.isEmpty { Text(workStatus).font(.footnote) }
            errorLine("workId")
        }.id("workId")
    }

    private var coverSection: some View {
        Section("Cover artwork") {
            if !draft["coverAssetId"].isEmpty {
                VStack(alignment: .leading, spacing: 4) {
                    CoverImage(assetID: draft["coverAssetId"], title: draft["title"])
                        .frame(width: 100, height: 150)
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel("Selected cover for " + draft["title"])
                        .accessibilityIdentifier("definition-cover-preview-" + draft["coverAssetId"])
                    if !coverCaption.isEmpty {
                        Text(coverCaption).font(.caption).foregroundStyle(.secondary)
                            .accessibilityIdentifier("definition-cover-credit")
                    }
                }.id("selected-cover")
            }
            VStack(alignment: .leading, spacing: 6) {
                Button {
                    endCoverLookup()
                    choosingUploadSource = true
                } label: {
                    Label("Upload cover", systemImage: "photo.badge.plus").frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .confirmationDialog("Upload cover", isPresented: $choosingUploadSource) {
                    Button("Choose from Photos") { photoPicker = true }
                    Button("Choose image file") { filePicker = true }
                }
                ViewThatFits(in: .horizontal) {
                    HStack(spacing: 14) { coverActions }
                    VStack(alignment: .leading) { coverActions }
                }
                .buttonStyle(.borderless)
                .font(.subheadline)
            }.disabled(busy)
            if !coverActivity.isEmpty {
                ProgressView(coverActivity)
            } else if loading == "coverAssetId" {
                ProgressView("Uploading cover…")
            }
            errorLine("coverAssetId")
        }.id("coverAssetId")
    }

    @ViewBuilder private var coverActions: some View {
        Button("Find Covers") { findCovers() }
            .disabled(coverSearch != nil)
        if !draft["coverAssetId"].isEmpty {
            Button("Remove", role: .destructive) {
                endCoverLookup()
                draft.edit("coverAssetId", "")
                coverCaption = ""
            }.accessibilityLabel("Remove cover").accessibilityIdentifier("definition-remove-cover")
        }
    }

    private func field(_ key: String, label: String? = nil, keyboard: UIKeyboardType = .default, multiline: Bool = false) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(label ?? CurationLabels.labels[key] ?? key).font(.caption).foregroundStyle(.secondary)
            TextField(label ?? CurationLabels.labels[key] ?? key, text: binding(key), axis: multiline ? .vertical : .horizontal)
                .focused($focusedField, equals: key)
                .accessibilityIdentifier("definition-" + key)
                .keyboardType(keyboard)
                .textInputAutocapitalization(["isbn", "officialSourceUrl", "publisherIdentifier"].contains(key) ? .never : .sentences)
                .disabled(draft.readOnly(key))
            errorLine(key)
        }
        .accessibilityElement(children: .contain)
        .id(key)
    }

    private func classificationToggle(_ key: String) -> some View {
        VStack(alignment: .leading) {
            Toggle(CurationLabels.labels[key] ?? key, isOn: Binding(get: { draft.flag(key) }, set: { selected in
                binding(key).wrappedValue = selected ? "Yes" : "No"
            }))
            errorLine(key)
        }.id(key)
    }

    private func picker(_ key: String, _ names: [String]) -> some View {
        VStack(alignment: .leading) {
            Picker(CurationLabels.labels[key] ?? key, selection: binding(key)) {
                if draft[key].isEmpty { Text("Choose…").tag("") }
                ForEach(names.indices.sorted { names[$0] < names[$1] }, id: \.self) { index in
                    if !(key == "publicationType" && index == 1 && draft.row.map { !$0["kind"].isNull && $0["kind"].int == 0 } == true) {
                        Text(names[index]).tag(String(index))
                    }
                }
            }.disabled(draft.readOnly(key))
            errorLine(key)
        }.id(key)
    }

    private func binding(_ key: String) -> Binding<String> {
        Binding(get: { draft[key] }, set: { value in
            guard value != draft[key] else { return }
            if key == "isbn" { resetLookup(for: key) }
            fieldErrors.removeValue(forKey: key)
            draft.edit(key, value)
            clearChangedCoverError()
        })
    }

    private func clearChangedCoverError() {
        if let issue = coverError, coverSearchContext.changedInput(for: issue.field, since: issue.context) {
            coverError = nil
        }
    }

    @ViewBuilder private func errorLine(_ key: String) -> some View {
        if let issue = fieldErrors[key], issue.value == draft[key] {
            CurationNotice(message: issue.message)
                .accessibilityIdentifier("definition-error-" + key)
        }
        if let issue = coverError, issue.field == key, !coverSearchContext.changedInput(for: key, since: issue.context) {
            CurationNotice(message: issue.message)
                .accessibilityIdentifier("definition-cover-error-" + key)
        }
    }

    private func setError(_ key: String, _ error: String, forCoverSearch: Bool = false) {
        if forCoverSearch {
            coverError = (field: key, message: error, context: coverSearchContext)
            if ["title", "isbn", "authors"].contains(key) && !draft.readOnly(key) {
                focusedField = key
            }
        } else {
            fieldErrors[key] = (value: draft[key], message: error)
        }
        scrollField = key
        scrollRequest += 1
    }

    private func resetLookup(for field: String) {
        lookupRevision += 1
        searchResults = []
        status = ""
        titleStatus = ""
        fieldErrors.removeValue(forKey: field)
    }

    private func run(_ field: String, operation: () async throws -> Void) async {
        guard !busy else { return }
        busy = true
        loading = field
        fieldErrors.removeValue(forKey: field)
        let revision = lookupRevision
        defer { busy = false; loading = "" }
        do { try await operation() }
        catch is CancellationError {}
        catch {
            if Task.isCancelled { return }
            if ["isbn","title-query"].contains(field) && revision != lookupRevision { return }
            let serverField = (error as? APIError)?.field
            setError(serverField == "authorIds" ? "authors" : serverField ?? field, error.localizedDescription)
        }
    }

    private func isbnPath(_ isbn: String) -> String? {
        let normalized = isbn.filter { !$0.isWhitespace && $0 != "-" }.uppercased()
        guard [10, 13].contains(normalized.count), normalized.allSatisfy({ $0.isASCII && ($0.isNumber || $0 == "X") }) else { return nil }
        return normalized
    }

    private var coverSearchContext: CoverSearchContext {
        CoverSearchContext(isbn: draft["isbn"], query: draft.coverSearchQuery, currentCoverID: draft["coverAssetId"])
    }

    private func findCovers() {
        guard !busy && coverSearch == nil else { return }
        let context = coverSearchContext
        coverError = nil
        coverActivity = "Finding covers…"
        coverSearch = Task {
            defer { if !Task.isCancelled { coverActivity = ""; coverSearch = nil } }
            do {
                let body = try context.requestBody()
                focusedField = nil
                let response = try await session.post("/api/covers/choices", body)
                guard !Task.isCancelled, context == coverSearchContext else { return }
                let choices = try ISBNCoverChoices(response: response, context: context)
                if choices.covers.isEmpty {
                    setError("coverAssetId", choices.incomplete
                        ? "No covers were returned. Some sources could not be reached. Try again."
                        : "No covers found for these book details.", forCoverSearch: true)
                } else {
                    coverChoices = choices
                }
            } catch {
                if !Task.isCancelled, context == coverSearchContext {
                    setError((error as? APIError)?.field ?? "coverAssetId", error.localizedDescription, forCoverSearch: true)
                }
            }
        }
    }

    private func endCoverLookup() {
        coverSearch?.cancel()
        coverSearch = nil
        coverChoices = nil
        coverActivity = ""
    }

    private func selectCover(_ asset: JSON) {
        draft.edit("coverAssetId", asset["id"].text)
        coverCaption = [asset["source"].text, ISBNCoverChoices.dimensions(of: asset)].filter { !$0.isEmpty }.joined(separator: " · ")
    }

    private func lookupISBN() async {
        guard let isbn = isbnPath(draft["isbn"]) else { setError("isbn", "Enter an ISBN-10 or ISBN-13 to look up."); return }
        await run("isbn") {
            draft.lookupCandidate = nil
            let revision = lookupRevision
            let result = try await session.get("/api/lookup/" + isbn)
            guard revision == lookupRevision else { return }
            draft.applyLookup(result)
            status = result["metadataSource"].text.isEmpty ? "Edition details found." : "Edition metadata from " + result["metadataSource"].text + "."
        }
    }

    private func lookupTitle() async {
        let title = titleQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !title.isEmpty else { setError("title-query", "Enter a title to find editions."); return }
        await run("title-query") {
            let revision = lookupRevision
            let result = try await session.get("/api/lookup/title", query: ["title": title, "author": CurationLabels.authorCredit(authorQuery)])
            guard revision == lookupRevision else { return }
            searchResults = result["editions"].items
            titleStatus = [searchResults.isEmpty ? "No matching editions." : "\(searchResults.count) matching editions.", result["notice"].text].filter { !$0.isEmpty }.joined(separator: " ")
        }
    }

    private func choose(_ result: JSON) async {
        await run("title-query") {
            let revision = lookupRevision
            let isbn = result["isbn"].text
            if !isbn.isEmpty {
                let response = try await session.get("/api/scan", query: ["code": isbn])
                guard revision == lookupRevision else { return }
                if !response["matches"].items.isEmpty {
                    matchedRetailCode = nil
                    knownEditions = response["matches"].items.map { $0["edition"] }
                    return
                }
            }
            draft.applyLookup(result)
            searchResults = []
            titleStatus = result["metadataSource"].text.isEmpty ? "Edition selected." : "Edition metadata from " + result["metadataSource"].text + "."
        }
    }

    private func acceptScan(_ scanned: ScanCode) async {
        guard !draft.readOnly("isbn") else { return }
        var foundISBN = false
        await run("isbn") {
            let result = try await session.get("/api/scan", query: scanned.query)
            if !result["matches"].items.isEmpty {
                matchedRetailCode = result["kind"].text == "retail" ? scanned : nil
                knownEditions = result["matches"].items.map { $0["edition"] }
                return
            }
            if result["kind"].text == "isbn" {
                draft.edit("isbn", result["code"].text)
                foundISBN = true
            } else {
                draft.edit("publisherIdentifier", [result["code"].text, scanned.supplement].compactMap { $0 }.joined(separator: " "))
                status = "Scanned \(scanned.display) into the publisher / issue identifier."
            }
        }
        if foundISBN { await lookupISBN() }
    }

    private func uploadCover(_ data: Data) async throws {
        let payload = try await Task.detached(priority: .userInitiated) { try Self.coverPayload(data) }.value
        let asset = try await session.upload("/api/covers", data: payload.data, contentType: payload.mime)
        selectCover(asset)
    }

    private nonisolated static func coverPayload(_ data: Data) throws -> (data: Data, mime: String) {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil), let rawType = CGImageSourceGetType(source), let type = UTType(rawType as String) else { throw CoverIssue.unreadable }
        var bytes = data
        var mime = type.preferredMIMEType
        if ![UTType.png, .jpeg, .webP].contains(type) {
            let options = [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true, kCGImageSourceThumbnailMaxPixelSize: 2000] as CFDictionary
            guard let image = CGImageSourceCreateThumbnailAtIndex(source, 0, options), let converted = UIImage(cgImage: image).jpegData(compressionQuality: 0.85) else { throw CoverIssue.unreadable }
            bytes = converted
            mime = "image/jpeg"
        }
        guard bytes.count <= 5 * 1024 * 1024 else { throw CoverIssue.tooLarge }
        return (bytes, mime ?? "image/jpeg")
    }

    private func submit() async {
        draft.finishAuthorEntry()
        if let (key, problem) = draft.issue { setError(key, problem); return }
        endCoverLookup()
        await run("submit") {
            draft.reference = try await session.refreshReferences()
            if let (key, problem) = draft.issue { setError(key, problem); return }
            let path = draft.row.map { "/api/spreadsheet-imports/validation/" + $0["id"].text + "/submit" } ?? "/api/proposals"
            _ = try await session.post(path, draft.submission)
            session.changed()
            dismiss()
        }
    }

    private enum CoverIssue: LocalizedError {
        case unreadable, tooLarge
        var errorDescription: String? {
            self == .tooLarge ? "Choose a cover smaller than 5 MB." : "This image could not be read."
        }
    }
}
