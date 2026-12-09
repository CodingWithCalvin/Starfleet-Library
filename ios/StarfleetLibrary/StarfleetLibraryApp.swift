import SwiftUI

@main
struct StarfleetLibraryApp: App {
    @StateObject private var session: LibrarySession
    @AppStorage("appearance") private var appearance = "system"

    init() {
        var base = LibraryAPI.production
        var configuration = URLSessionConfiguration.default
        #if DEBUG && targetEnvironment(simulator)
        if let address = ProcessInfo.processInfo.environment["STARFLEET_TEST_SERVER"],
           let url = URL(string: address), ["localhost", "127.0.0.1"].contains(url.host ?? ""), url.scheme == "http" {
            base = url
            configuration = .ephemeral
        }
        #endif
        _session = StateObject(wrappedValue: LibrarySession(api: LibraryAPI(base: base, configuration: configuration)))
    }

    var body: some Scene {
        WindowGroup {
            LibraryTabs().environmentObject(session)
                .preferredColorScheme(appearance == "dark" ? .dark : appearance == "light" ? .light : nil)
        }
    }
}

private struct IncomingPassword: Identifiable {
    let id = UUID()
    let token: String
    let purpose: String
}

private struct LibraryTabs: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.scenePhase) private var scenePhase
    @State private var selected = "catalog"
    @State private var started = false
    @State private var wentToBackground = false
    @State private var startupError: String?
    @State private var password: IncomingPassword?
    var body: some View {
        Group {
            if started {
                TabView(selection: $selected) {
                    NavigationStack { LibraryScreen(kind: .collection) }
                        .tabItem { Label("Collection", systemImage: "books.vertical") }.tag("collection")
                    NavigationStack { LibraryScreen(kind: .catalog) }
                        .tabItem { Label("Book Catalog", systemImage: "book.closed") }.tag("catalog")
                    NavigationStack { ScanScreen() }
                        .tabItem { Label("Scan", systemImage: "barcode.viewfinder") }.tag("scan")
                    NavigationStack { if session.isSignedIn { GuideScreen() } else { AccountScreen() } }
                        .tabItem { Label("Buying Guide", systemImage: "basket") }.tag("guide")
                    NavigationStack { MoreScreen() }
                        .tabItem { Label("More", systemImage: "ellipsis.circle") }.tag("more")
                }
                // Remove previous-account navigation stacks and sheets on identity changes.
                .id(session.member["id"].text)
            } else if let startupError {
                ContentUnavailableView {
                    Label("Library unavailable", systemImage: "wifi.exclamationmark")
                } description: { Text(startupError) } actions: {
                    Button("Try again") { Task { await start() } }
                }
            } else { ProgressView("Opening Starfleet Library") }
        }
        .task { if !started { await start() } }
        .onChange(of: scenePhase) { _, phase in
            if phase == .background { wentToBackground = true }
            if phase == .active && started && wentToBackground {
                wentToBackground = false
                Task {
                    let previous = session.member["id"]
                    do {
                        try await session.refreshAccount()
                        try await session.refreshReferences()
                        if previous == session.member["id"] { session.changed() }
                    } catch { /* The visible shelf can still be refreshed manually. */ }
                }
            }
        }
        .onOpenURL { url in
            guard let link = AccountEmailLink(url: url) else { return }
            password = IncomingPassword(token: link.token, purpose: link.purpose)
        }
        .sheet(item: $password) { link in NavigationStack { PasswordLinkScreen(token: link.token, purpose: link.purpose) } }
    }

    private func start() async {
        startupError = nil
        do {
            try await session.refreshAccount()
            try await session.refreshReferences()
            selected = session.isSignedIn ? "collection" : "catalog"
            started = true
        } catch { startupError = error.localizedDescription }
    }
}

private struct MoreScreen: View {
    @EnvironmentObject private var session: LibrarySession
    var body: some View {
        List {
            Section {
                NavigationLink {
                    AccountScreen()
                } label: {
                    HStack(spacing: 12) {
                        if !session.member["avatarUrl"].text.isEmpty {
                            RemoteImage(path: session.member["avatarUrl"].text).frame(width: 38, height: 38).clipShape(Circle())
                        } else { Image(systemName: "person.crop.circle").font(.title) }
                        VStack(alignment: .leading) {
                            Text(session.isSignedIn ? session.member["displayName"].text : "Sign In").font(.headline)
                            Text(session.isSignedIn ? "Profile And Settings" : "Account And Appearance").font(.subheadline).foregroundStyle(.secondary)
                        }
                    }
                }
            }
            if session.isSignedIn {
                Section("My Library") {
                    NavigationLink { LibraryScreen(kind: .wishlist) } label: { Label("Wishlist", systemImage: "bookmark") }
                    NavigationLink { ImportsScreen() } label: { Label("Import Collection", systemImage: "square.and.arrow.down") }
                    NavigationLink { FriendsScreen() } label: { Label("Friends And Sharing", systemImage: "person.2") }
                }
                Section("Community") {
                    NavigationLink { DefinitionEditor() } label: { Label("Submit A Book", systemImage: "plus.rectangle.on.rectangle") }
                    NavigationLink { ReviewScreen(mine: true) } label: { Label("My Submissions", systemImage: "tray") }
                    NavigationLink { ReviewScreen(mine: false) } label: { Label("Review Submissions", systemImage: "checklist") }
                    NavigationLink { IncompleteMetadataScreen() } label: { Label("Incomplete Metadata", systemImage: "text.magnifyingglass") }
                    if session.isAdmin {
                        NavigationLink { AdminScreen() } label: { Label("Administration", systemImage: "person.badge.key") }
                    }
                }
            }
            Section {
                NavigationLink { PublicShelfLookup() } label: { Label("Open A Public Collection", systemImage: "person.text.rectangle") }
            }
        }
        .navigationTitle("Starfleet Library")
    }
}

struct PublicShelfLookup: View {
    @State private var text = ""
    @State private var path: String?
    @State private var error = ""
    var body: some View {
        Form {
            Section("Collection link or username") {
                TextField("Username or public collection URL", text: $text)
                    .autocorrectionDisabled().textInputAutocapitalization(.never)
                    .onChange(of: text) { _, _ in error = "" }
                if !error.isEmpty { Text(error).foregroundStyle(.red) }
                Button("Open collection") {
                    guard let route = Self.apiPath(text) else { error = "Enter a public collection link or username."; return }
                    path = route
                }
            }
        }
        .navigationTitle("Public Collection")
        .navigationDestination(item: $path) { SharedLibraryScreen(path: $0) }
    }
    static func apiPath(_ raw: String) -> String? {
        var handle = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if let url = URLComponents(string: handle), url.scheme != nil {
            guard url.scheme?.lowercased() == "https", url.host?.lowercased() == LibraryAPI.production.host,
                  url.user == nil, url.password == nil, url.port == nil else { return nil }
            let segments = url.path.split(separator: "/")
            if segments.count == 2 && segments[0] == "u" { handle = String(segments[1]) }
            else if (url.path.isEmpty || url.path == "/"),
                    let token = url.queryItems?.first(where: { $0.name == "public" })?.value,
                    token.range(of: "^[a-fA-F0-9]{32}$", options: .regularExpression) != nil {
                return "/api/public/collections/" + token
            } else { return nil }
        }
        guard (3...30).contains(handle.count),
              handle.range(of: "^[a-zA-Z0-9]+(-[a-zA-Z0-9]+)*$", options: .regularExpression) != nil else { return nil }
        return "/api/public/collections/by-handle/" + handle.lowercased()
    }
}
