// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "CSharpLab",
    platforms: [.macOS(.v13)],
    targets: [
        .target(name: "CSharpInterp"),
        .executableTarget(name: "csrun", dependencies: ["CSharpInterp"]),
        .executableTarget(name: "CSharpLab", dependencies: ["CSharpInterp"]),
    ]
)
