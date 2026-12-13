import SwiftUI

enum GuidePublisher: String, CaseIterable {
    case pocket, titan

    var name: String { self == .pocket ? "Pocket Books" : "Titan Books" }
    var label: String { self == .pocket ? "Pocket Books (US)" : "Titan Books (UK)" }
}

struct GuidePreferences: Equatable {
    var numbering: GuidePublisher
    var preferredPublisherOnly: Bool

    init(numbering: GuidePublisher = .pocket, preferredPublisherOnly: Bool = false) {
        self.numbering = numbering
        self.preferredPublisherOnly = preferredPublisherOnly
    }

    init(_ json: JSON) {
        numbering = GuidePublisher(rawValue: json["numbering"].text) ?? .pocket
        preferredPublisherOnly = json["preferredPublisherOnly"].flag
    }

    var payload: JSON {
        .object(["numbering": .string(numbering.rawValue), "preferredPublisherOnly": .bool(preferredPublisherOnly)])
    }

    func usesTitan(_ series: Int) -> Bool { numbering == .titan && RunBook.classic(series) }
}

struct GuidePreferenceFields: View {
    @EnvironmentObject private var session: LibrarySession

    var body: some View {
        Section {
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
            Text("These settings save to your profile. They apply to classic numbered runs. Wishlist editions and story arcs stay the same.")
        }
        .disabled(session.savingGuide)
    }

    private func binding<T>(_ field: WritableKeyPath<GuidePreferences, T>) -> Binding<T> {
        Binding(get: { session.guidePreferences[keyPath: field] }, set: { value in
            var next = session.guidePreferences
            next[keyPath: field] = value
            Task { await session.saveGuidePreferences(next) }
        })
    }
}
