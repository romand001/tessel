use crate::nvml::NvmlHandle;
use crate::protocol::*;
use std::collections::{BTreeMap, HashMap};
use std::fs;
use std::path::Path;
use std::sync::Arc;
use std::time::{Instant, SystemTime, UNIX_EPOCH};

#[derive(Debug, Clone, Copy, Default)]
struct CpuTimes {
    busy: u64,
    total: u64,
}

#[derive(Debug, Clone, Copy, Default)]
struct DiskSample {
    read_sectors: u64,
    write_sectors: u64,
    io_ms: u64,
}

#[derive(Debug, Clone, Copy, Default)]
struct NetSample {
    rx_bytes: u64,
    tx_bytes: u64,
}

#[derive(Debug, Clone)]
pub struct LinuxTelemetryCollector {
    cpu_name: String,
    physical_core_count: usize,
    logical_thread_count: usize,
    physical_core_groups: Vec<Vec<usize>>,
    prev_total_cpu: Option<CpuTimes>,
    prev_per_cpu: Vec<CpuTimes>,
    prev_disks: HashMap<String, DiskSample>,
    prev_net: HashMap<String, NetSample>,
    prev_rapl_domains: HashMap<String, u64>,
    prev_npu_busy_us: Option<u64>,
    prev_sample_time: Option<Instant>,
    nvml: Option<Arc<NvmlHandle>>,
}

impl Default for LinuxTelemetryCollector {
    fn default() -> Self {
        Self::new()
    }
}

impl LinuxTelemetryCollector {
    pub fn new() -> Self {
        Self::with_nvml(NvmlHandle::try_load().map(Arc::new))
    }

    pub fn with_nvml(nvml: Option<Arc<NvmlHandle>>) -> Self {
        let (cpu_name, physical_core_groups, logical_count) = parse_cpu_topology();
        let physical_count = physical_core_groups.len().max(1);
        Self {
            cpu_name,
            physical_core_count: physical_count,
            logical_thread_count: logical_count.max(1),
            physical_core_groups,
            prev_total_cpu: None,
            prev_per_cpu: Vec::new(),
            prev_disks: HashMap::new(),
            prev_net: HashMap::new(),
            prev_rapl_domains: HashMap::new(),
            prev_npu_busy_us: None,
            prev_sample_time: None,
            nvml,
        }
    }

    pub fn build_manifest(
        &mut self,
        agent_id: &str,
        hostname: &str,
        agent_version: &str,
    ) -> ServerManifestMessage {
        let (mem_total_gb, _) = read_memory_metrics();
        let (gpu_name, gpu_vram_total_mb, _) = read_gpu_metrics(self.nvml.as_deref(), None);
        let drive_names = discover_block_drives();
        let hwmon = read_hwmon_sensors();
        let battery = read_battery();
        let npu_name = detect_linux_npu().map(|(name, _)| name);

        let physical_core_labels: Vec<String> = (0..self.physical_core_count)
            .map(|i| format!("C{i}"))
            .collect();
        let logical_thread_labels: Vec<String> = (0..self.logical_thread_count)
            .map(|i| format!("T{i}"))
            .collect();

        ServerManifestMessage {
            protocol_version: PROTOCOL_VERSION,
            agent_id: agent_id.to_string(),
            hostname: hostname.to_string(),
            os_kind: "linux".to_string(),
            os_version: read_os_pretty_name(),
            arch: std::env::consts::ARCH.to_string(),
            agent_version: agent_version.to_string(),
            cpu_name: self.cpu_name.clone(),
            physical_core_count: self.physical_core_count as i32,
            logical_thread_count: self.logical_thread_count as i32,
            physical_core_labels,
            logical_thread_labels,
            gpu_name,
            gpu_vram_total_mb,
            memory_total_gb: mem_total_gb,
            drive_names,
            fan_names: hwmon.fan_names,
            npu_name,
            has_battery: battery.is_present,
            is_elevated: is_root(),
            has_hardware_sensors: Path::new("/sys/class/hwmon").exists()
                || Path::new("/sys/class/thermal").exists()
                || self.nvml.is_some(),
        }
    }

    pub fn sample_tick(&mut self) -> TelemetryTickMessage {
        let now = Instant::now();
        let dt_sec = self
            .prev_sample_time
            .map(|t| now.duration_since(t).as_secs_f64().max(0.05))
            .unwrap_or(1.0);
        self.prev_sample_time = Some(now);

        let timestamp_unix_ms = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|d| d.as_millis() as i64)
            .unwrap_or(0);

        let uptime_seconds = read_uptime_seconds();
        let (process_count, thread_count) = read_process_and_thread_counts();

        // CPU load and per-core frequencies
        let (total_cpu_pct, logical_loads) = self.sample_cpu_loads();
        let per_cpu_clocks = read_per_cpu_clocks_mhz(self.logical_thread_count);
        let avg_clock = {
            let valid: Vec<f64> = per_cpu_clocks.iter().filter_map(|c| *c).collect();
            if valid.is_empty() {
                None
            } else {
                Some(valid.iter().sum::<f64>() / valid.len() as f64)
            }
        };

        let mut hwmon = read_hwmon_sensors();
        // Raspberry Pi / ARM SBC thermal_zone fallback whenever hwmon lacks CPU temps
        if !hwmon.temps.iter().any(|t| t.source == "CPU") {
            let tz_temps = read_thermal_zones();
            hwmon.temps.extend(tz_temps);
        }

        let cpu_pkg_temp = hwmon
            .temps
            .iter()
            .find(|t| t.source == "CPU")
            .map(|t| t.temperature_c);
        let cpu_power_watts = self
            .sample_rapl_watts(dt_sec)
            .or(hwmon.cpu_power_watts);

