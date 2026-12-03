import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

public struct LinbikAuthOptions: Sendable {
    public let backendURL: URL
    public let clientName: String
    public let callbackURL: URL
    public var loginPath = "/api/linbik/login"
    public var callbackPath = "/api/linbik/callback"
    public var refreshPath = "/api/linbik/refresh"
    public var logoutPath = "/api/linbik/logout"

    public init(backendURL: URL, clientName: String = "MobileIos", callbackURL: URL) {
        self.backendURL = backendURL
        self.clientName = clientName
        self.callbackURL = callbackURL
    }

    static func callbackScheme(for url: URL) -> String? {
        guard let callback = URLComponents(url: url, resolvingAgainstBaseURL: false),
              let scheme = callback.scheme?.lowercased(), !["http", "https"].contains(scheme),
              let host = callback.host, !host.isEmpty, !callback.path.isEmpty,
              callback.query == nil, callback.fragment == nil, callback.user == nil,
              callback.password == nil, callback.port == nil else { return nil }
        return scheme
    }
}

public struct LinbikUser: Decodable, Sendable {
    public let userId: UUID
    public let username: String
    public let displayName: String?
    public let integrations: [String]
}

public enum LinbikAuthError: Error, LocalizedError, Equatable {
    case invalidConfiguration
    case operationInProgress
    case browserUnavailable
    case invalidCallback
    case invalidResponse
    case backend(status: Int, message: String?)

    public var errorDescription: String? {
        switch self {
        case .invalidConfiguration: return "Check the Linbik backend URL, endpoint paths and callback URL."
        case .operationInProgress: return "A Linbik request is already in progress."
        case .browserUnavailable: return "Unable to open the Linbik sign-in page."
        case .invalidCallback: return "Linbik returned an invalid sign-in callback."
        case .invalidResponse: return "The Linbik backend returned an invalid response."
        case let .backend(status, message): return message ?? "The Linbik backend returned HTTP \(status)."
        }
    }
}

@MainActor
public final class LinbikPasetoAuthClient {
    let options: LinbikAuthOptions
    private let session: URLSession
    private var operationInProgress = false
    lazy var appAuthentication = LinbikAppAuthentication(callbackURL: options.callbackURL)

