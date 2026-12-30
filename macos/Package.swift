// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "TesselMac",
    platforms: [
        .macOS(.v13)
    ],
    products: [
        .executable(name: "Tessel", targets: ["TesselApp"]),
        .executable(name: "tessel-agent", targets: ["TesselAgent"]),
        .library(name: "TesselCore", targets: ["TesselCore"]),
        .library(name: "TesselMacTelemetry", targets: ["TesselMacTelemetry"]),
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
            name: "TesselMacTelemetry",
            dependencies: ["TesselCore", "CTesselSensors"],
            path: "Sources/TesselMacTelemetry",
            linkerSettings: [
                .linkedFramework("IOKit"),
                .linkedFramework("CoreFoundation"),
                .linkedFramework("Foundation"),
                .linkedFramework("Network"),
                .linkedFramework("Security"),
                .linkedFramework("UserNotifications")
            ]
        ),
        .target(
            name: "TesselAppKit",
            dependencies: ["TesselCore", "CTesselSensors", "TesselMacTelemetry"],
            path: "Sources/TesselAppKit",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("SwiftUI"),
                .linkedFramework("IOKit"),
                .linkedFramework("CoreFoundation"),
                .linkedFramework("Network"),
                .linkedFramework("Security"),
                .linkedFramework("UserNotifications")
            ]
        ),
        .executableTarget(
            name: "TesselApp",
            dependencies: ["TesselCore", "TesselAppKit"],
            path: "Sources/TesselApp"
        ),
        .executableTarget(
            name: "TesselAgent",
            dependencies: ["TesselCore", "TesselMacTelemetry"],
            path: "Sources/TesselAgent"
        ),
        .testTarget(
            name: "TesselCoreTests",
            dependencies: ["TesselCore"],
            path: "Tests/TesselCoreTests"
        ),
        .testTarget(
            name: "TesselAppTests",
            dependencies: ["TesselCore", "TesselMacTelemetry", "TesselAppKit"],
            path: "Tests/TesselAppTests"
        )
    ]
)