        let (_, _, gpu) = read_gpu_metrics(self.nvml.as_deref(), cpu_power_watts);
        if let Some(gt) = gpu.temperature_c {
            if !hwmon.temps.iter().any(|t| t.source == "GPU") {
                hwmon.temps.push(TemperatureReading {
                    source: "GPU".to_string(),
                    label: "GPU Core".to_string(),
                    temperature_c: gt,
                });
            }
        }

        // Map per-core coretemp readings onto physical cores and their sibling logical threads
        let mut logical_core_temps: Vec<Option<f64>> = vec![None; self.logical_thread_count];
        let physical_core_metrics: Vec<WireCoreMetrics> = self
            .physical_core_groups
            .iter()
            .enumerate()
            .map(|(core_idx, threads)| {
                let core_temp = hwmon.per_core_temps.get(&core_idx).copied();
                if let Some(t) = core_temp {
                    for &tid in threads {
                        if tid < logical_core_temps.len() {
                            logical_core_temps[tid] = Some(t);
                        }
                    }
                }
                if threads.is_empty() {
                    return WireCoreMetrics {
                        load_percent: total_cpu_pct,
                        clock_mhz: avg_clock,
                        temperature_c: core_temp,
                        power_watts: None,
                    };
                }
                let load_sum: f64 = threads
                    .iter()
                    .map(|idx| logical_loads.get(*idx).copied().unwrap_or(0.0))
                    .sum();
                let clocks: Vec<f64> = threads
                    .iter()
                    .filter_map(|idx| per_cpu_clocks.get(*idx).copied().flatten())
                    .collect();
                WireCoreMetrics {
                    load_percent: (load_sum / threads.len() as f64).clamp(0.0, 100.0),
                    clock_mhz: if clocks.is_empty() {
                        None
                    } else {
                        Some(clocks.iter().sum::<f64>() / clocks.len() as f64)
                    },
                    temperature_c: core_temp,
                    power_watts: None,
                }
            })
            .collect();

        let logical_thread_metrics: Vec<WireCoreMetrics> = (0..self.logical_thread_count)
            .map(|i| WireCoreMetrics {
                load_percent: logical_loads.get(i).copied().unwrap_or(total_cpu_pct),
                clock_mhz: per_cpu_clocks.get(i).copied().flatten(),
                temperature_c: logical_core_temps.get(i).copied().flatten(),
                power_watts: None,
            })
            .collect();

        let (_, memory) = read_memory_metrics();
        let battery = read_battery();
        let storage = self.sample_storage(dt_sec, &hwmon.temps);
        let network = self.sample_network(dt_sec);
        let npu = self.sample_npu(dt_sec);

        let total_sys_watts = match (cpu_power_watts, gpu.power_watts) {
            (Some(c), Some(g)) => Some(c + g),
            _ if battery.is_present && battery.is_charging == Some(false) => battery.power_watts,
            _ => None,
        };

