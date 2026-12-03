#if os(iOS)
import AuthenticationServices
import UIKit

extension LinbikPasetoAuthClient {
    public func signIn(presentationAnchor: UIWindow) async throws -> LinbikUser {
        try await signIn(presentationAnchor: presentationAnchor, prefersLinbikApp: false)
    }

    /// Enable the native handoff when the host forwards incoming URLs to handleCallback(_:).
    public func signIn(presentationAnchor: UIWindow, prefersLinbikApp: Bool) async throws -> LinbikUser {
        guard let scheme = options.callbackURL.scheme?.lowercased() else {
            throw LinbikAuthError.invalidConfiguration
        }
        return try await signIn { url in
            if prefersLinbikApp {
                return try await self.appAuthentication.authenticate(url, presentationAnchor: presentationAnchor)
            }
            return try await LinbikWebAuthentication.authenticate(url, callbackScheme: scheme, presentationAnchor: presentationAnchor)
        }
    }
}

extension LinbikAppAuthentication {
    /// Opens the Universal Link, falling back to a web session when iOS declines it.
    public func authenticate(_ url: URL, presentationAnchor: UIWindow) async throws -> URL {
        guard url.scheme?.lowercased() == "https", let host = url.host, !host.isEmpty,
              url.user == nil, url.password == nil,
              let scheme = LinbikAuthOptions.callbackScheme(for: callbackURL) else {
            throw LinbikAuthError.invalidConfiguration
        }
        return try await authenticate(launch: { completion in
            UIApplication.shared.open(url, options: [.universalLinksOnly: true], completionHandler: completion)
        }, web: {
            try await LinbikWebAuthentication.authenticate(url, callbackScheme: scheme, presentationAnchor: presentationAnchor)
        })
    }
}

@MainActor
public final class LinbikWebAuthentication: NSObject, ASWebAuthenticationPresentationContextProviding {
    private let anchor: UIWindow
    private var session: ASWebAuthenticationSession?
    private var continuation: CheckedContinuation<URL, Error>?

    /// Opens a backend-provided authorization URL and returns the browser callback.
    public static func authenticate(
        _ url: URL, callbackScheme: String, presentationAnchor: UIWindow
    ) async throws -> URL {
        guard url.scheme?.lowercased() == "https", let host = url.host, !host.isEmpty,
              url.user == nil, url.password == nil, !callbackScheme.isEmpty,
              !["http", "https"].contains(callbackScheme.lowercased()) else {
            throw LinbikAuthError.invalidConfiguration
        }
        return try await LinbikWebAuthentication(anchor: presentationAnchor).authenticate(url, scheme: callbackScheme)
    }

    private init(anchor: UIWindow) {
        self.anchor = anchor
    }

    public func presentationAnchor(for session: ASWebAuthenticationSession) -> ASPresentationAnchor {
        anchor
    }

    private func authenticate(_ url: URL, scheme: String) async throws -> URL {
        try await withTaskCancellationHandler {
            try Task.checkCancellation()
            return try await withCheckedThrowingContinuation { continuation in
                self.continuation = continuation
                let completion: ASWebAuthenticationSession.CompletionHandler = { [weak self] url, error in
                    Task { @MainActor in
                        if let url {
                            self?.finish(.success(url))
                        } else if (error as? ASWebAuthenticationSessionError)?.code == .canceledLogin {
                            self?.finish(.failure(CancellationError()))
                        } else {
                            self?.finish(.failure(error ?? LinbikAuthError.browserUnavailable))
                        }
                    }
                }
                let session: ASWebAuthenticationSession
                if #available(iOS 17.4, *) {
                    session = ASWebAuthenticationSession(url: url, callback: .customScheme(scheme), completionHandler: completion)
                } else {
                    session = ASWebAuthenticationSession(url: url, callbackURLScheme: scheme, completionHandler: completion)
                }
                self.session = session
                session.presentationContextProvider = self
                if !session.start() {
                    finish(.failure(LinbikAuthError.browserUnavailable))
                }
            }
        } onCancel: {
            Task { @MainActor in
                self.session?.cancel()
                self.finish(.failure(CancellationError()))
            }
        }
    }

    private func finish(_ result: Result<URL, Error>) {
        let continuation = self.continuation
        self.continuation = nil
        session = nil
        continuation?.resume(with: result)
    }
}
#endif
