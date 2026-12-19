// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "TesselMac",
    platforms: [
        .macOS(.v13)
    ],
    products: [
        .executable(name: "Tessel", targets: ["TesselApp"]),
        .library(name: "TesselCore", targets: ["TesselCore"]),
        .library(name: "TesselAppKit", targets: ["TesselAppKit"])
    ],
    targets: [
        .target(
            name: "CTesselSensors",
            path: "Sources/CTesselSensors",
            publicHeadersPath: "include",
            linkerSettings: [
                .linkedFramework("IOKit"),
                .linkedFramework("CoreFoundation"),
                .linkedFramework("Foundation")
            ]
        ),
        .target(
            name: "TesselCore",
            path: "Sources/TesselCore"
        ),
        .target(
            name: "TesselAppKit",
            dependencies: ["TesselCore", "CTesselSensors"],
            path: "Sources/TesselAppKit",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("SwiftUI"),
                .linkedFramework("IOKit"),
                .linkedFramework("CoreFoundation")
            ]
        ),
        .executableTarget(
            name: "TesselApp",
            dependencies: ["TesselCore", "TesselAppKit"],
            path: "Sources/TesselApp"
        ),
        .testTarget(
            name: "TesselCoreTests",
            dependencies: ["TesselCore"],
            path: "Tests/TesselCoreTests"
        ),
        .testTarget(
            name: "TesselAppTests",
            dependencies: ["TesselCore", "TesselAppKit"],
            path: "Tests/TesselAppTests"
        )
    ]
)
