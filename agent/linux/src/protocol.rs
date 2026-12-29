use crate::cbor::{decode, encode, CborError, CborValue};
use std::collections::BTreeMap;
use tokio::io::{AsyncRead, AsyncReadExt, AsyncWrite, AsyncWriteExt};

pub const DEFAULT_PORT: u16 = 7483;
pub const PROTOCOL_VERSION: i32 = 1;
pub const FRAME_HEADER_BYTES: usize = 5;
pub const MAX_FRAME_PAYLOAD_BYTES: usize = 4 * 1024 * 1024;
pub const MDNS_FULL_SERVICE_NAME: &str = "_tessel._tcp.local.";

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum WireMessageType {
    ClientHello = 0x01,
    ServerManifest = 0x02,
    SetCadence = 0x03,
    TelemetryTick = 0x04,
    ProcessSubscribe = 0x05,
    ProcessUnsubscribe = 0x06,
    ProcessListTick = 0x07,
    SingleProcessTick = 0x08,
    Ping = 0x09,
    Pong = 0x0A,
    Error = 0x7F,
}

impl WireMessageType {
    pub fn from_u8(v: u8) -> Option<Self> {
        match v {
            0x01 => Some(Self::ClientHello),
            0x02 => Some(Self::ServerManifest),
            0x03 => Some(Self::SetCadence),
            0x04 => Some(Self::TelemetryTick),
            0x05 => Some(Self::ProcessSubscribe),
            0x06 => Some(Self::ProcessUnsubscribe),
            0x07 => Some(Self::ProcessListTick),
            0x08 => Some(Self::SingleProcessTick),
            0x09 => Some(Self::Ping),
            0x0A => Some(Self::Pong),
            0x7F => Some(Self::Error),
            _ => None,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u32)]
pub enum WireErrorCode {
    AuthFailed = 1,
    UnsupportedVersion = 2,
    BadFrame = 3,
    RateLimited = 4,
    Internal = 5,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u32)]
pub enum ProcessSubscriptionMode {
    All = 1,
    Single = 2,
}

