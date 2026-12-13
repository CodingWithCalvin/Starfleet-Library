import Foundation
import SwiftUI
import ImageIO

/// Lossless envelope for the library's versioned metadata, including optional fields
/// that the server may add before a new client ships.
enum JSON: Codable, Hashable, Sendable {
    case object([String: JSON]), array([JSON]), string(String), number(Double), bool(Bool), null

    init(from decoder: Decoder) throws {
        let value = try decoder.singleValueContainer()
        if value.decodeNil() { self = .null }
        else if let bool = try? value.decode(Bool.self) { self = .bool(bool) }
        else if let number = try? value.decode(Double.self) { self = .number(number) }
        else if let string = try? value.decode(String.self) { self = .string(string) }
        else if let items = try? value.decode([JSON].self) { self = .array(items) }
        else { self = try .object(value.decode([String: JSON].self)) }
    }

    func encode(to encoder: Encoder) throws {
        var value = encoder.singleValueContainer()
        switch self {
        case .object(let fields): try value.encode(fields)
        case .array(let items): try value.encode(items)
        case .number(let number): try value.encode(number)
        case .bool(let flag): try value.encode(flag)
        case .string(let text): try value.encode(text)
        case .null: try value.encodeNil()
        }
    }

    subscript(_ key: String) -> JSON { fields[key] ?? .null }
    var fields: [String: JSON] { if case let .object(value) = self { return value }; return [:] }
    var items: [JSON] { if case let .array(value) = self { return value }; return [] }
    var text: String { if case let .string(value) = self { return value }; return "" }
    var int: Int { if case let .number(value) = self { return Int(exactly: value) ?? 0 }; return 0 }
    var flag: Bool { if case let .bool(value) = self { return value }; return false }
    var isNull: Bool { self == .null }
}

struct APIError: LocalizedError {
    let status: Int
    let message: String
    let field: String?
    var errorDescription: String? { message }
}

private final class SameOriginRedirects: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        // Every API and image route has a canonical first-party path. Fail closed
        // on redirects so a write or a CSRF header never travels to another origin.
        completionHandler(nil)
    }
}

actor LibraryAPI {
    static let production = URL(string: "https://starfleetlibrary.app")!
    let base: URL
    private let transport: URLSession

    init(base: URL = production, configuration: URLSessionConfiguration = .default) {
        self.base = base
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.timeoutIntervalForRequest = 45
        self.transport = URLSession(configuration: configuration, delegate: SameOriginRedirects(), delegateQueue: nil)
    }

    nonisolated static func endpoint(_ path: String, base: URL, query: [String: String] = [:]) throws -> URL {
        guard path.hasPrefix("/"), !path.hasPrefix("//"), !path.contains("\\"), !path.contains("#"),
              let url = URL(string: path, relativeTo: base)?.absoluteURL,
              var parts = URLComponents(url: url, resolvingAgainstBaseURL: false),
              url.scheme == base.scheme, url.host == base.host, url.port == base.port,
              url.user == nil, url.password == nil else { throw URLError(.badURL) }
        if !query.isEmpty {
            parts.queryItems = (parts.queryItems ?? []) + query.sorted(by: { $0.key < $1.key }).map { URLQueryItem(name: $0.key, value: $0.value) }
            // ASP.NET interprets a literal plus as a space in a query string.
            parts.percentEncodedQuery = parts.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        }
        guard let result = parts.url else { throw URLError(.badURL) }
        return result
    }

    func data(_ path: String, query: [String: String] = [:], method: String = "GET", body: Data? = nil,
              contentType: String? = nil, csrf: String? = nil, image: Bool = false,
              accept: String = "application/json") async throws -> (Data, HTTPURLResponse) {
        var request = URLRequest(url: try Self.endpoint(path, base: base, query: query))
        request.httpMethod = method
        request.httpBody = body
        request.setValue(image ? "image/*" : accept, forHTTPHeaderField: "Accept")
        if image { request.setValue(base.absoluteString + "/", forHTTPHeaderField: "Referer") }
        if let contentType { request.setValue(contentType, forHTTPHeaderField: "Content-Type") }
        if let csrf { request.setValue(csrf, forHTTPHeaderField: "X-CSRF-Token") }
        let (data, response) = try await transport.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        guard (200..<300).contains(http.statusCode) else {
            let payload = try? JSONDecoder().decode(JSON.self, from: data)
            let detail = payload?["error"].text ?? ""
            let field = payload?["field"].text ?? ""
            let fallback: String
            switch http.statusCode {
            case 401: fallback = "Sign in to continue."
            case 403: fallback = "Your account does not have access to this action."
            case 404: fallback = "This item could not be found."
            case 409: fallback = "This item changed. Refresh it and try again."
            case 429: fallback = "Too many requests. Please wait and try again."
            default: fallback = "The library could not complete this request (\(http.statusCode))."
            }
            throw APIError(status: http.statusCode, message: detail.isEmpty ? fallback : detail, field: field.isEmpty ? nil : field)
        }
        return (data, http)
    }

    func request(_ path: String, query: [String: String] = [:], method: String = "GET", body: Data? = nil,
                 contentType: String? = nil, csrf: String? = nil) async throws -> (value: JSON, contentLocation: String?) {
        let (data, response) = try await data(path, query: query, method: method, body: body, contentType: contentType, csrf: csrf)
        let value = data.isEmpty ? JSON.null : try JSONDecoder().decode(JSON.self, from: data)
        return (value, response.value(forHTTPHeaderField: "Content-Location"))
    }

    func thumbnail(_ path: String) async throws -> UIImage {
        let (bytes, _) = try await data(path, image: true)
        guard let source = CGImageSourceCreateWithData(bytes as CFData, nil),
              let thumb = CGImageSourceCreateThumbnailAtIndex(source, 0, [
                kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceShouldCacheImmediately: true, kCGImageSourceThumbnailMaxPixelSize: 650
              ] as CFDictionary) else { throw URLError(.cannotDecodeContentData) }
        return UIImage(cgImage: thumb)
    }
}