        TelemetryTickMessage {
            timestamp_unix_ms,
            uptime_seconds,
            process_count,
            thread_count,
            cpu_total_load_percent: total_cpu_pct,
            cpu_clock_mhz: avg_clock,
            cpu_package_temp_c: cpu_pkg_temp,
            cpu_power_watts,
            physical_core_metrics,
            logical_thread_metrics,
            gpu: gpu.clone(),
            memory,
            temperatures: hwmon.temps,
            power: WirePowerMetrics {
                cpu_power_watts,
                gpu_power_watts: gpu.power_watts,
                total_system_watts: total_sys_watts,
                fan_rpms: hwmon.fan_rpms,
                battery,
            },
            storage,
            network,
            npu,
        }
    }

    fn sample_cpu_loads(&mut self) -> (f64, Vec<f64>) {
        let Ok(stat) = fs::read_to_string("/proc/stat") else {
            return (0.0, vec![0.0; self.logical_thread_count]);
        };

        let mut total_now = CpuTimes::default();
        let mut per_now = Vec::with_capacity(self.logical_thread_count);

        for line in stat.lines() {
            if let Some(rest) = line.strip_prefix("cpu ") {
                total_now = parse_cpu_times(rest);
            } else if line.starts_with("cpu") {
                if let Some((tag, rest)) = line.split_once(' ') {
                    if tag[3..].chars().all(|c| c.is_ascii_digit()) {
                        per_now.push(parse_cpu_times(rest));
                    }
                }
            }
        }

        let total_pct = match self.prev_total_cpu {
            Some(prev) => compute_cpu_pct(prev, total_now),
            None => 0.0,
        };
        self.prev_total_cpu = Some(total_now);

        let mut loads = Vec::with_capacity(per_now.len());
        for (i, cur) in per_now.iter().enumerate() {
            let pct = self
                .prev_per_cpu
                .get(i)
                .map(|prev| compute_cpu_pct(*prev, *cur))
                .unwrap_or(0.0);
            loads.push(pct);
        }
        self.prev_per_cpu = per_now;

        (total_pct, loads)
    }

    /// Sums package energy deltas across all RAPL sockets (`intel-rapl:0`, `intel-rapl:1`, ...),
    /// handling counter wraparound via `max_energy_range_uj`.
    fn sample_rapl_watts(&mut self, dt_sec: f64) -> Option<f64> {
        let Ok(entries) = fs::read_dir("/sys/class/powercap") else {
            return None;
        };

        let mut total_watts = 0.0f64;
        let mut got_sample = false;

        for entry in entries.filter_map(|e| e.ok()) {
            let name = entry.file_name().to_string_lossy().to_string();
            // Match top-level package domains only (intel-rapl:0, intel-rapl:1, not subdomains intel-rapl:0:0)
            let Some(rest) = name.strip_prefix("intel-rapl:") else {
                continue;
            };
            if rest.contains(':') || !rest.chars().all(|c| c.is_ascii_digit()) {
                continue;
            }
            let dir = entry.path();
            let Ok(raw) = fs::read_to_string(dir.join("energy_uj")) else {
                continue;
            };
            let Ok(cur_uj) = raw.trim().parse::<u64>() else {
                continue;
            };
            let max_range_uj = fs::read_to_string(dir.join("max_energy_range_uj"))
                .ok()
                .and_then(|s| s.trim().parse::<u64>().ok())
                .unwrap_or(0);

            if let Some(prev) = self.prev_rapl_domains.insert(name, cur_uj) {
                let delta_uj = if cur_uj >= prev {
                    cur_uj - prev
                } else if max_range_uj > prev {
                    (max_range_uj - prev).saturating_add(cur_uj)
                } else {
                    continue;
                };
                total_watts += (delta_uj as f64 / 1_000_000.0) / dt_sec;
                got_sample = true;
            }
        }

        if got_sample {
            Some(total_watts.clamp(0.0, 2000.0))
        } else {
            None
        }
    }

    /// Samples Linux NPU accelerators (Intel `intel_vpu`, AMD `amdxdna`) exposed under `/sys/class/accel`.
    fn sample_npu(&mut self, dt_sec: f64) -> WireNpuMetrics {
        let Some((_name, dev_dir)) = detect_linux_npu() else {
            return WireNpuMetrics {
                is_available: false,
                utilization_percent: None,
            };
        };

        // Direct percentage if exposed
        if let Some(pct) = fs::read_to_string(dev_dir.join("busy_percent"))
            .ok()
            .and_then(|s| s.trim().parse::<f64>().ok())
        {
            return WireNpuMetrics {
                is_available: true,
                utilization_percent: Some(pct.clamp(0.0, 100.0)),
            };
        }

        // Intel NPU (`intel_vpu`) exposes cumulative busy time in microseconds
        if let Some(busy_us) = fs::read_to_string(dev_dir.join("npu_busy_time_us"))
            .ok()
            .and_then(|s| s.trim().parse::<u64>().ok())
        {
            let util = self.prev_npu_busy_us.replace(busy_us).map(|prev| {
                let delta_us = busy_us.saturating_sub(prev) as f64;
                ((delta_us / (dt_sec * 1_000_000.0)) * 100.0).clamp(0.0, 100.0)
            });
            return WireNpuMetrics {
                is_available: true,
                utilization_percent: util,
            };
        }

        WireNpuMetrics {
            is_available: true,
            utilization_percent: None,
        }
    }

    fn sample_storage(&mut self, dt_sec: f64, temps: &[TemperatureReading]) -> WireStorageMetrics {
        let drive_names = discover_block_drives();
        let Ok(diskstats) = fs::read_to_string("/proc/diskstats") else {
            return WireStorageMetrics {
                total_read_bytes_per_sec: 0.0,
                total_write_bytes_per_sec: 0.0,
                max_active_percent: None,
                drives: Vec::new(),
            };
        };

        let mut current: HashMap<String, DiskSample> = HashMap::new();
        for line in diskstats.lines() {
            let cols: Vec<&str> = line.split_whitespace().collect();
            if cols.len() < 14 {
                continue;
            }
            let name = cols[2];
            if !drive_names.iter().any(|d| d == name) {
                continue;
            }
            let read_sectors = cols[5].parse::<u64>().unwrap_or(0);
            let write_sectors = cols[9].parse::<u64>().unwrap_or(0);
            let io_ms = cols[12].parse::<u64>().unwrap_or(0);
            current.insert(
                name.to_string(),
                DiskSample {
                    read_sectors,
                    write_sectors,
                    io_ms,
                },
            );
        }

        let mut total_read = 0.0;
        let mut total_write = 0.0;
        let mut max_active: Option<f64> = None;
        let mut drives = Vec::with_capacity(drive_names.len());

        for name in &drive_names {
            let temp_c = temps
                .iter()
                .find(|t| t.source == "Storage" && t.label.to_lowercase().contains(&name.to_lowercase()))
                .or_else(|| temps.iter().find(|t| t.source == "Storage"))
                .map(|t| t.temperature_c);

            if let Some(cur) = current.get(name) {
                if let Some(prev) = self.prev_disks.get(name) {
                    let r_bps = cur.read_sectors.saturating_sub(prev.read_sectors) as f64 * 512.0 / dt_sec;
                    let w_bps = cur.write_sectors.saturating_sub(prev.write_sectors) as f64 * 512.0 / dt_sec;
                    let active = ((cur.io_ms.saturating_sub(prev.io_ms) as f64 / (dt_sec * 1000.0)) * 100.0)
                        .clamp(0.0, 100.0);
                    total_read += r_bps;
                    total_write += w_bps;
                    max_active = Some(max_active.map_or(active, |m| m.max(active)));
                    drives.push(WireDriveMetrics {
                        temperature_c: temp_c,
                        read_bytes_per_sec: Some(r_bps),
                        write_bytes_per_sec: Some(w_bps),
                        active_percent: Some(active),
                    });
                } else {
                    drives.push(WireDriveMetrics {
                        temperature_c: temp_c,
                        read_bytes_per_sec: Some(0.0),
                        write_bytes_per_sec: Some(0.0),
                        active_percent: Some(0.0),
                    });
                }
            }
        }
        self.prev_disks = current;

        WireStorageMetrics {
            total_read_bytes_per_sec: total_read,
            total_write_bytes_per_sec: total_write,
            max_active_percent: max_active,
            drives,
        }
    }

    fn sample_network(&mut self, dt_sec: f64) -> NetworkTelemetry {
        let Ok(raw) = fs::read_to_string("/proc/net/dev") else {
            return NetworkTelemetry {
                adapter_name: "None".to_string(),
                download_bytes_per_sec: 0.0,
                upload_bytes_per_sec: 0.0,
                link_speed_text: None,
                is_connected: false,
            };
        };

        let mut best_name = String::new();
        let mut best_down = 0.0;
        let mut best_up = 0.0;
        let mut best_score = -1.0f64;
        let mut current = HashMap::new();

        for line in raw.lines().skip(2) {
            let Some((iface_raw, rest)) = line.split_once(':') else {
                continue;
            };
            let iface = iface_raw.trim();
            if iface == "lo"
                || iface.starts_with("docker")
                || iface.starts_with("veth")
                || iface.starts_with("br-")
                || iface.starts_with("virbr")
            {
                continue;
            }
            let cols: Vec<&str> = rest.split_whitespace().collect();
            if cols.len() < 10 {
                continue;
            }
            let rx = cols[0].parse::<u64>().unwrap_or(0);
            let tx = cols[8].parse::<u64>().unwrap_or(0);
            let sample = NetSample {
                rx_bytes: rx,
                tx_bytes: tx,
            };
            let (down, up) = self
                .prev_net
                .get(iface)
                .map(|p| {
                    (
                        rx.saturating_sub(p.rx_bytes) as f64 / dt_sec,
                        tx.saturating_sub(p.tx_bytes) as f64 / dt_sec,
                    )
                })
                .unwrap_or((0.0, 0.0));
            current.insert(iface.to_string(), sample);

            let operstate = fs::read_to_string(format!("/sys/class/net/{iface}/operstate"))
                .unwrap_or_default();
            let is_up = operstate.trim() == "up";
            let score = (if is_up { 1_000_000_000.0 } else { 0.0 }) + down + up + (rx as f64 * 1e-6);
            if score > best_score {
                best_score = score;
                best_name = iface.to_string();
                best_down = down;
                best_up = up;
            }
        }
        self.prev_net = current;

        if best_name.is_empty() {
            return NetworkTelemetry {
                adapter_name: "None".to_string(),
                download_bytes_per_sec: 0.0,
                upload_bytes_per_sec: 0.0,
                link_speed_text: None,
                is_connected: false,
            };
        }

        let oper = fs::read_to_string(format!("/sys/class/net/{best_name}/operstate"))
            .unwrap_or_default();
        let is_connected = oper.trim() == "up";
        let link_speed_text = fs::read_to_string(format!("/sys/class/net/{best_name}/speed"))
            .ok()
            .and_then(|s| s.trim().parse::<i64>().ok())
            .filter(|&mbps| mbps > 0)
            .map(|mbps| {
                if mbps >= 1000 {
                    format!("{:.1} Gbps", mbps as f64 / 1000.0)
                } else {
                    format!("{mbps} Mbps")
                }
            });

        NetworkTelemetry {
            adapter_name: best_name,
            download_bytes_per_sec: best_down,
            upload_bytes_per_sec: best_up,
            link_speed_text,
            is_connected,
        }
    }
}

