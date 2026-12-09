import SwiftUI

struct CatalogReferencesScreen: View {
    @EnvironmentObject private var session: LibrarySession
    private enum Tab: String, CaseIterable { case series = "Series", arcs = "Story Arcs" }
    @State private var tab = Tab.series
    @State private var editing: ReferenceSelection?
    @State private var loadError = ""

    var body: some View {
        List {
            if !loadError.isEmpty {
                CurationNotice(message: loadError)
                Button("Retry") { Task { await refresh() } }
            }
            Picker("Directory", selection: $tab) {
                ForEach(Tab.allCases, id: \.self) { tab in Text(tab.rawValue).tag(tab) }
            }.pickerStyle(.segmented)
            if tab == .series {
                ForEach(session.references.series) { series in
                    Button { editing = .series(series) } label: {
                        LabeledContent(series.name, value: series.code)
                    }
                }
            } else {
                ForEach(session.references.arcs) { arc in
                    Button { editing = .arc(arc) } label: {
                        VStack(alignment: .leading, spacing: 4) {
                            Text(arc.name)
                            Text(session.references.series.filter { arc.series.contains($0.id) }.map(\.name).joined(separator: ", "))
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                }
            }
        }
        .navigationTitle("Series And Story Arcs")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button(tab == .series ? "Add Series" : "Add Story Arc", systemImage: "plus") {
                    editing = tab == .series ? .series(nil) : .arc(nil)
                }
            }
        }
        .task { await refresh() }
        .refreshable { await refresh() }
        .sheet(item: $editing, onDismiss: { Task { await refresh() } }) { selection in
            NavigationStack { ReferenceEditor(selection: selection) }
        }
    }

    private func refresh() async {
        do { try await session.refreshReferences(); loadError = "" }
        catch { if !Task.isCancelled { loadError = error.localizedDescription } }
    }
}

private enum ReferenceSelection: Identifiable {
    case series(CatalogSeries?)
    case arc(StoryReference?)

    var id: String {
        switch self {
        case .series(let record): "series-" + (record.map { String($0.id) } ?? "new")
        case .arc(let record): "arc-" + (record?.id ?? "new")
        }
    }
}

struct ArcPartDraft: Identifiable, Equatable {
    let id = UUID()
    let existing: Bool
    var number: String
    var title: String
    var series: Set<Int>

    init(_ part: StoryReference.Part) {
        existing = true
        number = String(part.number)
        title = part.title
        series = Set(part.series ?? [])
    }

    init(number: Int) {
        existing = false
        self.number = String(number)
        title = ""
        series = []
    }

    var payload: JSON {
        .object(["number": .number(Double(Int(number) ?? 0)), "title": .string(title),
                 "series": series.isEmpty ? .null : .array(series.sorted().map { .number(Double($0)) })])
    }
}