@MainActor
final class LibrarySession: ObservableObject {
    @Published private(set) var member: JSON = .null
    @Published private(set) var generation = 0
    private var csrf = ""
    let api: LibraryAPI
    private let images = NSCache<NSString, UIImage>()
    private struct ImageLoad {
        let task: Task<UIImage, Error>
        var viewers: Set<UUID>
    }
    private var imageLoads: [String: ImageLoad] = [:]
    @Published private(set) var references = ShelfReference.empty
    private var referenceRequest = 0
    @Published private(set) var guidePreferences = GuidePreferences()
    @Published private(set) var savingGuide = false
    @Published private(set) var guideError = ""
    private var guideRevision = 0

    @discardableResult func loadProfile() async throws -> JSON {
        let revision = guideRevision
        let profile = try await get("/api/account/profile")
        try Task.checkCancellation()
        if revision == guideRevision && !savingGuide {
            guidePreferences = GuidePreferences(profile["guidePreferences"])
        }
        return profile
    }

    func saveGuidePreferences(_ preferences: GuidePreferences) async {
        guard isSignedIn, !savingGuide, guidePreferences != preferences else { return }
        guideRevision += 1
        let revision = guideRevision
        savingGuide = true
        guideError = ""
        defer {
            if guideRevision == revision {
                guideRevision += 1
                savingGuide = false
            }
        }
        do {
            let saved = try await put("/api/account/profile/guide", preferences.payload)
            if guideRevision == revision { guidePreferences = GuidePreferences(saved) }
        } catch {
            if guideRevision == revision { guideError = "Could not save preferences. \(error.localizedDescription)" }
        }
    }

    @discardableResult func refreshReferences() async throws -> ShelfReference {
        referenceRequest += 1
        let request = referenceRequest
        let result = try await get("/api/catalog/references")
        try Task.checkCancellation()
        let snapshot = try ShelfReference(response: result)
        if request == referenceRequest && (references.series != snapshot.series || references.arcs != snapshot.arcs) {
            references = snapshot
            changed()
        }
        return snapshot
    }

    private var authorsByID: [String: CatalogAuthor] = [:]