fn parse_cpu_times(fields: &str) -> CpuTimes {
    let vals: Vec<u64> = fields
        .split_whitespace()
        .filter_map(|s| s.parse::<u64>().ok())
        .collect();
    if vals.len() < 4 {
        return CpuTimes::default();
    }
    let idle = vals[3] + vals.get(4).copied().unwrap_or(0);
    let total: u64 = vals.iter().sum();
    CpuTimes {
        busy: total.saturating_sub(idle),
        total,
    }
}

fn compute_cpu_pct(prev: CpuTimes, cur: CpuTimes) -> f64 {
    let dt = cur.total.saturating_sub(prev.total);
    if dt == 0 {
        return 0.0;
    }
    let db = cur.busy.saturating_sub(prev.busy);
    ((db as f64 / dt as f64) * 100.0).clamp(0.0, 100.0)
}

fn parse_cpu_topology() -> (String, Vec<Vec<usize>>, usize) {
    let raw = fs::read_to_string("/proc/cpuinfo").unwrap_or_default();
    let mut model = String::new();
    let mut groups: BTreeMap<(i32, i32), Vec<usize>> = BTreeMap::new();
    let mut cur_proc: Option<usize> = None;
    let mut cur_phys: i32 = 0;
    let mut cur_core: i32 = 0;
    let mut logical_count = 0usize;

    let flush = |proc_id: Option<usize>,
                 phys: i32,
                 core: i32,
                 groups: &mut BTreeMap<(i32, i32), Vec<usize>>| {
        if let Some(pid) = proc_id {
            groups.entry((phys, core)).or_default().push(pid);
        }
    };

    for line in raw.lines() {
        let trimmed = line.trim();
        if trimmed.is_empty() {
            flush(cur_proc, cur_phys, cur_core, &mut groups);
            cur_proc = None;
            cur_phys = 0;
            cur_core = 0;
            continue;
        }
        if let Some((k, v)) = trimmed.split_once(':') {
            let key = k.trim();
            let val = v.trim();
            match key {
                "processor" => {
                    if let Ok(id) = val.parse::<usize>() {
                        cur_proc = Some(id);
                        cur_core = id as i32;
                        logical_count = logical_count.max(id + 1);
                    }
                }
                "model name" | "Hardware" if model.is_empty() => {
                    model = val.to_string();
                }
                "physical id" => {
                    cur_phys = val.parse::<i32>().unwrap_or(0);
                }
                "core id" => {
                    cur_core = val.parse::<i32>().unwrap_or(cur_core);
                }
                _ => {}
            }
        }
    }
    flush(cur_proc, cur_phys, cur_core, &mut groups);

    if model.is_empty() {
        model = format!("Linux {} CPU", std::env::consts::ARCH);
    }
    if logical_count == 0 {
        logical_count = std::thread::available_parallelism()
            .map(|n| n.get())
            .unwrap_or(1);
    }
    let physical_groups: Vec<Vec<usize>> = if groups.is_empty() {
        (0..logical_count).map(|i| vec![i]).collect()
    } else {
        groups.into_values().collect()
    };

    (model, physical_groups, logical_count)
}

