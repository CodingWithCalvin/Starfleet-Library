import SwiftUI

struct SharedLibraryScreen: View {
    let path: String
    var body: some View { LibraryScreen(kind: .shared, path: path) }
}

struct LibraryScreen: View {
    let kind: LibraryKind
    let path: String?
    private let approvedOnly: Bool
    @EnvironmentObject private var session: LibrarySession
    @AppStorage private var layout: String
    @State private var snapshot = ShelfSnapshot.empty
    @State private var query = ""
    @State private var filter = ShelfFilter()
    @State private var showFilters = false
    @State private var loaded = false
    @State private var error = ""
    @State private var loadID = UUID()
    @State private var catalogTotal: Int?
    @State private var catalogStatus = CatalogStatus.approved
    @State private var expandedWorks = Set<String>()
    @State private var loadedAudience = ""

    private var managesCatalog: Bool { kind == .catalog && session.isAdmin && !approvedOnly }
    private var catalogAudience: String { managesCatalog ? "admin/" + session.member["id"].text : "public" }

    init(kind: LibraryKind, path: String? = nil, author: CatalogAuthor? = nil, approvedOnly: Bool = false) {
        self.kind = kind
        self.path = path
        self.approvedOnly = approvedOnly
        _filter = State(initialValue: ShelfFilter(author: author))
        _layout = AppStorage(wrappedValue: kind == .catalog ? "Table" : "Covers", "starfleet.layout.\(kind.rawValue)")
    }

    private var available: Bool { session.isSignedIn || kind == .catalog || (kind == .shared && !(path?.hasPrefix("/api/sharing/") ?? false)) }
    private var title: String { kind == .shared && !snapshot.displayName.isEmpty ? "\(snapshot.displayName)’s Collection" : kind.title }
    private var refreshKey: String { "\(kind.rawValue)|\(path ?? "")|\(session.member["id"].text)|\(catalogAudience)|\(session.generation)" }

    var body: some View {
        Group {
            if !available { AccountScreen() }
            else {
                libraryContent
                    .navigationTitle(title)
                    .searchable(text: $query, prompt: "Title, author or ISBN")
                    .toolbar { libraryToolbar }
                    .sheet(isPresented: $showFilters) { filterSheet }
            }
        }
        .task(id: refreshKey) { await load() }
    }

