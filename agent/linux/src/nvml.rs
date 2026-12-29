//! Zero-dependency runtime `dlopen` bindings for NVIDIA NVML (`libnvidia-ml.so.1`).
//! Degrades cleanly to `None` on hosts without an NVIDIA driver or library installed.

use std::collections::HashMap;
use std::ffi::{c_char, c_int, c_uint, c_ulonglong, c_void, CStr};
use std::sync::Mutex;

const RTLD_LAZY: c_int = 1;
const NVML_SUCCESS: c_int = 0;
const NVML_CLOCK_GRAPHICS: c_uint = 0;
const NVML_TEMPERATURE_GPU: c_uint = 0;

#[repr(C)]
#[derive(Default, Clone, Copy)]
struct NvmlUtilization {
    gpu: c_uint,
    memory: c_uint,
}

#[repr(C)]
#[derive(Default, Clone, Copy)]
struct NvmlMemory {
    total: c_ulonglong,
    free: c_ulonglong,
    used: c_ulonglong,
}

#[repr(C)]
#[derive(Default, Clone, Copy)]
struct NvmlProcessUtilizationSample {
    pid: c_uint,
    time_stamp: c_ulonglong,
    sm_util: c_uint,
    mem_util: c_uint,
    enc_util: c_uint,
    dec_util: c_uint,
}

extern "C" {
    fn dlopen(filename: *const c_char, flag: c_int) -> *mut c_void;
    fn dlsym(handle: *mut c_void, symbol: *const c_char) -> *mut c_void;
    fn dlclose(handle: *mut c_void) -> c_int;
}

type FnInit = unsafe extern "C" fn() -> c_int;
type FnShutdown = unsafe extern "C" fn() -> c_int;
type FnDeviceGetCount = unsafe extern "C" fn(*mut c_uint) -> c_int;
type FnDeviceGetHandleByIndex = unsafe extern "C" fn(c_uint, *mut *mut c_void) -> c_int;
type FnDeviceGetName = unsafe extern "C" fn(*mut c_void, *mut c_char, c_uint) -> c_int;
type FnDeviceGetUtilizationRates = unsafe extern "C" fn(*mut c_void, *mut NvmlUtilization) -> c_int;
type FnDeviceGetMemoryInfo = unsafe extern "C" fn(*mut c_void, *mut NvmlMemory) -> c_int;
type FnDeviceGetClockInfo = unsafe extern "C" fn(*mut c_void, c_uint, *mut c_uint) -> c_int;
type FnDeviceGetTemperature = unsafe extern "C" fn(*mut c_void, c_uint, *mut c_uint) -> c_int;
type FnDeviceGetPowerUsage = unsafe extern "C" fn(*mut c_void, *mut c_uint) -> c_int;
type FnDeviceGetProcessUtilization = unsafe extern "C" fn(
    *mut c_void,
    *mut NvmlProcessUtilizationSample,
    *mut c_uint,
    c_ulonglong,
) -> c_int;

#[derive(Debug, Clone)]
pub struct NvmlGpuSnapshot {
    pub name: String,
    pub utilization_percent: Option<f64>,
    pub core_clock_mhz: Option<f64>,
    pub temperature_c: Option<f64>,
    pub power_watts: Option<f64>,
    pub vram_used_mb: Option<f64>,
    pub vram_total_mb: Option<f64>,
}

struct NvmlInner {
    handle: *mut c_void,
    device: *mut c_void,
    device_name: String,
    shutdown: Option<FnShutdown>,
    get_util: Option<FnDeviceGetUtilizationRates>,
    get_mem: Option<FnDeviceGetMemoryInfo>,
    get_clock: Option<FnDeviceGetClockInfo>,
    get_temp: Option<FnDeviceGetTemperature>,
    get_power: Option<FnDeviceGetPowerUsage>,
    get_proc_util: Option<FnDeviceGetProcessUtilization>,
    last_proc_ts: u64,
}