fn read_per_cpu_clocks_mhz(logical_count: usize) -> Vec<Option<f64>> {
    (0..logical_count)
        .map(|i| {
            fs::read_to_string(format!(
                "/sys/devices/system/cpu/cpu{i}/cpufreq/scaling_cur_freq"
            ))
            .ok()
            .and_then(|s| s.trim().parse::<f64>().ok())
            .filter(|&khz| khz > 0.0)
            .map(|khz| khz / 1000.0)
        })
        .collect()
}

fn read_memory_metrics() -> (f64, WireMemoryMetrics) {
    let raw = fs::read_to_string("/proc/meminfo").unwrap_or_default();
    let mut vals: HashMap<&str, u64> = HashMap::new();
    for line in raw.lines() {
        if let Some((k, rest)) = line.split_once(':') {
            if let Some(kb_str) = rest.split_whitespace().next() {
                if let Ok(kb) = kb_str.parse::<u64>() {
                    vals.insert(k.trim(), kb);
                }
            }
        }
    }

    let kb_to_gb = |k: u64| k as f64 / (1024.0 * 1024.0);
    let total_kb = vals.get("MemTotal").copied().unwrap_or(0);
    let avail_kb = vals
        .get("MemAvailable")
        .copied()
        .unwrap_or_else(|| vals.get("MemFree").copied().unwrap_or(0));
    let used_kb = total_kb.saturating_sub(avail_kb);
    let cached_kb = vals.get("Cached").copied().unwrap_or(0)
        + vals.get("Buffers").copied().unwrap_or(0)
        + vals.get("SReclaimable").copied().unwrap_or(0);

    let total_gb = kb_to_gb(total_kb);
    let used_gb = kb_to_gb(used_kb);
    let avail_gb = kb_to_gb(avail_kb);
    let used_pct = if total_kb > 0 {
        (used_kb as f64 / total_kb as f64) * 100.0
    } else {
        0.0
    };

    (
        total_gb,
        WireMemoryMetrics {
            used_gb,
            available_gb: avail_gb,
            committed_gb: vals.get("Committed_AS").map(|&k| kb_to_gb(k)),
            commit_limit_gb: vals.get("CommitLimit").map(|&k| kb_to_gb(k)),
            cached_gb: if cached_kb > 0 {
                Some(kb_to_gb(cached_kb))
            } else {
                None
            },
            used_percent: used_pct.clamp(0.0, 100.0),
        },
    )
}

struct HwmonSnapshot {
    temps: Vec<TemperatureReading>,
    fan_names: Vec<String>,
    fan_rpms: Vec<f64>,
    per_core_temps: HashMap<usize, f64>,
    cpu_power_watts: Option<f64>,
}

/// Parses a `coretemp` label such as `"Core 0"` or `"Core 12"` into its 0-based core index.
pub fn parse_coretemp_core_index(label: &str) -> Option<usize> {
    let trimmed = label.trim();
    let rest = trimmed
        .strip_prefix("Core ")
        .or_else(|| trimmed.strip_prefix("core "))?;
    rest.trim().parse::<usize>().ok()
}

/// Parses an AMD `pp_dpm_sclk` table and returns the currently active (`*`) GPU clock in MHz.
pub fn parse_pp_dpm_sclk_active_mhz(content: &str) -> Option<f64> {
    for line in content.lines() {
        if !line.contains('*') {
            continue;
        }
        for token in line.split_whitespace() {
            let lower = token.to_ascii_lowercase();
            if let Some(num) = lower.strip_suffix("mhz") {
                if let Ok(mhz) = num.parse::<f64>() {
                    if mhz > 0.0 {
                        return Some(mhz);
                    }
                }
            }
        }
    }
    None
}

/// Classifies a Linux `/sys/class/thermal/thermal_zone*/type` string into `"CPU"` or `"System"`.
pub fn classify_thermal_zone(zone_type: &str) -> &'static str {
    let lower = zone_type.trim().to_ascii_lowercase();
    if lower.contains("cpu")
        || lower.contains("soc")
        || lower.contains("bcm2835")
        || lower.contains("x86_pkg")
        || lower.contains("tcpu")
        || lower.contains("k10temp")
    {
        "CPU"
    } else {
        "System"
    }
}

/// Computes battery power in watts from microamps and microvolts when `power_now` is absent.
pub fn compute_battery_watts_from_micros(current_now_ua: f64, voltage_now_uv: f64) -> Option<f64> {
    if !current_now_ua.is_finite() || !voltage_now_uv.is_finite() || voltage_now_uv <= 0.0 {
        return None;
    }
    let watts = (current_now_ua.abs() * voltage_now_uv) / 1_000_000_000_000.0;
    if (0.0..=500.0).contains(&watts) {
        Some(watts)
    } else {
        None
    }
}

