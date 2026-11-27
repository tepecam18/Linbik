// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "LinbikPasetoAuth",
    platforms: [.iOS(.v15), .macOS(.v12)],
    products: [.library(name: "LinbikPasetoAuth", targets: ["LinbikPasetoAuth"])],
    targets: [
        .target(name: "LinbikPasetoAuth", path: "src/iOS/Linbik.PasetoAuthManager.iOS/Sources"),
        .testTarget(
            name: "LinbikPasetoAuthTests",
            dependencies: ["LinbikPasetoAuth"],
            path: "src/iOS/Linbik.PasetoAuthManager.iOS/Tests"
        )
    ]
)
