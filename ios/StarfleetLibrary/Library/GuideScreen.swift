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
    @State private var catalogUnavailable = false
    @State private var error = ""
    @State private var projectionID = UUID()
    @State private var requestID = UUID()

    private var key: String {
        let f = filter.shelf
        let preferences = session.guidePreferences
        return "\(projectionID)|\(f.series)|\(f.format)|\(f.arc)|\(f.kind)|\(f.publication.label)|\(filter.printOnly)|\(filter.first)|\(filter.last)|\(preferences.numbering.rawValue)|\(preferences.preferredPublisherOnly)|\(preferences.completeSeries.sorted())"
    }
    private var titanEnd: Int? {
        let series = filter.shelf.series
        guard session.guidePreferences.usesTitan(series) else { return nil }
        return session.references.titanRuns[series]?.keys.max() ?? 0
    }

    var body: some View {
        Group {
            if !session.isSignedIn { AccountScreen() }
            else {
                let visible = report.items.filter { $0.matches(query, kind: filter.shelf.kind) }
                let sections = GuideSection.grouped(visible)
                let printable = sections.map(\.sharedText).joined(separator: "\n\n")
                guideContent(sections)
                    .navigationTitle("Buying Guide")
                    .searchable(text: $query, prompt: "Title, author, ISBN or reason")
                    .toolbar {
                        ToolbarItemGroup(placement: .topBarTrailing) {
                            Button { showFilters = true } label: { Label("Filters", systemImage: "line.3.horizontal.decrease.circle") }
                            Menu {
                                Button { ShelfPrint.buyingGuide(visible) } label: { Label("Print Buying Guide", systemImage: "printer") }
                                ShareLink(item: printable, subject: Text("Starfleet Library Buying Guide")) { Label("Share List", systemImage: "square.and.arrow.up") }
                                NavigationLink { ScanScreen() } label: { Label("Scan Barcode", systemImage: "barcode.viewfinder") }
                            } label: { Label("Guide Options", systemImage: "ellipsis.circle") }
                        }
                    }
                    .sheet(isPresented: $showFilters) { filters }
                    .onChange(of: session.guidePreferences.numbering) { _, _ in resetRange() }
                    .task(id: key) { await calculate() }
            }
        }
        .task(id: "\(session.member["id"].text)|\(session.generation)") { await load() }
    }

    @ViewBuilder private func guideContent(_ sections: [GuideSection]) -> some View {
        if !error.isEmpty { ShelfLoadError(message: error) { Task { await load() } } }
        else if !loaded { ProgressView("Preparing buying guide…") }
        else {
            GeometryReader { geometry in
                guideList(sections, width: geometry.size.width)
            }
        }
    }

    private func guideList(_ sections: [GuideSection], width: CGFloat) -> some View {
        let total = sections.reduce(0) { $0 + $1.items.count }
        let inset: CGFloat = 16
        let spacing: CGFloat = 10
        let twoColumnCardWidth: CGFloat = 480
        let usableWidth = max(0, width - 2 * inset)
        let accessible = typeSize.isAccessibilitySize
        let count = accessible ? 1 : max(1, Int((usableWidth + spacing) / (twoColumnCardWidth + spacing)))
        let cardWidth = (usableWidth - CGFloat(count - 1) * spacing) / CGFloat(count)
        let columns = Array(repeating: GridItem(.flexible(), spacing: spacing, alignment: .topLeading), count: count)
        return ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Text(summary).font(.subheadline).foregroundStyle(.secondary)
                if catalogUnavailable {
                    Text("The catalog is unavailable. Only wishlist and reference gaps are shown. Pull down to retry.")
                        .font(.footnote).foregroundStyle(.secondary)
                }
                Text(total == 1 ? "1 title to look for" : "\(total) titles to look for")
                    .font(.headline).accessibilityAddTraits(.isHeader)
                if sections.isEmpty {
                    Text("No titles match this selection.").foregroundStyle(.secondary)
                } else {
                    LazyVGrid(columns: columns, alignment: .leading, spacing: spacing) {
                        ForEach(sections) { section in
                            Section {
                                ForEach(section.items) { item in
                                    guideCard(item, reasonsBeside: !accessible && cardWidth >= twoColumnCardWidth)
                                }
                            } header: {
                                Text(section.heading).font(.title3.weight(.semibold))
                                    .frame(maxWidth: .infinity, alignment: .leading)
                                    .padding(.top, 8)
                                    .accessibilityAddTraits(.isHeader)
                            }
                        }
                    }
                }
                if !report.warnings.isEmpty {
                    Text("Numbering notes").font(.headline).accessibilityAddTraits(.isHeader)
                    ForEach(report.warnings, id: \.self) { Text($0).font(.footnote).foregroundStyle(.secondary) }
                }
            }
            .padding(inset)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .background(Color(uiColor: .systemGroupedBackground))
        .refreshable {
                do { try await session.refreshReferences(); await load() }
                catch { if !Task.isCancelled { self.error = error.localizedDescription } }
            }
    }

    @ViewBuilder private func guideCard(_ item: GuideItem, reasonsBeside: Bool) -> some View {
        let card = GuideItemCard(item: item, reasonsBeside: reasonsBeside)
        if let edition = item.edition {
            NavigationLink {
                CatalogBookScreen(id: edition.edition["id"].text)
            } label: { card }
            .buttonStyle(.plain)
            .accessibilityHint("View this edition and manage your wishlist.")
        } else { card }
    }

    private var summary: String {
        let f = filter.shelf
        let run = f.series >= 0 ? "\(session.references.series(id: f.series)?.code ?? "Unknown") #\(filter.first)–\(filter.last)" : "numbered series you’ve started"
        let arc = session.references.arcs.first { $0.id == f.arc }?.name ?? "story arcs you’ve started"
        let scope = f.format >= 0 ? "Looking for \(ShelfText.label(CurationLabels.formats, f.format).lowercased()) editions." : filter.printOnly ? "Looking for paperbacks and hardcovers." : "Includes print gaps and gaps in other formats."
        let preferences = session.guidePreferences
        let goals = session.references.series.filter {
            preferences.completeSeries.contains($0.id) && (f.series < 0 || $0.id == f.series)
        }
        let complete = goals.isEmpty || catalogUnavailable ? "" : " Complete Series includes missing catalog titles for \(goals.map(\.name).formatted())."
        if titanEnd == 0 { return "Your wishlist plus gaps in \(arc). \(scope)\(complete) No numbered Titan Books run is documented for this series." }
        let publisher = preferences.numbering.name
        var numbering = ""
        if f.series < 0 || RunBook.classic(f.series) {
            numbering = " Classic runs use \(publisher) numbering."
            if preferences.numbering == .titan { numbering += " Titan covers TOS #1–62 and TNG #1–28." }
            if preferences.preferredPublisherOnly { numbering += " Only \(publisher) copies count toward numbered runs." }
        }
        return "Your wishlist plus gaps in \(run) and \(arc). \(scope)\(complete)\(numbering)"
    }

    private var filters: some View {
        NavigationStack {
            Form {
                ShelfFilterFields(filter: $filter.shelf, showSort: false)
                GuidePreferenceFields()
                Section("Numbered runs") {
                    Toggle("Print editions only", isOn: $filter.printOnly)
                    LabeledContent("First number") {
                        TextField("First number", value: $filter.first, format: .number).keyboardType(.numberPad).multilineTextAlignment(.trailing)
                    }.disabled(filter.shelf.series < 0 || titanEnd == 0)
                    LabeledContent("Last number") {
                        TextField("Last number", value: $filter.last, format: .number).keyboardType(.numberPad).multilineTextAlignment(.trailing)
                    }.disabled(filter.shelf.series < 0 || titanEnd == 0)
                    if titanEnd == 0 {
                        Text("No numbered Titan Books run is documented for this series.").font(.footnote)
                    } else if let end = titanEnd, filter.last > end {
                        Text("Only Titan Books numbers 1–\(end) are included for this series.").font(.footnote)
                    } else if filter.shelf.series >= 0 && (filter.first < 1 || filter.last < filter.first || filter.last > 1000) {
                        CurationNotice(message: "Choose a range between 1 and 1000, with the last number at least as large as the first.")
                    }
                }
                Button("Reset filters") { filter = GuideFilter() }
            }
            .navigationTitle("Filter Buying Guide").navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("Done") { showFilters = false }.disabled(session.savingGuide) } }
        }
        .interactiveDismissDisabled(session.savingGuide)
        .onChange(of: filter.shelf.series) { _, _ in resetRange() }
        .onChange(of: filter.shelf.format) { _, format in
            if format == 2 || format == 3 { filter.printOnly = false }
        }
        .onChange(of: filter.printOnly) { _, printOnly in
            if printOnly && filter.shelf.format >= 2 { filter.shelf.format = -1 }
        }
    }

    private func resetRange() {
        let series = filter.shelf.series
        guard series >= 0 else { return }
        filter.first = 1
        filter.last = max(1, projection?.suggestedLast(series, preferences: session.guidePreferences) ?? 1)
    }

    @MainActor private func load() async {
        let request = UUID()
        requestID = request
        guard session.isSignedIn else { projection = nil; loaded = false; report = ShoppingGuide(); error = ""; return }
        error = ""
        do {
            async let shopping = try? session.get("/api/catalog/shopping")
            async let profile = session.loadProfile()
            let data = try await session.get("/api/collection")
            _ = try await profile
            let catalog = await shopping
            let reference = session.references
            let next = await Task.detached(priority: .userInitiated) {
                let withdrawn = Set(data["withdrawn"].items.map(\.text))
                let rows = ShelfRow.copies(data, reference: reference).filter {
                    $0.copy["ownership"].int == 0 || !withdrawn.contains($0.edition["id"].text)
                }
                let editions = catalog?["editions"].items.map { ShelfRow(edition: $0, reference: reference) } ?? []
                return GuideProjection(rows: rows, reference: reference, catalog: editions)
            }.value
            guard !Task.isCancelled && request == requestID else { return }
            catalogUnavailable = catalog == nil
            projection = next
            projectionID = UUID()
        } catch {
            if !Task.isCancelled && request == requestID { self.error = error.localizedDescription }
        }
    }

    @MainActor private func calculate() async {
        guard let projection else { return }
        let f = filter
        let preferences = session.guidePreferences
        let result = await Task.detached(priority: .userInitiated) { projection.report(f, preferences: preferences) }.value
        guard !Task.isCancelled else { return }
        report = result
        loaded = true
    }
}

