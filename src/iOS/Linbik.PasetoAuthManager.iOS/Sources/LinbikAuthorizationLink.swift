import Foundation

public enum LinbikAuthorizationLink {
    /// Extracts the authorization token from a Linbik universal link.
    public static func token(from url: URL) -> String? {
        let path = url.pathComponents
        guard url.scheme == "https", url.host == "linbik.com",
              url.user == nil, url.password == nil, url.port == nil,
              path.count == 3, path[1] == "auth", !path[2].isEmpty else { return nil }
        return path[2]
    }
}
