import SwiftUI

extension JSON {
    var recordID: String { CurationLabels.value(self["id"]) }
}

enum CurationLabels {
    static let formats = ["Paperback", "Hardcover", "E-book", "Audiobook"]
    static let types = ["Novel", "Comic", "Reference book", "Technical manual", "Guide", "Other licensed publication"]
    static let series = ["The Original Series", "The Next Generation", "Deep Space Nine", "Voyager", "Enterprise", "Discovery", "Picard", "Other / Crossover", "Strange New Worlds", "Titan", "New Frontier", "Vanguard", "Seekers", "Starfleet Corps of Engineers", "Department of Temporal Investigations", "Lower Decks", "Prodigy", "The Animated Series"]
    static let states = ["Pending", "Approved", "Rejected", "Superseded"]
    static let labels = [
        "title": "Title", "authors": "Authors", "isbn": "ISBN", "publisherIdentifier": "Publisher / issue identifier",
        "format": "Format", "publicationType": "Publication type", "kind": "Kind", "series": "Series",
        "bookNumber": "Series number", "storyArcId": "Story / arc collection", "storyArcPart": "Part number",
        "publisher": "Publisher", "publicationYear": "Publication year", "edition": "Edition description",
        "pageCount": "Pages", "officialSourceUrl": "Publisher or license-holder page",
        "eligibilityNotes": "Source note", "coverAssetId": "Cover artwork"
    ]

    static func value(_ value: JSON) -> String {
        switch value {
        case let .string(s): return s
        case let .number(n): return n.rounded() == n ? String(format: "%.0f", n) : String(n)
        case let .bool(b): return b ? "Yes" : "No"
        default: return ""
        }
    }

    static func choice(_ names: [String], _ value: JSON) -> String {
        guard case let .number(n) = value, names.indices.contains(Int(n)) else { return "Unspecified" }
        return names[Int(n)]
    }

    static func authorCredit(_ text: String) -> String {
        text.components(separatedBy: ";")
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
            .joined(separator: ", ")
    }

    static func display(_ field: String, _ json: JSON) -> String {
        switch field {
        case "authors": return authorCredit(json.text)
        case "kind": return choice(["Book", "Comic"], json)
        case "format": return choice(formats, json)
        case "publicationType": return choice(types, json)
        case "series": return choice(series, json)
        case "storyArcPart" where !json.isNull && json.int == 0: return "Omnibus"
        case "storyArcId": return json.text.replacingOccurrences(of: "-", with: " ").capitalized
        default: return value(json)
        }
    }

    static func approval(_ source: String) -> String {
        switch source {
        case "administrator": return "Approved by administrator"
        case "initialImport": return "Initial catalog approval"
        case "community": return "Approved by community"
        default: return "Approved"
        }
    }

    static func date(_ raw: JSON) -> String {
        if case let .number(milliseconds) = raw {
            return Date(timeIntervalSince1970: milliseconds / 1000).formatted(date: .abbreviated, time: .shortened)
        }
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let date = formatter.date(from: raw.text) ?? ISO8601DateFormatter().date(from: raw.text)
        return date?.formatted(date: .abbreviated, time: .shortened) ?? raw.text
    }

    static func unpack(_ json: JSON) -> JSON {
        guard case let .string(encoded) = json else { return json }
        return (try? JSONDecoder().decode(JSON.self, from: Data(encoded.utf8))) ?? .null
    }
}

struct CurationNotice: View {
    let message: String
    var body: some View {
        if !message.isEmpty {
            Label(message, systemImage: "exclamationmark.circle")
                .font(.footnote).foregroundStyle(.red)
                .accessibilityElement(children: .ignore)
                .accessibilityLabel("Error. " + message)
        }
    }
}

struct CurationAction: View {
    let title: String
    var role: ButtonRole? = nil
    var disabled = false
    let perform: @MainActor () async throws -> Void
    @State private var running = false
    @State private var error = ""

    init(title: String, role: ButtonRole? = nil, disabled: Bool = false, perform: @escaping @MainActor () async throws -> Void) {
        self.title = title
        self.role = role
        self.disabled = disabled
        self.perform = perform
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Button(role: role) {
                guard !running else { return }
                running = true
                error = ""
                Task { @MainActor in
                    defer { running = false }
                    do { try await perform() }
                    catch is CancellationError {}
                    catch { self.error = error.localizedDescription }
                }
            } label: {
                HStack {
                    Text(title)
                    if running { ProgressView().controlSize(.small) }
                }
            }
            .disabled(running || disabled)
            CurationNotice(message: error)
        }
    }
}

struct CurationPerson: View {
    let name: String
    let avatar: String
    var body: some View {
        HStack {
            if !avatar.isEmpty {
                RemoteImage(path: avatar).frame(width: 30, height: 30).clipShape(Circle())
                    .accessibilityHidden(true)
            }
            Text(name)
        }
    }
}

struct MetadataRows: View {
    let metadata: JSON
    var body: some View {
        if !metadata["coverAssetId"].text.isEmpty {
            CoverImage(assetID: metadata["coverAssetId"].text, title: metadata["title"].text)
                .frame(width: 90, height: 140)
        }
        ForEach(["title", "authors", "format", "isbn", "publisherIdentifier", "publicationType", "series", "bookNumber", "storyArcId", "storyArcPart", "publisher", "publicationYear", "edition", "pageCount", "eligibilityNotes"], id: \.self) { key in
            let value = CurationLabels.display(key, metadata[key])
            if !value.isEmpty {
                LabeledContent(CurationLabels.labels[key] ?? key, value: value)
            }
        }
        if let url = URL(string: metadata["officialSourceUrl"].text), url.scheme?.lowercased() == "https" {
            Link("Publisher or license-holder page", destination: url)
        }
    }
}

