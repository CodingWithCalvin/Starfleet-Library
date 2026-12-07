import SwiftUI
import UniformTypeIdentifiers

/// Account emails carry a single-use token in their fragment. Keep it in memory only.
struct AccountEmailLink: Identifiable {
    let purpose: String
    let token: String
    var id: String { token }

    init?(url: URL) {
        guard let parts = URLComponents(url: url, resolvingAgainstBaseURL: false),
              parts.scheme?.lowercased() == "https", parts.host?.lowercased() == LibraryAPI.production.host,
              parts.user == nil, parts.password == nil, parts.port == nil || parts.port == 443,
              parts.path == "/" || parts.path.isEmpty,
              let purpose = parts.queryItems?.first(where: { $0.name == "auth" })?.value,
              ["verify", "reset"].contains(purpose), let fragment = parts.percentEncodedFragment
        else { return nil }
        var values = URLComponents()
        values.percentEncodedQuery = fragment
        guard let token = values.queryItems?.first(where: { $0.name == "token" })?.value,
              !token.isEmpty, token.count <= 512 else { return nil }
        self.purpose = purpose
        self.token = token
    }
}

@MainActor
final class AccountFeedback: ObservableObject {
    @Published var active: String?
    @Published var errorField: String?
    @Published var errorMessage = ""
    @Published var noticeField: String?
    @Published var noticeMessage = ""

    func clear(_ field: String) {
        if errorField == field { errorField = nil }
        if noticeField == field { noticeField = nil }
    }

    func message(_ text: String, at field: String) {
        noticeField = field
        noticeMessage = text
    }

    func run(_ field: String, _ action: @escaping @MainActor () async throws -> Void) {
        guard active == nil else { return }
        active = field
        errorField = nil
        noticeField = nil
        Task {
            defer { active = nil }
            do { try await action() }
            catch is CancellationError { }
            catch {
                errorField = (error as? APIError)?.field ?? field
                errorMessage = error.localizedDescription
            }
        }
    }

    @ViewBuilder func feedback(_ field: String) -> some View {
        if errorField == field {
            Label(errorMessage, systemImage: "exclamationmark.circle").font(.footnote).foregroundStyle(.red)
        }
        if noticeField == field {
            Text(noticeMessage).font(.footnote).foregroundStyle(.secondary)
        }
        if active == field { ProgressView().controlSize(.small) }
    }
}

struct AccountInputError: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

struct LibraryFile: FileDocument {
    static var readableContentTypes: [UTType] { [.json, .libraryWorkbook] }
    let data: Data
    init(data: Data) { self.data = data }
    init(configuration: ReadConfiguration) throws {
        guard let data = configuration.file.regularFileContents else { throw CocoaError(.fileReadCorruptFile) }
        self.data = data
    }
    func fileWrapper(configuration: WriteConfiguration) throws -> FileWrapper { FileWrapper(regularFileWithContents: data) }
}

struct AccountAppearance: View {
    @AppStorage("appearance") private var appearance = "system"
    var body: some View {
        Section("Appearance") {
            Picker("Theme", selection: $appearance) {
                Text("Dark").tag("dark")
                Text("Light").tag("light")
                Text("System").tag("system")
            }
        }
    }
}

struct AccountScreen: View {
    @EnvironmentObject private var session: LibrarySession
    var body: some View {
        if session.isSignedIn { ProfileScreen().id(session.member["id"].text) }
        else { LoginScreen() }
    }
}

