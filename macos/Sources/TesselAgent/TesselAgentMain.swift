import Foundation
import TesselCore
import TesselMacTelemetry

/// Dedicated lightweight macOS headless telemetry agent (`tessel-agent`) speaking `tessel-wire/1` over TLS 1.3
/// using unprivileged `CTesselSensors` + Bonjour `_tessel._tcp` announcement.
@main
struct TesselAgentMain {
    static func main() async {
        var bindAddress = "0.0.0.0"
        var port: UInt16 = UInt16(TesselWireConstants.defaultPort)
        if let envPort = ProcessInfo.processInfo.environment["TESSEL_AGENT_PORT"],
           let parsed = UInt16(envPort), parsed > 0 {
            port = parsed
        }
        var tokenOverride = ProcessInfo.processInfo.environment["TESSEL_AGENT_TOKEN"]
        var configDir = ProcessInfo.processInfo.environment["TESSEL_AGENT_CONFIG_DIR"]
            .map { URL(fileURLWithPath: $0, isDirectory: true) }
            ?? MacAgentIdentity.defaultConfigDirectory()
        var noMdns = false
        var statusOnly = false

        let args = Array(CommandLine.arguments.dropFirst())
        var idx = 0
        while idx < args.count {
            let arg = args[idx]
            switch arg {
            case "status":
                statusOnly = true
            case "--bind":
                idx += 1
                guard idx < args.count, !args[idx].trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                    fputs("error: missing --bind value\n", stderr)
                    exit(2)
                }
                bindAddress = args[idx].trimmingCharacters(in: .whitespacesAndNewlines)
            case "--port":
                idx += 1
                guard idx < args.count, let p = UInt16(args[idx]), p > 0 else {
                    fputs("error: invalid --port value\n", stderr)
                    exit(2)
                }
                port = p
            case "--token":
                idx += 1
                guard idx < args.count else {
                    fputs("error: missing --token value\n", stderr)
                    exit(2)
                }
                tokenOverride = args[idx]
            case "--config-dir":
                idx += 1
                guard idx < args.count else {
                    fputs("error: missing --config-dir value\n", stderr)
                    exit(2)
                }
                configDir = URL(fileURLWithPath: args[idx], isDirectory: true)
            case "--no-mdns":
                noMdns = true
            case "-h", "--help":
                print("tessel-agent \(RemoteAgentDeployer.defaultAppVersion) (tessel-wire/1)")
                print("USAGE: tessel-agent [status] [--bind 0.0.0.0] [--port 7483] [--token <token>] [--config-dir <path>] [--no-mdns]")
                exit(0)
            default:
                fputs("error: unknown argument \(arg)\n", stderr)
                exit(2)
            }
            idx += 1
        }

        do {
            let identity = try MacAgentIdentity.loadOrCreate(configDir: configDir, tokenOverride: tokenOverride)
            print("Tessel Agent \(RemoteAgentDeployer.defaultAppVersion) (tessel-wire/1)")
            print("  Hostname:    \(identity.hostname)")
            print("  Agent ID:    \(identity.agentId)")
            print("  Listen:      \(bindAddress):\(port)")
            print("  Fingerprint: \(identity.fingerprintSha256)")
            print("  Token:       \(identity.token)")
            fflush(stdout)

            if statusOnly {
                exit(0)
            }

            let telemetry = MacOsTelemetryProvider()
            let processes = MacOsProcessTelemetryProvider()
            let server = MacAgentServer(identity: identity, telemetryProvider: telemetry, processProvider: processes)
            _ = try await server.start(port: port, advertiseBonjour: !noMdns, bindAddress: bindAddress)

            // Wait until SIGINT / SIGTERM
            await withCheckedContinuation { (cont: CheckedContinuation<Void, Never>) in
                let sigInt = DispatchSource.makeSignalSource(signal: SIGINT, queue: .main)
                let sigTerm = DispatchSource.makeSignalSource(signal: SIGTERM, queue: .main)
                signal(SIGINT, SIG_IGN)
                signal(SIGTERM, SIG_IGN)
                let once = SignalOnceFlag()
                let stopHandler = {
                    guard once.trySet() else { return }
                    server.stop()
                    sigInt.cancel()
                    sigTerm.cancel()
                    cont.resume()
                }
                sigInt.setEventHandler(handler: stopHandler)
                sigTerm.setEventHandler(handler: stopHandler)
                sigInt.resume()
                sigTerm.resume()
            }
        } catch {
            fputs("error: \(error)\n", stderr)
            exit(1)
        }
    }
}

private final class SignalOnceFlag: @unchecked Sendable {
    private let lock = NSLock()
    private var flag = false
    func trySet() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if flag { return false }
        flag = true
        return true
    }
}