/// Loads a server-backed screen again when a mutation changes the shared session generation.
struct CurationContent<Content: View>: View {
    @EnvironmentObject private var session: LibrarySession
    let path: String
    var query: [String: String] = [:]
    @ViewBuilder let content: (JSON) -> Content
    @State private var value: JSON?
    @State private var loadedSource = ""
    @State private var failure = ""
    @State private var retry = 0

    init(path: String, query: [String: String] = [:], @ViewBuilder content: @escaping (JSON) -> Content) {
        self.path = path
        self.query = query
        self.content = content
    }

    private var source: String {
        let items = query.sorted { $0.key < $1.key }.map { URLQueryItem(name: $0.key, value: $0.value) }
        var components = URLComponents()
        components.queryItems = items
        return "\(session.member["id"].text)|\(path)?\(components.percentEncodedQuery ?? "")"
    }
    private var key: String { "\(source)#\(session.generation)-\(retry)" }
    var body: some View {
        Group {
            if !failure.isEmpty {
                ContentUnavailableView {
                    Label("Couldn’t load this page", systemImage: "wifi.exclamationmark")
                } description: { Text(failure) } actions: { Button("Try again") { retry += 1 } }
            } else if let value, source == loadedSource {
                content(value)
            } else {
                ProgressView()
            }
        }
        .task(id: key) {
            let requested = key
            failure = ""
            do {
                let result = try await session.get(path, query: query)
                try Task.checkCancellation()
                if key == requested { loadedSource = source; value = result }
            } catch {
                if !Task.isCancelled && key == requested { failure = error.localizedDescription }
            }
        }
        .refreshable {
            let requested = key
            do {
                let fresh = try await session.get(path, query: query)
                try Task.checkCancellation()
                guard key == requested else { return }
                loadedSource = source
                value = fresh
                failure = ""
            } catch { if !Task.isCancelled { failure = error.localizedDescription } }
        }
    }
}

struct ReasonScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    let title: String
    let detail: String
    let path: String
    var fields: [String: JSON] = [:]
    var destructive = false
    var verifies = false
    let work: ProposalWorkReview?
    var requiresReason = true
    var success: (() -> Void)? = nil
    @State private var reason = ""
    @State private var license = false
    @State private var metadata = false
    @State private var confirmsLink = false
    @State private var confirmsCover = false
    @StateObject private var feedback = AccountFeedback()

    init(title: String, detail: String, path: String, fields: [String: JSON] = [:], destructive: Bool = false,
         verifies: Bool = false, requiresReason: Bool = true, work: ProposalWorkReview? = nil, success: (() -> Void)? = nil) {
        self.title = title
        self.detail = detail
        self.path = path
        self.fields = fields
        self.destructive = destructive
        self.verifies = verifies
        self.work = work
        self.requiresReason = requiresReason
        self.success = success
    }

    var body: some View {
        Form {
            if let work, work.linksEditions {
                Section(work.heading) {
                    Text(detail)
                    if let note = work.existingLinksNote { Text(note).font(.footnote).foregroundStyle(.secondary) }
                }
                Section(work.editionLabels.first) { EditionLinkFacts(metadata: work.source) }
                Section(work.editionLabels.second) { EditionLinkFacts(metadata: work.link["targetEdition"]["metadata"]) }
            } else {
                Section { Text(detail) }
            }
            if let work, work.changesCover { FeaturedCoverComparison(change: work.cover) }
            if verifies {
                Toggle("I verified this is an officially licensed Star Trek publication.", isOn: $license)
                    .onChange(of: license) { _, _ in feedback.clear("confirmsLicense") }
                feedback.feedback("confirmsLicense")
                Toggle("I checked the edition, ISBN, format, artwork, and metadata.", isOn: $metadata)
                    .onChange(of: metadata) { _, _ in feedback.clear("confirmsMetadata") }
                feedback.feedback("confirmsMetadata")
                if work?.linksEditions == true {
                    Toggle("I verified these are two editions of the same book or comic.", isOn: $confirmsLink)
                        .onChange(of: confirmsLink) { _, _ in feedback.clear("confirmsWorkLink") }
                    feedback.feedback("confirmsWorkLink")
                }
                if work?.changesCover == true {
                    Toggle("I verified this artwork should be the featured cover for this work.", isOn: $confirmsCover)
                        .onChange(of: confirmsCover) { _, _ in feedback.clear("confirmsWorkCover") }
                    feedback.feedback("confirmsWorkCover")
                }
            }
            if requiresReason || verifies {
                Section(requiresReason ? "Reason" : "Reason (optional)") {
                    TextField("Reason", text: $reason, axis: .vertical).lineLimit(3...8)
                        .onChange(of: reason) { _, _ in feedback.clear("reason") }
                    feedback.feedback("reason")
                }
            }
            Button(title, role: destructive ? .destructive : nil) {
                feedback.run("decision") {
                    var body = fields
                    if requiresReason || verifies { body["reason"] = .string(reason) }
                    if verifies {
                        body["confirmsLicense"] = .bool(license)
                        body["confirmsMetadata"] = .bool(metadata)
                        if let work {
                            body.merge(work.confirmationFields(linkConfirmed: confirmsLink, coverConfirmed: confirmsCover)) { _, new in new }
                        }
                    }
                    _ = try await session.post(path, .object(body))
                    session.changed()
                    dismiss()
                    success?()
                }
            }.disabled(feedback.active != nil || (requiresReason && reason.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                || (verifies && !(license && metadata)) || work?.allowsApproval(linkConfirmed: confirmsLink, coverConfirmed: confirmsCover) == false)
            feedback.feedback("decision")
        }
        .navigationTitle(title).navigationBarTitleDisplayMode(.inline)
    }
}