private enum LoginPurpose: String {
    case login, register, reset = "forgot-password"
    var title: String {
        switch self {
        case .login: return "Sign in"
        case .register: return "Create an account"
        case .reset: return "Reset password"
        }
    }
}
private struct LoginScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @StateObject private var feedback = AccountFeedback()
    @State private var purpose = LoginPurpose.login
    @State private var email = ""
    @State private var password = ""

    var body: some View {
        Form {
            Section(purpose.title) {
                TextField("Email address", text: $email).keyboardType(.emailAddress).textContentType(.username)
                    .autocorrectionDisabled().textInputAutocapitalization(.never)
                    .onChange(of: email) { feedback.clear("email") }
                feedback.feedback("email")
                if purpose == .login {
                    SecureField("Password", text: $password).textContentType(.password)
                        .onChange(of: password) { feedback.clear("password") }
                    feedback.feedback("password")
                }
                Button(purpose == .login ? "Sign in" : (purpose == .reset ? "Send reset link" : "Send verification link")) {
                    submit()
                }
                .disabled(email.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || (purpose == .login && password.isEmpty))
                feedback.feedback("login")
            }
            Section {
                if purpose != .login { Button("Back to sign in") { change(.login) } }
                if purpose != .register { Button("Create an account") { change(.register) } }
                if purpose != .reset { Button("Forgot password?") { change(.reset) } }
            }
            EmailLinkEntry()
            AccountAppearance()
        }
        .navigationTitle("Account")
        .disabled(feedback.active != nil)
    }

    private func change(_ newPurpose: LoginPurpose) {
        password = ""
        feedback.errorField = nil
        feedback.noticeField = nil
        purpose = newPurpose
    }

    private func submit() {
        feedback.run("login") {
            var values: [String: JSON] = ["email": .string(email.trimmingCharacters(in: .whitespacesAndNewlines))]
            if purpose == .login { values["password"] = .string(password) }
            _ = try await session.post("/api/account/" + purpose.rawValue, .object(values))
            if purpose == .login {
                password = ""
                try await session.refreshAccount()
            } else {
                feedback.message(purpose == .reset
                    ? "If this address has an account, you’ll receive a password reset link."
                    : "Check your inbox for a link to verify your email and set a password.", at: "login")
            }
        }
    }
}

struct EmailLinkEntry: View {
    @State private var input = ""
    @State private var link: AccountEmailLink?
    @State private var invalid = false
    var body: some View {
        Section {
            DisclosureGroup("Use a link from your email") {
                SecureField("Paste verification or reset link", text: $input)
                    .keyboardType(.URL).textInputAutocapitalization(.never).autocorrectionDisabled()
                    .onChange(of: input) { invalid = false }
                if invalid { Text("Paste the full Starfleet Library verification or reset link.").foregroundStyle(.red) }
                Button("Continue") {
                    guard let url = URL(string: input.trimmingCharacters(in: .whitespacesAndNewlines)),
                          let parsed = AccountEmailLink(url: url) else { invalid = true; return }
                    input = ""
                    link = parsed
                }.disabled(input.isEmpty)
            }
        }
        .sheet(item: $link) { action in
            NavigationStack { PasswordLinkScreen(token: action.token, purpose: action.purpose) }
        }
    }
}

struct PasswordLinkScreen: View {
    let token: String
    let purpose: String
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    @StateObject private var feedback = AccountFeedback()
    @State private var password = ""
    @State private var displayName = ""
    @State private var completed = false
    @State private var requestAnother = false
    @State private var email = ""
    var body: some View {
        Form {
            if completed {
                Section {
                    Text(purpose == "verify" ? "Your email is verified and you’re signed in." : "Your password has been reset. Sign in with your new password.")
                    Button("Done") { dismiss() }
                }
            } else if requestAnother {
                Section("Request a new link") {
                    TextField("Email address", text: $email).keyboardType(.emailAddress).textContentType(.emailAddress)
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                    feedback.feedback("email")
                    Button("Send link") {
                        feedback.run("request") {
                            let path = purpose == "reset" ? "forgot-password" : (session.isSignedIn ? "enroll" : "register")
                            _ = try await session.post("/api/account/" + path, .object(["email": .string(email.trimmingCharacters(in: .whitespacesAndNewlines))]))
                            feedback.message("Check your inbox for the new link.", at: "request")
                        }
                    }.disabled(email.isEmpty)
                    feedback.feedback("request")
                }
            } else {
                Section {
                    if purpose == "verify" && !session.isSignedIn {
                        TextField("Display name (optional)", text: $displayName).textContentType(.nickname)
                        feedback.feedback("displayName")
                    }
                    SecureField("New password", text: $password).textContentType(.newPassword)
                        .onChange(of: password) { feedback.clear("password") }
                    feedback.feedback("password")
                    Button(purpose == "verify" ? "Verify email and sign in" : "Save new password") {
                        feedback.run("confirm") {
                            var payload: [String: JSON] = ["token": .string(token), "password": .string(password)]
                            if !displayName.isEmpty { payload["displayName"] = .string(displayName) }
                            _ = try await session.post("/api/account/" + (purpose == "verify" ? "verify" : "reset-password"), .object(payload))
                            password = ""
                            try await session.refreshAccount()
                            completed = true
                        }
                    }.disabled(!(15...128).contains(password.utf16.count))
                    feedback.feedback("confirm")
                } footer: { Text("Use a password of 15 to 128 characters.") }
                Button("Request another link") { requestAnother = true }
            }
        }
        .disabled(feedback.active != nil)
        .navigationTitle(purpose == "verify" ? "Set Your Password" : "Reset Password")
    }
}