fn read_hwmon_sensors() -> HwmonSnapshot {
    let mut temps = Vec::new();
    let mut fan_names = Vec::new();
    let mut fan_rpms = Vec::new();
    let mut per_core_temps = HashMap::new();
    let mut cpu_power_watts: Option<f64> = None;

    let Ok(entries) = fs::read_dir("/sys/class/hwmon") else {
        return HwmonSnapshot {
            temps,
            fan_names,
            fan_rpms,
            per_core_temps,
            cpu_power_watts,
        };
    };

    let mut dirs: Vec<_> = entries.filter_map(|e| e.ok()).map(|e| e.path()).collect();
    dirs.sort();

    for dir in dirs {
        let chip = fs::read_to_string(dir.join("name"))
            .unwrap_or_default()
            .trim()
            .to_string();
        let source = match chip.as_str() {
            "coretemp" | "k10temp" | "zenpower" | "cpu_thermal" | "amd_energy" | "zenergy" => "CPU",
            "amdgpu" | "nouveau" | "i915" | "xe" => "GPU",
            "nvme" | "drivetemp" => "Storage",
            _ => "System",
        };

        for idx in 1..=32 {
            let input_path = dir.join(format!("temp{idx}_input"));
            if let Ok(raw) = fs::read_to_string(&input_path) {
                if let Ok(mc) = raw.trim().parse::<f64>() {
                    let c = mc / 1000.0;
                    if (-20.0..=150.0).contains(&c) {
                        let label = fs::read_to_string(dir.join(format!("temp{idx}_label")))
                            .ok()
                            .map(|s| s.trim().to_string())
                            .filter(|s| !s.is_empty())
                            .unwrap_or_else(|| {
                                if chip.is_empty() {
                                    format!("Temp {idx}")
                                } else {
                                    format!("{chip} #{idx}")
                                }
                            });
                        if source == "CPU" {
                            if let Some(core_idx) = parse_coretemp_core_index(&label) {
                                per_core_temps.insert(core_idx, c);
                            }
                        }
                        temps.push(TemperatureReading {
                            source: source.to_string(),
                            label,
                            temperature_c: c,
                        });
                    }
                }
            }

            if idx <= 16 {
                let fan_path = dir.join(format!("fan{idx}_input"));
                if let Ok(raw) = fs::read_to_string(&fan_path) {
                    if let Ok(rpm) = raw.trim().parse::<f64>() {
                        if (0.0..=20000.0).contains(&rpm) {
                            let label = fs::read_to_string(dir.join(format!("fan{idx}_label")))
                                .ok()
                                .map(|s| s.trim().to_string())
                                .filter(|s| !s.is_empty())
                                .unwrap_or_else(|| format!("Fan #{idx}"));
                            fan_names.push(label);
                            fan_rpms.push(rpm);
                        }
                    }
                }
            }
        }

        // Unprivileged AMD/Intel CPU power via hwmon (`amd_energy`, `zenergy`, `zenpower`, `k10temp`)
        if source == "CPU" && cpu_power_watts.is_none() {
            for idx in 1..=4 {
                let avg = fs::read_to_string(dir.join(format!("power{idx}_average")))
                    .or_else(|_| fs::read_to_string(dir.join(format!("power{idx}_input"))));
                if let Ok(raw) = avg {
                    if let Ok(uw) = raw.trim().parse::<f64>() {
                        let w = uw / 1_000_000.0;
                        if w > 0.0 && w <= 2000.0 {
                            cpu_power_watts = Some(w);
                            break;
                        }
                    }
                }
            }
        }
    }

    HwmonSnapshot {
        temps,
        fan_names,
        fan_rpms,
        per_core_temps,
        cpu_power_watts,
    }
}

/// Reads `/sys/class/thermal/thermal_zone*` as a fallback for Raspberry Pi, ARM SBCs, and VMs.
fn read_thermal_zones() -> Vec<TemperatureReading> {
    let mut temps = Vec::new();
    let Ok(entries) = fs::read_dir("/sys/class/thermal") else {
        return temps;
    };
    let mut dirs: Vec<_> = entries
        .filter_map(|e| e.ok())
        .filter(|e| e.file_name().to_string_lossy().starts_with("thermal_zone"))
        .map(|e| e.path())
        .collect();
    dirs.sort();

    for dir in dirs {
        let Ok(raw) = fs::read_to_string(dir.join("temp")) else {
            continue;
        };
        let Ok(mc) = raw.trim().parse::<f64>() else {
            continue;
        };
        let c = mc / 1000.0;
        if !(-20.0..=150.0).contains(&c) {
            continue;
        }
        let ztype = fs::read_to_string(dir.join("type"))
            .unwrap_or_default()
            .trim()
            .to_string();
        let source = classify_thermal_zone(&ztype);
        let label = if ztype.is_empty() {
            dir.file_name()
                .map(|n| n.to_string_lossy().to_string())
                .unwrap_or_else(|| "Thermal Zone".to_string())
        } else {
            ztype
        };
        temps.push(TemperatureReading {
            source: source.to_string(),
            label,
            temperature_c: c,
        });
    }
    temps
}

/// Detects Intel (`intel_vpu`) or AMD (`amdxdna`) NPU devices under `/sys/class/accel/accel*`.
fn detect_linux_npu() -> Option<(String, std::path::PathBuf)> {
    let entries = fs::read_dir("/sys/class/accel").ok()?;
    let mut devs: Vec<_> = entries
        .filter_map(|e| e.ok())
        .filter(|e| e.file_name().to_string_lossy().starts_with("accel"))
        .map(|e| e.path())
        .collect();
    devs.sort();

    for accel in devs {
        let dev = accel.join("device");
        let uevent = fs::read_to_string(dev.join("uevent")).unwrap_or_default();
        let lower = uevent.to_ascii_lowercase();
        if lower.contains("intel_vpu") {
            return Some(("Intel NPU".to_string(), dev));
        }
        if lower.contains("amdxdna") {
            return Some(("AMD XDNA NPU".to_string(), dev));
        }
        if let Ok(target) = fs::read_link(dev.join("driver")) {
            let drv = target
                .file_name()
                .map(|n| n.to_string_lossy().to_ascii_lowercase())
                .unwrap_or_default();
            if drv.contains("vpu") || drv.contains("npu") {
                return Some(("Intel NPU".to_string(), dev));
            }
            if drv.contains("xdna") {
                return Some(("AMD XDNA NPU".to_string(), dev));
            }
        }
    }
    None
}

