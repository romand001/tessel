use crate::nvml::NvmlHandle;
use crate::protocol::ProcessMetricsSnapshot;
use std::collections::HashMap;
use std::ffi::{c_int, c_long};
use std::fs;
use std::sync::Arc;
use std::time::{Instant, SystemTime, UNIX_EPOCH};

const SC_CLK_TCK: c_int = 2;
const SC_PAGESIZE: c_int = 30;

extern "C" {
    fn sysconf(name: c_int) -> c_long;
}

/// Queries the running Linux kernel's `sysconf(_SC_CLK_TCK)` and `sysconf(_SC_PAGESIZE)` dynamically
/// (critical on ARM64 16KB/64KB page kernels), falling back to `(100.0, 4096)` safely.
pub fn query_linux_system_units() -> (f64, i64) {
    let clk_tck = unsafe { sysconf(SC_CLK_TCK) };
    let page_size = unsafe { sysconf(SC_PAGESIZE) };
    let ticks = if clk_tck > 0 { clk_tck as f64 } else { 100.0 };
    let pages = if page_size > 0 { page_size as i64 } else { 4096 };
    (ticks, pages)
}

#[derive(Debug, Clone, Copy)]
struct PrevProcSample {
    start_time_ticks: u64,
    cpu_ticks: u64,
    io_bytes: u64,
    sampled_at: Instant,
}

/// Demand-driven read-only Linux `/proc` process collector guarding `(pid, start_time_ticks)` against PID reuse.
#[derive(Debug, Default)]
pub struct LinuxProcessCollector {
    prev: HashMap<i32, PrevProcSample>,
    clk_tck: f64,
    page_size: i64,
    num_cpus: f64,
    nvml: Option<Arc<NvmlHandle>>,
}

impl LinuxProcessCollector {
    pub fn new() -> Self {
        Self::with_nvml(None)
    }

    pub fn with_nvml(nvml: Option<Arc<NvmlHandle>>) -> Self {
        let num_cpus = std::thread::available_parallelism()
            .map(|n| n.get() as f64)
            .unwrap_or(1.0);
        let (clk_tck, page_size) = query_linux_system_units();
        Self {
            prev: HashMap::new(),
            clk_tck,
            page_size,
            num_cpus,
            nvml,
        }
    }

    pub fn sample_all(&mut self) -> Vec<ProcessMetricsSnapshot> {
        let uptime_sec = read_uptime();
        let boot_unix_ms = current_unix_ms() - (uptime_sec * 1000.0) as i64;
        let now = Instant::now();
        let gpu_by_pid = self
            .nvml
            .as_ref()
            .map(|n| n.sample_process_utilization())
            .unwrap_or_default();

        let Ok(entries) = fs::read_dir("/proc") else {
            return Vec::new();
        };

        let mut results = Vec::new();
        let mut next_prev = HashMap::new();

        for entry in entries.filter_map(|e| e.ok()) {
            let name = entry.file_name();
            let Some(pid_str) = name.to_str() else {
                continue;
            };
            let Ok(pid) = pid_str.parse::<i32>() else {
                continue;
            };

            if let Some((snap, sample)) =
                self.read_proc(pid, uptime_sec, boot_unix_ms, now, gpu_by_pid.get(&pid).copied())
            {
                next_prev.insert(pid, sample);
                results.push(snap);
            }
        }

        self.prev = next_prev;
        results
    }

    pub fn sample_single(
        &mut self,
        pid: i32,
        last_known: Option<&ProcessMetricsSnapshot>,
    ) -> Option<ProcessMetricsSnapshot> {
        let uptime_sec = read_uptime();
        let boot_unix_ms = current_unix_ms() - (uptime_sec * 1000.0) as i64;
        let now = Instant::now();
        let gpu_pct = self
            .nvml
            .as_ref()
            .and_then(|n| n.sample_process_utilization().get(&pid).copied());

        if let Some((snap, sample)) = self.read_proc(pid, uptime_sec, boot_unix_ms, now, gpu_pct) {
            // Detect PID reuse via create_time_unix_ms mismatch (>2s drift)
            if let (Some(prev_known), Some(prev_ct), Some(cur_ct)) = (
                last_known,
                last_known.and_then(|k| k.create_time_unix_ms),
                snap.create_time_unix_ms,
            ) {
                if (cur_ct - prev_ct).abs() > 2000 {
                    let mut exited = prev_known.clone();
                    exited.is_exited = true;
                    return Some(exited);
                }
            }
            self.prev.insert(pid, sample);
            return Some(snap);
        }

        last_known.map(|k| {
            let mut exited = k.clone();
            exited.is_exited = true;
            exited
        })
    }

