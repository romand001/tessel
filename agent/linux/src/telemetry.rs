use crate::protocol::*;
use std::collections::{BTreeMap, HashMap};
use std::fs;
use std::path::Path;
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
    prev_rapl_uj: Option<u64>,
    prev_sample_time: Option<Instant>,
}

impl Default for LinuxTelemetryCollector {
    fn default() -> Self {
        Self::new()
    }
}

impl LinuxTelemetryCollector {
    pub fn new() -> Self {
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
            prev_rapl_uj: None,
            prev_sample_time: None,
        }
    }

    pub fn build_manifest(
        &mut self,
        agent_id: &str,
        hostname: &str,
        agent_version: &str,
    ) -> ServerManifestMessage {
        let (mem_total_gb, _) = read_memory_metrics();
        let (gpu_name, gpu_vram_total_mb, _) = read_gpu_metrics();
        let drive_names = discover_block_drives();
        let (_, fan_names, _) = read_hwmon_sensors();
        let battery = read_battery();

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
            fan_names,
            npu_name: None,
            has_battery: battery.is_present,
            is_elevated: is_root(),
            has_hardware_sensors: Path::new("/sys/class/hwmon").exists(),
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

        let (temps, _fan_names, fan_rpms) = read_hwmon_sensors();
        let cpu_pkg_temp = temps
            .iter()
            .find(|t| t.source == "CPU")
            .map(|t| t.temperature_c);
        let cpu_power_watts = self.sample_rapl_watts(dt_sec);

        let logical_thread_metrics: Vec<WireCoreMetrics> = (0..self.logical_thread_count)
            .map(|i| WireCoreMetrics {
                load_percent: logical_loads.get(i).copied().unwrap_or(total_cpu_pct),
                clock_mhz: per_cpu_clocks.get(i).copied().flatten(),
                temperature_c: None,
                power_watts: None,
            })
            .collect();

        let physical_core_metrics: Vec<WireCoreMetrics> = self
            .physical_core_groups
            .iter()
            .map(|threads| {
                if threads.is_empty() {
                    return WireCoreMetrics {
                        load_percent: total_cpu_pct,
                        clock_mhz: avg_clock,
                        temperature_c: None,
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
                    temperature_c: None,
                    power_watts: None,
                }
            })
            .collect();

        let (_, _, gpu) = read_gpu_metrics();
        let (_, memory) = read_memory_metrics();
        let battery = read_battery();
        let storage = self.sample_storage(dt_sec, &temps);
        let network = self.sample_network(dt_sec);

        let total_sys_watts = match (cpu_power_watts, gpu.power_watts) {
            (Some(c), Some(g)) => Some(c + g),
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
            temperatures: temps,
            power: WirePowerMetrics {
                cpu_power_watts,
                gpu_power_watts: gpu.power_watts,
                total_system_watts: total_sys_watts,
                fan_rpms,
                battery,
            },
            storage,
            network,
            npu: WireNpuMetrics {
                is_available: false,
                utilization_percent: None,
            },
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

    fn sample_rapl_watts(&mut self, dt_sec: f64) -> Option<f64> {
        let raw = fs::read_to_string("/sys/class/powercap/intel-rapl:0/energy_uj").ok()?;
        let cur_uj: u64 = raw.trim().parse().ok()?;
        let prev = self.prev_rapl_uj.replace(cur_uj)?;
        if cur_uj >= prev {
            let delta_j = (cur_uj - prev) as f64 / 1_000_000.0;
            Some((delta_j / dt_sec).clamp(0.0, 1000.0))
        } else {
            None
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

fn read_hwmon_sensors() -> (Vec<TemperatureReading>, Vec<String>, Vec<f64>) {
    let mut temps = Vec::new();
    let mut fan_names = Vec::new();
    let mut fan_rpms = Vec::new();

    let Ok(entries) = fs::read_dir("/sys/class/hwmon") else {
        return (temps, fan_names, fan_rpms);
    };

    let mut dirs: Vec<_> = entries.filter_map(|e| e.ok()).map(|e| e.path()).collect();
    dirs.sort();

    for dir in dirs {
        let chip = fs::read_to_string(dir.join("name"))
            .unwrap_or_default()
            .trim()
            .to_string();
        let source = match chip.as_str() {
            "coretemp" | "k10temp" | "zenpower" | "cpu_thermal" => "CPU",
            "amdgpu" | "nouveau" | "i915" | "xe" => "GPU",
            "nvme" | "drivetemp" => "Storage",
            _ => "System",
        };

        for idx in 1..=16 {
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
                        temps.push(TemperatureReading {
                            source: source.to_string(),
                            label,
                            temperature_c: c,
                        });
                    }
                }
            }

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

    (temps, fan_names, fan_rpms)
}

fn read_gpu_metrics() -> (String, Option<f64>, WireGpuMetrics) {
    // Check AMD / Intel DRM sysfs cards first (zero external processes)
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
                .and_then(|s| s.trim().parse::<f64>().ok());
            let vram_used = fs::read_to_string(dev.join("mem_info_vram_used"))
                .ok()
                .and_then(|s| s.trim().parse::<f64>().ok())
                .map(|b| b / (1024.0 * 1024.0));
            let vram_total = fs::read_to_string(dev.join("mem_info_vram_total"))
                .ok()
                .and_then(|s| s.trim().parse::<f64>().ok())
                .map(|b| b / (1024.0 * 1024.0));

            if busy.is_some() || vram_total.is_some() {
                let vendor = fs::read_to_string(dev.join("vendor")).unwrap_or_default();
                let gpu_name = if vendor.trim().eq_ignore_ascii_case("0x1002") {
                    "AMD Radeon GPU".to_string()
                } else if vendor.trim().eq_ignore_ascii_case("0x8086") {
                    "Intel Graphics".to_string()
                } else {
                    "Linux DRM GPU".to_string()
                };
                return (
                    gpu_name,
                    vram_total,
                    WireGpuMetrics {
                        utilization_percent: busy,
                        core_clock_mhz: None,
                        temperature_c: None,
                        hotspot_temp_c: None,
                        power_watts: None,
                        vram_used_mb: vram_used,
                        shared_memory_used_mb: None,
                        is_shared_package_power: false,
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
            .map(|uw| uw / 1_000_000.0);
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