pub fn normalize_interval_ms(ms: i32) -> i32 {
    if ms <= 750 {
        500
    } else if ms >= 1500 {
        2000
    } else {
        1000
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct ClientHelloMessage {
    pub protocol_version: i32,
    pub token: String,
    pub client_name: String,
    pub interval_ms: i32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct ServerManifestMessage {
    pub protocol_version: i32,
    pub agent_id: String,
    pub hostname: String,
    pub os_kind: String,
    pub os_version: String,
    pub arch: String,
    pub agent_version: String,
    pub cpu_name: String,
    pub physical_core_count: i32,
    pub logical_thread_count: i32,
    pub physical_core_labels: Vec<String>,
    pub logical_thread_labels: Vec<String>,
    pub gpu_name: String,
    pub gpu_vram_total_mb: Option<f64>,
    pub memory_total_gb: f64,
    pub drive_names: Vec<String>,
    pub fan_names: Vec<String>,
    pub npu_name: Option<String>,
    pub has_battery: bool,
    pub is_elevated: bool,
    pub has_hardware_sensors: bool,
}

#[derive(Debug, Clone, PartialEq)]
pub struct SetCadenceMessage {
    pub interval_ms: i32,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WireCoreMetrics {
    pub load_percent: f64,
    pub clock_mhz: Option<f64>,
    pub temperature_c: Option<f64>,
    pub power_watts: Option<f64>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WireGpuMetrics {
    pub utilization_percent: Option<f64>,
    pub core_clock_mhz: Option<f64>,
    pub temperature_c: Option<f64>,
    pub hotspot_temp_c: Option<f64>,
    pub power_watts: Option<f64>,
    pub vram_used_mb: Option<f64>,
    pub shared_memory_used_mb: Option<f64>,
    pub is_shared_package_power: bool,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WireMemoryMetrics {
    pub used_gb: f64,
    pub available_gb: f64,
    pub committed_gb: Option<f64>,
    pub commit_limit_gb: Option<f64>,
    pub cached_gb: Option<f64>,
    pub used_percent: f64,
}

#[derive(Debug, Clone, PartialEq)]
pub struct TemperatureReading {
    pub source: String,
    pub label: String,
    pub temperature_c: f64,
}

#[derive(Debug, Clone, PartialEq)]
pub struct BatteryTelemetry {
    pub is_present: bool,
    pub charge_percent: Option<f64>,
    pub power_watts: Option<f64>,
    pub is_charging: Option<bool>,
    pub status_text: Option<String>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WirePowerMetrics {
    pub cpu_power_watts: Option<f64>,
    pub gpu_power_watts: Option<f64>,
    pub total_system_watts: Option<f64>,
    pub fan_rpms: Vec<f64>,
    pub battery: BatteryTelemetry,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WireDriveMetrics {
    pub temperature_c: Option<f64>,
    pub read_bytes_per_sec: Option<f64>,
    pub write_bytes_per_sec: Option<f64>,
    pub active_percent: Option<f64>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WireStorageMetrics {
    pub total_read_bytes_per_sec: f64,
    pub total_write_bytes_per_sec: f64,
    pub max_active_percent: Option<f64>,
    pub drives: Vec<WireDriveMetrics>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct NetworkTelemetry {
    pub adapter_name: String,
    pub download_bytes_per_sec: f64,
    pub upload_bytes_per_sec: f64,
    pub link_speed_text: Option<String>,
    pub is_connected: bool,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WireNpuMetrics {
    pub is_available: bool,
    pub utilization_percent: Option<f64>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct TelemetryTickMessage {
    pub timestamp_unix_ms: i64,
    pub uptime_seconds: f64,
    pub process_count: i32,
    pub thread_count: i32,
    pub cpu_total_load_percent: f64,
    pub cpu_clock_mhz: Option<f64>,
    pub cpu_package_temp_c: Option<f64>,
    pub cpu_power_watts: Option<f64>,
    pub physical_core_metrics: Vec<WireCoreMetrics>,
    pub logical_thread_metrics: Vec<WireCoreMetrics>,
    pub gpu: WireGpuMetrics,
    pub memory: WireMemoryMetrics,
    pub temperatures: Vec<TemperatureReading>,
    pub power: WirePowerMetrics,
    pub storage: WireStorageMetrics,
    pub network: NetworkTelemetry,
    pub npu: WireNpuMetrics,
}

#[derive(Debug, Clone, PartialEq)]
pub struct ProcessSubscribeMessage {
    pub mode: ProcessSubscriptionMode,
    pub pid: Option<i32>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct ProcessMetricsSnapshot {
    pub pid: i32,
    pub parent_pid: Option<i32>,
    pub name: String,
    pub cpu_percent: f64,
    pub working_set_bytes: i64,
    pub private_bytes: i64,
    pub disk_bytes_per_sec: f64,
    pub gpu_percent: Option<f64>,
    pub thread_count: i32,
    pub handle_count: i32,
    pub uptime_seconds: Option<f64>,
    pub is_exited: bool,
    pub create_time_unix_ms: Option<i64>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct ProcessListTickMessage {
    pub timestamp_unix_ms: i64,
    pub processes: Vec<ProcessMetricsSnapshot>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct SingleProcessTickMessage {
    pub timestamp_unix_ms: i64,
    pub process: Option<ProcessMetricsSnapshot>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct PingMessage {
    pub seq: u64,
    pub sent_unix_ms: i64,
}

#[derive(Debug, Clone, PartialEq)]
pub struct PongMessage {
    pub seq: u64,
    pub sent_unix_ms: i64,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WireErrorMessage {
    pub code: WireErrorCode,
    pub message: String,
}

/// Wraps a wire message type and CBOR payload into a 5-byte length-prefixed frame.
pub fn encode_frame(msg_type: WireMessageType, payload: &[u8]) -> Result<Vec<u8>, CborError> {
    if payload.len() > MAX_FRAME_PAYLOAD_BYTES {
        return Err(CborError(format!(
            "Frame payload length {} exceeds max {MAX_FRAME_PAYLOAD_BYTES}",
            payload.len()
        )));
    }
    let mut out = Vec::with_capacity(FRAME_HEADER_BYTES + payload.len());
    out.extend_from_slice(&(payload.len() as u32).to_be_bytes());
    out.push(msg_type as u8);
    out.extend_from_slice(payload);
    Ok(out)
}

/// Decodes a 5-byte big-endian frame header returning `(raw_msg_type, payload_len)`.
pub fn decode_frame_header(header: &[u8]) -> Result<(u8, usize), CborError> {
    if header.len() < FRAME_HEADER_BYTES {
        return Err(CborError("Truncated tessel-wire/1 frame header".into()));
    }
    let len = u32::from_be_bytes([header[0], header[1], header[2], header[3]]) as usize;
    if len > MAX_FRAME_PAYLOAD_BYTES {
        return Err(CborError(format!(
            "Frame length {len} exceeds maximum allowed {MAX_FRAME_PAYLOAD_BYTES} bytes"
        )));
    }
    Ok((header[4], len))
}

/// Decodes a complete framed buffer containing exactly one frame.
pub fn decode_frame(frame: &[u8]) -> Result<(u8, Vec<u8>), CborError> {
    let (raw_type, len) = decode_frame_header(frame)?;
    let expected = FRAME_HEADER_BYTES + len;
    if frame.len() != expected {
        return Err(CborError(format!(
            "Frame byte length {} does not match declared length {expected}",
            frame.len()
        )));
    }
    Ok((raw_type, frame[FRAME_HEADER_BYTES..expected].to_vec()))
}

pub async fn write_frame<W: AsyncWrite + Unpin>(
    writer: &mut W,
    frame_bytes: &[u8],
) -> std::io::Result<()> {
    writer.write_all(frame_bytes).await?;
    writer.flush().await
}

/// Reads one complete length-prefixed frame asynchronously, returning `Ok(None)` on clean EOF.
pub async fn read_frame<R: AsyncRead + Unpin>(
    reader: &mut R,
) -> Result<Option<(u8, Vec<u8>)>, CborError> {
    let mut header = [0u8; FRAME_HEADER_BYTES];
    let mut read_so_far = 0usize;
    while read_so_far < FRAME_HEADER_BYTES {
        let n = reader
            .read(&mut header[read_so_far..])
            .await
            .map_err(|e| CborError(format!("I/O error reading frame header: {e}")))?;
        if n == 0 {
            if read_so_far == 0 {
                return Ok(None);
            }
            return Err(CborError("Connection closed mid-frame header".into()));
        }
        read_so_far += n;
    }

    let (raw_type, len) = decode_frame_header(&header)?;
    let mut payload = vec![0u8; len];
    if len > 0 {
        reader
            .read_exact(&mut payload)
            .await
            .map_err(|_| CborError("Connection closed mid-frame payload".into()))?;
    }
    Ok(Some((raw_type, payload)))
}

// ---- Encoders ----

pub fn encode_client_hello(msg: &ClientHelloMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::from_i64(msg.protocol_version as i64));
    m.insert(1, CborValue::Text(msg.token.clone()));
    m.insert(2, CborValue::Text(msg.client_name.clone()));
    m.insert(3, CborValue::from_i64(normalize_interval_ms(msg.interval_ms) as i64));
    encode_frame(WireMessageType::ClientHello, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_server_manifest(msg: &ServerManifestMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::from_i64(msg.protocol_version as i64));
    m.insert(1, CborValue::Text(msg.agent_id.clone()));
    m.insert(2, CborValue::Text(msg.hostname.clone()));
    m.insert(3, CborValue::Text(msg.os_kind.clone()));
    m.insert(4, CborValue::Text(msg.os_version.clone()));
    m.insert(5, CborValue::Text(msg.arch.clone()));
    m.insert(6, CborValue::Text(msg.agent_version.clone()));
    m.insert(7, CborValue::Text(msg.cpu_name.clone()));
    m.insert(8, CborValue::from_i64(msg.physical_core_count as i64));
    m.insert(9, CborValue::from_i64(msg.logical_thread_count as i64));
    m.insert(
        10,
        CborValue::Array(msg.physical_core_labels.iter().map(|s| CborValue::Text(s.clone())).collect()),
    );
    m.insert(
        11,
        CborValue::Array(msg.logical_thread_labels.iter().map(|s| CborValue::Text(s.clone())).collect()),
    );
    m.insert(12, CborValue::Text(msg.gpu_name.clone()));
    m.insert(13, CborValue::from_opt_f64(msg.gpu_vram_total_mb));
    m.insert(14, CborValue::from_safe_f64(msg.memory_total_gb));
    m.insert(
        15,
        CborValue::Array(msg.drive_names.iter().map(|s| CborValue::Text(s.clone())).collect()),
    );
    m.insert(
        16,
        CborValue::Array(msg.fan_names.iter().map(|s| CborValue::Text(s.clone())).collect()),
    );
    m.insert(17, CborValue::from_opt_str(msg.npu_name.as_deref()));
    m.insert(18, CborValue::Bool(msg.has_battery));
    m.insert(19, CborValue::Bool(msg.is_elevated));
    m.insert(20, CborValue::Bool(msg.has_hardware_sensors));
    encode_frame(WireMessageType::ServerManifest, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_set_cadence(msg: &SetCadenceMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::from_i64(normalize_interval_ms(msg.interval_ms) as i64));
    encode_frame(WireMessageType::SetCadence, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_telemetry_tick(msg: &TelemetryTickMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::from_i64(msg.timestamp_unix_ms));
    m.insert(1, CborValue::from_safe_f64(msg.uptime_seconds));
    m.insert(2, CborValue::from_i64(msg.process_count.max(0) as i64));
    m.insert(3, CborValue::from_i64(msg.thread_count.max(0) as i64));
    m.insert(4, CborValue::from_safe_f64(msg.cpu_total_load_percent));
    m.insert(5, CborValue::from_opt_f64(msg.cpu_clock_mhz));
    m.insert(6, CborValue::from_opt_f64(msg.cpu_package_temp_c));
    m.insert(7, CborValue::from_opt_f64(msg.cpu_power_watts));
    m.insert(
        8,
        CborValue::Array(msg.physical_core_metrics.iter().map(encode_core).collect()),
    );
    m.insert(
        9,
        CborValue::Array(msg.logical_thread_metrics.iter().map(encode_core).collect()),
    );
    m.insert(
        10,
        CborValue::Array(vec![
            CborValue::from_opt_f64(msg.gpu.utilization_percent),
            CborValue::from_opt_f64(msg.gpu.core_clock_mhz),
            CborValue::from_opt_f64(msg.gpu.temperature_c),
            CborValue::from_opt_f64(msg.gpu.hotspot_temp_c),
            CborValue::from_opt_f64(msg.gpu.power_watts),
            CborValue::from_opt_f64(msg.gpu.vram_used_mb),
            CborValue::from_opt_f64(msg.gpu.shared_memory_used_mb),
            CborValue::Bool(msg.gpu.is_shared_package_power),
        ]),
    );
    m.insert(
        11,
        CborValue::Array(vec![
            CborValue::from_safe_f64(msg.memory.used_gb),
            CborValue::from_safe_f64(msg.memory.available_gb),
            CborValue::from_opt_f64(msg.memory.committed_gb),
            CborValue::from_opt_f64(msg.memory.commit_limit_gb),
            CborValue::from_opt_f64(msg.memory.cached_gb),
            CborValue::from_safe_f64(msg.memory.used_percent),
        ]),
    );
    m.insert(
        12,
        CborValue::Array(
            msg.temperatures
                .iter()
                .map(|t| {
                    CborValue::Array(vec![
                        CborValue::Text(t.source.clone()),
                        CborValue::Text(t.label.clone()),
                        CborValue::from_safe_f64(t.temperature_c),
                    ])
                })
                .collect(),
        ),
    );
    m.insert(
        13,
        CborValue::Array(vec![
            CborValue::from_opt_f64(msg.power.cpu_power_watts),
            CborValue::from_opt_f64(msg.power.gpu_power_watts),
            CborValue::from_opt_f64(msg.power.total_system_watts),
            CborValue::Array(
                msg.power
                    .fan_rpms
                    .iter()
                    .map(|r| CborValue::from_safe_f64(*r))
                    .collect(),
            ),
            CborValue::Array(vec![
                CborValue::Bool(msg.power.battery.is_present),
                CborValue::from_opt_f64(msg.power.battery.charge_percent),
                CborValue::from_opt_f64(msg.power.battery.power_watts),
                CborValue::from_opt_bool(msg.power.battery.is_charging),
                CborValue::from_opt_str(msg.power.battery.status_text.as_deref()),
            ]),
        ]),
    );
    m.insert(
        14,
        CborValue::Array(vec![
            CborValue::from_safe_f64(msg.storage.total_read_bytes_per_sec),
            CborValue::from_safe_f64(msg.storage.total_write_bytes_per_sec),
            CborValue::from_opt_f64(msg.storage.max_active_percent),
            CborValue::Array(
                msg.storage
                    .drives
                    .iter()
                    .map(|d| {
                        CborValue::Array(vec![
                            CborValue::from_opt_f64(d.temperature_c),
                            CborValue::from_opt_f64(d.read_bytes_per_sec),
                            CborValue::from_opt_f64(d.write_bytes_per_sec),
                            CborValue::from_opt_f64(d.active_percent),
                        ])
                    })
                    .collect(),
            ),
        ]),
    );
    m.insert(
        15,
        CborValue::Array(vec![
            CborValue::Text(msg.network.adapter_name.clone()),
            CborValue::from_safe_f64(msg.network.download_bytes_per_sec),
            CborValue::from_safe_f64(msg.network.upload_bytes_per_sec),
            CborValue::from_opt_str(msg.network.link_speed_text.as_deref()),
            CborValue::Bool(msg.network.is_connected),
        ]),
    );
    m.insert(
        16,
        CborValue::Array(vec![
            CborValue::Bool(msg.npu.is_available),
            CborValue::from_opt_f64(msg.npu.utilization_percent),
        ]),
    );
    encode_frame(WireMessageType::TelemetryTick, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_process_subscribe(msg: &ProcessSubscribeMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::UInt(msg.mode as u64));
    if let Some(pid) = msg.pid {
        m.insert(1, CborValue::from_i64(pid as i64));
    }
    encode_frame(WireMessageType::ProcessSubscribe, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_process_unsubscribe() -> Result<Vec<u8>, CborError> {
    encode_frame(
        WireMessageType::ProcessUnsubscribe,
        &encode(&CborValue::IntMap(BTreeMap::new()))?,
    )
}

pub fn encode_process_list_tick(msg: &ProcessListTickMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::from_i64(msg.timestamp_unix_ms));
    m.insert(
        1,
        CborValue::Array(msg.processes.iter().map(encode_process).collect()),
    );
    encode_frame(WireMessageType::ProcessListTick, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_single_process_tick(msg: &SingleProcessTickMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::from_i64(msg.timestamp_unix_ms));
    m.insert(
        1,
        msg.process
            .as_ref()
            .map(encode_process)
            .unwrap_or(CborValue::Null),
    );
    encode_frame(WireMessageType::SingleProcessTick, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_ping(msg: &PingMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::UInt(msg.seq));
    m.insert(1, CborValue::from_i64(msg.sent_unix_ms));
    encode_frame(WireMessageType::Ping, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_pong(msg: &PongMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::UInt(msg.seq));
    m.insert(1, CborValue::from_i64(msg.sent_unix_ms));
    encode_frame(WireMessageType::Pong, &encode(&CborValue::IntMap(m))?)
}

pub fn encode_error(msg: &WireErrorMessage) -> Result<Vec<u8>, CborError> {
    let mut m = BTreeMap::new();
    m.insert(0, CborValue::UInt(msg.code as u64));
    m.insert(1, CborValue::Text(msg.message.clone()));
    encode_frame(WireMessageType::Error, &encode(&CborValue::IntMap(m))?)
}

// ---- Decoders ----

pub fn decode_client_hello(payload: &[u8]) -> Result<ClientHelloMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    Ok(ClientHelloMessage {
        protocol_version: req(map, 0)?.as_i32()?,
        token: req(map, 1)?.as_text()?.to_string(),
        client_name: req(map, 2)?.as_text()?.to_string(),
        interval_ms: normalize_interval_ms(req(map, 3)?.as_i32()?),
    })
}

pub fn decode_server_manifest(payload: &[u8]) -> Result<ServerManifestMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    Ok(ServerManifestMessage {
        protocol_version: req(map, 0)?.as_i32()?,
        agent_id: req(map, 1)?.as_text()?.to_string(),
        hostname: req(map, 2)?.as_text()?.to_string(),
        os_kind: req(map, 3)?.as_text()?.to_string(),
        os_version: req(map, 4)?.as_text()?.to_string(),
        arch: req(map, 5)?.as_text()?.to_string(),
        agent_version: req(map, 6)?.as_text()?.to_string(),
        cpu_name: req(map, 7)?.as_text()?.to_string(),
        physical_core_count: req(map, 8)?.as_i32()?,
        logical_thread_count: req(map, 9)?.as_i32()?,
        physical_core_labels: req(map, 10)?
            .as_array()?
            .iter()
            .map(|v| v.as_text().map(|s| s.to_string()))
            .collect::<Result<Vec<_>, _>>()?,
        logical_thread_labels: req(map, 11)?
            .as_array()?
            .iter()
            .map(|v| v.as_text().map(|s| s.to_string()))
            .collect::<Result<Vec<_>, _>>()?,
        gpu_name: req(map, 12)?.as_text()?.to_string(),
        gpu_vram_total_mb: match map.get(&13) {
            Some(v) => v.as_opt_f64()?,
            None => None,
        },
        memory_total_gb: req(map, 14)?.as_f64()?,
        drive_names: req(map, 15)?
            .as_array()?
            .iter()
            .map(|v| v.as_text().map(|s| s.to_string()))
            .collect::<Result<Vec<_>, _>>()?,
        fan_names: req(map, 16)?
            .as_array()?
            .iter()
            .map(|v| v.as_text().map(|s| s.to_string()))
            .collect::<Result<Vec<_>, _>>()?,
        npu_name: match map.get(&17) {
            Some(v) => v.as_opt_text()?,
            None => None,
        },
        has_battery: req(map, 18)?.as_bool()?,
        is_elevated: req(map, 19)?.as_bool()?,
        has_hardware_sensors: req(map, 20)?.as_bool()?,
    })
}

pub fn decode_set_cadence(payload: &[u8]) -> Result<SetCadenceMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    Ok(SetCadenceMessage {
        interval_ms: normalize_interval_ms(req(map, 0)?.as_i32()?),
    })
}

pub fn decode_telemetry_tick(payload: &[u8]) -> Result<TelemetryTickMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;

    let gpu_arr = req_arr(req(map, 10)?, 8)?;
    let gpu = WireGpuMetrics {
        utilization_percent: gpu_arr[0].as_opt_f64()?,
        core_clock_mhz: gpu_arr[1].as_opt_f64()?,
        temperature_c: gpu_arr[2].as_opt_f64()?,
        hotspot_temp_c: gpu_arr[3].as_opt_f64()?,
        power_watts: gpu_arr[4].as_opt_f64()?,
        vram_used_mb: gpu_arr[5].as_opt_f64()?,
        shared_memory_used_mb: gpu_arr[6].as_opt_f64()?,
        is_shared_package_power: gpu_arr[7].as_bool()?,
    };

    let mem_arr = req_arr(req(map, 11)?, 6)?;
    let memory = WireMemoryMetrics {
        used_gb: mem_arr[0].as_f64()?,
        available_gb: mem_arr[1].as_f64()?,
        committed_gb: mem_arr[2].as_opt_f64()?,
        commit_limit_gb: mem_arr[3].as_opt_f64()?,
        cached_gb: mem_arr[4].as_opt_f64()?,
        used_percent: mem_arr[5].as_f64()?,
    };

    let temperatures = req(map, 12)?
        .as_array()?
        .iter()
        .map(|item| {
            let a = req_arr(item, 3)?;
            Ok(TemperatureReading {
                source: a[0].as_text()?.to_string(),
                label: a[1].as_text()?.to_string(),
                temperature_c: a[2].as_f64()?,
            })
        })
        .collect::<Result<Vec<_>, CborError>>()?;

    let pwr_arr = req_arr(req(map, 13)?, 5)?;
    let bat_arr = req_arr(&pwr_arr[4], 5)?;
    let power = WirePowerMetrics {
        cpu_power_watts: pwr_arr[0].as_opt_f64()?,
        gpu_power_watts: pwr_arr[1].as_opt_f64()?,
        total_system_watts: pwr_arr[2].as_opt_f64()?,
        fan_rpms: pwr_arr[3]
            .as_array()?
            .iter()
            .map(|v| v.as_f64())
            .collect::<Result<Vec<_>, _>>()?,
        battery: BatteryTelemetry {
            is_present: bat_arr[0].as_bool()?,
            charge_percent: bat_arr[1].as_opt_f64()?,
            power_watts: bat_arr[2].as_opt_f64()?,
            is_charging: bat_arr[3].as_opt_bool()?,
            status_text: bat_arr[4].as_opt_text()?,
        },
    };

    let sto_arr = req_arr(req(map, 14)?, 4)?;
    let drives = sto_arr[3]
        .as_array()?
        .iter()
        .map(|item| {
            let a = req_arr(item, 4)?;
            Ok(WireDriveMetrics {
                temperature_c: a[0].as_opt_f64()?,
                read_bytes_per_sec: a[1].as_opt_f64()?,
                write_bytes_per_sec: a[2].as_opt_f64()?,
                active_percent: a[3].as_opt_f64()?,
            })
        })
        .collect::<Result<Vec<_>, CborError>>()?;
    let storage = WireStorageMetrics {
        total_read_bytes_per_sec: sto_arr[0].as_f64()?,
        total_write_bytes_per_sec: sto_arr[1].as_f64()?,
        max_active_percent: sto_arr[2].as_opt_f64()?,
        drives,
    };

    let net_arr = req_arr(req(map, 15)?, 5)?;
    let network = NetworkTelemetry {
        adapter_name: net_arr[0].as_text()?.to_string(),
        download_bytes_per_sec: net_arr[1].as_f64()?,
        upload_bytes_per_sec: net_arr[2].as_f64()?,
        link_speed_text: net_arr[3].as_opt_text()?,
        is_connected: net_arr[4].as_bool()?,
    };

    let npu_arr = req_arr(req(map, 16)?, 2)?;
    let npu = WireNpuMetrics {
        is_available: npu_arr[0].as_bool()?,
        utilization_percent: npu_arr[1].as_opt_f64()?,
    };

    Ok(TelemetryTickMessage {
        timestamp_unix_ms: req(map, 0)?.as_i64()?,
        uptime_seconds: req(map, 1)?.as_f64()?,
        process_count: req(map, 2)?.as_i32()?,
        thread_count: req(map, 3)?.as_i32()?,
        cpu_total_load_percent: req(map, 4)?.as_f64()?,
        cpu_clock_mhz: match map.get(&5) {
            Some(v) => v.as_opt_f64()?,
            None => None,
        },
        cpu_package_temp_c: match map.get(&6) {
            Some(v) => v.as_opt_f64()?,
            None => None,
        },
        cpu_power_watts: match map.get(&7) {
            Some(v) => v.as_opt_f64()?,
            None => None,
        },
        physical_core_metrics: req(map, 8)?
            .as_array()?
            .iter()
            .map(decode_core)
            .collect::<Result<Vec<_>, _>>()?,
        logical_thread_metrics: req(map, 9)?
            .as_array()?
            .iter()
            .map(decode_core)
            .collect::<Result<Vec<_>, _>>()?,
        gpu,
        memory,
        temperatures,
        power,
        storage,
        network,
        npu,
    })
}

pub fn decode_process_subscribe(payload: &[u8]) -> Result<ProcessSubscribeMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    let mode = match req(map, 0)?.as_u64()? {
        1 => ProcessSubscriptionMode::All,
        2 => ProcessSubscriptionMode::Single,
        other => return Err(CborError(format!("Invalid ProcessSubscriptionMode {other}"))),
    };
    let pid = match map.get(&1) {
        Some(v) => v.as_opt_i32()?,
        None => None,
    };
    Ok(ProcessSubscribeMessage { mode, pid })
}

pub fn decode_process_unsubscribe(payload: &[u8]) -> Result<(), CborError> {
    let val = decode(payload)?;
    let _ = val.as_int_map()?;
    Ok(())
}

pub fn decode_process_list_tick(payload: &[u8]) -> Result<ProcessListTickMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    Ok(ProcessListTickMessage {
        timestamp_unix_ms: req(map, 0)?.as_i64()?,
        processes: req(map, 1)?
            .as_array()?
            .iter()
            .map(decode_process)
            .collect::<Result<Vec<_>, _>>()?,
    })
}

pub fn decode_single_process_tick(payload: &[u8]) -> Result<SingleProcessTickMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    let proc_val = req(map, 1)?;
    let process = match proc_val {
        CborValue::Null => None,
        other => Some(decode_process(other)?),
    };
    Ok(SingleProcessTickMessage {
        timestamp_unix_ms: req(map, 0)?.as_i64()?,
        process,
    })
}

pub fn decode_ping(payload: &[u8]) -> Result<PingMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    Ok(PingMessage {
        seq: req(map, 0)?.as_u64()?,
        sent_unix_ms: req(map, 1)?.as_i64()?,
    })
}

pub fn decode_pong(payload: &[u8]) -> Result<PongMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    Ok(PongMessage {
        seq: req(map, 0)?.as_u64()?,
        sent_unix_ms: req(map, 1)?.as_i64()?,
    })
}

pub fn decode_error(payload: &[u8]) -> Result<WireErrorMessage, CborError> {
    let val = decode(payload)?;
    let map = val.as_int_map()?;
    let code = match req(map, 0)?.as_u64()? {
        1 => WireErrorCode::AuthFailed,
        2 => WireErrorCode::UnsupportedVersion,
        3 => WireErrorCode::BadFrame,
        4 => WireErrorCode::RateLimited,
        _ => WireErrorCode::Internal,
    };
    Ok(WireErrorMessage {
        code,
        message: req(map, 1)?.as_text()?.to_string(),
    })
}

/// Constant-time token comparison to prevent timing side channels on pairing tokens.
pub fn constant_time_token_eq(a: &str, b: &str) -> bool {
    let ab = a.as_bytes();
    let bb = b.as_bytes();
    if ab.is_empty() || bb.is_empty() || ab.len() != bb.len() {
        return false;
    }
    let mut diff: u8 = 0;
    for (x, y) in ab.iter().zip(bb.iter()) {
        diff |= x ^ y;
    }
    diff == 0
}

fn encode_core(c: &WireCoreMetrics) -> CborValue {
    CborValue::Array(vec![
        CborValue::from_safe_f64(c.load_percent),
        CborValue::from_opt_f64(c.clock_mhz),
        CborValue::from_opt_f64(c.temperature_c),
        CborValue::from_opt_f64(c.power_watts),
    ])
}

fn decode_core(v: &CborValue) -> Result<WireCoreMetrics, CborError> {
    let a = req_arr(v, 4)?;
    Ok(WireCoreMetrics {
        load_percent: a[0].as_f64()?,
        clock_mhz: a[1].as_opt_f64()?,
        temperature_c: a[2].as_opt_f64()?,
        power_watts: a[3].as_opt_f64()?,
    })
}

fn encode_process(p: &ProcessMetricsSnapshot) -> CborValue {
    CborValue::Array(vec![
        CborValue::from_i64(p.pid as i64),
        CborValue::from_opt_i64(p.parent_pid.map(|x| x as i64)),
        CborValue::Text(p.name.clone()),
        CborValue::from_safe_f64(p.cpu_percent),
        CborValue::from_i64(p.working_set_bytes),
        CborValue::from_i64(p.private_bytes),
        CborValue::from_safe_f64(p.disk_bytes_per_sec),
        CborValue::from_opt_f64(p.gpu_percent),
        CborValue::from_i64(p.thread_count as i64),
        CborValue::from_i64(p.handle_count as i64),
        CborValue::from_opt_f64(p.uptime_seconds),
        CborValue::Bool(p.is_exited),
        CborValue::from_opt_i64(p.create_time_unix_ms),
    ])
}

fn decode_process(v: &CborValue) -> Result<ProcessMetricsSnapshot, CborError> {
    let a = req_arr(v, 13)?;
    Ok(ProcessMetricsSnapshot {
        pid: a[0].as_i32()?,
        parent_pid: a[1].as_opt_i32()?,
        name: a[2].as_text()?.to_string(),
        cpu_percent: a[3].as_f64()?,
        working_set_bytes: a[4].as_i64()?,
        private_bytes: a[5].as_i64()?,
        disk_bytes_per_sec: a[6].as_f64()?,
        gpu_percent: a[7].as_opt_f64()?,
        thread_count: a[8].as_i32()?,
        handle_count: a[9].as_i32()?,
        uptime_seconds: a[10].as_opt_f64()?,
        is_exited: a[11].as_bool()?,
        create_time_unix_ms: a[12].as_opt_i64()?,
    })
}

fn req<'a>(map: &'a BTreeMap<u64, CborValue>, key: u64) -> Result<&'a CborValue, CborError> {
    map.get(&key)
        .ok_or_else(|| CborError(format!("Missing required CBOR key {key}")))
}

fn req_arr(val: &CborValue, min_len: usize) -> Result<&[CborValue], CborError> {
    let arr = val.as_array()?;
    if arr.len() < min_len {
        return Err(CborError(format!(
            "Expected CBOR array of length >= {min_len}, got {}",
            arr.len()
        )));
    }
    Ok(arr)
}
