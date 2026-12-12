import SwiftUI
import UIKit

struct ShelfPicker: View {
    let title: String
    let choices: [String]
    @Binding var selection: Int
    var any = true

    var body: some View {
        Picker(title, selection: $selection) {
            if any { Text("All").tag(-1) }
            ForEach(choices.indices.sorted { choices[$0].localizedStandardCompare(choices[$1]) == .orderedAscending }, id: \.self) { i in
                Text(choices[i]).tag(i)
            }
        }
    }
}

struct ShelfFilterFields: View {
    @EnvironmentObject private var session: LibrarySession
    @Binding var filter: ShelfFilter
    var includeReading = false
    var showSort = true
    var showPublication = true
    var body: some View {
        Section("Filters") {
            Picker("Series", selection: Binding(get: { filter.series }, set: { filter.selectSeries($0, reference: session.references) })) {
                Text("All").tag(-1)
                ForEach(session.references.series) { series in Text(series.name).tag(series.id) }
            }
            Picker("Story / arc", selection: $filter.arc) {
                Text("All").tag("")
                ForEach(session.references.arcs(for: filter.series), id: \.id) { arc in
                    Text(arc.name).tag(arc.id)
                }
            }
            ShelfPicker(title: "Format", choices: CurationLabels.formats, selection: $filter.format)
            ShelfPicker(title: "Type", choices: ["Book", "Comic"], selection: $filter.kind)
            if showPublication {
                Picker("Publication classification", selection: $filter.publication) {
                    ForEach(PublicationFilter.choices, id: \.self) { choice in Text(choice.label).tag(choice) }
                }
            }
            if includeReading { ShelfPicker(title: "Reading status", choices: ShelfText.reading, selection: $filter.reading) }
            if showSort {
                Picker("Sort by", selection: $filter.sort) {
                    ForEach(ShelfSort.allCases, id: \.self) { sort in Text(sort.rawValue).tag(sort) }
                }
            }
        }
    }
}

@MainActor
enum ShelfPrint {
    static func present(title: String, text: String) {
        let formatter = UISimpleTextPrintFormatter(text: title + "\n\n" + text)
        formatter.color = .black
        formatter.font = .systemFont(ofSize: 11)
        formatter.perPageContentInsets = UIEdgeInsets(top: 36, left: 36, bottom: 36, right: 36)
        present(title: title) { $0.printFormatter = formatter }
    }

    static func buyingGuide(_ items: [GuideItem]) {
        present(title: BuyingGuidePrintRenderer.title) { $0.printPageRenderer = BuyingGuidePrintRenderer(items: items) }
    }

    private static func present(title: String, configure: (UIPrintInteractionController) -> Void) {
        guard let scene = UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }).first(where: { $0.activationState == .foregroundActive }),
              let window = scene.keyWindow else { return }
        let info = UIPrintInfo(dictionary: nil)
        info.jobName = title
        info.outputType = .general
        let printer = UIPrintInteractionController.shared
        printer.printInfo = info
        configure(printer)
        printer.present(from: CGRect(x: window.bounds.midX, y: window.bounds.midY, width: 1, height: 1), in: window, animated: true, completionHandler: nil)
    }
}

struct ShelfIdentity: View {
    let profile: JSON
    let name: String

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            ZStack {
                Circle().fill(Color.accentColor.opacity(0.15))
                let initials = name.split(separator: " ").prefix(2).compactMap(\.first).map(String.init).joined()
                Text(initials).font(.headline).accessibilityHidden(true)
                if !profile["avatarUrl"].text.isEmpty {
                    RemoteImage(path: profile["avatarUrl"].text).background(.background).clipShape(Circle())
                }
            }
            .frame(width: 46, height: 46)
            VStack(alignment: .leading, spacing: 4) {
                Text(name).font(.headline)
                if !profile["bio"].text.isEmpty { Text(profile["bio"].text).font(.subheadline) }
                if !profile["location"].text.isEmpty { Label(profile["location"].text, systemImage: "mappin").font(.caption).foregroundStyle(.secondary) }
                if !profile["favoriteSeries"].text.isEmpty { Text("Favorite series · \(profile["favoriteSeries"].text)").font(.caption).foregroundStyle(.secondary) }
            }
        }
    }
}

struct ShelfLoadError: View {
    let message: String
    let retry: () -> Void
    var body: some View {
        ContentUnavailableView {
            Label("Couldn’t load this page", systemImage: "exclamationmark.circle")
        } description: { Text(message) } actions: { Button("Try again", action: retry) }
    }
}
