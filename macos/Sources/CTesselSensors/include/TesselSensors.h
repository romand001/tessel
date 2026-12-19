#ifndef TESSEL_SENSORS_H
#define TESSEL_SENSORS_H

#include <stdbool.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define TESSEL_MAX_CORES 256
#define TESSEL_MAX_DRIVES 32
#define TESSEL_MAX_NET_IFACES 64
#define TESSEL_MAX_FANS 16
#define TESSEL_MAX_TEMPS 64

typedef struct {
    uint64_t user;
    uint64_t system;
    uint64_t idle;
    uint64_t nice;
} tessel_cpu_core_ticks;

typedef struct {
    char brand_name[128];
    int32_t physical_cores;
    int32_t logical_cores;
    int32_t perf_cores;
    int32_t efficiency_cores;
    double nominal_freq_mhz;
    bool has_nominal_freq;
} tessel_cpu_topology;

typedef struct {
    uint64_t total_bytes;
    uint64_t used_bytes;
    uint64_t available_bytes;
    uint64_t cached_bytes;
    uint64_t swap_used_bytes;
    uint64_t swap_total_bytes;
    double uptime_seconds;
    bool valid;
} tessel_memory_stats;

typedef struct {
    char name[128];
    bool has_utilization;
    double utilization_percent;
    bool has_in_use_mem;
    uint64_t in_use_system_bytes;
    bool has_alloc_mem;
    uint64_t alloc_system_bytes;
    bool has_vram_total;
    uint64_t vram_total_bytes;
} tessel_gpu_stats;

typedef struct {
    char name[128];
    uint64_t bytes_read;
    uint64_t bytes_written;
    uint64_t read_time_ns;
    uint64_t write_time_ns;
} tessel_storage_drive_raw;

typedef struct {
    char name[64];
    uint64_t rx_bytes;
    uint64_t tx_bytes;
    uint64_t baudrate_bps;
    bool is_up;
    bool is_running;
    bool is_loopback;
} tessel_net_iface_raw;

typedef struct {
    bool is_present;
    bool has_charge;
    double charge_percent;
    bool has_power_watts;
    double power_watts;
    bool has_is_charging;
    bool is_charging;
    char status_text[64];
} tessel_battery_stats;

typedef struct {
    char name[64];
    double rpm;
} tessel_fan_raw;

typedef struct {
    char source[32];
    char label[64];
    double temp_c;
} tessel_temp_raw;

typedef struct {
    tessel_fan_raw fans[TESSEL_MAX_FANS];
    int32_t fan_count;
    bool has_system_watts;
    double system_watts;
    bool has_cpu_temp;
    double cpu_temp_c;
    bool has_gpu_temp;
    double gpu_temp_c;
} tessel_smc_stats;

typedef struct {
    bool available;
    bool has_cpu_watts;
    double cpu_watts;
    bool has_gpu_watts;
    double gpu_watts;
    bool has_ane_watts;
    double ane_watts;
    bool has_dram_watts;
    double dram_watts;
} tessel_ioreport_sample;

typedef struct {
    int32_t pid;
    int32_t parent_pid;
    bool has_parent_pid;
    char name[256];
    uint64_t cpu_time_ns;
    int64_t resident_bytes;
    int64_t phys_footprint_bytes;
    uint64_t disk_io_bytes;
    uint64_t gpu_time_ns;
    bool has_gpu_time;
    int32_t thread_count;
    int32_t fd_count;
    double create_time_epoch_sec;
    bool has_create_time;
    bool has_detailed_metrics;
} tessel_proc_raw;

typedef struct tessel_ioreport_ctx tessel_ioreport_ctx;

// CPU & Memory
void tessel_read_cpu_topology(tessel_cpu_topology *out_topo);
int32_t tessel_read_cpu_ticks(tessel_cpu_core_ticks *out_ticks, int32_t max_cores);
void tessel_read_memory_stats(tessel_memory_stats *out_mem);

// GPU, Storage, Network, Battery
void tessel_read_gpu_stats(tessel_gpu_stats *out_gpu);
int32_t tessel_read_storage_stats(tessel_storage_drive_raw *out_drives, int32_t max_drives);
int32_t tessel_read_network_stats(tessel_net_iface_raw *out_ifaces, int32_t max_ifaces);
void tessel_read_battery_stats(tessel_battery_stats *out_battery);

// SMC, HID Temperatures, and Runtime-Resolved IOReport (Apple Silicon)
void tessel_read_smc_stats(tessel_smc_stats *out_smc);
int32_t tessel_read_hid_temperatures(tessel_temp_raw *out_temps, int32_t max_temps);
tessel_ioreport_ctx *tessel_ioreport_create(void);
void tessel_ioreport_destroy(tessel_ioreport_ctx *ctx);
void tessel_ioreport_sample_delta(tessel_ioreport_ctx *ctx, tessel_ioreport_sample *out_sample);

// Processes (libproc + IOAccelerator AppUsage)
int32_t tessel_list_pids(int32_t *out_pids, int32_t max_pids);
bool tessel_read_process(int32_t pid, tessel_proc_raw *out_proc);
int32_t tessel_read_gpu_usage_by_pid(int32_t *out_pids, uint64_t *out_gpu_time_ns, int32_t max_entries);

#ifdef __cplusplus
}
#endif

#endif // TESSEL_SENSORS_H