fn read_gpu_metrics(
    nvml: Option<&NvmlHandle>,
    cpu_power_watts: Option<f64>,
) -> (String, Option<f64>, WireGpuMetrics) {
    // 1. Prefer NVIDIA NVML (dlopen libnvidia-ml.so.1) when available
    if let Some(handle) = nvml {
        if let Some(snap) = handle.sample_gpu() {
            return (
                snap.name,
                snap.vram_total_mb,
                WireGpuMetrics {
                    utilization_percent: snap.utilization_percent,
                    core_clock_mhz: snap.core_clock_mhz,
                    temperature_c: snap.temperature_c,
                    hotspot_temp_c: None,
                    power_watts: snap.power_watts,
                    vram_used_mb: snap.vram_used_mb,
                    shared_memory_used_mb: None,
                    is_shared_package_power: false,
                },
            );
        }
    }

    // 2. Check AMD (`amdgpu`) / Intel (`i915`, `xe`) DRM sysfs + attached hwmon sensors
    if let Ok(entries) = fs::read_dir("/sys/class/drm") {
        let mut cards: Vec<_> = entries
            .filter_map(|e| e.ok())
            .filter(|e| {
                let n = e.file_name().to_string_lossy().to_string();
                n.starts_with("card") && !n.contains('-')
            })
            .map(|e| e.path())
            .collect();
        cards.sort();

        for card in cards {
            let dev = card.join("device");
            let busy = fs::read_to_string(dev.join("gpu_busy_percent"))
                .ok()
                .and_then(|s| s.trim().parse::<f64>().ok())
                .map(|v| v.clamp(0.0, 100.0));
            let vram_used = fs::read_to_string(dev.join("mem_info_vram_used"))
                .ok()
                .and_then(|s| s.trim().parse::<f64>().ok())
                .map(|b| b / (1024.0 * 1024.0));
            let vram_total = fs::read_to_string(dev.join("mem_info_vram_total"))
                .ok()
                .and_then(|s| s.trim().parse::<f64>().ok())
                .map(|b| b / (1024.0 * 1024.0));
            let gtt_used = fs::read_to_string(dev.join("mem_info_gtt_used"))
                .ok()
                .and_then(|s| s.trim().parse::<f64>().ok())
                .map(|b| b / (1024.0 * 1024.0));

            let mut core_clock_mhz = fs::read_to_string(dev.join("pp_dpm_sclk"))
                .ok()
                .and_then(|s| parse_pp_dpm_sclk_active_mhz(&s))
                .or_else(|| {
                    fs::read_to_string(card.join("gt_cur_freq_mhz"))
                        .ok()
                        .and_then(|s| s.trim().parse::<f64>().ok())
                        .filter(|&v| v > 0.0)
                });

            let mut temp_c: Option<f64> = None;
            let mut hotspot_c: Option<f64> = None;
            let mut power_w: Option<f64> = None;

            // Read card-local hwmon (edge/junction temps, power1_average/input, freq1_input)
            if let Ok(hwmons) = fs::read_dir(dev.join("hwmon")) {
                for hw in hwmons.filter_map(|e| e.ok()).map(|e| e.path()) {
                    for idx in 1..=6 {
                        if let Ok(raw) = fs::read_to_string(hw.join(format!("temp{idx}_input"))) {
                            if let Ok(mc) = raw.trim().parse::<f64>() {
                                let c = mc / 1000.0;
                                if (-20.0..=150.0).contains(&c) {
                                    let lbl = fs::read_to_string(hw.join(format!("temp{idx}_label")))
                                        .unwrap_or_default()
                                        .to_ascii_lowercase();
                                    if lbl.contains("junction") || lbl.contains("hotspot") {
                                        hotspot_c = Some(c);
                                    } else if temp_c.is_none() || lbl.contains("edge") {
                                        temp_c = Some(c);
                                    }
                                }
                            }
                        }
                    }
                    if power_w.is_none() {
                        let p = fs::read_to_string(hw.join("power1_average"))
                            .or_else(|_| fs::read_to_string(hw.join("power1_input")));
                        if let Ok(raw) = p {
                            if let Ok(uw) = raw.trim().parse::<f64>() {
                                let w = uw / 1_000_000.0;
                                if w > 0.0 && w <= 1000.0 {
                                    power_w = Some(w);
                                }
                            }
                        }
                    }
                    if core_clock_mhz.is_none() {
                        if let Ok(raw) = fs::read_to_string(hw.join("freq1_input")) {
                            if let Ok(hz) = raw.trim().parse::<f64>() {
                                if hz > 0.0 {
                                    core_clock_mhz = Some(hz / 1_000_000.0);
                                }
                            }
                        }
                    }
                }
            }

            if busy.is_some() || vram_total.is_some() || temp_c.is_some() || core_clock_mhz.is_some() {
                let vendor = fs::read_to_string(dev.join("vendor")).unwrap_or_default();
                let vendor_t = vendor.trim();
                let gpu_name = if vendor_t.eq_ignore_ascii_case("0x1002") {
                    "AMD Radeon GPU".to_string()
                } else if vendor_t.eq_ignore_ascii_case("0x8086") {
                    "Intel Graphics".to_string()
                } else if vendor_t.eq_ignore_ascii_case("0x10de") {
                    "NVIDIA GPU".to_string()
                } else {
                    "Linux DRM GPU".to_string()
                };

                let is_integrated = vendor_t.eq_ignore_ascii_case("0x8086")
                    || (vendor_t.eq_ignore_ascii_case("0x1002") && vram_total.unwrap_or(0.0) <= 1024.0);
                let is_shared_pkg = power_w.is_none()
                    && cpu_power_watts.map_or(false, |w| w > 0.0)
                    && is_integrated;

                return (
                    gpu_name,
                    vram_total,
                    WireGpuMetrics {
                        utilization_percent: busy,
                        core_clock_mhz,
                        temperature_c: temp_c,
                        hotspot_temp_c: hotspot_c,
                        power_watts: power_w,
                        vram_used_mb: vram_used,
                        shared_memory_used_mb: gtt_used,
                        is_shared_package_power: is_shared_pkg,
                    },
                );
            }
        }
    }

    (
        "GPU".to_string(),
        None,
        WireGpuMetrics {
            utilization_percent: None,
            core_clock_mhz: None,
            temperature_c: None,
            hotspot_temp_c: None,
            power_watts: None,
            vram_used_mb: None,
            shared_memory_used_mb: None,
            is_shared_package_power: false,
        },
    )
}

