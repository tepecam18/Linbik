import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif
import XCTest
@testable import LinbikPasetoAuth

final class LinbikPasetoAuthTests: XCTestCase {
    @MainActor
    func testNativeHandoffAcceptsOnlyItsCallbackAndCompletesOnce() async throws {
        let endpoint = URL(string: "com.example.linbikauth://oauth/callback")!
        let callback = URL(string: endpoint.absoluteString + "?code=one%2Btwo")!
        let auth = LinbikAppAuthentication(callbackURL: endpoint)
        XCTAssertFalse(auth.handleCallback(callback))
        let result = try await auth.authenticate(launch: { opened in
            opened(true)
            XCTAssertFalse(auth.handleCallback(URL(string: "other://oauth/callback?code=one")!))
            XCTAssertFalse(auth.handleCallback(URL(string: endpoint.absoluteString + "?state=only")!))
            XCTAssertTrue(auth.handleCallback(callback))
            XCTAssertFalse(auth.handleCallback(callback))
        }, web: {
            XCTFail("Native success must complete without starting web authentication")
            return callback
        })
        XCTAssertEqual(result, callback)
    }

    @MainActor
    func testUnavailableAppAllowsWebFallback() async throws {
        let auth = LinbikAppAuthentication(callbackURL: URL(string: "demo://oauth/callback")!)
        let callback = URL(string: "demo://oauth/callback?code=web")!
        let result = try await auth.authenticate(launch: { $0(false) }, web: { callback })
        XCTAssertEqual(result, callback)
        XCTAssertFalse(auth.handleCallback(URL(string: "demo://oauth/callback?code=late")!))
    }

    @MainActor
    func testCancelledHandoffCanBeRetried() async throws {
        let auth = LinbikAppAuthentication(callbackURL: URL(string: "demo://oauth/callback")!)
        let launched = expectation(description: "iOS accepted the link")
        let task = Task { @MainActor in
            try await auth.authenticate(launch: { opened in
                opened(true)
                launched.fulfill()
            }, web: {
                XCTFail("Cancellation must not open the browser")
                throw CancellationError()
            })
        }
        await fulfillment(of: [launched], timeout: 2)
        task.cancel()
        do {
            _ = try await task.value
            XCTFail("Cancellation must end the pending handoff")
        } catch is CancellationError {}
        let callback = URL(string: "demo://oauth/callback?code=retry")!
        let result = try await auth.authenticate(launch: { $0(false) }, web: { callback })
        XCTAssertEqual(result, callback)
    }

    @MainActor
    func testSignInRefreshAndSignOut() async throws {
        let client = try makeClient()
        let user = try await client.signIn { authorizationURL in
            XCTAssertEqual(authorizationURL.absoluteString, "https://login.example/authorize")
            return URL(string: "com.example.linbikauth://oauth/callback?code=one%2Btwo")!
        }
        XCTAssertEqual(user.username, "demo")
        XCTAssertEqual(user.integrations, ["demo-integration"])

        let refreshedUser = try await client.refresh()
        XCTAssertEqual(refreshedUser.userId, user.userId)
        XCTAssertNil(refreshedUser.displayName)
        try await client.signOut()
    }

    @MainActor
    func testRejectsUnexpectedCallbackBeforeSendingCode() async throws {
        let client = try makeClient()
        do {
            _ = try await client.signIn { _ in
                URL(string: "com.example.linbikauth://oauth/unexpected?code=one%2Btwo")!
            }
            XCTFail("Unexpected callback path should fail")
        } catch let error as LinbikAuthError {
            XCTAssertEqual(error, .invalidCallback)
        }
    }

    @MainActor
    func testForwardsAuthorizationErrorAndState() async throws {
        let client = try makeClient()
        do {
            _ = try await client.signIn { _ in
                URL(string: "com.example.linbikauth://oauth/callback?error=authorization_expired&state=demo-state")!
            }
            XCTFail("Expired authorization should fail")
        } catch let error as LinbikAuthError {
            XCTAssertEqual(error, .backend(status: 400, message: "Sign-in expired"))
        }
    }

    @MainActor
    private func makeClient() throws -> LinbikPasetoAuthClient {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [MockBackend.self]
        return try LinbikPasetoAuthClient(options: LinbikAuthOptions(
            backendURL: URL(string: "https://backend.example/prefix/")!,
            callbackURL: URL(string: "com.example.linbikauth://oauth/callback")!
        ), session: URLSession(configuration: configuration))
    }
}

private final class MockBackend: URLProtocol {
    override class func canInit(with request: URLRequest) -> Bool { true }

    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        guard let url = request.url, url.host == "backend.example" else {
            client?.urlProtocol(self, didFailWithError: URLError(.unsupportedURL))
            return
        }
        let query = URLComponents(url: url, resolvingAgainstBaseURL: false)?.percentEncodedQuery
        let status: Int
        let json: String
        switch (request.httpMethod, url.path, query) {
        case ("GET", "/prefix/api/linbik/login", "name=MobileIos"):
            status = 200
            json = #"{"isSuccess":true,"data":{"redirectPath":"https://login.example/authorize"}}"#
        case ("GET", "/prefix/api/linbik/callback", "code=one%2Btwo"):
            status = 200
            json = #"{"isSuccess":true,"data":{"userId":"71cf4a5f-6552-48aa-83e5-6ebca4380681","username":"demo","displayName":"Demo","integrations":["demo-integration"]}}"#
        case ("GET", "/prefix/api/linbik/callback", "error=authorization_expired&state=demo-state"):
            status = 400
            json = #"{"isSuccess":false,"friendlyMessage":{"message":"Sign-in expired"}}"#
        case ("POST", "/prefix/api/linbik/refresh", nil):
            status = 200
            json = #"{"isSuccess":true,"data":{"userId":"71cf4a5f-6552-48aa-83e5-6ebca4380681","username":"demo","displayName":null,"integrations":[]}}"#
        case ("GET", "/prefix/api/linbik/logout", nil):
            status = 200
            json = #"{"isSuccess":true}"#
        default:
            status = 404
            json = #"{"isSuccess":false}"#
        }
        let response = HTTPURLResponse(url: url, statusCode: status, httpVersion: nil, headerFields: [
            "Content-Type": "application/json"
        ])!
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data(json.utf8))
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {}
}
