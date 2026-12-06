import SwiftUI

struct RemoteImage: View {
    let path: String
    @EnvironmentObject private var session: LibrarySession
    @State private var display: UIImage?
    @State private var loadedKey = ""

    private var key: String { session.member["id"].text + "|" + path }

    var body: some View {
        Group {
            if let display, loadedKey == key {
                Image(uiImage: display).resizable().scaledToFit()
            } else {
                Color.clear
            }
        }
        .task(id: key) {
            let current = key
            display = nil
            guard !path.isEmpty, let loaded = try? await session.image(path),
                  !Task.isCancelled, key == current else { return }
            display = loaded
            loadedKey = current
        }
        .accessibilityHidden(true)
    }
}

struct CoverImage: View {
    let assetID: String
    let title: String
    var body: some View {
        ZStack {
            Rectangle().fill(.quaternary)
            Image(systemName: "book.closed").foregroundStyle(.secondary)
            if !assetID.isEmpty {
                RemoteImage(path: "/api/covers/" + assetID)
            }
        }
        .aspectRatio(2.0 / 3, contentMode: .fit)
        .clipShape(RoundedRectangle(cornerRadius: 4))
        .accessibilityLabel("Cover of " + title)
    }
}