    /// Use the same cookie-enabled session for this client and protected API requests.
    public init(options: LinbikAuthOptions, session: URLSession = .shared) throws {
        guard let backend = URLComponents(url: options.backendURL, resolvingAgainstBaseURL: false),
              backend.scheme?.lowercased() == "https", let backendHost = backend.host, !backendHost.isEmpty,
              backend.query == nil, backend.fragment == nil, backend.user == nil, backend.password == nil,
              LinbikAuthOptions.callbackScheme(for: options.callbackURL) != nil,
              !options.clientName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            throw LinbikAuthError.invalidConfiguration
        }
        self.options = options
        self.session = session
    }

    func signIn(authenticate: (URL) async throws -> URL) async throws -> LinbikUser {
        try beginOperation()
        defer { operationInProgress = false }

        let login: LoginResponse = try await fetch(path: options.loginPath, query: [
            URLQueryItem(name: "name", value: options.clientName)
        ]).requiredData()
        guard login.redirectPath.scheme?.lowercased() == "https", let host = login.redirectPath.host, !host.isEmpty,
              login.redirectPath.user == nil, login.redirectPath.password == nil else {
            throw LinbikAuthError.invalidResponse
        }

        let callback = try await authenticate(login.redirectPath)
        try Task.checkCancellation()
        let query = try Self.callbackQuery(from: callback, expected: options.callbackURL)
        return try await fetch(path: options.callbackPath, query: query).requiredData()
    }

    public func refresh() async throws -> LinbikUser {
        try beginOperation()
        defer { operationInProgress = false }
        return try await fetch(path: options.refreshPath, method: "POST").requiredData()
    }

    public func signOut() async throws {
        try beginOperation()
        defer { operationInProgress = false }
        let _: Response<EmptyResponse> = try await fetch(path: options.logoutPath)
    }

    private func beginOperation() throws {
        try Task.checkCancellation()
        guard !operationInProgress else { throw LinbikAuthError.operationInProgress }
        operationInProgress = true
    }

    /// Forward incoming URLs here from onOpenURL or the UIKit scene delegate.
    @discardableResult
    public func handleCallback(_ url: URL) -> Bool {
        appAuthentication.handleCallback(url)
    }

    static func callbackQuery(from url: URL, expected: URL) throws -> [URLQueryItem] {
        guard let callback = URLComponents(url: url, resolvingAgainstBaseURL: false),
              callback.scheme?.lowercased() == expected.scheme?.lowercased(),
              callback.host?.lowercased() == expected.host?.lowercased(), callback.path == expected.path,
              callback.fragment == nil, callback.user == nil, callback.password == nil, callback.port == nil else {
            throw LinbikAuthError.invalidCallback
        }

        let query = callback.queryItems ?? []
        let codes = query.filter { $0.name == "code" }
        let errors = query.filter { $0.name == "error" }
        if errors.isEmpty, codes.count == 1, let code = codes.first?.value, !code.isEmpty {
            return codes
        }
        let states = query.filter { $0.name == "state" }
        if codes.isEmpty, errors.count == 1, let error = errors.first?.value, !error.isEmpty,
           states.count == 1, let state = states.first?.value, !state.isEmpty {
            return errors + states
        }
        throw LinbikAuthError.invalidCallback
    }

    private func fetch<Payload: Decodable>(
        path: String,
        method: String = "GET",
        query: [URLQueryItem] = []
    ) async throws -> Response<Payload> {
        let segments = path.split(separator: "/")
        guard path.hasPrefix("/"), !path.hasPrefix("//"), !segments.isEmpty,
              segments.allSatisfy({ $0 != "." && $0 != ".." }),
              !path.contains("?"), !path.contains("#"), !path.contains("\\"),
              var url = URLComponents(url: options.backendURL, resolvingAgainstBaseURL: false) else {
            throw LinbikAuthError.invalidConfiguration
        }
        let prefix = url.path.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let basePath = prefix.isEmpty ? "" : "/" + prefix
        url.path = basePath + path
        url.queryItems = query.isEmpty ? nil : query
        // Default form decoders treat a literal plus as a space.
        url.percentEncodedQuery = url.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        guard let endpoint = url.url else { throw LinbikAuthError.invalidConfiguration }

        var request = URLRequest(url: endpoint)
        request.httpMethod = method
        request.cachePolicy = .reloadIgnoringLocalCacheData
        request.setValue("application/json", forHTTPHeaderField: "Accept")

        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw LinbikAuthError.invalidResponse }
        let decoder = JSONDecoder()
        let status = http.statusCode
        guard (200..<300).contains(status) else {
            let failure = try? decoder.decode(Response<EmptyResponse>.self, from: data)
            throw LinbikAuthError.backend(status: status, message: failure?.friendlyMessage?.message)
        }
        guard let envelope = try? decoder.decode(Response<Payload>.self, from: data) else {
            throw LinbikAuthError.invalidResponse
        }
        guard envelope.isSuccess else {
            throw LinbikAuthError.backend(status: status, message: envelope.friendlyMessage?.message)
        }
        return envelope
    }
}

private struct LoginResponse: Decodable {
    let redirectPath: URL
}

private struct EmptyResponse: Decodable {}

private struct Response<Payload: Decodable>: Decodable {
    struct FriendlyMessage: Decodable {
        let message: String?
    }

    let isSuccess: Bool
    let data: Payload?
    let friendlyMessage: FriendlyMessage?

    func requiredData() throws -> Payload {
        guard let data else { throw LinbikAuthError.invalidResponse }
        return data
    }
}