    @ViewBuilder private var libraryContent: some View {
        if !error.isEmpty && (!loaded || kind != .catalog) {
            ShelfLoadError(message: error) { Task { await load() } }
        } else if !loaded || (kind == .catalog && loadedAudience != catalogAudience) {
            ProgressView("Loading books…")
        } else {
            let scoped = managesCatalog ? snapshot.rows.filter { catalogStatus.includes($0.edition) } : snapshot.rows
            let rows = filter.apply(scoped, query: query)
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    if !snapshot.displayName.isEmpty {
                        ShelfIdentity(profile: snapshot.profile, name: snapshot.displayName)
                    }
                    if !error.isEmpty {
                        VStack(alignment: .leading, spacing: 4) {
                            CurationNotice(message: error)
                            Button("Retry catalog loading") { Task { await load() } }
                        }
                    }
                    if managesCatalog {
                        Picker("Catalog status", selection: $catalogStatus) {
                            ForEach(CatalogStatus.allCases, id: \.self) { status in Text(status.rawValue).tag(status) }
                        }.pickerStyle(.menu)
                    }
                    if let token = snapshot.friendToken { PublicFriendAction(token: token) }
                    if let author = filter.author {
                        HStack {
                            Label(author.name, systemImage: "person")
                            Button("Clear author filter") { filter.author = nil }.font(.caption)
                        }
                    }
                    let count = rows.reduce(0) { $0 + $1.count }
                    Text(kind == .catalog ? "\(count) editions" : "\(count) \(count == 1 ? "copy" : "copies")").font(.subheadline).foregroundStyle(.secondary)
                    if error.isEmpty, let catalogTotal, snapshot.rows.count < catalogTotal {
                        ProgressView("Loading \(snapshot.rows.count) of \(catalogTotal) editions", value: Double(snapshot.rows.count), total: Double(catalogTotal))
                            .font(.caption)
                    }
                    if rows.isEmpty {
                        if !query.isEmpty || filter != ShelfFilter() || (managesCatalog && catalogStatus != .approved) {
                            if query.isEmpty {
                                ContentUnavailableView("No editions match these filters", systemImage: "line.3.horizontal.decrease.circle")
                            } else { ContentUnavailableView.search(text: query) }
                            Button("Clear search and filters") {
                                query = ""; filter = ShelfFilter(); catalogStatus = .approved
                            }
                        } else {
                            ContentUnavailableView("No books yet", systemImage: "books.vertical")
                            if kind == .collection || kind == .wishlist {
                                NavigationLink("Browse Book Catalog") { LibraryScreen(kind: .catalog, approvedOnly: kind == .wishlist) }
                            }
                        }
                    } else if layout == "Covers" { coverGrid(rows) }
                    else if layout == "Cards" { cardList(rows) }
                    else { table(rows) }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding()
            }
            .refreshable {
                do { try await session.refreshReferences(); await load() }
                catch { if !Task.isCancelled { self.error = error.localizedDescription } }
            }
        }
    }

    @ToolbarContentBuilder private var libraryToolbar: some ToolbarContent {
        ToolbarItemGroup(placement: .topBarTrailing) {
            if kind == .wishlist {
                NavigationLink { LibraryScreen(kind: .catalog, approvedOnly: true) } label: {
                    Label("Add from Book Catalog", systemImage: "plus")
                }
            }
            Button { showFilters = true } label: {
                Label("Filters", systemImage: filter == ShelfFilter() ? "line.3.horizontal.decrease.circle" : "line.3.horizontal.decrease.circle.fill")
            }
            Menu {
                Picker("Layout", selection: $layout) {
                    ForEach(["Cards", "Covers", "Table"], id: \.self) { Text($0).tag($0) }
                }
                if kind != .shared {
                    NavigationLink { ScanScreen() } label: { Label("Scan Barcode", systemImage: "barcode.viewfinder") }
                    if session.isSignedIn {
                        NavigationLink { DefinitionEditor() } label: { Label("Submit A Book", systemImage: "plus") }
                    }
                }
                if managesCatalog {
                    NavigationLink { CatalogWorkbookScreen() } label: { Label("Catalog Workbook", systemImage: "tablecells") }
                }
                if kind == .wishlist {
                    Button { ShelfPrint.present(title: "Starfleet Library · Wishlist", text: printableWishlist) } label: { Label("Print Wishlist", systemImage: "printer") }
                    ShareLink(item: printableWishlist, subject: Text("Starfleet Library wishlist")) { Label("Share Wishlist", systemImage: "square.and.arrow.up") }
                }
                if kind == .collection {
                    NavigationLink { FriendsScreen() } label: { Label("Share Collection", systemImage: "person.2") }
                }
            } label: { Label("Library Options", systemImage: "ellipsis.circle") }
        }
    }

    private var printableWishlist: String {
        filter.apply(snapshot.rows, query: query).map { r in
            ["☐ " + r.title, r.authors, r.seriesLabel, r.formatLabel, r.metadata["isbn"].text].filter { !$0.isEmpty }.joined(separator: " · ")
        }.joined(separator: "\n")
    }

    private var filterSheet: some View {
        NavigationStack {
            Form {
                NavigationLink {
                    ShelfAuthorChoices(selection: $filter.author, available: Set(snapshot.rows.flatMap { CatalogAuthor.orderedIDs($0.metadata) ?? [] }))
                } label: { LabeledContent("Author", value: filter.author?.name ?? "All authors") }
                ShelfFilterFields(filter: $filter, includeReading: kind == .collection || kind == .wishlist)
                Button("Reset filters") { filter = ShelfFilter() }
            }
            .navigationTitle("Filter Books").navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("Done") { showFilters = false } } }
        }
        .presentationDetents([.medium, .large])
    }

    @ViewBuilder private func destination(_ row: ShelfRow, group: [ShelfRow] = []) -> some View {
        if kind == .catalog {
            CatalogBookScreen(id: row.id, edition: row.edition, group: group)
        } else {
            EditionScreen(edition: row.edition, group: group, shared: kind == .shared, knownWithdrawn: snapshot.withdrawn.contains(row.edition["id"].text), selectedCopy: row.copy)
        }
    }

    private func coverGrid(_ rows: [ShelfRow]) -> some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 126), spacing: 10)], spacing: 12) {
            ForEach(ShelfGroup.group(rows, separateUnavailable: managesCatalog)) { group in
                let row = managesCatalog ? group.managementRepresentative : group.representative
                let status = managesCatalog ? CatalogStatus.label(for: row.edition) : nil
                NavigationLink {
                    destination(row, group: group.rows)
                } label: {
                    CoverImage(assetID: group.coverAssetID, title: row.title)
                        .overlay(alignment: .bottomLeading) {
                            VStack(alignment: .leading, spacing: 2) {
                                if let status {
                                    Text(status).font(.caption2.bold())
                                        .padding(.horizontal, 6).padding(.vertical, 2).background(.black.opacity(0.8), in: Capsule()).foregroundStyle(.white)
                                }
                                ForEach(group.formatBadges, id: \.self) { badge in
                                    Text(badge).font(.caption2.bold()).padding(.horizontal, 6).padding(.vertical, 2)
                                        .background(.black.opacity(0.8), in: Capsule()).foregroundStyle(.white)
                                }
                            }.padding(5)
                        }
                        .overlay(alignment: .topTrailing) {
                            if kind == .catalog, row.edition.linkedEditionLabel != nil {
                                Label(String(row.edition["linkedEditionCount"].int), systemImage: "link")
                                    .font(.caption2.bold()).padding(.horizontal, 6).padding(.vertical, 3)
                                    .background(.black.opacity(0.8), in: Capsule()).foregroundStyle(.white).padding(5)
                            }
                        }
                }
                .buttonStyle(.plain)
                .accessibilityLabel(([row.title] + group.formatBadges + [status, kind == .catalog ? row.edition.linkedEditionLabel : nil].compactMap { $0 }).joined(separator: ", "))
            }
        }
    }

    private func cardList(_ rows: [ShelfRow]) -> some View {
        LazyVStack(alignment: .leading, spacing: 10) {
            ForEach(rows) { row in
                NavigationLink { destination(row) } label: {
                    HStack(spacing: 12) {
                        CoverImage(assetID: row.shoppingCover, title: row.title).frame(width: 52)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(row.typeLabel).font(.caption.bold()).foregroundStyle(.secondary)
                            Text(row.title).font(.headline)
                            if kind == .catalog, let label = row.edition.linkedEditionLabel { LinkedEditionBadge(text: label) }
                            if managesCatalog { Text(CatalogStatus.label(for: row.edition)).font(.caption).foregroundStyle(.secondary) }
                            Text(row.authors).font(.subheadline)
                            let format = row.formatLabel + (row.count > 1 ? " ×\(row.count)" : "")
                            Text([format, row.condition?.label].compactMap { $0 }.joined(separator: " · ")).font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Image(systemName: "chevron.right").font(.caption).foregroundStyle(.tertiary)
                    }
                    .padding(10).background(.quaternary.opacity(0.5), in: RoundedRectangle(cornerRadius: 10))
                }.buttonStyle(.plain)
            }
        }
    }

    private func table(_ rows: [ShelfRow]) -> some View {
        ScrollView(.horizontal) {
            LazyVStack(alignment: .leading, spacing: 0) {
                let headers = ["Title", "Author", "Series / #", "Publication", "Format", "ISBN", kind == .catalog ? "Editions" : "Copies"]
                tableRow(headers + (kind == .collection ? ["Condition"] : []) + (managesCatalog ? ["Status"] : [])).font(.subheadline.bold())
                if kind == .catalog {
                    ForEach(ShelfGroup.group(rows, separateUnavailable: true)) { group in
                        Divider()
                        if group.rows.count > 1 {
                            catalogWorkRow(group)
                        } else {
                            editionTableRow(group.rows[0])
                        }
                    }
                } else {
                    ForEach(rows) { row in
                        Divider()
                        editionTableRow(row)
                    }
                }
            }
        }
    }

    @ViewBuilder private func catalogWorkRow(_ group: ShelfGroup) -> some View {
        let row = group.representative
        let expanded = expandedWorks.contains(group.id)
        let values = [row.title, row.authors, row.seriesLabel, row.classification.label, group.formatBadges.joined(separator: ", "), "", String(group.rows.count)]
        Button {
            if expanded { expandedWorks.remove(group.id) }
            else { expandedWorks.insert(group.id) }
        } label: {
            tableRow(values + (managesCatalog ? [CatalogStatus.label(for: group.managementRepresentative.edition)] : []),
                     linkedEditionLabel: "\(group.rows.count) matching editions", disclosure: expanded)
        }.buttonStyle(.plain)
            .accessibilityValue(expanded ? "Expanded" : "Collapsed")
            .accessibilityHint("Shows or hides the matching editions")
        if expanded {
            ForEach(group.rows) { edition in
                Divider()
                editionTableRow(edition, nested: true)
            }
        }
    }

    private func editionTableRow(_ row: ShelfRow, nested: Bool = false) -> some View {
        let values = [row.title, row.authors, row.seriesLabel, row.classification.label, row.formatLabel, row.metadata["isbn"].text, String(row.count)]
        return NavigationLink { destination(row) } label: {
            tableRow(values + (kind == .collection ? [row.condition?.label ?? ""] : []) + (managesCatalog ? [CatalogStatus.label(for: row.edition)] : []),
                     linkedEditionLabel: kind == .catalog && !nested ? row.edition.linkedEditionLabel : nil, nested: nested)
        }.buttonStyle(.plain)
    }

    private func tableRow(_ values: [String], linkedEditionLabel: String? = nil, disclosure: Bool? = nil, nested: Bool = false) -> some View {
        let widths: [CGFloat] = [184, 138, 95, 160, 85, 125, 55, managesCatalog ? 170 : 90]
        return HStack(alignment: .firstTextBaseline, spacing: 12) {
            ForEach(values.indices, id: \.self) { index in
                VStack(alignment: .leading, spacing: 3) {
                    HStack(alignment: .firstTextBaseline, spacing: 4) {
                        if index == 0, let disclosure {
                            Image(systemName: disclosure ? "chevron.down" : "chevron.right").font(.caption).accessibilityHidden(true)
                        }
                        Text(values[index]).font(index == 0 ? .subheadline.weight(.semibold) : .subheadline)
                    }
                    .padding(.leading, index == 0 && nested ? 18 : 0)
                    if index == 0, let linkedEditionLabel { LinkedEditionBadge(text: linkedEditionLabel) }
                }
                .frame(width: widths[index], alignment: .leading)
            }
        }.padding(.vertical, 9).contentShape(Rectangle())
    }

    @MainActor private func load() async {
        let request = UUID()
        loadID = request
        guard available else { snapshot = .empty; loaded = false; error = ""; return }
        let audience = catalogAudience
        let adminCatalog = managesCatalog
        if kind == .catalog && loadedAudience != audience {
            snapshot = .empty; loaded = false; catalogTotal = nil; catalogStatus = .approved
            expandedWorks.removeAll()
            loadedAudience = audience
        }
        error = ""
        do {
            let reference = session.references
            var rows: [ShelfRow]
            var profile: JSON = .null
            var name = ""
            var token: String?
            var withdrawn = Set<String>()
            switch kind {
            case .shared:
                guard let path else { throw URLError(.badURL) }
                let response = try await session.getLocated(path)
                let shelf = response.value
                name = shelf["displayName"].text
                profile = shelf["profile"]
                if path.hasPrefix("/api/public/collections/") {
                    let canonical = path.contains("/by-handle/") ? (response.contentLocation ?? "") : path
                    if let url = URL(string: canonical), url.host == nil || url.host == LibraryAPI.production.host {
                        let segments = url.path.split(separator: "/")
                        if segments.count == 4, segments.prefix(3).map(String.init) == ["api","public","collections"],
                           let value = segments.last, value.count == 32, value.allSatisfy(\.isHexDigit) { token = String(value) }
                    }
                }
                rows = await Task.detached(priority: .userInitiated) { shelf["editions"].items.map { ShelfRow(edition: $0, reference: reference) } }.value
            case .catalog:
                rows = []
                var offset = 0
                var seen = Set<String>()
                while true {
                    try Task.checkCancellation()
                    var parameters = ["skip": String(offset)]
                    if adminCatalog { parameters["includeMetadata"] = "true" }
                    let page = try await session.get(adminCatalog ? "/api/admin/definitions" : "/api/catalog", query: parameters)
                    let next = page[adminCatalog ? "items" : "editions"].items
                    let batch = await Task.detached(priority: .userInitiated) { next.map { ShelfRow(edition: $0, reference: reference) } }.value
                    guard !Task.isCancelled && loadID == request && catalogAudience == audience else { return }
                    rows.append(contentsOf: batch.filter { seen.insert($0.id).inserted })
                    offset += next.count
                    let total = page["total"].int
                    if next.isEmpty || offset >= total { break }
                    catalogTotal = total
                    // A retry keeps visible rows and the reader's place while earlier pages are fetched again.
                    if rows.count >= snapshot.rows.count {
                        snapshot = ShelfSnapshot(rows: rows, profile: .null, displayName: "", friendToken: nil, withdrawn: [])
                        loaded = true
                    }
                }
            case .collection, .wishlist:
                let shelf = try await session.get("/api/collection")
                let ownership = kind == .wishlist ? 1 : 0
                rows = await Task.detached(priority: .userInitiated) { ShelfRow.copies(shelf, ownership: ownership, reference: reference) }.value
                withdrawn = Set(shelf["withdrawn"].items.map(\.text))
                if kind == .collection {
                    profile = (try? await session.get("/api/account/profile")) ?? session.member
                    name = profile["displayName"].text
                }
            }
            guard !Task.isCancelled && loadID == request && catalogAudience == audience else { return }
            snapshot = ShelfSnapshot(rows: rows, profile: profile, displayName: name, friendToken: token, withdrawn: withdrawn)
            catalogTotal = nil
            loaded = true
        } catch {
            if !Task.isCancelled && loadID == request && catalogAudience == audience {
                self.error = error.localizedDescription
                if kind != .catalog { snapshot = .empty }
            }
        }
    }
}
