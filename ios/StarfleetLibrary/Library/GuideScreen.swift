import SwiftUI

struct GuideScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dynamicTypeSize) private var typeSize
    @State private var projection: GuideProjection?
    @State private var filter = GuideFilter()
    @State private var query = ""
    @State private var showFilters = false
    @State private var report = ShoppingGuide()
    @State private var loaded = false
    @State private var error = ""
    @State private var projectionID = UUID()
    @State private var requestID = UUID()

    private var key: String {
        let f = filter.shelf
        return "\(projectionID)|\(f.series)|\(f.format)|\(f.arc)|\(filter.printOnly)|\(filter.first)|\(filter.last)"
    }
    private var visible: [GuideItem] { report.items.filter { $0.matches(query, kind: filter.shelf.kind) } }
    private var printable: String { visible.map { $0.lines.joined(separator: " · ") }.joined(separator: "\n\n") }

    var body: some View {
        Group {
            if !session.isSignedIn { AccountScreen() }
            else {
                guideContent
                    .navigationTitle("Buying guide")
                    .searchable(text: $query, prompt: "Title, ISBN or reason")
                    .toolbar {
                        ToolbarItemGroup(placement: .topBarTrailing) {
                            Button { showFilters = true } label: { Label("Filters", systemImage: "line.3.horizontal.decrease.circle") }
                            Menu {
                                Button { ShelfPrint.buyingGuide(visible) } label: { Label("Print buying guide", systemImage: "printer") }
                                ShareLink(item: printable, subject: Text("Starfleet Library buying guide")) { Label("Share list", systemImage: "square.and.arrow.up") }
                                NavigationLink { ScanScreen() } label: { Label("Scan barcode", systemImage: "barcode.viewfinder") }
                            } label: { Label("Guide options", systemImage: "ellipsis.circle") }
                        }
                    }
                    .sheet(isPresented: $showFilters) { filters }
                    .task(id: key) { await calculate() }
            }
        }
        .task(id: "\(session.member["id"].text)|\(session.generation)") { await load() }
    }

    @ViewBuilder private var guideContent: some View {
        if !error.isEmpty { ShelfLoadError(message: error) { Task { await load() } } }
        else if !loaded { ProgressView("Preparing buying guide…") }
        else {
            let items = visible
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    Text(summary).font(.subheadline).foregroundStyle(.secondary)
                    Text(items.count == 1 ? "1 title to look for" : "\(items.count) titles to look for")
                        .font(.headline).accessibilityAddTraits(.isHeader)
                    if items.isEmpty {
                        Text("No titles match this selection.").foregroundStyle(.secondary)
                    } else {
                        let columns = [GridItem(typeSize.isAccessibilitySize ? .flexible() : .adaptive(minimum: 256),
                                                spacing: 10, alignment: .topLeading)]
                        LazyVGrid(columns: columns, alignment: .leading, spacing: 10) {
                            ForEach(items) { item in GuideItemCard(item: item) }
                        }
                    }
                    if !report.warnings.isEmpty {
                        Text("Numbering notes").font(.headline).accessibilityAddTraits(.isHeader)
                        ForEach(report.warnings, id: \.self) { Text($0).font(.footnote).foregroundStyle(.secondary) }
                    }
                }
                .padding()
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .background(Color(uiColor: .systemGroupedBackground))
            .refreshable { await load() }
        }
    }

    private var summary: String {
        let f = filter.shelf
        let run = f.series >= 0 ? "\(ShelfText.label(ShelfText.seriesCodes, f.series)) #\(filter.first)–\(filter.last)" : "numbered series you’ve started"
        let arc = ShelfReference.shared.arcs.first { $0.id == f.arc }?.name ?? "story arcs you’ve started"
        let scope = f.format >= 0 ? "Looking for \(ShelfText.label(CurationLabels.formats, f.format).lowercased()) editions." : filter.printOnly ? "Looking for paperbacks and hardcovers." : "Includes print gaps and gaps in other formats."
        return "Your wishlist plus gaps in \(run) and \(arc). \(scope)"
    }

    private var filters: some View {
        NavigationStack {
            Form {
                ShelfFilterFields(filter: $filter.shelf, showSort: false)
                Section("Numbered runs") {
                    Toggle("Print editions only", isOn: $filter.printOnly)
                    LabeledContent("First number") {
                        TextField("First number", value: $filter.first, format: .number).keyboardType(.numberPad).multilineTextAlignment(.trailing)
                    }.disabled(filter.shelf.series < 0)
                    LabeledContent("Last number") {
                        TextField("Last number", value: $filter.last, format: .number).keyboardType(.numberPad).multilineTextAlignment(.trailing)
                    }.disabled(filter.shelf.series < 0)
                    if filter.shelf.series >= 0 && (filter.first < 1 || filter.last < filter.first || filter.last > 1000) {
                        CurationNotice(message: "Choose a range between 1 and 1000, with the last number at least as large as the first.")
                    }
                }
                Button("Reset filters") { filter = GuideFilter() }
            }
            .navigationTitle("Filter buying guide").navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("Done") { showFilters = false } } }
        }
        .onChange(of: filter.shelf.series) { _, series in
            if series >= 0 { filter.last = max(1, projection?.suggestedLast(series) ?? 1) }
        }
        .onChange(of: filter.shelf.format) { _, format in
            if format == 2 || format == 3 { filter.printOnly = false }
        }
        .onChange(of: filter.printOnly) { _, printOnly in
            if printOnly && filter.shelf.format >= 2 { filter.shelf.format = -1 }
        }
    }

    @MainActor private func load() async {
        let request = UUID()
        requestID = request
        guard session.isSignedIn else { projection = nil; loaded = false; report = ShoppingGuide(); error = ""; return }
        error = ""
        do {
            let data = try await session.get("/api/collection")
            let next = await Task.detached(priority: .userInitiated) { GuideProjection(rows: ShelfRow.copies(data)) }.value
            guard !Task.isCancelled && request == requestID else { return }
            projection = next
            projectionID = UUID()
        } catch {
            if !Task.isCancelled && request == requestID { self.error = error.localizedDescription }
        }
    }

    @MainActor private func calculate() async {
        guard let projection else { return }
        let f = filter
        let result = await Task.detached(priority: .userInitiated) { projection.report(f) }.value
        guard !Task.isCancelled else { return }
        report = result
        loaded = true
    }
}

private struct GuideItemCard: View {
    let item: GuideItem

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(item.title).font(.headline).accessibilityAddTraits(.isHeader)
            Text(item.formats.joined(separator: ", ")).font(.subheadline.weight(.medium))
            if !item.isbn.isEmpty {
                Text((item.referenceISBN ? "Reference ISBN " : "ISBN ") + item.isbn)
                    .font(.caption.monospacedDigit()).textSelection(.enabled)
            }
            ForEach(item.why, id: \.self) { reason in
                Text(reason).font(.footnote).foregroundStyle(.secondary)
            }
            if !item.held.isEmpty {
                Text("Already owned as " + item.held.joined(separator: ", ")).font(.footnote).foregroundStyle(.secondary)
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .background(Color(uiColor: .secondarySystemGroupedBackground), in: RoundedRectangle(cornerRadius: 8))
        .overlay { RoundedRectangle(cornerRadius: 8).strokeBorder(Color(uiColor: .separator), lineWidth: 1) }
        .accessibilityElement(children: .contain)
    }
}
