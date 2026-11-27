#if os(iOS)
import AuthenticationServices
import UIKit

extension LinbikPasetoAuthClient {
    public func signIn(presentationAnchor: UIWindow) async throws -> LinbikUser {
        guard let scheme = options.callbackURL.scheme?.lowercased() else {
            throw LinbikAuthError.invalidConfiguration
        }
        return try await signIn { url in
            try await LinbikWebAuthentication(anchor: presentationAnchor).authenticate(url, scheme: scheme)
        }
    }
}

@MainActor
private final class LinbikWebAuthentication: NSObject, ASWebAuthenticationPresentationContextProviding {
    private let anchor: UIWindow
    private var session: ASWebAuthenticationSession?
    private var continuation: CheckedContinuation<URL, Error>?

    init(anchor: UIWindow) {
        self.anchor = anchor
    }

    func presentationAnchor(for session: ASWebAuthenticationSession) -> ASPresentationAnchor {
        anchor
    }

    func authenticate(_ url: URL, scheme: String) async throws -> URL {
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
