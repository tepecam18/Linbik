import SwiftUI
import UIKit
import LinbikPasetoAuth

@main
struct LinbikAuthExampleApp: App {
    var body: some Scene {
        WindowGroup { SignInView() }
    }
}

@MainActor
private struct SignInView: View {
    @State private var backendAddress = ""
    @State private var client: LinbikPasetoAuthClient?
    @State private var user: LinbikUser?
    @State private var message = ""
    @State private var busy = false
    @State private var operation: Task<Void, Never>?

    var body: some View {
        Form {
            TextField("HTTPS backend URL", text: $backendAddress)
                .keyboardType(.URL)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .disabled(user != nil)

            if let client, let user {
                Text(user.displayName ?? user.username)
                Button("Refresh session") {
                    run { self.user = try await client.refresh() }
                }
                Button("Sign out") {
                    run {
                        try await client.signOut()
                        self.user = nil
                        self.client = nil
                    }
                }
            } else {
                Button("Sign in with Linbik") {
                    run {
                        guard let backend = URL(string: backendAddress),
                              let callback = URL(string: "com.example.linbikauth://oauth/callback") else {
                            throw LinbikAuthError.invalidConfiguration
                        }
                        guard let window = UIApplication.shared.connectedScenes
                            .compactMap({ $0 as? UIWindowScene })
                            .first(where: { $0.activationState == .foregroundActive })?.keyWindow else {
                            throw LinbikAuthError.browserUnavailable
                        }
                        let client = try LinbikPasetoAuthClient(options: LinbikAuthOptions(
                            backendURL: backend,
                            callbackURL: callback
                        ))
                        self.client = client
                        user = try await client.signIn(presentationAnchor: window, prefersLinbikApp: true)
                    }
                }
                .disabled(backendAddress.isEmpty)
            }

            if !message.isEmpty { Text(message) }
        }
        .disabled(busy)
        .safeAreaInset(edge: .bottom) {
            if busy && user == nil {
                Button("Cancel sign-in") { operation?.cancel() }
            }
        }
        .onOpenURL { url in
            _ = client?.handleCallback(url)
        }
    }

    private func run(_ operation: @MainActor @escaping () async throws -> Void) {
        busy = true
        message = ""
        self.operation = Task {
            defer {
                busy = false
                self.operation = nil
            }
            do {
                try await operation()
            } catch is CancellationError {
                message = "Sign-in cancelled."
            } catch {
                message = error.localizedDescription
            }
        }
    }
}
