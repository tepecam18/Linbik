import Foundation

/// Keep one instance for both authenticate(_:presentationAnchor:) and incoming callback URLs.
@MainActor
public final class LinbikAppAuthentication {
    let callbackURL: URL
    private var attempt: LinbikAppHandoff?

    public init(callbackURL: URL) {
        self.callbackURL = callbackURL
    }

    func authenticate(
        launch: (@escaping @MainActor (Bool) -> Void) -> Void,
        web: () async throws -> URL
    ) async throws -> URL {
        guard attempt == nil else { throw LinbikAuthError.operationInProgress }
        let handoff = LinbikAppHandoff()
        attempt = handoff
        defer { attempt = nil }
        let callback = try await handoff.open(launch)
        try Task.checkCancellation()
        if let callback { return callback }
        let webCallback = try await web()
        _ = try LinbikPasetoAuthClient.callbackQuery(from: webCallback, expected: callbackURL)
        return webCallback
    }

    @discardableResult
    public func handleCallback(_ url: URL) -> Bool {
        guard let attempt,
              (try? LinbikPasetoAuthClient.callbackQuery(from: url, expected: callbackURL)) != nil
        else { return false }
        return attempt.receive(url)
    }
}

/// One attempt to open Linbik Mobil. A nil result means iOS declined the Universal Link.
@MainActor
private final class LinbikAppHandoff {
    private var pending: CheckedContinuation<URL?, Error>?

    func open(_ launch: (@escaping @MainActor (Bool) -> Void) -> Void) async throws -> URL? {
        try await withTaskCancellationHandler {
            try Task.checkCancellation()
            return try await withCheckedThrowingContinuation { continuation in
                pending = continuation
                launch { opened in
                    if !opened { self.finish(.success(nil)) }
                }
            }
        } onCancel: {
            Task { @MainActor in self.finish(.failure(CancellationError())) }
        }
    }

    @discardableResult
    func receive(_ url: URL) -> Bool {
        guard pending != nil else { return false }
        finish(.success(url))
        return true
    }

    private func finish(_ result: Result<URL?, Error>) {
        let continuation = pending
        pending = nil
        continuation?.resume(with: result)
    }
}
