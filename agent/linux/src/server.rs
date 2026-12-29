use crate::identity::AgentIdentity;
use crate::nvml::NvmlHandle;
use crate::processes::{current_unix_ms, LinuxProcessCollector};
use crate::protocol::*;
use crate::telemetry::LinuxTelemetryCollector;
use std::collections::HashMap;
use std::net::IpAddr;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::watch;
use tokio_rustls::TlsAcceptor;

/// Injectable collector seam enabling deterministic zero-idle-polling and TLS loopback tests.
pub trait TelemetrySource: Send + Sync + 'static {
    fn build_manifest(&self, agent_id: &str, hostname: &str, agent_version: &str) -> ServerManifestMessage;
    fn sample_tick(&self) -> TelemetryTickMessage;
    fn sample_processes(&self) -> Vec<ProcessMetricsSnapshot>;
    fn sample_single_process(
        &self,
        pid: i32,
        last_known: Option<&ProcessMetricsSnapshot>,
    ) -> Option<ProcessMetricsSnapshot>;
}

/// Live Linux `/proc` and `/sys` telemetry source.
pub struct LiveLinuxTelemetrySource {
    telemetry: Mutex<LinuxTelemetryCollector>,
    processes: Mutex<LinuxProcessCollector>,
}

impl Default for LiveLinuxTelemetrySource {
    fn default() -> Self {
        Self::new()
    }
}

impl LiveLinuxTelemetrySource {
    pub fn new() -> Self {
        let nvml = NvmlHandle::try_load().map(Arc::new);
        Self {
            telemetry: Mutex::new(LinuxTelemetryCollector::with_nvml(nvml.clone())),
            processes: Mutex::new(LinuxProcessCollector::with_nvml(nvml)),
        }
    }
}

impl TelemetrySource for LiveLinuxTelemetrySource {
    fn build_manifest(&self, agent_id: &str, hostname: &str, agent_version: &str) -> ServerManifestMessage {
        let mut t = self.telemetry.lock().unwrap();
        t.build_manifest(agent_id, hostname, agent_version)
    }

    fn sample_tick(&self) -> TelemetryTickMessage {
        let mut t = self.telemetry.lock().unwrap();
        t.sample_tick()
    }

    fn sample_processes(&self) -> Vec<ProcessMetricsSnapshot> {
        let mut p = self.processes.lock().unwrap();
        p.sample_all()
    }

    fn sample_single_process(
        &self,
        pid: i32,
        last_known: Option<&ProcessMetricsSnapshot>,
    ) -> Option<ProcessMetricsSnapshot> {
        let mut p = self.processes.lock().unwrap();
        p.sample_single(pid, last_known)
    }
}

#[derive(Default)]
struct AuthThrottle {
    failures: HashMap<IpAddr, (u32, Instant)>,
}

impl AuthThrottle {
    fn evaluate(&mut self, ip: IpAddr) -> (Option<Duration>, bool) {
        if let Some((count, last)) = self.failures.get(&ip) {
            if last.elapsed() > Duration::from_secs(60) {
                self.failures.remove(&ip);
                return (None, false);
            }
            if *count >= 5 {
                let delay = Duration::from_millis(500 * (*count as u64).min(10));
                let rate_limited = *count >= 10;
                return (Some(delay), rate_limited);
            }
        }
        (None, false)
    }

    fn record_failure(&mut self, ip: IpAddr) {
        let entry = self.failures.entry(ip).or_insert((0, Instant::now()));
        entry.0 = entry.0.saturating_add(1);
        entry.1 = Instant::now();
    }

    fn clear(&mut self, ip: IpAddr) {
        self.failures.remove(&ip);
    }
}

/// Runs the async TLS 1.3 tessel-wire/1 accept loop until `shutdown_rx` signals true.
/// Zero hardware or process sampling occurs while zero clients are connected.
pub async fn run_server<S: TelemetrySource>(
    listener: TcpListener,
    identity: AgentIdentity,
    source: Arc<S>,
    mut shutdown_rx: watch::Receiver<bool>,
) -> std::io::Result<()> {
    let acceptor = TlsAcceptor::from(identity.tls_config.clone());
    let throttle = Arc::new(Mutex::new(AuthThrottle::default()));

    loop {
        tokio::select! {
            _ = shutdown_rx.changed() => {
                if *shutdown_rx.borrow() {
                    break;
                }
            }
            accepted = listener.accept() => {
                let (stream, peer) = accepted?;
                let acceptor_c = acceptor.clone();
                let identity_c = identity.clone();
                let source_c = source.clone();
                let throttle_c = throttle.clone();
                let mut conn_shutdown = shutdown_rx.clone();

                tokio::spawn(async move {
                    let _ = handle_connection(
                        stream,
                        peer.ip(),
                        acceptor_c,
                        identity_c,
                        source_c,
                        throttle_c,
                        &mut conn_shutdown,
                    ).await;
                });
            }
        }
    }

    Ok(())
}

