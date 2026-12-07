import SwiftUI

struct SharedLibraryScreen: View {
    let path: String
    var body: some View { LibraryScreen(kind: .shared, path: path) }
}

struct LibraryScreen: View {
    let kind: LibraryKind
    let path: String?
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

    init(kind: LibraryKind, path: String? = nil) {
        self.kind = kind
        self.path = path
        _layout = AppStorage(wrappedValue: kind == .catalog ? "Table" : "Covers", "starfleet.layout.\(kind.rawValue)")
    }

    private var available: Bool { session.isSignedIn || kind == .catalog || (kind == .shared && !(path?.hasPrefix("/api/sharing/") ?? false)) }
    private var title: String { kind == .shared && !snapshot.displayName.isEmpty ? "\(snapshot.displayName)’s collection" : kind.title }
    private var refreshKey: String { "\(kind.rawValue)|\(path ?? "")|\(session.member["id"].text)|\(session.generation)" }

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
        } else if !loaded {
            ProgressView("Loading books…")
        } else {
            let rows = filter.apply(snapshot.rows, query: query)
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
                    if let token = snapshot.friendToken { PublicFriendAction(token: token) }
                    let count = rows.reduce(0) { $0 + $1.count }
                    Text(kind == .catalog ? "\(count) editions" : "\(count) \(count == 1 ? "copy" : "copies")").font(.subheadline).foregroundStyle(.secondary)
                    if error.isEmpty, let catalogTotal, snapshot.rows.count < catalogTotal {
                        ProgressView("Loading \(snapshot.rows.count) of \(catalogTotal) editions", value: Double(snapshot.rows.count), total: Double(catalogTotal))
                            .font(.caption)
                    }
                    if rows.isEmpty {
                        if !query.isEmpty || filter != ShelfFilter() {
                            ContentUnavailableView.search(text: query)
                            Button("Clear search and filters") { query = ""; filter = ShelfFilter() }
                        } else {
                            ContentUnavailableView("No books yet", systemImage: "books.vertical")
                            if kind == .collection || kind == .wishlist {
                                NavigationLink("Browse book catalog") { LibraryScreen(kind: .catalog) }
                            }
                        }
                    } else if layout == "Covers" { coverGrid(rows) }
                    else if layout == "Cards" { cardList(rows) }
                    else { table(rows) }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding()
            }
            .refreshable { await load() }
        }
    }

    @ToolbarContentBuilder private var libraryToolbar: some ToolbarContent {
        ToolbarItemGroup(placement: .topBarTrailing) {
            Button { showFilters = true } label: {
                Label("Filters", systemImage: filter == ShelfFilter() ? "line.3.horizontal.decrease.circle" : "line.3.horizontal.decrease.circle.fill")
            }
            Menu {
                Picker("Layout", selection: $layout) {
                    ForEach(["Cards", "Covers", "Table"], id: \.self) { Text($0).tag($0) }
                }
                if kind != .shared {
                    NavigationLink { ScanScreen() } label: { Label("Scan barcode", systemImage: "barcode.viewfinder") }
                    if session.isSignedIn {
                        NavigationLink { DefinitionEditor() } label: { Label("Submit a book", systemImage: "plus") }
                    }
                }
                if kind == .wishlist {
                    Button { ShelfPrint.present(title: "Starfleet Library · Wishlist", text: printableWishlist) } label: { Label("Print wishlist", systemImage: "printer") }
                    ShareLink(item: printableWishlist, subject: Text("Starfleet Library wishlist")) { Label("Share wishlist", systemImage: "square.and.arrow.up") }
                }
                if kind == .collection {
                    NavigationLink { FriendsScreen() } label: { Label("Share collection", systemImage: "person.2") }
                }
            } label: { Label("Library options", systemImage: "ellipsis.circle") }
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
                ShelfFilterFields(filter: $filter, includeReading: kind == .collection || kind == .wishlist)
                Button("Reset filters") { filter = ShelfFilter() }
            }
            .navigationTitle("Filter books").navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("Done") { showFilters = false } } }
        }
        .presentationDetents([.medium, .large])
    }

    private func destination(_ row: ShelfRow, group: [ShelfRow] = []) -> some View {
        EditionScreen(edition: row.edition, group: group, shared: kind == .shared, catalog: kind == .catalog, knownWithdrawn: snapshot.withdrawn.contains(row.edition["id"].text), selectedCopy: row.copy)
    }

    private func coverGrid(_ rows: [ShelfRow]) -> some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 126), spacing: 10)], spacing: 12) {
            ForEach(ShelfGroup.group(rows)) { group in
                let row = group.representative
                NavigationLink {
                    destination(row, group: group.rows)
                } label: {
                    CoverImage(assetID: group.coverAssetID, title: row.title)
                        .overlay(alignment: .bottomLeading) {
                            VStack(alignment: .leading, spacing: 2) {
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
                .accessibilityLabel(([row.title] + group.formatBadges + [kind == .catalog ? row.edition.linkedEditionLabel : nil].compactMap { $0 }).joined(separator: ", "))
            }
        }
    }

    private func cardList(_ rows: [ShelfRow]) -> some View {
        LazyVStack(alignment: .leading, spacing: 10) {
            ForEach(rows) { row in
                NavigationLink { destination(row) } label: {
                    HStack(spacing: 12) {
                        CoverImage(assetID: row.metadata["coverAssetId"].text, title: row.title).frame(width: 52)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(row.typeLabel).font(.caption.bold()).foregroundStyle(.secondary)
                            Text(row.title).font(.headline)
                            if kind == .catalog, let label = row.edition.linkedEditionLabel { LinkedEditionBadge(text: label) }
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
                tableRow(["Title", "Author", "Series / #", "Format", "ISBN", "Copies"] + (kind == .collection ? ["Condition"] : [])).font(.subheadline.bold())
                ForEach(rows) { row in
                    Divider()
                    NavigationLink { destination(row) } label: {
                        tableRow([row.title, row.authors, row.typeLabel, row.formatLabel, row.metadata["isbn"].text, String(row.count)] +
                            (kind == .collection ? [row.condition?.label ?? ""] : []),
                            linkedEditionLabel: kind == .catalog ? row.edition.linkedEditionLabel : nil)
                    }.buttonStyle(.plain)
                }
            }
        }
    }

    private func tableRow(_ values: [String], linkedEditionLabel: String? = nil) -> some View {
        let widths: [CGFloat] = [184, 138, 95, 85, 125, 55, 90]
        return HStack(alignment: .firstTextBaseline, spacing: 12) {
            ForEach(values.indices, id: \.self) { index in
                VStack(alignment: .leading, spacing: 3) {
                    Text(values[index]).font(index == 0 ? .subheadline.weight(.semibold) : .subheadline)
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
        error = ""
        do {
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
                rows = await Task.detached(priority: .userInitiated) { shelf["editions"].items.map { ShelfRow(edition: $0) } }.value
            case .catalog:
                rows = []
                var offset = 0
                var seen = Set<String>()
                while true {
                    try Task.checkCancellation()
                    let page = try await session.get("/api/catalog", query: ["skip": String(offset)])
                    let next = page["editions"].items
                    let batch = await Task.detached(priority: .userInitiated) { next.map { ShelfRow(edition: $0) } }.value
                    guard !Task.isCancelled && loadID == request else { return }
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
                rows = await Task.detached(priority: .userInitiated) { ShelfRow.copies(shelf, ownership: ownership) }.value
                withdrawn = Set(shelf["withdrawn"].items.map(\.text))
                if kind == .collection {
                    profile = (try? await session.get("/api/account/profile")) ?? session.member
                    name = profile["displayName"].text
                }
            }
            guard !Task.isCancelled && loadID == request else { return }
            snapshot = ShelfSnapshot(rows: rows, profile: profile, displayName: name, friendToken: token, withdrawn: withdrawn)
            catalogTotal = nil
            loaded = true
        } catch {
            if !Task.isCancelled && loadID == request {
                self.error = error.localizedDescription
                if kind != .catalog { snapshot = .empty }
            }
        }
    }
}
