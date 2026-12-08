import SwiftUI

struct CatalogPublishers {
    let names: [String]
    private let approvedByKey: [String: String]
    private let aliases: [String: String]
    private let labels: [String: String]

    static func clean(_ value: String) -> String {
        value.split(whereSeparator: \.isWhitespace).joined(separator: " ")
    }

    private static func key(_ name: String) -> String { clean(name).lowercased() }

    init(_ response: JSON) throws {
        guard case let .array(publishers) = response["publishers"], case let .object(rawAliases) = response["aliases"]
        else { throw URLError(.cannotParseResponse) }
        var approved: [String: String] = [:]
        for publisher in publishers {
            let name = Self.clean(publisher.text)
            if !name.isEmpty { approved[Self.key(name)] = name }
        }
        approvedByKey = approved
        var aliases: [String: String] = [:]
        for (raw, value) in rawAliases {
            let canonical = Self.clean(value.text)
            if !canonical.isEmpty { aliases[Self.key(raw)] = approved[Self.key(canonical)] ?? canonical }
        }
        var labels: [String: String] = [:]
        for (name, value) in response["labels"].fields {
            let label = Self.clean(value.text)
            if let canonical = approved[Self.key(name)], !label.isEmpty {
                labels[canonical] = label
                aliases[Self.key(label)] = canonical
            }
        }
        self.aliases = aliases
        self.labels = labels
        names = approved.values.sorted {
            (labels[$0] ?? $0).localizedStandardCompare(labels[$1] ?? $1) == .orderedAscending
        }
    }

    func preferredName(for raw: String) -> String {
        let key = Self.key(raw)
        return aliases[key] ?? approvedByKey[key] ?? Self.clean(raw)
    }

    func isApproved(_ name: String) -> Bool { approvedByKey[Self.key(preferredName(for: name))] != nil }

    func displayName(for raw: String) -> String {
        let name = preferredName(for: raw)
        return labels[name] ?? name
    }

    func matching(_ query: String) -> [String] {
        let key = Self.key(query)
        guard !key.isEmpty else { return names }
        let alternate = Set(aliases.filter { $0.key.contains(key) }.map { $0.value })
        return names.filter { Self.key($0).contains(key) || alternate.contains($0) }
    }
}

struct PublisherSelectionSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Binding var value: String
    let directory: CatalogPublishers?
    let loadError: String
    let retry: () async -> Void
    @State private var query = ""

    init(value: Binding<String>, directory: CatalogPublishers?, loadError: String, retry: @escaping () async -> Void) {
        _value = value
        self.directory = directory
        self.loadError = loadError
        self.retry = retry
        let current = value.wrappedValue
        _query = State(initialValue: directory?.isApproved(current) == false ? current : "")
    }

    private var entered: String { directory?.preferredName(for: query) ?? CatalogPublishers.clean(query) }

    var body: some View {
        NavigationStack {
            List {
                if let directory {
                    Section("Approved publishers") {
                        let matches = directory.matching(query)
                        if matches.isEmpty { Text("No matching approved publishers.").foregroundStyle(.secondary) }
                        ForEach(matches, id: \.self) { name in
                            Button { choose(name) } label: {
                                HStack {
                                    Text(directory.displayName(for: name))
                                    Spacer()
                                    if directory.preferredName(for: value) == name { Image(systemName: "checkmark") }
                                }
                            }.accessibilityAddTraits(directory.preferredName(for: value) == name ? .isSelected : [])
                        }
                    }
                } else if !loadError.isEmpty {
                    Section {
                        CurationNotice(message: loadError)
                        Button("Retry publisher list") { Task { await retry() } }
                    }
                } else {
                    ProgressView("Loading publishers")
                }
                if !entered.isEmpty && directory?.isApproved(entered) != true {
                    Section {
                        if entered.utf16.count <= 300 {
                            Button(directory == nil ? "Use “\(entered)”" : "Propose “\(entered)”") { choose(entered) }
                        } else {
                            CurationNotice(message: "Use a publisher name of 300 characters or fewer.")
                        }
                    } footer: { Text("New publisher names are reviewed with the book definition.") }
                }
            }
            .searchable(text: $query, prompt: "Find or propose a publisher")
            .navigationTitle("Choose Publisher").navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } } }
        }
    }

    private func choose(_ name: String) {
        value = name
        dismiss()
    }
}
