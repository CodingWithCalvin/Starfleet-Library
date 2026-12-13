import SwiftUI
import PhotosUI
import ImageIO
import UniformTypeIdentifiers

private struct ProfileDraft {
    var name = ""
    var bio = ""
    var location = ""
    var series = ""
    var showAvatar = false
    var showBio = false
    var showLocation = false
    var showSeries = false

    init() {}
    init(_ profile: JSON) {
        name = profile["displayName"].text
        bio = profile["bio"].text
        location = profile["location"].text
        series = profile["favoriteSeries"].text
        let visibility = profile["collectionVisibility"]
        showAvatar = visibility["avatar"].flag
        showBio = visibility["bio"].flag
        showLocation = visibility["location"].flag
        showSeries = visibility["favoriteSeries"].flag
    }
    var payload: JSON {
        .object(["displayName": .string(name), "bio": .string(bio), "location": .string(location),
                 "favoriteSeries": .string(series), "collectionVisibility": .object([
                    "avatar": .bool(showAvatar), "bio": .bool(showBio),
                    "location": .bool(showLocation), "favoriteSeries": .bool(showSeries)])])
    }
}

struct ProfileScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @StateObject private var feedback = AccountFeedback()
    @State private var draft = ProfileDraft()
    @State private var loaded = false
    @State private var avatarURL = ""
    @State private var avatarSource = "initials"
    @State private var photo: PhotosPickerItem?
    @State private var enrollmentEmail = ""
    @State private var confirmingRevoke = false
    @State private var deleting = false
    @State private var exporting = false
    @State private var exportFile: LibraryFile?

    var body: some View {
        Form {
            if loaded {
                Section("Profile") {
                    TextField("Display name", text: $draft.name).textContentType(.nickname)
                        .onChange(of: draft.name) { feedback.clear("displayName") }
                    feedback.feedback("displayName")
                    TextField("Location", text: $draft.location)
                        .onChange(of: draft.location) { feedback.clear("location") }
                    feedback.feedback("location")
                    HStack {
                        TextField("Favorite Star Trek series", text: $draft.series)
                            .onChange(of: draft.series) { feedback.clear("favoriteSeries") }
                        Menu {
                            ForEach(session.references.series) { series in
                                Button(series.name) { draft.series = series.name }
                            }
                        } label: { Label("Choose a series", systemImage: "chevron.up.chevron.down").labelStyle(.iconOnly) }
                    }
                    feedback.feedback("favoriteSeries")
                    TextField("Bio", text: $draft.bio, axis: .vertical).lineLimit(2...6)
                        .onChange(of: draft.bio) { feedback.clear("bio") }
                    feedback.feedback("bio")
                }
                Section("Show on my shared collection") {
                    Toggle("Profile picture", isOn: $draft.showAvatar)
                    Toggle("Bio", isOn: $draft.showBio)
                    Toggle("Location", isOn: $draft.showLocation)
                    Toggle("Favorite series", isOn: $draft.showSeries)
                    Button("Save profile") {
                        feedback.run("save") {
                            let updated = try await session.put("/api/account/profile", draft.payload)
                            updateProfile(updated)
                            try await session.refreshAccount()
                            session.changed()
                            feedback.message("Profile saved.", at: "save")
                        }
                    }
                    feedback.feedback("save")
                }
                GuidePreferenceFields()
                avatarSection
            } else {
                Section {
                    if feedback.errorField == "load" { Button("Reload profile") { load() } }
                    feedback.feedback("load")
                }
            }
            AccountAppearance()
            Section("Sign-in and security") {
                if !session.member["email"].text.isEmpty { Text(session.member["email"].text).textSelection(.enabled) }
                if !session.member["hasPassword"].flag {
                    TextField("Email address", text: $enrollmentEmail).keyboardType(.emailAddress)
                        .textContentType(.emailAddress).textInputAutocapitalization(.never).autocorrectionDisabled()
                }
                feedback.feedback("email")
                Button(session.member["hasPassword"].flag ? "Send password reset email" : "Send verification email") {
                    feedback.run("security") {
                        let hasPassword = session.member["hasPassword"].flag
                        let email = hasPassword ? session.member["email"].text : enrollmentEmail
                        _ = try await session.post("/api/account/" + (hasPassword ? "forgot-password" : "enroll"),
                                                   .object(["email": .string(email.trimmingCharacters(in: .whitespacesAndNewlines))]))
                        feedback.message("Check your inbox for instructions.", at: "security")
                    }
                }
                feedback.feedback("security")
                Button("Sign out") { signOut(everywhere: false) }
                Button("Sign out everywhere", role: .destructive) { confirmingRevoke = true }
                feedback.feedback("signout")
            }
            EmailLinkEntry()
            Section("Library and sharing") {
                NavigationLink("Friends And Sharing") { FriendsScreen() }
                NavigationLink("Import Collection") { ImportsScreen() }
                Button("Export my library") {
                    feedback.run("export") {
                        let library = try await session.get("/api/collection")
                        var object = library.fields
                        object["exportedAt"] = .string(Date().ISO8601Format())
                        let encoder = JSONEncoder()
                        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
                        exportFile = LibraryFile(data: try encoder.encode(JSON.object(object)))
                        exporting = true
                    }
                }
                feedback.feedback("export")
            }
            Section("Delete account") {
                Text("Deleting your account permanently removes your collection, wishlist and notes. Your contributed book definitions stay in the shared catalog.")
                Button("Delete account", role: .destructive) { deleting = true }
                    .disabled(!session.member["hasPassword"].flag)
            }
        }
        .navigationTitle("Profile")
        .task { if !loaded { load() } }
        .disabled(feedback.active != nil)
        .sheet(isPresented: $deleting) { NavigationStack { DeleteAccountScreen() } }
        .confirmationDialog("Sign out of all sessions, including this iPhone?", isPresented: $confirmingRevoke, titleVisibility: .visible) {
            Button("Sign out everywhere", role: .destructive) { signOut(everywhere: true) }
        }
        .fileExporter(isPresented: $exporting, document: exportFile, contentType: .json, defaultFilename: "starfleet-library") { result in
            exportFile = nil
            if case .failure(let error) = result {
                feedback.errorField = "export"
                feedback.errorMessage = error.localizedDescription
            }
        }
    }

    private var avatarSection: some View {
        Section("Profile picture") {
            HStack {
                if avatarURL.isEmpty {
                    Image(systemName: "person.crop.circle").font(.largeTitle)
                } else {
                    RemoteImage(path: avatarURL).frame(width: 52, height: 52).clipShape(Circle())
                }
                Picker("Picture source", selection: $avatarSource) {
                    Text("Gravatar").tag("gravatar")
                    Text("Initials").tag("initials")
                    Text("Upload an image").tag("upload")
                }
            }
            if avatarSource == "upload" {
                PhotosPicker(selection: $photo, matching: .images) {
                    Label(photo == nil ? "Choose photo" : "Change selected photo", systemImage: "photo")
                }
                feedback.feedback("image")
            }
            if avatarSource == "gravatar" {
                Text("Using Gravatar sends a hash of your account email address to Gravatar to find your picture.")
                    .font(.footnote).foregroundStyle(.secondary)
            }
            Button(avatarSource == "upload" ? "Upload picture" : (avatarSource == "initials" ? "Use initials" : "Use Gravatar")) {
                saveAvatar()
            }.disabled(avatarSource == "upload" && photo == nil)
            feedback.feedback("picture")
        }
    }

    private func signOut(everywhere: Bool) {
        feedback.run("signout") {
            _ = try await session.post("/api/account/" + (everywhere ? "revoke-all" : "signout"))
            try await session.refreshAccount()
        }
    }
    private func load() {
        feedback.run("load") { updateProfile(try await session.loadProfile()) }
    }
    private func updateProfile(_ profile: JSON) {
        draft = ProfileDraft(profile)
        avatarURL = profile["avatarUrl"].text
        avatarSource = profile["avatarSource"].text
        loaded = true
    }

    private func saveAvatar() {
        feedback.run("picture") {
            let result: JSON
            switch avatarSource {
            case "upload":
                guard let data = try await photo?.loadTransferable(type: Data.self) else {
                    throw AccountInputError("Choose a readable image to use as your profile picture.")
                }
                let jpeg = try await Task.detached { try Self.avatarJPEG(data) }.value
                result = try await session.upload("/api/account/profile/avatar", data: jpeg, contentType: "image/jpeg", method: "PUT")
            case "gravatar": result = try await session.post("/api/account/profile/gravatar")
            default: result = try await session.delete("/api/account/profile/avatar")
            }
            avatarURL = result["avatarUrl"].text
            avatarSource = result["avatarSource"].text
            photo = nil
            try await session.refreshAccount()
            session.changed()
            feedback.message("Profile picture updated.", at: "picture")
        }
    }

    nonisolated private static func avatarJPEG(_ data: Data) throws -> Data {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
              let image = CGImageSourceCreateThumbnailAtIndex(source, 0, [
                kCGImageSourceCreateThumbnailFromImageAlways: true,
                kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceThumbnailMaxPixelSize: 1024
              ] as CFDictionary) else { throw AccountInputError("This photo could not be read.") }
        let bytes = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(bytes as CFMutableData, UTType.jpeg.identifier as CFString, 1, nil) else {
            throw AccountInputError("This photo could not be converted.")
        }
        CGImageDestinationAddImage(destination, image, [kCGImageDestinationLossyCompressionQuality: 0.88] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else { throw AccountInputError("This photo could not be converted.") }
        return bytes as Data
    }
}

private struct DeleteAccountScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    @StateObject private var feedback = AccountFeedback()
    @State private var password = ""
    @State private var confirmation = ""
    var body: some View {
        Form {
            Section {
                Text("This permanently deletes your account and personal library, including your wishlist, notes and reading progress.")
                SecureField("Current password", text: $password).textContentType(.password)
                    .onChange(of: password) { feedback.clear("password") }
                feedback.feedback("password")
                TextField("Type DELETE to confirm", text: $confirmation)
                    .textInputAutocapitalization(.characters).autocorrectionDisabled()
                    .onChange(of: confirmation) { feedback.clear("confirmation") }
                feedback.feedback("confirmation")
                Button("Permanently delete account", role: .destructive) {
                    feedback.run("delete") {
                        _ = try await session.delete("/api/account", .object(["password": .string(password), "confirmation": .string(confirmation)]))
                        password = ""
                        try await session.refreshAccount()
                        dismiss()
                    }
                }.disabled(password.isEmpty || confirmation != "DELETE")
                feedback.feedback("delete")
            }
        }
        .navigationTitle("Delete Account")
        .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } } }
        .disabled(feedback.active != nil)
    }
}