private struct GuideItemCard: View {
    let item: GuideItem
    let reasonsBeside: Bool
    @Environment(\.dynamicTypeSize) private var typeSize

    var body: some View {
        Group {
            if reasonsBeside {
                HStack(alignment: .top, spacing: 12) {
                    identity.frame(maxWidth: .infinity, alignment: .leading)
                    Divider()
                    explanation.frame(maxWidth: .infinity, alignment: .leading)
                }
            } else {
                VStack(alignment: .leading, spacing: 8) {
                    identity
                    Divider()
                    explanation
                }
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .topLeading)
        .background(Color(uiColor: .secondarySystemGroupedBackground), in: RoundedRectangle(cornerRadius: 8))
        .overlay { RoundedRectangle(cornerRadius: 8).strokeBorder(Color(uiColor: .separator), lineWidth: 1) }
        .accessibilityElement(children: .contain)
    }

    private var identity: some View {
        let layout = typeSize.isAccessibilitySize
            ? AnyLayout(VStackLayout(alignment: .leading, spacing: 8))
            : AnyLayout(HStackLayout(alignment: .top, spacing: 10))
        return layout {
            if let edition = item.edition {
                CoverImage(assetID: edition.shoppingCover, title: item.title)
                    .frame(width: reasonsBeside ? 48 : 62).accessibilityHidden(true)
            }
            VStack(alignment: .leading, spacing: 4) {
                Text(item.title).font(.headline).accessibilityAddTraits(.isHeader)
                if let edition = item.edition, !edition.authors.isEmpty {
                    Text(edition.authors).font(.subheadline).foregroundStyle(.secondary)
                }
                Text("Look for: " + item.formats.joined(separator: ", ")).font(.subheadline.weight(.medium))
                if let numbers = item.numberLabel {
                    Text(numbers).font(.caption.weight(.medium))
                }
                if !item.isbn.isEmpty {
                    Text(item.isbnLabel).font(.caption.monospacedDigit())
                }
                if let preferred = item.preferredISBN { Text(preferred).font(.caption.monospacedDigit()) }
                if item.edition != nil {
                    Label("View edition", systemImage: "book").font(.caption.weight(.medium)).foregroundStyle(.tint)
                }
            }
        }
    }

    private var explanation: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(GuideItem.explanationHeading).font(.subheadline.weight(.semibold))
            ForEach(item.explanationLines, id: \.self) { reason in
                Text(reason).font(.footnote).foregroundStyle(.secondary)
            }
        }
    }
}