private struct ReferenceEditor: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    let selection: ReferenceSelection
    @State private var name: String
    @State private var code: String
    @State private var series: Set<Int>
    @State private var parts: [ArcPartDraft]
    @State private var version: Int?
    @State private var originalParts: [ArcPartDraft]
    @State private var error = ""
    @State private var errorField = ""
    @State private var saving = false
    @State private var conflict = false

    init(selection: ReferenceSelection) {
        self.selection = selection
        let initialParts: [ArcPartDraft]
        switch selection {
        case .series(let value):
            _name = State(initialValue: value?.name ?? "")
            _code = State(initialValue: value?.code ?? "")
            _series = State(initialValue: [])
            _version = State(initialValue: value?.version)
            initialParts = []
        case .arc(let value):
            _name = State(initialValue: value?.name ?? "")
            _code = State(initialValue: "")
            _series = State(initialValue: Set(value?.series ?? []))
            _version = State(initialValue: value?.version)
            initialParts = (value?.parts ?? []).sorted { $0.number < $1.number }.map(ArcPartDraft.init)
        }
        _parts = State(initialValue: initialParts)
        _originalParts = State(initialValue: initialParts)
    }

    private var isArc: Bool { if case .arc = selection { true } else { false } }
    private func notice(_ key: String) -> some View {
        CurationNotice(message: errorField == key ? error : "")
    }

    var body: some View {
        Form {
            Section {
                TextField("Name", text: $name)
                notice("name")
                if !isArc {
                    TextField("Short code", text: $code)
                        .autocorrectionDisabled().textInputAutocapitalization(.characters)
                    notice("code")
                }
            }
            if isArc {
                Section("Participating series") {
                    ForEach(session.references.series) { value in
                        Toggle(value.name, isOn: Binding(get: { series.contains(value.id) }, set: { on in
                            if on { series.insert(value.id) } else { series.remove(value.id) }
                        }))
                    }
                    notice("series")
                }
                Section("Numbered parts") {
                    ForEach($parts) { $part in
                        DisclosureGroup(part.title.isEmpty ? "Part \(part.number)" : "\(part.number). \(part.title)") {
                            TextField("Part number", text: $part.number).keyboardType(.numberPad).disabled(part.existing)
                            TextField("Title", text: $part.title)
                            Text("Leave all series unchecked when this part belongs to every series in the arc.").font(.caption)
                            ForEach(session.references.series.filter { series.contains($0.id) || part.series.contains($0.id) }) { value in
                                Toggle(value.name, isOn: Binding(get: { part.series.contains(value.id) }, set: { on in
                                    if on { part.series.insert(value.id) } else { part.series.remove(value.id) }
                                }))
                            }
                            Button("Remove part", role: .destructive) { parts.removeAll { $0.id == part.id } }
                        }
                    }
                    Button("Add part", systemImage: "plus") {
                        parts.append(ArcPartDraft(number: (parts.compactMap { Int($0.number) }.max() ?? 0) + 1))
                    }
                    notice("parts")
                }
            }
            notice("")
            if conflict {
                Button("Reload current version") { Task { await reload() } }
            }
        }
        .navigationTitle(isArc ? "Story Arc" : "Series")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() }.disabled(saving) }
            ToolbarItem(placement: .confirmationAction) {
                Button("Save") { Task { await save() } }.disabled(saving || conflict)
            }
        }
        .interactiveDismissDisabled(saving)
    }

    private func fail(_ field: String, _ message: String) {
        errorField = field
        error = message
    }

    private func save() async {
        guard !saving else { return }
        saving = true
        defer { saving = false }
        error = ""
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard (1...150).contains(name.count) else { return fail("name", "Enter a name of up to 150 characters.") }
        var body: [String: JSON] = ["name": .string(name)]
        let route: String
        let key: String?
        switch selection {
        case .series(let current):
            route = "series"
            key = current.map { String($0.id) }
            let code = code.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
            guard code.range(of: "^[A-Z0-9-]{1,24}$", options: .regularExpression) != nil else {
                return fail("code", "Enter a short code with up to 24 letters, numbers, or hyphens.")
            }
            body["code"] = .string(code)
        case .arc(let current):
            route = "arcs"
            key = current?.id
            guard !series.isEmpty else { return fail("series", "Choose at least one participating series.") }
            body["series"] = .array(series.sorted().map { .number(Double($0)) })
            let numbers = parts.compactMap { Int($0.number) }
            guard numbers.count == parts.count, Set(numbers).count == parts.count,
                  numbers.allSatisfy({ (1...1000).contains($0) }),
                  parts.allSatisfy({ (1...500).contains($0.title.trimmingCharacters(in: .whitespacesAndNewlines).count) && $0.series.isSubset(of: series) }) else {
                return fail("parts", "Give each part a unique number from 1 to 1000, a title of up to 500 characters, and series that belong to this arc.")
            }
            if parts != originalParts { body["parts"] = .array(parts.map(\.payload)) }
        }
        let path = "/api/admin/references/" + route
        do {
            if let key {
                guard let version else { return fail("", "Reload this entry before saving.") }
                body["version"] = .number(Double(version))
                _ = try await session.put(path + "/" + key, .object(body))
            } else {
                _ = try await session.post(path, .object(body))
            }
            // The write has completed. Close this draft before reloading so a failed read cannot resubmit it.
            dismiss()
        } catch {
            guard !Task.isCancelled else { return }
            let issue = error as? APIError
            let field = issue?.field ?? ""
            conflict = issue?.status == 409 && key != nil && (field == "version" || field.isEmpty)
            fail(["name", "code", "series", "parts"].contains(field) ? field : "", error.localizedDescription)
        }
    }

    private func reload() async {
        do {
            let references = try await session.refreshReferences()
            switch selection {
            case .series(let initial):
                guard let id = initial?.id, let current = references.series(id: id) else { return }
                name = current.name
                code = current.code
                version = current.version
            case .arc(let initial):
                guard let current = references.arcs.first(where: { $0.id == initial?.id }) else { return }
                name = current.name
                series = Set(current.series)
                version = current.version
                parts = current.parts.sorted { $0.number < $1.number }.map(ArcPartDraft.init)
                originalParts = parts
            }
            error = ""
            conflict = false
        } catch { fail("", error.localizedDescription) }
    }
}