    func catalogAuthors() async throws -> [CatalogAuthor] {
        let authors = try CatalogAuthor.directory(await get("/api/catalog/authors"))
        authorsByID = Dictionary(authors.map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        return authors
    }

    func linkedAuthors(_ ids: [String]) async throws -> [CatalogAuthor] {
        if ids.contains(where: { authorsByID[$0] == nil }) { _ = try await catalogAuthors() }
        return ids.compactMap { authorsByID[$0] }
    }

    init(api: LibraryAPI = LibraryAPI()) {
        self.api = api
        images.totalCostLimit = 40 * 1024 * 1024
    }
    var isSignedIn: Bool { !member.isNull }
    var isOwner: Bool { member["isOwner"].flag }
    var isAdmin: Bool { member["isAdmin"].flag || isOwner }
    func changed() { generation += 1 }

    func refreshAccount() async throws {
        let (value, _) = try await api.request("/api/account")
        guard !value["csrf"].text.isEmpty else { throw URLError(.cannotParseResponse) }
        csrf = value["csrf"].text
        setMember(value["member"])
    }

    private func setMember(_ next: JSON) {
        guard member != next else { return }
        let accountChanged = member["id"] != next["id"]
        member = next
        if accountChanged {
            for load in imageLoads.values { load.task.cancel() }
            imageLoads.removeAll()
            images.removeAllObjects()
            authorsByID = [:]
            guideRevision += 1
            guidePreferences = GuidePreferences()
            guideError = ""
            savingGuide = false
            changed()
        }
    }

    private func handle(_ error: Error) {
        if (error as? APIError)?.status == 401, isSignedIn { csrf = ""; setMember(.null) }
    }

    func getLocated(_ path: String, query: [String: String] = [:]) async throws -> (value: JSON, contentLocation: String?) {
        do { return try await api.request(path, query: query) }
        catch { handle(error); throw error }
    }
    func get(_ path: String, query: [String: String] = [:]) async throws -> JSON {
        try await getLocated(path, query: query).value
    }
    func download(_ path: String, accepting type: String) async throws -> Data {
        do { return try await api.data(path, accept: type).0 }
        catch { handle(error); throw error }
    }
    func post(_ path: String, _ body: JSON = .object([:]), query: [String: String] = [:]) async throws -> JSON {
        try await write(path, "POST", body, query: query)
    }
    func put(_ path: String, _ body: JSON) async throws -> JSON { try await write(path, "PUT", body) }
    func delete(_ path: String, _ body: JSON? = nil) async throws -> JSON { try await write(path, "DELETE", body) }
    private func write(_ path: String, _ method: String, _ body: JSON?, query: [String: String] = [:]) async throws -> JSON {
        try await mutate(path, method, try body.map { try JSONEncoder().encode($0) }, body == nil ? nil : "application/json", query: query)
    }
    func upload(_ path: String, data: Data, contentType: String, method: String = "POST") async throws -> JSON {
        try await mutate(path, method, data, contentType)
    }

    private func mutate(_ path: String, _ method: String, _ body: Data?, _ type: String?, query: [String: String] = [:]) async throws -> JSON {
        if csrf.isEmpty { try await refreshAccount() }
        let user = member["id"]
        do { return try await api.request(path, query: query, method: method, body: body, contentType: type, csrf: csrf).value }
        catch let error as APIError where error.status == 403 && error.message == "Refresh this page and try again." {
            // The server rejected the token before running the handler. Retry once
            // only if the refreshed session still belongs to the same member.
            try await refreshAccount()
            guard user == member["id"] else { throw error }
            return try await api.request(path, query: query, method: method, body: body, contentType: type, csrf: csrf).value
        } catch { handle(error); throw error }
    }

    func image(_ path: String) async throws -> UIImage {
        let account = member["id"]
        if let image = images.object(forKey: path as NSString) { return image }
        try Task.checkCancellation()
        let viewer = UUID()
        var load = imageLoads[path] ?? ImageLoad(task: Task { [api] in try await api.thumbnail(path) }, viewers: [])
        load.viewers.insert(viewer)
        imageLoads[path] = load
        defer { stopViewing(path, viewer) }
        let task = load.task
        let image = try await withTaskCancellationHandler {
            try await task.value
        } onCancel: {
            Task { @MainActor in self.stopViewing(path, viewer) }
        }
        guard member["id"] == account else { throw CancellationError() }
        images.setObject(image, forKey: path as NSString, cost: Int(image.size.width * image.size.height) * 4)
        try Task.checkCancellation()
        return image
    }

    private func stopViewing(_ path: String, _ viewer: UUID) {
        guard var load = imageLoads[path], load.viewers.remove(viewer) != nil else { return }
        if load.viewers.isEmpty {
            imageLoads[path] = nil
            load.task.cancel()
        } else { imageLoads[path] = load }
    }
}