async fn handle_connection<S: TelemetrySource>(
    tcp: TcpStream,
    peer_ip: IpAddr,
    acceptor: TlsAcceptor,
    identity: AgentIdentity,
    source: Arc<S>,
    throttle: Arc<Mutex<AuthThrottle>>,
    shutdown_rx: &mut watch::Receiver<bool>,
) -> Result<(), String> {
    let _ = tcp.set_nodelay(true);
    let mut tls = tokio::time::timeout(Duration::from_secs(10), acceptor.accept(tcp))
        .await
        .map_err(|_| "TLS handshake timeout".to_string())?
        .map_err(|e| format!("TLS handshake failed: {e}"))?;

    // Wait for ClientHello with timeout
    let hello_frame = tokio::time::timeout(Duration::from_secs(10), read_frame(&mut tls))
        .await
        .map_err(|_| "ClientHello timeout".to_string())?
        .map_err(|e| e.to_string())?;

    let Some((raw_type, payload)) = hello_frame else {
        return Ok(());
    };

    if raw_type != WireMessageType::ClientHello as u8 {
        let err = encode_error(&WireErrorMessage {
            code: WireErrorCode::BadFrame,
            message: "Expected ClientHello as first message".into(),
        })
        .map_err(|e| e.to_string())?;
        let _ = write_frame(&mut tls, &err).await;
        return Ok(());
    }

    let hello = match decode_client_hello(&payload) {
        Ok(h) => h,
        Err(e) => {
            let err = encode_error(&WireErrorMessage {
                code: WireErrorCode::BadFrame,
                message: format!("Malformed ClientHello: {e}"),
            })
            .map_err(|e| e.to_string())?;
            let _ = write_frame(&mut tls, &err).await;
            return Ok(());
        }
    };

    if hello.protocol_version != PROTOCOL_VERSION {
        let err = encode_error(&WireErrorMessage {
            code: WireErrorCode::UnsupportedVersion,
            message: format!("Unsupported protocol version {}", hello.protocol_version),
        })
        .map_err(|e| e.to_string())?;
        let _ = write_frame(&mut tls, &err).await;
        return Ok(());
    }

    let (delay, is_rate_limited) = {
        let mut t = throttle.lock().unwrap();
        t.evaluate(peer_ip)
    };
    if let Some(d) = delay {
        tokio::time::sleep(d).await;
    }
    if is_rate_limited {
        let err = encode_error(&WireErrorMessage {
            code: WireErrorCode::RateLimited,
            message: "Too many failed authentication attempts; try again later".into(),
        })
        .map_err(|e| e.to_string())?;
        let _ = write_frame(&mut tls, &err).await;
        return Ok(());
    }

    if !constant_time_token_eq(&hello.token, &identity.token) {
        {
            let mut t = throttle.lock().unwrap();
            t.record_failure(peer_ip);
        }
        let err = encode_error(&WireErrorMessage {
            code: WireErrorCode::AuthFailed,
            message: "Invalid pairing token".into(),
        })
        .map_err(|e| e.to_string())?;
        let _ = write_frame(&mut tls, &err).await;
        return Ok(());
    }

    {
        let mut t = throttle.lock().unwrap();
        t.clear(peer_ip);
    }

    // Authenticated! Send static ServerManifest + initial TelemetryTick immediately.
    let manifest = source.build_manifest(&identity.agent_id, &identity.hostname, env!("CARGO_PKG_VERSION"));
    let manifest_bytes = encode_server_manifest(&manifest).map_err(|e| e.to_string())?;
    write_frame(&mut tls, &manifest_bytes)
        .await
        .map_err(|e| e.to_string())?;

    let initial_tick = source.sample_tick();
    let tick_bytes = encode_telemetry_tick(&initial_tick).map_err(|e| e.to_string())?;
    write_frame(&mut tls, &tick_bytes)
        .await
        .map_err(|e| e.to_string())?;

    let mut interval_ms = normalize_interval_ms(hello.interval_ms) as u64;
    let mut ticker = tokio::time::interval(Duration::from_millis(interval_ms));
    ticker.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Skip);
    ticker.tick().await; // consume immediate initial tick

    let mut proc_sub: Option<(ProcessSubscriptionMode, Option<i32>)> = None;
    let mut last_single_proc: Option<ProcessMetricsSnapshot> = None;

    loop {
        tokio::select! {
            _ = shutdown_rx.changed() => {
                if *shutdown_rx.borrow() {
                    break;
                }
            }
            _ = ticker.tick() => {
                let tick = source.sample_tick();
                let bytes = encode_telemetry_tick(&tick).map_err(|e| e.to_string())?;
                if write_frame(&mut tls, &bytes).await.is_err() {
                    break;
                }

                // Demand-driven read-only process sampling strictly when subscribed
                if let Some((mode, pid)) = proc_sub {
                    match mode {
                        ProcessSubscriptionMode::All => {
                            let list = source.sample_processes();
                            let msg = ProcessListTickMessage {
                                timestamp_unix_ms: current_unix_ms(),
                                processes: list,
                            };
                            let b = encode_process_list_tick(&msg).map_err(|e| e.to_string())?;
                            if write_frame(&mut tls, &b).await.is_err() {
                                break;
                            }
                        }
                        ProcessSubscriptionMode::Single => {
                            if let Some(target_pid) = pid {
                                let sampled = source.sample_single_process(target_pid, last_single_proc.as_ref());
                                last_single_proc = sampled.clone();
                                let msg = SingleProcessTickMessage {
                                    timestamp_unix_ms: current_unix_ms(),
                                    process: sampled,
                                };
                                let b = encode_single_process_tick(&msg).map_err(|e| e.to_string())?;
                                if write_frame(&mut tls, &b).await.is_err() {
                                    break;
                                }
                            }
                        }
                    }
                }
            }
            incoming = read_frame(&mut tls) => {
                match incoming {
                    Ok(None) => break,
                    Ok(Some((raw_type, payload))) => {
                        match WireMessageType::from_u8(raw_type) {
                            Some(WireMessageType::SetCadence) => {
                                if let Ok(sc) = decode_set_cadence(&payload) {
                                    interval_ms = normalize_interval_ms(sc.interval_ms) as u64;
                                    ticker = tokio::time::interval(Duration::from_millis(interval_ms));
                                    ticker.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Skip);
                                    ticker.tick().await;
                                }
                            }
                            Some(WireMessageType::ProcessSubscribe) => {
                                match decode_process_subscribe(&payload) {
                                    Ok(sub) => {
                                        proc_sub = Some((sub.mode, sub.pid));
                                        last_single_proc = None;
                                        // Push first process snapshot immediately on subscribe
                                        match sub.mode {
                                            ProcessSubscriptionMode::All => {
                                                let list = source.sample_processes();
                                                let msg = ProcessListTickMessage {
                                                    timestamp_unix_ms: current_unix_ms(),
                                                    processes: list,
                                                };
                                                let b = encode_process_list_tick(&msg).map_err(|e| e.to_string())?;
                                                if write_frame(&mut tls, &b).await.is_err() {
                                                    break;
                                                }
                                            }
                                            ProcessSubscriptionMode::Single => {
                                                if let Some(target_pid) = sub.pid {
                                                    let sampled = source.sample_single_process(target_pid, None);
                                                    last_single_proc = sampled.clone();
                                                    let msg = SingleProcessTickMessage {
                                                        timestamp_unix_ms: current_unix_ms(),
                                                        process: sampled,
                                                    };
                                                    let b = encode_single_process_tick(&msg).map_err(|e| e.to_string())?;
                                                    if write_frame(&mut tls, &b).await.is_err() {
                                                        break;
                                                    }
                                                }
                                            }
                                        }
                                    }
                                    Err(e) => {
                                        let err = encode_error(&WireErrorMessage {
                                            code: WireErrorCode::BadFrame,
                                            message: format!("Malformed ProcessSubscribe: {e}"),
                                        }).map_err(|e| e.to_string())?;
                                        let _ = write_frame(&mut tls, &err).await;
                                    }
                                }
                            }
                            Some(WireMessageType::ProcessUnsubscribe) => {
                                proc_sub = None;
                                last_single_proc = None;
                            }
                            Some(WireMessageType::Ping) => {
                                if let Ok(ping) = decode_ping(&payload) {
                                    let pong = encode_pong(&PongMessage {
                                        seq: ping.seq,
                                        sent_unix_ms: ping.sent_unix_ms,
                                    }).map_err(|e| e.to_string())?;
                                    if write_frame(&mut tls, &pong).await.is_err() {
                                        break;
                                    }
                                }
                            }
                            _ => {
                                // Strictly read-only: reject unknown or unsupported message types cleanly
                                let err = encode_error(&WireErrorMessage {
                                    code: WireErrorCode::BadFrame,
                                    message: format!("Unsupported message type 0x{raw_type:02X}"),
                                }).map_err(|e| e.to_string())?;
                                let _ = write_frame(&mut tls, &err).await;
                            }
                        }
                    }
                    Err(e) => {
                        let err = encode_error(&WireErrorMessage {
                            code: WireErrorCode::BadFrame,
                            message: e.to_string(),
                        }).map_err(|e| e.to_string())?;
                        let _ = write_frame(&mut tls, &err).await;
                        break;
                    }
                }
            }
        }
    }

    Ok(())
}
