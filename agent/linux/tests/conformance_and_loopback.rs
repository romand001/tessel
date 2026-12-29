use rustls::client::danger::{HandshakeSignatureValid, ServerCertVerified, ServerCertVerifier};
use rustls::pki_types::{CertificateDer, ServerName, UnixTime};
use rustls::{DigitallySignedStruct, Error as TlsError, SignatureScheme};
use serde_json::Value;
use std::collections::BTreeMap;
use std::path::PathBuf;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::Arc;
use std::time::Duration;
use tessel_agent::cbor::{decode as cbor_decode, encode as cbor_encode, CborValue};
use tessel_agent::identity::{format_sha256_fingerprint, load_or_create_identity};
use tessel_agent::mdns::{build_mdns_announcement, MdnsAdvertisement};
use tessel_agent::processes::LinuxProcessCollector;
use tessel_agent::protocol::*;
use tessel_agent::server::{run_server, TelemetrySource};
use tessel_agent::telemetry::LinuxTelemetryCollector;
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::watch;
use tokio_rustls::TlsConnector;

fn shared_remote_protocol_path() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("..")
        .join("..")
        .join("shared")
        .join("conformance-tests")
        .join("remote-protocol.json")
}

fn to_hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

fn from_hex(hex: &str) -> Vec<u8> {
    (0..hex.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&hex[i..i + 2], 16).unwrap())
        .collect()
}

#[test]
fn conformance_remote_protocol_matches_all_golden_vectors() {
    let raw = std::fs::read_to_string(shared_remote_protocol_path()).expect("read remote-protocol.json");
    let root: Value = serde_json::from_str(&raw).expect("parse json");

    assert_eq!(PROTOCOL_VERSION as i64, root["protocolVersion"].as_i64().unwrap());
    assert_eq!(DEFAULT_PORT as i64, root["defaultPort"].as_i64().unwrap());
    assert_eq!(MAX_FRAME_PAYLOAD_BYTES as i64, root["maxFramePayloadBytes"].as_i64().unwrap());

    for prim in root["cborPrimitives"].as_array().unwrap() {
        let kind = prim["kind"].as_str().unwrap();
        let expected = prim["expectedHex"].as_str().unwrap();
        let val = match kind {
            "null" => CborValue::Null,
            "bool" => CborValue::Bool(prim["value"].as_bool().unwrap()),
            "uint" => CborValue::UInt(prim["value"].as_u64().unwrap()),
            "int" => CborValue::from_i64(prim["value"].as_i64().unwrap()),
            "float64" => CborValue::Float64(prim["value"].as_f64().unwrap()),
            "text" => CborValue::Text(prim["value"].as_str().unwrap().to_string()),
            "intmap-sorted" => {
                let mut m = BTreeMap::new();
                m.insert(10, CborValue::Text("b".into()));
                m.insert(2, CborValue::from_i64(7));
                m.insert(0, CborValue::Bool(true));
                CborValue::IntMap(m)
            }
            other => panic!("Unexpected primitive kind {other}"),
        };
        let encoded = cbor_encode(&val).expect("encode primitive");
        assert_eq!(to_hex(&encoded), expected, "Primitive {}", prim["name"]);
        let decoded = cbor_decode(&encoded).expect("decode primitive");
        assert_eq!(to_hex(&cbor_encode(&decoded).unwrap()), expected);
    }

    for wf in root["wireFrames"].as_array().unwrap() {
        let expected = wf["frameHex"].as_str().unwrap();
        let raw_bytes = from_hex(expected);
        let (raw_type, payload) = decode_frame(&raw_bytes).expect("decode frame");
        assert_eq!(raw_type as i64, wf["msgType"].as_i64().unwrap());
        let msg_type = WireMessageType::from_u8(raw_type).expect("known msg type");
        let re_encoded = match msg_type {
            WireMessageType::ClientHello => encode_client_hello(&decode_client_hello(&payload).unwrap()).unwrap(),
            WireMessageType::ServerManifest => encode_server_manifest(&decode_server_manifest(&payload).unwrap()).unwrap(),
            WireMessageType::SetCadence => encode_set_cadence(&decode_set_cadence(&payload).unwrap()).unwrap(),
            WireMessageType::TelemetryTick => encode_telemetry_tick(&decode_telemetry_tick(&payload).unwrap()).unwrap(),
            WireMessageType::ProcessSubscribe => encode_process_subscribe(&decode_process_subscribe(&payload).unwrap()).unwrap(),
            WireMessageType::ProcessUnsubscribe => {
                decode_process_unsubscribe(&payload).unwrap();
                encode_process_unsubscribe().unwrap()
            }
            WireMessageType::ProcessListTick => encode_process_list_tick(&decode_process_list_tick(&payload).unwrap()).unwrap(),
            WireMessageType::SingleProcessTick => encode_single_process_tick(&decode_single_process_tick(&payload).unwrap()).unwrap(),
            WireMessageType::Ping => encode_ping(&decode_ping(&payload).unwrap()).unwrap(),
            WireMessageType::Pong => encode_pong(&decode_pong(&payload).unwrap()).unwrap(),
            WireMessageType::Error => encode_error(&decode_error(&payload).unwrap()).unwrap(),
        };
        assert_eq!(to_hex(&re_encoded), expected, "WireFrame {}", wf["name"]);
    }

    // Forward-compat unknown integer key ignored
    let compat = &root["unknownKeyForwardCompat"];
    let pong = decode_pong(&from_hex(compat["payloadHex"].as_str().unwrap())).unwrap();
    assert_eq!(pong.seq, compat["expectedSeq"].as_u64().unwrap());
    assert_eq!(pong.sent_unix_ms, compat["expectedSentUnixMs"].as_i64().unwrap());

    // Malformed CBOR and frames rejected cleanly
    for bad in root["invalidInputs"].as_array().unwrap() {
        let bytes = from_hex(bad["hex"].as_str().unwrap());
        if bad["kind"].as_str().unwrap() == "cbor" {
            assert!(cbor_decode(&bytes).is_err(), "Expected CBOR error for {}", bad["name"]);
        } else {
            assert!(decode_frame(&bytes).is_err(), "Expected frame error for {}", bad["name"]);
        }
    }
}