// Raw NVML pointers are guarded exclusively behind `Mutex<NvmlInner>`
unsafe impl Send for NvmlInner {}

impl Drop for NvmlInner {
    fn drop(&mut self) {
        unsafe {
            if let Some(shutdown) = self.shutdown {
                let _ = shutdown();
            }
            if !self.handle.is_null() {
                let _ = dlclose(self.handle);
            }
        }
    }
}

/// Thread-safe runtime handle to NVIDIA NVML (`libnvidia-ml.so.1`).
pub struct NvmlHandle {
    inner: Mutex<NvmlInner>,
}

impl std::fmt::Debug for NvmlHandle {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("NvmlHandle").finish_non_exhaustive()
    }
}

impl NvmlHandle {
    /// Attempts to `dlopen` `libnvidia-ml.so.1` and bind GPU index 0; returns `None` if absent.
    pub fn try_load() -> Option<Self> {
        unsafe {
            let candidates = [
                b"libnvidia-ml.so.1\0".as_slice(),
                b"libnvidia-ml.so\0".as_slice(),
            ];
            let mut handle: *mut c_void = std::ptr::null_mut();
            for lib in candidates {
                handle = dlopen(lib.as_ptr() as *const c_char, RTLD_LAZY);
                if !handle.is_null() {
                    break;
                }
            }
            if handle.is_null() {
                return None;
            }

            let init_sym = load_sym::<FnInit>(handle, b"nvmlInit_v2\0")
                .or_else(|| load_sym::<FnInit>(handle, b"nvmlInit\0"));
            let shutdown = load_sym::<FnShutdown>(handle, b"nvmlShutdown\0");
            let get_count = load_sym::<FnDeviceGetCount>(handle, b"nvmlDeviceGetCount_v2\0")
                .or_else(|| load_sym::<FnDeviceGetCount>(handle, b"nvmlDeviceGetCount\0"));
            let get_dev = load_sym::<FnDeviceGetHandleByIndex>(handle, b"nvmlDeviceGetHandleByIndex_v2\0")
                .or_else(|| load_sym::<FnDeviceGetHandleByIndex>(handle, b"nvmlDeviceGetHandleByIndex\0"));

            let (Some(init_fn), Some(count_fn), Some(dev_fn)) = (init_sym, get_count, get_dev) else {
                let _ = dlclose(handle);
                return None;
            };

            if init_fn() != NVML_SUCCESS {
                let _ = dlclose(handle);
                return None;
            }

            let mut count: c_uint = 0;
            if count_fn(&mut count) != NVML_SUCCESS || count == 0 {
                if let Some(s) = shutdown {
                    let _ = s();
                }
                let _ = dlclose(handle);
                return None;
            }

            let mut device: *mut c_void = std::ptr::null_mut();
            if dev_fn(0, &mut device) != NVML_SUCCESS || device.is_null() {
                if let Some(s) = shutdown {
                    let _ = s();
                }
                let _ = dlclose(handle);
                return None;
            }

            let mut name_buf = [0 as c_char; 96];
            let device_name = load_sym::<FnDeviceGetName>(handle, b"nvmlDeviceGetName\0")
                .and_then(|f| {
                    if f(device, name_buf.as_mut_ptr(), name_buf.len() as c_uint) == NVML_SUCCESS {
                        CStr::from_ptr(name_buf.as_ptr())
                            .to_str()
                            .ok()
                            .map(|s| s.trim().to_string())
                            .filter(|s| !s.is_empty())
                    } else {
                        None
                    }
                })
                .unwrap_or_else(|| "NVIDIA GPU".to_string());

            Some(Self {
                inner: Mutex::new(NvmlInner {
                    handle,
                    device,
                    device_name,
                    shutdown,
                    get_util: load_sym(handle, b"nvmlDeviceGetUtilizationRates\0"),
                    get_mem: load_sym(handle, b"nvmlDeviceGetMemoryInfo\0"),
                    get_clock: load_sym(handle, b"nvmlDeviceGetClockInfo\0"),
                    get_temp: load_sym(handle, b"nvmlDeviceGetTemperature\0"),
                    get_power: load_sym(handle, b"nvmlDeviceGetPowerUsage\0"),
                    get_proc_util: load_sym(handle, b"nvmlDeviceGetProcessUtilization\0"),
                    last_proc_ts: 0,
                }),
            })
        }
    }

