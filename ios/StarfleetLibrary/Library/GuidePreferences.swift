import SwiftUI

enum GuidePublisher: String, CaseIterable {
    case pocket, titan

    var name: String { self == .pocket ? "Pocket Books" : "Titan Books" }
    var label: String { self == .pocket ? "Pocket Books (US)" : "Titan Books (UK)" }
}

struct GuidePreferences: Equatable {
    var numbering: GuidePublisher
    var preferredPublisherOnly: Bool
    var completeSeries: Set<Int>

    init(numbering: GuidePublisher = .pocket, preferredPublisherOnly: Bool = false, completeSeries: Set<Int> = []) {
        self.numbering = numbering
        self.preferredPublisherOnly = preferredPublisherOnly
        self.completeSeries = completeSeries
    }

    init(_ json: JSON) {
        numbering = GuidePublisher(rawValue: json["numbering"].text) ?? .pocket
        preferredPublisherOnly = json["preferredPublisherOnly"].flag
        completeSeries = Set(json["completeSeries"].items.compactMap { item -> Int? in
            guard case let .number(value) = item, value >= 0 else { return nil }
            return Int(exactly: value)
        })
    }

    var payload: JSON {
        .object(["numbering": .string(numbering.rawValue), "preferredPublisherOnly": .bool(preferredPublisherOnly),
                 "completeSeries": .array(completeSeries.sorted().map { .number(Double($0)) })])
    }

    func usesTitan(_ series: Int) -> Bool { numbering == .titan && RunBook.classic(series) }
}

struct GuidePreferenceFields: View {
    @EnvironmentObject private var session: LibrarySession

    var body: some View {
        Section {
            DisclosureGroup {
                Text("Include missing titles from the approved catalog, even if you haven’t started an arc. Your wishlist stays the same.")
                    .font(.footnote).foregroundStyle(.secondary)
                ForEach(session.references.series) { series in
                    Toggle(series.name, isOn: seriesSelection(series.id))
                }
            } label: {
                LabeledContent("Complete Series", value: completeSeriesSummary)
            }
            Picker("Numbering", selection: binding(\.numbering)) {
                ForEach(GuidePublisher.allCases, id: \.self) { publisher in
                    Text(publisher.label).tag(publisher)
                }
            }
            Picker("Count copies from", selection: binding(\.preferredPublisherOnly)) {
                Text("Any publisher").tag(false)
                Text("Preferred publisher only").tag(true)
            }
            if session.savingGuide { ProgressView("Saving preferences…") }
            if !session.guideError.isEmpty { CurationNotice(message: session.guideError) }
        } header: {
            Text("Buying Guide preferences")
        } footer: {
            Text("These settings save to your profile. Numbering and publisher preferences apply to classic numbered runs.")
        }
        .disabled(session.savingGuide)
    }

    private var completeSeriesSummary: String {
        let selected = session.guidePreferences.completeSeries
        if selected.isEmpty { return "Off" }
        if selected.count == 1, let id = selected.first, let series = session.references.series(id: id) { return series.code }
        return "\(selected.count) selected"
    }

    private func seriesSelection(_ id: Int) -> Binding<Bool> {
        let selection = binding(\.completeSeries)
        return Binding(get: { selection.wrappedValue.contains(id) }, set: { enabled in
            var updated = selection.wrappedValue
            if enabled { updated.insert(id) } else { updated.remove(id) }
            selection.wrappedValue = updated
        })
    }

    private func binding<T>(_ field: WritableKeyPath<GuidePreferences, T>) -> Binding<T> {
        Binding(get: { session.guidePreferences[keyPath: field] }, set: { value in
            var next = session.guidePreferences
            next[keyPath: field] = value
            Task { await session.saveGuidePreferences(next) }
        })
    }
}