#[test]
fn mdns_announcement_never_leaks_auth_token() {
    let ad = MdnsAdvertisement {
        agent_id: "linux-abc123".into(),
        hostname: "nas-box".into(),
        os_kind: "linux".into(),
        fingerprint_prefix: "AABBCCDDEEFF0011".into(),
        port: 7483,
    };
    let pkt = build_mdns_announcement(&ad);
    let as_lossy = String::from_utf8_lossy(&pkt);
    assert!(as_lossy.contains("v=1"));
    assert!(as_lossy.contains("os=linux"));
    assert!(as_lossy.contains("id=linux-abc123"));
    assert!(!as_lossy.contains("TESL-"));
}

#[test]
fn live_linux_telemetry_and_process_collectors_smoke() {
    let mut tel = LinuxTelemetryCollector::new();
    let manifest = tel.build_manifest("linux-smoke", "smoke-host", "1.0.0");
    assert!(manifest.physical_core_count >= 1);
    assert!(manifest.logical_thread_count >= 1);
    assert!(manifest.memory_total_gb > 0.0);

    let tick = tel.sample_tick();
    assert!(tick.uptime_seconds >= 0.0);
    assert!(tick.process_count >= 1);
    assert_eq!(tick.physical_core_metrics.len(), manifest.physical_core_count as usize);

    let mut procs = LinuxProcessCollector::new();
    let list = procs.sample_all();
    assert!(!list.is_empty());
    let my_pid = std::process::id() as i32;
    let mine = procs.sample_single(my_pid, None);
    assert!(mine.is_some());
    assert_eq!(mine.unwrap().pid, my_pid);
}

#[derive(Debug)]
struct PinnedFingerprintVerifier {
    expected_fp: String,
}