    fn read_proc(
        &self,
        pid: i32,
        uptime_sec: f64,
        boot_unix_ms: i64,
        now: Instant,
        gpu_percent: Option<f64>,
    ) -> Option<(ProcessMetricsSnapshot, PrevProcSample)> {
        let stat_raw = fs::read_to_string(format!("/proc/{pid}/stat")).ok()?;
        let lparen = stat_raw.find('(')?;
        let rparen = stat_raw.rfind(')')?;
        if rparen <= lparen {
            return None;
        }

        let name = stat_raw[lparen + 1..rparen].to_string();
        let fields: Vec<&str> = stat_raw[rparen + 1..].split_whitespace().collect();
        if fields.len() < 22 {
            return None;
        }

        let ppid = fields[1].parse::<i32>().ok();
        let utime = fields[11].parse::<u64>().unwrap_or(0);
        let stime = fields[12].parse::<u64>().unwrap_or(0);
        let num_threads = fields[17].parse::<i32>().unwrap_or(1).max(1);
        let start_ticks = fields[19].parse::<u64>().unwrap_or(0);
        let rss_pages = fields[21].parse::<i64>().unwrap_or(0).max(0);

        let working_set_bytes = rss_pages.saturating_mul(self.page_size);
        let private_bytes = read_private_rss_bytes(pid).unwrap_or(working_set_bytes);
        let io_bytes = read_io_total_bytes(pid).unwrap_or(0);
        let handle_count = fs::read_dir(format!("/proc/{pid}/fd"))
            .map(|rd| rd.count() as i32)
            .unwrap_or(0);

        let total_cpu_ticks = utime.saturating_add(stime);
        let (cpu_pct, disk_bps) = match self.prev.get(&pid) {
            Some(prev) if prev.start_time_ticks == start_ticks => {
                let dt = now.duration_since(prev.sampled_at).as_secs_f64().max(0.05);
                let cpu_sec =
                    total_cpu_ticks.saturating_sub(prev.cpu_ticks) as f64 / self.clk_tck;
                let cpu = ((cpu_sec / (dt * self.num_cpus)) * 100.0).clamp(0.0, 100.0);
                let disk = io_bytes.saturating_sub(prev.io_bytes) as f64 / dt;
                (cpu, disk)
            }
            _ => (0.0, 0.0),
        };

        let start_sec = start_ticks as f64 / self.clk_tck;
        let proc_uptime = (uptime_sec - start_sec).max(0.0);
        let create_time_unix_ms = boot_unix_ms + (start_sec * 1000.0) as i64;

        let snap = ProcessMetricsSnapshot {
            pid,
            parent_pid: ppid,
            name,
            cpu_percent: cpu_pct,
            working_set_bytes,
            private_bytes,
            disk_bytes_per_sec: disk_bps,
            gpu_percent,
            thread_count: num_threads,
            handle_count,
            uptime_seconds: Some(proc_uptime),
            is_exited: false,
            create_time_unix_ms: Some(create_time_unix_ms),
        };

        let sample = PrevProcSample {
            start_time_ticks: start_ticks,
            cpu_ticks: total_cpu_ticks,
            io_bytes,
            sampled_at: now,
        };

        Some((snap, sample))
    }
}

fn read_private_rss_bytes(pid: i32) -> Option<i64> {
    let raw = fs::read_to_string(format!("/proc/{pid}/status")).ok()?;
    for line in raw.lines() {
        if let Some(rest) = line.strip_prefix("RssAnon:") {
            let kb = rest.split_whitespace().next()?.parse::<i64>().ok()?;
            return Some(kb.saturating_mul(1024));
        }
    }
    None
}

fn read_io_total_bytes(pid: i32) -> Option<u64> {
    let raw = fs::read_to_string(format!("/proc/{pid}/io")).ok()?;
    let mut r = 0u64;
    let mut w = 0u64;
    for line in raw.lines() {
        if let Some(rest) = line.strip_prefix("read_bytes:") {
            r = rest.trim().parse().unwrap_or(0);
        } else if let Some(rest) = line.strip_prefix("write_bytes:") {
            w = rest.trim().parse().unwrap_or(0);
        }
    }
    Some(r.saturating_add(w))
}

fn read_uptime() -> f64 {
    fs::read_to_string("/proc/uptime")
        .ok()
        .and_then(|s| s.split_whitespace().next()?.parse::<f64>().ok())
        .unwrap_or(0.0)
}

pub fn current_unix_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}