fn discover_block_drives() -> Vec<String> {
    let Ok(entries) = fs::read_dir("/sys/block") else {
        return Vec::new();
    };
    let mut names: Vec<String> = entries
        .filter_map(|e| e.ok())
        .map(|e| e.file_name().to_string_lossy().to_string())
        .filter(|n| {
            !n.starts_with("loop")
                && !n.starts_with("ram")
                && !n.starts_with("dm-")
                && !n.starts_with("zram")
                && !n.starts_with("sr")
        })
        .collect();
    names.sort();
    names
}

fn read_battery() -> BatteryTelemetry {
    let Ok(entries) = fs::read_dir("/sys/class/power_supply") else {
        return BatteryTelemetry {
            is_present: false,
            charge_percent: None,
            power_watts: None,
            is_charging: None,
            status_text: None,
        };
    };

    for entry in entries.filter_map(|e| e.ok()) {
        let dir = entry.path();
        let kind = fs::read_to_string(dir.join("type")).unwrap_or_default();
        if kind.trim() != "Battery" {
            continue;
        }
        let charge = fs::read_to_string(dir.join("capacity"))
            .ok()
            .and_then(|s| s.trim().parse::<f64>().ok());
        let status = fs::read_to_string(dir.join("status"))
            .ok()
            .map(|s| s.trim().to_string())
            .filter(|s| !s.is_empty());
        let power_watts = fs::read_to_string(dir.join("power_now"))
            .ok()
            .and_then(|s| s.trim().parse::<f64>().ok())
            .map(|uw| uw / 1_000_000.0)
            .or_else(|| {
                let cur_ua = fs::read_to_string(dir.join("current_now"))
                    .ok()?
                    .trim()
                    .parse::<f64>()
                    .ok()?;
                let volt_uv = fs::read_to_string(dir.join("voltage_now"))
                    .ok()?
                    .trim()
                    .parse::<f64>()
                    .ok()?;
                compute_battery_watts_from_micros(cur_ua, volt_uv)
            });
        let is_charging = status.as_deref().map(|s| s.eq_ignore_ascii_case("Charging"));
        return BatteryTelemetry {
            is_present: true,
            charge_percent: charge,
            power_watts,
            is_charging,
            status_text: status,
        };
    }

    BatteryTelemetry {
        is_present: false,
        charge_percent: None,
        power_watts: None,
        is_charging: None,
        status_text: None,
    }
}

fn read_uptime_seconds() -> f64 {
    fs::read_to_string("/proc/uptime")
        .ok()
        .and_then(|s| s.split_whitespace().next()?.parse::<f64>().ok())
        .unwrap_or(0.0)
}

fn read_process_and_thread_counts() -> (i32, i32) {
    let Ok(entries) = fs::read_dir("/proc") else {
        return (0, 0);
    };
    let mut procs = 0i32;
    let mut threads = 0i32;
    for entry in entries.filter_map(|e| e.ok()) {
        let name = entry.file_name();
        let Some(s) = name.to_str() else { continue };
        if !s.chars().all(|c| c.is_ascii_digit()) {
            continue;
        }
        procs += 1;
        if let Ok(stat) = fs::read_to_string(entry.path().join("stat")) {
            if let Some(rparen) = stat.rfind(')') {
                let fields: Vec<&str> = stat[rparen + 1..].split_whitespace().collect();
                if let Some(t) = fields.get(17).and_then(|v| v.parse::<i32>().ok()) {
                    threads += t.max(1);
                    continue;
                }
            }
        }
        threads += 1;
    }
    (procs, threads)
}

fn read_os_pretty_name() -> String {
    if let Ok(raw) = fs::read_to_string("/etc/os-release") {
        for line in raw.lines() {
            if let Some(rest) = line.strip_prefix("PRETTY_NAME=") {
                return rest.trim().trim_matches('"').to_string();
            }
        }
    }
    "Linux".to_string()
}

fn is_root() -> bool {
    fs::read_to_string("/proc/self/status")
        .ok()
        .and_then(|s| {
            s.lines()
                .find(|l| l.starts_with("Uid:"))
                .and_then(|l| l.split_whitespace().nth(2))
                .map(|euid| euid == "0")
        })
        .unwrap_or(false)
}