    pub fn sample_gpu(&self) -> Option<NvmlGpuSnapshot> {
        let guard = self.inner.lock().ok()?;
        unsafe {
            let mut util_pct = None;
            if let Some(f) = guard.get_util {
                let mut u = NvmlUtilization::default();
                if f(guard.device, &mut u) == NVML_SUCCESS {
                    util_pct = Some((u.gpu as f64).clamp(0.0, 100.0));
                }
            }

            let mut vram_used_mb = None;
            let mut vram_total_mb = None;
            if let Some(f) = guard.get_mem {
                let mut m = NvmlMemory::default();
                if f(guard.device, &mut m) == NVML_SUCCESS && m.total > 0 {
                    vram_used_mb = Some(m.used as f64 / (1024.0 * 1024.0));
                    vram_total_mb = Some(m.total as f64 / (1024.0 * 1024.0));
                }
            }

            let mut core_clock_mhz = None;
            if let Some(f) = guard.get_clock {
                let mut mhz: c_uint = 0;
                if f(guard.device, NVML_CLOCK_GRAPHICS, &mut mhz) == NVML_SUCCESS && mhz > 0 {
                    core_clock_mhz = Some(mhz as f64);
                }
            }

            let mut temperature_c = None;
            if let Some(f) = guard.get_temp {
                let mut temp: c_uint = 0;
                if f(guard.device, NVML_TEMPERATURE_GPU, &mut temp) == NVML_SUCCESS && temp > 0 && temp < 150 {
                    temperature_c = Some(temp as f64);
                }
            }

            let mut power_watts = None;
            if let Some(f) = guard.get_power {
                let mut mw: c_uint = 0;
                if f(guard.device, &mut mw) == NVML_SUCCESS && mw > 0 {
                    power_watts = Some(mw as f64 / 1000.0);
                }
            }

            Some(NvmlGpuSnapshot {
                name: guard.device_name.clone(),
                utilization_percent: util_pct,
                core_clock_mhz,
                temperature_c,
                power_watts,
                vram_used_mb,
                vram_total_mb,
            })
        }
    }

    /// Samples per-PID NVIDIA GPU utilization percentages (`0..=100`).
    pub fn sample_process_utilization(&self) -> HashMap<i32, f64> {
        let mut out = HashMap::new();
        let Ok(mut guard) = self.inner.lock() else {
            return out;
        };
        let Some(f) = guard.get_proc_util else {
            return out;
        };

        let mut samples = vec![NvmlProcessUtilizationSample::default(); 256];
        let mut count: c_uint = samples.len() as c_uint;
        let rc = unsafe { f(guard.device, samples.as_mut_ptr(), &mut count, guard.last_proc_ts) };
        if rc != NVML_SUCCESS {
            return out;
        }

        let mut max_ts = guard.last_proc_ts;
        for sample in samples.iter().take((count as usize).min(samples.len())) {
            if sample.time_stamp > max_ts {
                max_ts = sample.time_stamp;
            }
            let pct = (sample.sm_util as f64).clamp(0.0, 100.0);
            let entry = out.entry(sample.pid as i32).or_insert(0.0);
            *entry = (*entry + pct).clamp(0.0, 100.0);
        }
        guard.last_proc_ts = max_ts;
        out
    }
}

unsafe fn load_sym<T: Copy>(handle: *mut c_void, name: &[u8]) -> Option<T> {
    let ptr = dlsym(handle, name.as_ptr() as *const c_char);
    if ptr.is_null() {
        None
    } else {
        Some(std::mem::transmute_copy(&ptr))
    }
}