impl ServerCertVerifier for PinnedFingerprintVerifier {
    fn verify_server_cert(
        &self,
        end_entity: &CertificateDer<'_>,
        _intermediates: &[CertificateDer<'_>],
        _server_name: &ServerName<'_>,
        _ocsp_response: &[u8],
        _now: UnixTime,
    ) -> Result<ServerCertVerified, TlsError> {
        let actual = format_sha256_fingerprint(end_entity.as_ref());
        if actual == self.expected_fp {
            Ok(ServerCertVerified::assertion())
        } else {
            Err(TlsError::General(format!("Fingerprint mismatch: {actual}")))
        }
    }

    fn verify_tls12_signature(
        &self,
        _message: &[u8],
        _cert: &CertificateDer<'_>,
        _dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, TlsError> {
        Ok(HandshakeSignatureValid::assertion())
    }

    fn verify_tls13_signature(
        &self,
        _message: &[u8],
        _cert: &CertificateDer<'_>,
        _dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, TlsError> {
        Ok(HandshakeSignatureValid::assertion())
    }

    fn supported_verify_schemes(&self) -> Vec<SignatureScheme> {
        vec![
            SignatureScheme::ECDSA_NISTP256_SHA256,
            SignatureScheme::ECDSA_NISTP384_SHA384,
            SignatureScheme::RSA_PSS_SHA256,
            SignatureScheme::RSA_PKCS1_SHA256,
            SignatureScheme::ED25519,
        ]
    }
}

struct CountingStubSource {
    tick_calls: AtomicUsize,
    proc_calls: AtomicUsize,
}

impl TelemetrySource for CountingStubSource {
    fn build_manifest(&self, agent_id: &str, hostname: &str, agent_version: &str) -> ServerManifestMessage {
        ServerManifestMessage {
            protocol_version: 1,
            agent_id: agent_id.into(),
            hostname: hostname.into(),
            os_kind: "linux".into(),
            os_version: "Ubuntu 24.04".into(),
            arch: "x86_64".into(),
            agent_version: agent_version.into(),
            cpu_name: "Test CPU".into(),
            physical_core_count: 1,
            logical_thread_count: 1,
            physical_core_labels: vec!["C0".into()],
            logical_thread_labels: vec!["T0".into()],
            gpu_name: "Test GPU".into(),
            gpu_vram_total_mb: None,
            memory_total_gb: 32.0,
            drive_names: vec![],
            fan_names: vec![],
            npu_name: None,
            has_battery: false,
            is_elevated: false,
            has_hardware_sensors: true,
        }
    }

    fn sample_tick(&self) -> TelemetryTickMessage {
        self.tick_calls.fetch_add(1, Ordering::SeqCst);
        TelemetryTickMessage {
            timestamp_unix_ms: 1767000000000,
            uptime_seconds: 100.0,
            process_count: 10,
            thread_count: 40,
            cpu_total_load_percent: 25.0,
            cpu_clock_mhz: Some(3600.0),
            cpu_package_temp_c: Some(52.0),
            cpu_power_watts: Some(35.0),
            physical_core_metrics: vec![WireCoreMetrics {
                load_percent: 25.0,
                clock_mhz: Some(3600.0),
                temperature_c: Some(52.0),
                power_watts: None,
            }],
            logical_thread_metrics: vec![WireCoreMetrics {
                load_percent: 25.0,
                clock_mhz: Some(3600.0),
                temperature_c: Some(52.0),
                power_watts: None,
            }],
            gpu: WireGpuMetrics {
                utilization_percent: None,
                core_clock_mhz: None,
                temperature_c: None,
                hotspot_temp_c: None,
                power_watts: None,
                vram_used_mb: None,
                shared_memory_used_mb: None,
                is_shared_package_power: false,
            },
            memory: WireMemoryMetrics {
                used_gb: 8.0,
                available_gb: 24.0,
                committed_gb: None,
                commit_limit_gb: None,
                cached_gb: Some(2.0),
                used_percent: 25.0,
            },
            temperatures: vec![],
            power: WirePowerMetrics {
                cpu_power_watts: Some(35.0),
                gpu_power_watts: None,
                total_system_watts: None,
                fan_rpms: vec![],
                battery: BatteryTelemetry {
                    is_present: false,
                    charge_percent: None,
                    power_watts: None,
                    is_charging: None,
                    status_text: None,
                },
            },
            storage: WireStorageMetrics {
                total_read_bytes_per_sec: 0.0,
                total_write_bytes_per_sec: 0.0,
                max_active_percent: None,
                drives: vec![],
            },
            network: NetworkTelemetry {
                adapter_name: "eth0".into(),
                download_bytes_per_sec: 1024.0,
                upload_bytes_per_sec: 512.0,
                link_speed_text: Some("1 Gbps".into()),
                is_connected: true,
            },
            npu: WireNpuMetrics {
                is_available: false,
                utilization_percent: None,
            },
        }
    }

    fn sample_processes(&self) -> Vec<ProcessMetricsSnapshot> {
        self.proc_calls.fetch_add(1, Ordering::SeqCst);
        vec![ProcessMetricsSnapshot {
            pid: 101,
            parent_pid: Some(1),
            name: "tessel-worker".into(),
            cpu_percent: 4.5,
            working_set_bytes: 33_554_432,
            private_bytes: 16_777_216,
            disk_bytes_per_sec: 0.0,
            gpu_percent: None,
            thread_count: 4,
            handle_count: 20,
            uptime_seconds: Some(60.0),
            is_exited: false,
            create_time_unix_ms: Some(1766999940000),
        }]
    }

    fn sample_single_process(
        &self,
        pid: i32,
        _last_known: Option<&ProcessMetricsSnapshot>,
    ) -> Option<ProcessMetricsSnapshot> {
        self.proc_calls.fetch_add(1, Ordering::SeqCst);
        Some(ProcessMetricsSnapshot {
            pid,
            parent_pid: Some(1),
            name: "tessel-worker".into(),
            cpu_percent: 4.5,
            working_set_bytes: 33_554_432,
            private_bytes: 16_777_216,
            disk_bytes_per_sec: 0.0,
            gpu_percent: None,
            thread_count: 4,
            handle_count: 20,
            uptime_seconds: Some(60.0),
            is_exited: false,
            create_time_unix_ms: Some(1766999940000),
        })
    }
}

#[tokio::test]
async fn tls_loopback_auth_pinning_demand_processes_and_zero_idle_polling() {
    let temp_dir = std::env::temp_dir().join(format!("tessel-agent-test-{}", std::process::id()));
    let _ = std::fs::remove_dir_all(&temp_dir);

    let id1 = load_or_create_identity(&temp_dir, None).expect("bootstrap identity");
    let id2 = load_or_create_identity(&temp_dir, None).expect("reload identity");
    assert_eq!(id1.agent_id, id2.agent_id);
    assert_eq!(id1.token, id2.token);
    assert_eq!(id1.fingerprint_sha256, id2.fingerprint_sha256);

    let listener = TcpListener::bind("127.0.0.1:0").await.expect("bind loopback");
    let addr = listener.local_addr().unwrap();
    let source = Arc::new(CountingStubSource {
        tick_calls: AtomicUsize::new(0),
        proc_calls: AtomicUsize::new(0),
    });
    let (tx, rx) = watch::channel(false);

    let srv_source = source.clone();
    let srv_id = id1.clone();
    let server_task = tokio::spawn(async move {
        run_server(listener, srv_id, srv_source, rx).await.unwrap();
    });

    // Zero idle polling guarantee: sleep while no clients connected
    tokio::time::sleep(Duration::from_millis(120)).await;
    assert_eq!(source.tick_calls.load(Ordering::SeqCst), 0);
    assert_eq!(source.proc_calls.load(Ordering::SeqCst), 0);

    // 1. Fingerprint mismatch aborts TLS handshake before ClientHello
    let provider = Arc::new(rustls::crypto::aws_lc_rs::default_provider());
    let bad_cfg = rustls::ClientConfig::builder_with_provider(provider.clone())
        .with_safe_default_protocol_versions()
        .unwrap()
        .dangerous()
        .with_custom_certificate_verifier(Arc::new(PinnedFingerprintVerifier {
            expected_fp: "00:".repeat(31) + "00",
        }))
        .with_no_client_auth();
    let bad_connector = TlsConnector::from(Arc::new(bad_cfg));
    let tcp_bad = TcpStream::connect(addr).await.unwrap();
    let sni = ServerName::try_from("localhost").unwrap();
    assert!(bad_connector.connect(sni.clone(), tcp_bad).await.is_err());

    // 2. Valid pin + invalid token -> Error(AuthFailed)
    let good_cfg = rustls::ClientConfig::builder_with_provider(provider)
        .with_safe_default_protocol_versions()
        .unwrap()
        .dangerous()
        .with_custom_certificate_verifier(Arc::new(PinnedFingerprintVerifier {
            expected_fp: id1.fingerprint_sha256.clone(),
        }))
        .with_no_client_auth();
    let connector = TlsConnector::from(Arc::new(good_cfg));

    let tcp_unauth = TcpStream::connect(addr).await.unwrap();
    let mut tls_unauth = connector.connect(sni.clone(), tcp_unauth).await.unwrap();
    let bad_hello = encode_client_hello(&ClientHelloMessage {
        protocol_version: 1,
        token: "WRONG-TOKEN".into(),
        client_name: "test-client".into(),
        interval_ms: 500,
    })
    .unwrap();
    write_frame(&mut tls_unauth, &bad_hello).await.unwrap();
    let (err_type, err_payload) = read_frame(&mut tls_unauth).await.unwrap().unwrap();
    assert_eq!(err_type, WireMessageType::Error as u8);
    assert_eq!(decode_error(&err_payload).unwrap().code, WireErrorCode::AuthFailed);
    assert_eq!(source.tick_calls.load(Ordering::SeqCst), 0);

    // 3. Valid pin + valid token -> ServerManifest + TelemetryTick + Ping/Pong + On-demand ProcessSubscribe + Unknown msg Error
    let tcp = TcpStream::connect(addr).await.unwrap();
    let mut tls = connector.connect(sni, tcp).await.unwrap();
    let hello = encode_client_hello(&ClientHelloMessage {
        protocol_version: 1,
        token: id1.token.clone(),
        client_name: "test-client".into(),
        interval_ms: 500,
    })
    .unwrap();
    write_frame(&mut tls, &hello).await.unwrap();

    let (m_type, m_payload) = read_frame(&mut tls).await.unwrap().unwrap();
    assert_eq!(m_type, WireMessageType::ServerManifest as u8);
    let manifest = decode_server_manifest(&m_payload).unwrap();
    assert_eq!(manifest.agent_id, id1.agent_id);

    let (t_type, t_payload) = read_frame(&mut tls).await.unwrap().unwrap();
    assert_eq!(t_type, WireMessageType::TelemetryTick as u8);
    let tick = decode_telemetry_tick(&t_payload).unwrap();
    assert_eq!(tick.cpu_total_load_percent, 25.0);
    assert_eq!(source.proc_calls.load(Ordering::SeqCst), 0);

    // Ping -> Pong
    let ping = encode_ping(&PingMessage { seq: 7, sent_unix_ms: 12345 }).unwrap();
    write_frame(&mut tls, &ping).await.unwrap();
    loop {
        let (rt, rp) = read_frame(&mut tls).await.unwrap().unwrap();
        if rt == WireMessageType::Pong as u8 {
            let pong = decode_pong(&rp).unwrap();
            assert_eq!(pong.seq, 7);
            break;
        }
    }

    // Demand-driven ProcessSubscribe(All) -> ProcessListTick -> ProcessUnsubscribe
    let sub_all = encode_process_subscribe(&ProcessSubscribeMessage {
        mode: ProcessSubscriptionMode::All,
        pid: None,
    })
    .unwrap();
    write_frame(&mut tls, &sub_all).await.unwrap();
    loop {
        let (rt, rp) = read_frame(&mut tls).await.unwrap().unwrap();
        if rt == WireMessageType::ProcessListTick as u8 {
            let list = decode_process_list_tick(&rp).unwrap();
            assert_eq!(list.processes.len(), 1);
            assert_eq!(list.processes[0].name, "tessel-worker");
            break;
        }
    }

    // ProcessSubscribe(Single) -> SingleProcessTick
    let sub_single = encode_process_subscribe(&ProcessSubscribeMessage {
        mode: ProcessSubscriptionMode::Single,
        pid: Some(101),
    })
    .unwrap();
    write_frame(&mut tls, &sub_single).await.unwrap();
    loop {
        let (rt, rp) = read_frame(&mut tls).await.unwrap().unwrap();
        if rt == WireMessageType::SingleProcessTick as u8 {
            let single = decode_single_process_tick(&rp).unwrap();
            assert_eq!(single.process.unwrap().pid, 101);
            break;
        }
    }

    write_frame(&mut tls, &encode_process_unsubscribe().unwrap()).await.unwrap();

    // Unknown/mutation message rejected cleanly (strictly read-only)
    let mut bad_frame = vec![0, 0, 0, 1, 0x55, 0xA0];
    write_frame(&mut tls, &bad_frame).await.unwrap();
    bad_frame.clear();
    loop {
        let (rt, rp) = read_frame(&mut tls).await.unwrap().unwrap();
        if rt == WireMessageType::Error as u8 {
            let err = decode_error(&rp).unwrap();
            assert_eq!(err.code, WireErrorCode::BadFrame);
            break;
        }
    }

    drop(tls);
    let _ = tx.send(true);
    let _ = server_task.await;
    let _ = std::fs::remove_dir_all(&temp_dir);
}

#[test]
fn linux_hardware_parsers_sysconf_and_nvml_fallback() {
    // Dynamic sysconf clk_tck & page_size
    let (clk_tck, page_size) = tessel_agent::processes::query_linux_system_units();
    assert!(clk_tck >= 10.0);
    assert!(page_size >= 4096 && (page_size & (page_size - 1)) == 0);

    // Coretemp per-core index parsing
    assert_eq!(tessel_agent::telemetry::parse_coretemp_core_index("Core 0"), Some(0));
    assert_eq!(tessel_agent::telemetry::parse_coretemp_core_index("Core 15"), Some(15));
    assert_eq!(tessel_agent::telemetry::parse_coretemp_core_index("Package id 0"), None);

    // AMD pp_dpm_sclk active clock parsing
    let sclk = "0: 500Mhz\n1: 1850Mhz *\n2: 2400Mhz\n";
    assert_eq!(tessel_agent::telemetry::parse_pp_dpm_sclk_active_mhz(sclk), Some(1850.0));
    assert_eq!(tessel_agent::telemetry::parse_pp_dpm_sclk_active_mhz("0: 500Mhz\n"), None);

    // Raspberry Pi / ARM SBC thermal zone classification
    assert_eq!(tessel_agent::telemetry::classify_thermal_zone("cpu-thermal"), "CPU");
    assert_eq!(tessel_agent::telemetry::classify_thermal_zone("bcm2835_thermal"), "CPU");
    assert_eq!(tessel_agent::telemetry::classify_thermal_zone("x86_pkg_temp"), "CPU");
    assert_eq!(tessel_agent::telemetry::classify_thermal_zone("iwlwifi_1"), "System");

    // Battery current * voltage fallback (2.0A * 12.0V = 24.0W)
    let watts = tessel_agent::telemetry::compute_battery_watts_from_micros(-2_000_000.0, 12_000_000.0);
    assert!((watts.unwrap() - 24.0).abs() < 1e-6);
    assert_eq!(tessel_agent::telemetry::compute_battery_watts_from_micros(1000.0, 0.0), None);

    // Runtime NVML loader must never panic whether NVIDIA drivers are installed or not
    if let Some(nvml) = tessel_agent::nvml::NvmlHandle::try_load() {
        let snap = nvml.sample_gpu();
        assert!(snap.is_some());
        let _ = nvml.sample_process_utilization();
    }
}
