import SwiftUI

enum CollectionAddress {
    static func validHandle(_ name: String) -> Bool {
        (3...30).contains(name.utf8.count) &&
        name.range(of: #"^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$"#, options: .regularExpression) == name.startIndex..<name.endIndex
    }
    static func url(token: String, handle: String) -> URL? {
        guard !token.isEmpty else { return nil }
        var url = URLComponents()
        url.scheme = LibraryAPI.production.scheme
        url.host = LibraryAPI.production.host
        if validHandle(handle) { url.path = "/u/" + handle.lowercased() }
        else {
            url.path = "/"
            url.queryItems = [URLQueryItem(name: "view", value: "shared"), URLQueryItem(name: "public", value: token)]
        }
        return url.url
    }
}

struct FriendsScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @StateObject private var feedback = AccountFeedback()
    @State private var settings = JSON.null
    @State private var friendCode = ""
    @State private var handle = ""
    @State private var removePerson: JSON?
    @State private var changeSharing = false
    private var token: String { settings["publicToken"].text }
    private var relationships: [JSON] {
        settings["relationships"].items.sorted {
            $0["displayName"].text.localizedCaseInsensitiveCompare($1["displayName"].text) == .orderedAscending
        }
    }
    var body: some View {
        List {
            if settings.isNull {
                Section {
                    if feedback.errorField == "load" { Button("Retry") { load() } }
                    feedback.feedback("load")
                }
            } else {
                if feedback.errorField == "load" {
                    feedback.feedback("load")
                    Button("Reload friends") { load() }
                }
                Section("Friends") {
                    let friends = relationships.filter { $0["status"].text == "friends" }
                    if friends.isEmpty { Text("Accepted friends can browse each other’s collections.").foregroundStyle(.secondary) }
                    ForEach(friends, id: \.self) { person in
                        let id = person["id"].text
                        NavigationLink {
                            SharedLibraryScreen(path: "/api/sharing/relationships/\(id)/collection")
                        } label: { identity(person) }
                        .swipeActions {
                            Button("Remove", role: .destructive) { removePerson = person }
                        }
                        .contextMenu { Button("Remove friend", role: .destructive) { removePerson = person } }
                        feedback.feedback(id)
                    }
                }
                let requests = relationships.filter { $0["status"].text != "friends" }
                if !requests.isEmpty {
                    Section("Friend requests") {
                        ForEach(requests, id: \.self) { person in requestRow(person) }
                    }
                }
                Section("Add a friend") {
                    LabeledContent("Your friend code") {
                        Text(settings["friendCode"].text).font(.caption.monospaced()).textSelection(.enabled)
                    }
                    ShareLink(item: settings["friendCode"].text) { Label("Share friend code", systemImage: "square.and.arrow.up") }
                    TextField("Their friend code", text: $friendCode)
                        .textInputAutocapitalization(.characters).autocorrectionDisabled()
                        .onChange(of: friendCode) { feedback.clear("friendCode") }
                    feedback.feedback("friendCode")
                    Button("Send friend request") {
                        feedback.run("friendCode") {
                            let code = friendCode.trimmingCharacters(in: .whitespacesAndNewlines)
                            _ = try await session.post("/api/sharing/requests", .object(["friendCode": .string(code)]))
                            friendCode = ""
                            try await reload()
                            feedback.message("Your friends and requests are up to date.", at: "friendCode")
                        }
                    }.disabled(friendCode.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
                publicSection
            }
        }
        .navigationTitle("Friends and sharing")
        .task(id: session.member["id"].text) { load() }
        .disabled(feedback.active != nil)
        .refreshable {
            do { try await reload() }
            catch { feedback.errorField = "load"; feedback.errorMessage = error.localizedDescription }
        }
        .confirmationDialog("Remove this friend?", isPresented: Binding(
            get: { removePerson != nil }, set: { if !$0 { removePerson = nil } }
        ), titleVisibility: .visible, presenting: removePerson) { person in
            Button("Remove " + person["displayName"].text, role: .destructive) { relationshipAction(person, accept: false) }
        }
        .confirmationDialog(token.isEmpty ? "Make your collection public?" : "Turn off public sharing?", isPresented: $changeSharing, titleVisibility: .visible) {
            Button(token.isEmpty ? "Make public" : "Turn off sharing") {
                feedback.run("public") {
                    _ = try await session.put("/api/sharing/public", .object(["enabled": .bool(token.isEmpty)]))
                    try await reload()
                }
            }
        } message: {
            Text(token.isEmpty ? "Anyone with the link will be able to see your owned books and the profile details you chose to share." : "The current public link will stop working. Accepted friends will still see your collection.")
        }
    }

    private var publicSection: some View {
        Section {
            if let url = CollectionAddress.url(token: token, handle: settings["publicHandle"].text) {
                NavigationLink("View public collection") { SharedLibraryScreen(path: "/api/public/collections/" + token) }
                ShareLink(item: url) { Label("Share public link", systemImage: "square.and.arrow.up") }
                Text(url.absoluteString).font(.footnote).foregroundStyle(.secondary).textSelection(.enabled)
            }
            Button(token.isEmpty ? "Make collection public" : "Turn off public sharing") { changeSharing = true }
            feedback.feedback("public")
            TextField("Public handle", text: $handle).textInputAutocapitalization(.never).autocorrectionDisabled()
                .onChange(of: handle) { feedback.clear("handle") }
            feedback.feedback("handle")
            Button(handle.isEmpty ? "Clear handle" : "Save handle") {
                feedback.run("handle") {
                    let newHandle = handle.trimmingCharacters(in: .whitespacesAndNewlines)
                    guard newHandle.isEmpty || CollectionAddress.validHandle(newHandle) else {
                        throw AccountInputError("Use 3–30 letters or digits with single hyphens between groups.")
                    }
                    _ = try await session.put("/api/sharing/handle", .object(["handle": newHandle.isEmpty ? .null : .string(newHandle.lowercased())]))
                    try await reload()
                    feedback.message(newHandle.isEmpty ? "Handle cleared." : "Handle saved.", at: "handle")
                }
            }.disabled(handle == settings["publicHandle"].text)
        } header: { Text("Public collection") } footer: {
            Text("Wishlist, notes, ratings and reading progress stay private. You can reserve a handle while your collection is private. Changing your handle releases the old address.")
        }
    }

    @ViewBuilder private func identity(_ person: JSON) -> some View {
        HStack {
            if !person["avatarUrl"].text.isEmpty {
                RemoteImage(path: person["avatarUrl"].text).frame(width: 32, height: 32).clipShape(Circle())
            }
            Text(person["displayName"].text)
        }
    }
    @ViewBuilder private func requestRow(_ person: JSON) -> some View {
        let incoming = person["status"].text == "incoming"
        VStack(alignment: .leading, spacing: 8) {
            identity(person)
            Text(incoming ? "Wants to be friends" : "Request sent").font(.caption).foregroundStyle(.secondary)
            HStack {
                if incoming { Button("Accept") { relationshipAction(person, accept: true) } }
                Button(incoming ? "Decline" : "Cancel request", role: .destructive) { relationshipAction(person, accept: false) }
            }.buttonStyle(.borderless)
            feedback.feedback(person["id"].text)
        }
    }
    private func relationshipAction(_ person: JSON, accept: Bool) {
        let id = person["id"].text
        feedback.run(id) {
            let path = "/api/sharing/relationships/" + id
            if accept { _ = try await session.post(path + "/accept") }
            else { _ = try await session.delete(path) }
            try await reload()
        }
    }
    private func load() { feedback.run("load") { try await reload() } }
    private func reload() async throws {
        let result = try await session.get("/api/sharing")
        settings = result
        handle = result["publicHandle"].text
    }
}

/// Use the canonical token from the collection response, so actions stay bound to the shelf being displayed.
struct PublicFriendAction: View {
    let token: String
    @EnvironmentObject private var session: LibrarySession
    @State private var status = JSON.null
    @StateObject private var feedback = AccountFeedback()
    var body: some View {
        Group {
            if !session.isSignedIn {
                NavigationLink("Sign in to add friend") { AccountScreen() }
            } else {
                switch status["status"].text {
                case "self": EmptyView()
                case "none": Button("Add friend") { update(accept: false) }
                case "outgoing": Label("Request sent", systemImage: "clock")
                case "incoming": Button("Accept friend request") { update(accept: true) }
                case "friends": Label("Already friends", systemImage: "person.2")
                default:
                    if feedback.errorField != nil { Button("Retry friendship status") { load() } }
                }
                feedback.feedback("friendship")
            }
        }
        .disabled(feedback.active != nil)
        .task(id: token + session.member["id"].text) { if session.isSignedIn { load() } }
    }
    private func refresh() async throws {
        status = try await session.get("/api/sharing/public-friendship", query: ["token": token])
    }
    private func load() { feedback.run("friendship") { try await refresh() } }
    private func update(accept: Bool) {
        feedback.run("friendship") {
            do {
                if accept {
                    _ = try await session.post("/api/sharing/relationships/" + status["relationshipId"].text + "/accept")
                } else {
                    _ = try await session.post("/api/sharing/public-requests", .object(["token": .string(token)]))
                }
            } catch {
                try await refresh()
                throw error
            }
            try await refresh()
        }
    }
}
