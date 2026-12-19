#import "TesselSensors.h"

#import <CoreFoundation/CoreFoundation.h>
#import <Foundation/Foundation.h>
#import <IOKit/IOKitLib.h>
#import <IOKit/ps/IOPSKeys.h>
#import <IOKit/ps/IOPowerSources.h>
#import <IOKit/storage/IOBlockStorageDriver.h>
#import <dlfcn.h>
#import <ifaddrs.h>
#import <libproc.h>
#import <mach/mach.h>
#import <mach/mach_host.h>
#import <mach/mach_time.h>
#import <mach/processor_info.h>
#import <net/if.h>
#import <net/if_dl.h>
#import <stdio.h>
#import <stdlib.h>
#import <string.h>
#import <sys/proc_info.h>
#import <sys/resource.h>
#import <sys/sysctl.h>
#import <sys/time.h>
#import <unistd.h>

// MARK: - Helpers

static void copy_cstr(char *dst, size_t dst_size, const char *src) {
    if (!dst || dst_size == 0) return;
    if (!src) {
        dst[0] = '\0';
        return;
    }
    strlcpy(dst, src, dst_size);
}

static bool read_sysctl_int32(const char *name, int32_t *out_val) {
    int32_t val = 0;
    size_t sz = sizeof(val);
    if (sysctlbyname(name, &val, &sz, NULL, 0) == 0) {
        *out_val = val;
        return true;
    }
    return false;
}

static bool read_sysctl_uint64(const char *name, uint64_t *out_val) {
    uint64_t val = 0;
    size_t sz = sizeof(val);
    if (sysctlbyname(name, &val, &sz, NULL, 0) == 0) {
        *out_val = val;
        return true;
    }
    return false;
}

static double mach_ticks_to_ns_factor(void) {
    static double factor = 0.0;
    if (factor == 0.0) {
        mach_timebase_info_data_t info;
        if (mach_timebase_info(&info) == KERN_SUCCESS && info.denom > 0) {
            factor = (double)info.numer / (double)info.denom;
        } else {
            factor = 1.0;
        }
    }
    return factor;
}

// MARK: - CPU Topology & Ticks

void tessel_read_cpu_topology(tessel_cpu_topology *out_topo) {
    if (!out_topo) return;
    memset(out_topo, 0, sizeof(*out_topo));

    char brand[128] = {0};
    size_t brand_sz = sizeof(brand) - 1;
    if (sysctlbyname("machdep.cpu.brand_string", brand, &brand_sz, NULL, 0) == 0 && brand[0] != '\0') {
        copy_cstr(out_topo->brand_name, sizeof(out_topo->brand_name), brand);
    } else {
        copy_cstr(out_topo->brand_name, sizeof(out_topo->brand_name), "Apple Silicon CPU");
    }

    int32_t phys = 0, logical = 0, perf = 0, eff = 0;
    if (read_sysctl_int32("hw.physicalcpu", &phys) && phys > 0) {
        out_topo->physical_cores = phys;
    }
    if (read_sysctl_int32("hw.logicalcpu", &logical) && logical > 0) {
        out_topo->logical_cores = logical;
    }
    if (out_topo->physical_cores <= 0) {
        out_topo->physical_cores = out_topo->logical_cores > 0 ? out_topo->logical_cores : 1;
    }
    if (out_topo->logical_cores <= 0) {
        out_topo->logical_cores = out_topo->physical_cores;
    }

    if (read_sysctl_int32("hw.perflevel0.physicalcpu", &perf) && perf > 0) {
        out_topo->perf_cores = perf;
    }
    if (read_sysctl_int32("hw.perflevel1.physicalcpu", &eff) && eff > 0) {
        out_topo->efficiency_cores = eff;
    }

    uint64_t freq_hz = 0;
    if (read_sysctl_uint64("hw.cpufrequency", &freq_hz) && freq_hz > 0) {
        out_topo->nominal_freq_mhz = (double)freq_hz / 1e6;
        out_topo->has_nominal_freq = true;
    }
}

int32_t tessel_read_cpu_ticks(tessel_cpu_core_ticks *out_ticks, int32_t max_cores) {
    if (!out_ticks || max_cores <= 0) return 0;

    natural_t cpu_count = 0;
    processor_info_array_t cpu_info = NULL;
    mach_msg_type_number_t info_count = 0;

    kern_return_t kr = host_processor_info(
        mach_host_self(),
        PROCESSOR_CPU_LOAD_INFO,
        &cpu_count,
        &cpu_info,
        &info_count
    );
    if (kr != KERN_SUCCESS || cpu_info == NULL) {
        return 0;
    }

    int32_t count = (int32_t)cpu_count;
    if (count > max_cores) count = max_cores;

    for (int32_t i = 0; i < count; i++) {
        integer_t *slot = &cpu_info[i * CPU_STATE_MAX];
        out_ticks[i].user = (uint64_t)(uint32_t)slot[CPU_STATE_USER];
        out_ticks[i].system = (uint64_t)(uint32_t)slot[CPU_STATE_SYSTEM];
        out_ticks[i].idle = (uint64_t)(uint32_t)slot[CPU_STATE_IDLE];
        out_ticks[i].nice = (uint64_t)(uint32_t)slot[CPU_STATE_NICE];
    }

    // Always release Mach-allocated processor_info buffer to prevent leaks
    vm_deallocate(mach_task_self(), (vm_address_t)cpu_info, (vm_size_t)(info_count * sizeof(integer_t)));
    return count;
}

// MARK: - Memory & Uptime

void tessel_read_memory_stats(tessel_memory_stats *out_mem) {
    if (!out_mem) return;
    memset(out_mem, 0, sizeof(*out_mem));

    uint64_t total_mem = 0;
    if (!read_sysctl_uint64("hw.memsize", &total_mem) || total_mem == 0) {
        return;
    }
    out_mem->total_bytes = total_mem;

    vm_size_t page_size = 0;
    if (host_page_size(mach_host_self(), &page_size) != KERN_SUCCESS || page_size == 0) {
        page_size = (vm_size_t)getpagesize();
    }

    vm_statistics64_data_t vm_stat;
    mach_msg_type_number_t count = HOST_VM_INFO64_COUNT;
    if (host_statistics64(mach_host_self(), HOST_VM_INFO64, (host_info64_t)&vm_stat, &count) == KERN_SUCCESS) {
        // Activity Monitor formula: App Memory (internal - purgeable) + Wired + Compressed
        uint64_t internal_pages = vm_stat.internal_page_count;
        uint64_t purgeable_pages = vm_stat.purgeable_count;
        uint64_t app_pages = internal_pages > purgeable_pages ? (internal_pages - purgeable_pages) : 0;
        uint64_t wired_pages = vm_stat.wire_count;
        uint64_t compressed_pages = vm_stat.compressor_page_count;

        uint64_t used = (app_pages + wired_pages + compressed_pages) * (uint64_t)page_size;
        if (used > total_mem) used = total_mem;

        uint64_t cached = ((uint64_t)vm_stat.external_page_count + purgeable_pages) * (uint64_t)page_size;
        out_mem->used_bytes = used;
        out_mem->available_bytes = total_mem - used;
        out_mem->cached_bytes = cached;
        out_mem->valid = true;
    }

    struct xsw_usage swap_info;
    size_t swap_sz = sizeof(swap_info);
    if (sysctlbyname("vm.swapusage", &swap_info, &swap_sz, NULL, 0) == 0) {
        out_mem->swap_used_bytes = swap_info.xsu_used;
        out_mem->swap_total_bytes = swap_info.xsu_total;
    }

    struct timeval boottime;
    size_t bt_sz = sizeof(boottime);
    if (sysctlbyname("kern.boottime", &boottime, &bt_sz, NULL, 0) == 0 && boottime.tv_sec > 0) {
        struct timeval now;
        gettimeofday(&now, NULL);
        double elapsed = (double)(now.tv_sec - boottime.tv_sec) + ((double)(now.tv_usec - boottime.tv_usec) / 1e6);
        out_mem->uptime_seconds = elapsed > 0.0 ? elapsed : 0.0;
    }
}

// MARK: - GPU (IOKit IOAccelerator)

void tessel_read_gpu_stats(tessel_gpu_stats *out_gpu) {
    if (!out_gpu) return;
    memset(out_gpu, 0, sizeof(*out_gpu));
    copy_cstr(out_gpu->name, sizeof(out_gpu->name), "GPU");

    @autoreleasepool {
        CFMutableDictionaryRef matching = IOServiceMatching("IOAccelerator");
        if (!matching) return;

        io_iterator_t iterator = IO_OBJECT_NULL;
        if (IOServiceGetMatchingServices(MACH_PORT_NULL, matching, &iterator) != KERN_SUCCESS) {
            return;
        }

        io_registry_entry_t service = IO_OBJECT_NULL;
        while ((service = IOIteratorNext(iterator)) != IO_OBJECT_NULL) {
            CFMutableDictionaryRef props = NULL;
            if (IORegistryEntryCreateCFProperties(service, &props, kCFAllocatorDefault, 0) == KERN_SUCCESS && props) {
                NSDictionary *dict = (__bridge NSDictionary *)props;

                id modelVal = dict[@"model"];
                if ([modelVal isKindOfClass:[NSString class]] && [(NSString *)modelVal length] > 0) {
                    copy_cstr(out_gpu->name, sizeof(out_gpu->name), [(NSString *)modelVal UTF8String]);
                } else if ([modelVal isKindOfClass:[NSData class]]) {
                    NSString *str = [[NSString alloc] initWithData:(NSData *)modelVal encoding:NSUTF8StringEncoding];
                    NSString *trimmed = [str stringByTrimmingCharactersInSet:[NSCharacterSet controlCharacterSet]];
                    if (trimmed.length > 0) {
                        copy_cstr(out_gpu->name, sizeof(out_gpu->name), [trimmed UTF8String]);
                    }
                } else {
                    io_name_t className = {0};
                    if (IOObjectGetClass(service, className) == KERN_SUCCESS && strstr(className, "AGX") != NULL) {
                        copy_cstr(out_gpu->name, sizeof(out_gpu->name), "Apple GPU");
                    }
                }

                NSDictionary *perf = dict[@"PerformanceStatistics"];
                if ([perf isKindOfClass:[NSDictionary class]]) {
                    NSNumber *util = perf[@"Device Utilization %"] ?: perf[@"Renderer Utilization %"] ?: perf[@"Tiler Utilization %"];
                    if ([util isKindOfClass:[NSNumber class]]) {
                        out_gpu->utilization_percent = [util doubleValue];
                        out_gpu->has_utilization = true;
                    }
                    NSNumber *inUse = perf[@"In use system memory"] ?: perf[@"vramUsedBytes"];
                    if ([inUse isKindOfClass:[NSNumber class]]) {
                        out_gpu->in_use_system_bytes = [inUse unsignedLongLongValue];
                        out_gpu->has_in_use_mem = true;
                    }
                    NSNumber *allocMem = perf[@"Alloc system memory"];
                    if ([allocMem isKindOfClass:[NSNumber class]]) {
                        out_gpu->alloc_system_bytes = [allocMem unsignedLongLongValue];
                        out_gpu->has_alloc_mem = true;
                    }
                }

                NSNumber *vram = dict[@"VRAM,totalMB"];
                if ([vram isKindOfClass:[NSNumber class]] && [vram unsignedLongLongValue] > 0) {
                    out_gpu->vram_total_bytes = [vram unsignedLongLongValue] * 1024ULL * 1024ULL;
                    out_gpu->has_vram_total = true;
                }

                CFRelease(props);
            }
            IOObjectRelease(service);
            if (out_gpu->has_utilization || out_gpu->has_in_use_mem) {
                break;
            }
        }
        IOObjectRelease(iterator);
    }
}

// MARK: - Storage (IOKit IOBlockStorageDriver)

int32_t tessel_read_storage_stats(tessel_storage_drive_raw *out_drives, int32_t max_drives) {
    if (!out_drives || max_drives <= 0) return 0;

    int32_t count = 0;
    @autoreleasepool {
        CFMutableDictionaryRef matching = IOServiceMatching("IOBlockStorageDriver");
        if (!matching) return 0;

        io_iterator_t iterator = IO_OBJECT_NULL;
        if (IOServiceGetMatchingServices(MACH_PORT_NULL, matching, &iterator) != KERN_SUCCESS) {
            return 0;
        }

        io_registry_entry_t driver = IO_OBJECT_NULL;
        while ((driver = IOIteratorNext(iterator)) != IO_OBJECT_NULL && count < max_drives) {
            CFTypeRef statsRef = IORegistryEntryCreateCFProperty(driver, CFSTR(kIOBlockStorageDriverStatisticsKey), kCFAllocatorDefault, 0);
            if (statsRef) {
                if (CFGetTypeID(statsRef) == CFDictionaryGetTypeID()) {
                    NSDictionary *stats = (__bridge NSDictionary *)statsRef;
                    uint64_t rBytes = [stats[@kIOBlockStorageDriverStatisticsBytesReadKey] unsignedLongLongValue];
                    uint64_t wBytes = [stats[@kIOBlockStorageDriverStatisticsBytesWrittenKey] unsignedLongLongValue];
                    uint64_t rTime = [stats[@kIOBlockStorageDriverStatisticsTotalReadTimeKey] unsignedLongLongValue];
                    uint64_t wTime = [stats[@kIOBlockStorageDriverStatisticsTotalWriteTimeKey] unsignedLongLongValue];

                    char driveName[128];
                    snprintf(driveName, sizeof(driveName), "Disk %d", count);

                    io_registry_entry_t parent = IO_OBJECT_NULL;
                    if (IORegistryEntryGetParentEntry(driver, kIOServicePlane, &parent) == KERN_SUCCESS && parent != IO_OBJECT_NULL) {
                        CFTypeRef charRef = IORegistryEntryCreateCFProperty(parent, CFSTR("Device Characteristics"), kCFAllocatorDefault, 0);
                        if (charRef && CFGetTypeID(charRef) == CFDictionaryGetTypeID()) {
                            NSDictionary *dc = (__bridge NSDictionary *)charRef;
                            NSString *prod = dc[@"Product Name"];
                            if ([prod isKindOfClass:[NSString class]]) {
                                NSString *trimmed = [prod stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
                                if (trimmed.length > 0) {
                                    copy_cstr(driveName, sizeof(driveName), [trimmed UTF8String]);
                                }
                            }
                        }
                        if (charRef) CFRelease(charRef);
                        IOObjectRelease(parent);
                    }

                    copy_cstr(out_drives[count].name, sizeof(out_drives[count].name), driveName);
                    out_drives[count].bytes_read = rBytes;
                    out_drives[count].bytes_written = wBytes;
                    out_drives[count].read_time_ns = rTime;
                    out_drives[count].write_time_ns = wTime;
                    count++;
                }
                CFRelease(statsRef);
            }
            IOObjectRelease(driver);
        }
        IOObjectRelease(iterator);
    }
    return count;
}

// MARK: - Network (getifaddrs)

int32_t tessel_read_network_stats(tessel_net_iface_raw *out_ifaces, int32_t max_ifaces) {
    if (!out_ifaces || max_ifaces <= 0) return 0;

    struct ifaddrs *ifap = NULL;
    if (getifaddrs(&ifap) != 0 || !ifap) return 0;

    int32_t count = 0;
    for (struct ifaddrs *ifa = ifap; ifa != NULL && count < max_ifaces; ifa = ifa->ifa_next) {
        if (!ifa->ifa_addr || ifa->ifa_addr->sa_family != AF_LINK || !ifa->ifa_data || !ifa->ifa_name) {
            continue;
        }
        const struct if_data *data = (const struct if_data *)ifa->ifa_data;
        copy_cstr(out_ifaces[count].name, sizeof(out_ifaces[count].name), ifa->ifa_name);
        out_ifaces[count].rx_bytes = data->ifi_ibytes;
        out_ifaces[count].tx_bytes = data->ifi_obytes;
        out_ifaces[count].baudrate_bps = data->ifi_baudrate;
        out_ifaces[count].is_up = (ifa->ifa_flags & IFF_UP) != 0;
        out_ifaces[count].is_running = (ifa->ifa_flags & IFF_RUNNING) != 0;
        out_ifaces[count].is_loopback = (ifa->ifa_flags & IFF_LOOPBACK) != 0;
        count++;
    }

    freeifaddrs(ifap);
    return count;
}

// MARK: - Battery (IOPowerSources + AppleSmartBattery)

void tessel_read_battery_stats(tessel_battery_stats *out_battery) {
    if (!out_battery) return;
    memset(out_battery, 0, sizeof(*out_battery));

    @autoreleasepool {
        CFTypeRef blob = IOPSCopyPowerSourcesInfo();
        if (blob) {
            CFArrayRef sources = IOPSCopyPowerSourcesList(blob);
            if (sources) {
                CFIndex n = CFArrayGetCount(sources);
                for (CFIndex i = 0; i < n; i++) {
                    CFTypeRef ps = CFArrayGetValueAtIndex(sources, i);
                    CFDictionaryRef desc = IOPSGetPowerSourceDescription(blob, ps);
                    if (!desc) continue;
                    NSDictionary *dict = (__bridge NSDictionary *)desc;
                    NSString *type = dict[@kIOPSTypeKey];
                    if (![type isEqualToString:@kIOPSInternalBatteryType]) continue;

                    out_battery->is_present = true;
                    NSNumber *curr = dict[@kIOPSCurrentCapacityKey];
                    NSNumber *maxCap = dict[@kIOPSMaxCapacityKey];
                    if ([curr isKindOfClass:[NSNumber class]] && [maxCap isKindOfClass:[NSNumber class]] && [maxCap doubleValue] > 0.0) {
                        out_battery->charge_percent = ([curr doubleValue] / [maxCap doubleValue]) * 100.0;
                        out_battery->has_charge = true;
                    }
                    NSNumber *charging = dict[@kIOPSIsChargingKey];
                    NSNumber *charged = dict[@kIOPSIsChargedKey];
                    NSString *state = dict[@kIOPSPowerSourceStateKey];
                    if ([charging isKindOfClass:[NSNumber class]]) {
                        out_battery->is_charging = [charging boolValue];
                        out_battery->has_is_charging = true;
                    }
                    if ([charged isKindOfClass:[NSNumber class]] && [charged boolValue]) {
                        copy_cstr(out_battery->status_text, sizeof(out_battery->status_text), "Charged");
                    } else if (out_battery->has_is_charging && out_battery->is_charging) {
                        copy_cstr(out_battery->status_text, sizeof(out_battery->status_text), "Charging");
                    } else if ([state isEqualToString:@kIOPSACPowerValue]) {
                        copy_cstr(out_battery->status_text, sizeof(out_battery->status_text), "AC Power");
                    } else {
                        copy_cstr(out_battery->status_text, sizeof(out_battery->status_text), "Discharging");
                    }
                    break;
                }
                CFRelease(sources);
            }
            CFRelease(blob);
        }

        // Supplement live wattage from AppleSmartBattery registry entry (mV * mA / 1e6)
        if (out_battery->is_present) {
            io_service_t smartBat = IOServiceGetMatchingService(MACH_PORT_NULL, IOServiceMatching("AppleSmartBattery"));
            if (smartBat != IO_OBJECT_NULL) {
                CFMutableDictionaryRef props = NULL;
                if (IORegistryEntryCreateCFProperties(smartBat, &props, kCFAllocatorDefault, 0) == KERN_SUCCESS && props) {
                    NSDictionary *dict = (__bridge NSDictionary *)props;
                    NSNumber *voltageMv = dict[@"Voltage"];
                    NSNumber *amperageMa = dict[@"InstantAmperage"] ?: dict[@"Amperage"];
                    if ([voltageMv isKindOfClass:[NSNumber class]] && [amperageMa isKindOfClass:[NSNumber class]]) {
                        // InstantAmperage is signed 64-bit integer stored in NSNumber
                        int64_t mA = [amperageMa longLongValue];
                        double mV = [voltageMv doubleValue];
                        double watts = (mV * (double)llabs(mA)) / 1e6;
                        if (watts >= 0.0 && watts < 300.0) {
                            out_battery->power_watts = watts;
                            out_battery->has_power_watts = true;
                        }
                    }
                    CFRelease(props);
                }
                IOObjectRelease(smartBat);
            }
        }
    }
}

// MARK: - AppleSMC Read-Only Client (Fans, System Power, Fallback Temps)

typedef struct {
    char major;
    char minor;
    char build;
    char reserved[1];
    uint16_t release;
} smc_key_vers_t;

typedef struct {
    uint16_t version;
    uint16_t length;
    uint32_t cpu_p_limit;
    uint32_t gpu_p_limit;
    uint32_t mem_p_limit;
} smc_p_limit_t;

typedef struct {
    uint32_t data_size;
    uint32_t data_type;
    uint8_t data_attributes;
} smc_key_info_t;

typedef struct {
    uint32_t key;
    smc_key_vers_t vers;
    smc_p_limit_t p_limit_data;
    smc_key_info_t key_info;
    uint8_t result;
    uint8_t status;
    uint8_t data8;
    uint32_t data32;
    uint8_t bytes[32];
} smc_param_t;

_Static_assert(sizeof(smc_param_t) == 80, "AppleSMC struct layout must be 80 bytes");

static uint32_t smc_fourcc(const char *str) {
    return ((uint32_t)(uint8_t)str[0] << 24)
         | ((uint32_t)(uint8_t)str[1] << 16)
         | ((uint32_t)(uint8_t)str[2] << 8)
         | ((uint32_t)(uint8_t)str[3]);
}

static bool smc_read_key(io_connect_t conn, const char *key_str, double *out_val) {
    if (conn == IO_OBJECT_NULL || !key_str || strlen(key_str) != 4 || !out_val) return false;

    smc_param_t input;
    smc_param_t output;
    memset(&input, 0, sizeof(input));
    memset(&output, 0, sizeof(output));

    input.key = smc_fourcc(key_str);
    input.data8 = 9; // kSMCGetKeyInfo
    size_t out_size = sizeof(output);

    if (IOConnectCallStructMethod(conn, 2, &input, sizeof(input), &output, &out_size) != KERN_SUCCESS || output.result != 0) {
        return false;
    }

    uint32_t data_size = output.key_info.data_size;
    uint32_t data_type = output.key_info.data_type;
    if (data_size == 0 || data_size > 32) return false;

    memset(&input, 0, sizeof(input));
    memset(&output, 0, sizeof(output));
    input.key = smc_fourcc(key_str);
    input.key_info.data_size = data_size;
    input.data8 = 5; // kSMCReadKey
    out_size = sizeof(output);

    if (IOConnectCallStructMethod(conn, 2, &input, sizeof(input), &output, &out_size) != KERN_SUCCESS || output.result != 0) {
        return false;
    }

    if (data_type == smc_fourcc("flt ") && data_size == 4) {
        float f = 0.0f;
        memcpy(&f, output.bytes, 4);
        *out_val = (double)f;
        return true;
    }
    if (data_type == smc_fourcc("fpe2") && data_size == 2) {
        uint16_t raw = ((uint16_t)output.bytes[0] << 8) | output.bytes[1];
        *out_val = (double)raw / 4.0;
        return true;
    }
    if (data_type == smc_fourcc("sp78") && data_size == 2) {
        int16_t raw = (int16_t)(((uint16_t)output.bytes[0] << 8) | output.bytes[1]);
        *out_val = (double)raw / 256.0;
        return true;
    }
    if (data_type == smc_fourcc("ui8 ") && data_size == 1) {
        *out_val = (double)output.bytes[0];
        return true;
    }
    if (data_type == smc_fourcc("ui16") && data_size == 2) {
        uint16_t raw = ((uint16_t)output.bytes[0] << 8) | output.bytes[1];
        *out_val = (double)raw;
        return true;
    }

    return false;
}

void tessel_read_smc_stats(tessel_smc_stats *out_smc) {
    if (!out_smc) return;
    memset(out_smc, 0, sizeof(*out_smc));

    io_service_t service = IOServiceGetMatchingService(MACH_PORT_NULL, IOServiceMatching("AppleSMC"));
    if (service == IO_OBJECT_NULL) return;

    io_connect_t conn = IO_OBJECT_NULL;
    kern_return_t kr = IOServiceOpen(service, mach_task_self(), 0, &conn);
    IOObjectRelease(service);
    if (kr != KERN_SUCCESS || conn == IO_OBJECT_NULL) return;

    // Fans
    double fnum = 0.0;
    if (smc_read_key(conn, "FNum", &fnum) && fnum >= 1.0 && fnum <= TESSEL_MAX_FANS) {
        int32_t fan_total = (int32_t)fnum;
        for (int32_t i = 0; i < fan_total && out_smc->fan_count < TESSEL_MAX_FANS; i++) {
            char key[8];
            snprintf(key, sizeof(key), "F%dAc", i);
            double rpm = 0.0;
            if (smc_read_key(conn, key, &rpm) && rpm >= 0.0 && rpm < 20000.0) {
                char label[32];
                if (fan_total == 2) {
                    snprintf(label, sizeof(label), i == 0 ? "Left Fan" : "Right Fan");
                } else {
                    snprintf(label, sizeof(label), "Fan #%d", i + 1);
                }
                copy_cstr(out_smc->fans[out_smc->fan_count].name, sizeof(out_smc->fans[0].name), label);
                out_smc->fans[out_smc->fan_count].rpm = rpm;
                out_smc->fan_count++;
            }
        }
    }

    // Total System Power (Apple Silicon & Intel SMC PSTR key)
    double pstr = 0.0;
    if (smc_read_key(conn, "PSTR", &pstr) && pstr > 0.0 && pstr < 500.0) {
        out_smc->system_watts = pstr;
        out_smc->has_system_watts = true;
    }

    // Fallback CPU / GPU temps via SMC (Intel & Apple Silicon keys)
    const char *cpu_keys[] = {"Tp09", "Tp0T", "Tp01", "TC0P", "TC0D", "TC0E", NULL};
    for (int i = 0; cpu_keys[i] != NULL; i++) {
        double t = 0.0;
        if (smc_read_key(conn, cpu_keys[i], &t) && t >= 10.0 && t <= 125.0) {
            out_smc->cpu_temp_c = t;
            out_smc->has_cpu_temp = true;
            break;
        }
    }

    const char *gpu_keys[] = {"Tg05", "Tg0D", "Tg0f", "TG0D", "TG0P", NULL};
    for (int i = 0; gpu_keys[i] != NULL; i++) {
        double t = 0.0;
        if (smc_read_key(conn, gpu_keys[i], &t) && t >= 10.0 && t <= 125.0) {
            out_smc->gpu_temp_c = t;
            out_smc->has_gpu_temp = true;
            break;
        }
    }

    IOServiceClose(conn);
}

// MARK: - Apple Silicon IOHID Thermal Sensors (Runtime dlopen/dlsym, Exact 64-bit ABI)

typedef CFTypeRef (*fn_IOHIDEventSystemClientCreate)(CFAllocatorRef allocator);
typedef int (*fn_IOHIDEventSystemClientSetMatching)(CFTypeRef client, CFDictionaryRef match);
typedef CFArrayRef (*fn_IOHIDEventSystemClientCopyServices)(CFTypeRef client);
typedef CFTypeRef (*fn_IOHIDServiceClientCopyProperty)(CFTypeRef service, CFStringRef key);
typedef CFTypeRef (*fn_IOHIDServiceClientCopyEvent)(CFTypeRef service, int64_t type, int32_t options, int64_t timestamp);
typedef double (*fn_IOHIDEventGetFloatValue)(CFTypeRef event, int32_t field);

int32_t tessel_read_hid_temperatures(tessel_temp_raw *out_temps, int32_t max_temps) {
    if (!out_temps || max_temps <= 0) return 0;

    static void *iokit_handle = NULL;
    static bool attempted = false;
    static fn_IOHIDEventSystemClientCreate pCreate = NULL;
    static fn_IOHIDEventSystemClientSetMatching pSetMatching = NULL;
    static fn_IOHIDEventSystemClientCopyServices pCopyServices = NULL;
    static fn_IOHIDServiceClientCopyProperty pCopyProperty = NULL;
    static fn_IOHIDServiceClientCopyEvent pCopyEvent = NULL;
    static fn_IOHIDEventGetFloatValue pGetFloatValue = NULL;

    if (!attempted) {
        attempted = true;
        iokit_handle = dlopen("/System/Library/Frameworks/IOKit.framework/IOKit", RTLD_LAZY);
        if (iokit_handle) {
            pCreate = (fn_IOHIDEventSystemClientCreate)dlsym(iokit_handle, "IOHIDEventSystemClientCreate");
            pSetMatching = (fn_IOHIDEventSystemClientSetMatching)dlsym(iokit_handle, "IOHIDEventSystemClientSetMatching");
            pCopyServices = (fn_IOHIDEventSystemClientCopyServices)dlsym(iokit_handle, "IOHIDEventSystemClientCopyServices");
            pCopyProperty = (fn_IOHIDServiceClientCopyProperty)dlsym(iokit_handle, "IOHIDServiceClientCopyProperty");
            pCopyEvent = (fn_IOHIDServiceClientCopyEvent)dlsym(iokit_handle, "IOHIDServiceClientCopyEvent");
            pGetFloatValue = (fn_IOHIDEventGetFloatValue)dlsym(iokit_handle, "IOHIDEventGetFloatValue");
        }
    }

    if (!pCreate || !pSetMatching || !pCopyServices || !pCopyProperty || !pCopyEvent || !pGetFloatValue) {
        return 0;
    }

    int32_t count = 0;
    @autoreleasepool {
        CFTypeRef client = pCreate(kCFAllocatorDefault);
        if (!client) return 0;

        NSDictionary *match = @{
            @"PrimaryUsagePage": @(0xFF00),
            @"PrimaryUsage": @(5)
        };
        pSetMatching(client, (__bridge CFDictionaryRef)match);

        CFArrayRef services = pCopyServices(client);
        if (services) {
            CFIndex n = CFArrayGetCount(services);
            // kIOHIDEventTypeTemperature = 15, field = (15 << 16)
            const int64_t kTempEventType = 15;
            const int32_t kTempField = (15 << 16);

            for (CFIndex i = 0; i < n && count < max_temps; i++) {
                CFTypeRef svc = CFArrayGetValueAtIndex(services, i);
                if (!svc) continue;

                CFTypeRef nameRef = pCopyProperty(svc, CFSTR("Product"));
                if (!nameRef) continue;
                NSString *product = nil;
                if (CFGetTypeID(nameRef) == CFStringGetTypeID()) {
                    product = [(__bridge NSString *)nameRef copy];
                }
                CFRelease(nameRef);
                if (!product || product.length == 0) continue;

                CFTypeRef event = pCopyEvent(svc, kTempEventType, 0, 0);
                if (!event) continue;

                double temp = pGetFloatValue(event, kTempField);
                CFRelease(event);

                if (temp >= 10.0 && temp <= 125.0) {
                    const char *source = "SoC";
                    if ([product containsString:@"GPU"] || [product containsString:@"gACC"]) {
                        source = "GPU";
                    } else if ([product containsString:@"pACC"] || [product containsString:@"eACC"] || [product containsString:@"PMU tdie"]) {
                        source = "CPU";
                    } else if ([product containsString:@"NAND"] || [product containsString:@"SSD"]) {
                        source = "SSD";
                    } else if ([product containsString:@"Battery"] || [product containsString:@"gas gauge"]) {
                        source = "Battery";
                    }

                    copy_cstr(out_temps[count].source, sizeof(out_temps[0].source), source);
                    copy_cstr(out_temps[count].label, sizeof(out_temps[0].label), [product UTF8String]);
                    out_temps[count].temp_c = temp;
                    count++;
                }
            }
            CFRelease(services);
        }
        CFRelease(client);
    }

    return count;
}

// MARK: - Apple Silicon IOReport Energy Channels (Runtime dlopen/dlsym)

typedef CFDictionaryRef (*fn_IOReportCopyChannelsInGroup)(CFStringRef group, CFStringRef subgroup, uint64_t a, uint64_t b, uint64_t c);
typedef CFTypeRef (*fn_IOReportCreateSubscription)(void *a, CFMutableDictionaryRef channels, CFMutableDictionaryRef *out_sub_channels, uint64_t d, CFTypeRef e);
typedef CFDictionaryRef (*fn_IOReportCreateSamples)(CFTypeRef sub, CFMutableDictionaryRef channels, CFTypeRef a);
typedef CFDictionaryRef (*fn_IOReportCreateSamplesDelta)(CFDictionaryRef a, CFDictionaryRef b, CFTypeRef c);
typedef void (*fn_IOReportIterate)(CFDictionaryRef samples, int (^block)(CFDictionaryRef channel));
typedef int64_t (*fn_IOReportSimpleGetIntegerValue)(CFDictionaryRef channel, int32_t idx);
typedef CFStringRef (*fn_IOReportChannelGetChannelName)(CFDictionaryRef channel);
typedef CFStringRef (*fn_IOReportChannelGetUnitLabel)(CFDictionaryRef channel);

struct tessel_ioreport_ctx {
    void *lib;
    fn_IOReportCreateSamples pCreateSamples;
    fn_IOReportCreateSamplesDelta pCreateDelta;
    fn_IOReportIterate pIterate;
    fn_IOReportSimpleGetIntegerValue pGetInt;
    fn_IOReportChannelGetChannelName pGetName;
    fn_IOReportChannelGetUnitLabel pGetUnit;
    CFTypeRef subscription;
    CFMutableDictionaryRef channels;
    CFDictionaryRef prev_sample;
    uint64_t prev_time_ns;
};

tessel_ioreport_ctx *tessel_ioreport_create(void) {
    void *lib = dlopen("/usr/lib/libIOReport.dylib", RTLD_LAZY);
    if (!lib) return NULL;

    fn_IOReportCopyChannelsInGroup pCopyChannels = (fn_IOReportCopyChannelsInGroup)dlsym(lib, "IOReportCopyChannelsInGroup");
    fn_IOReportCreateSubscription pCreateSub = (fn_IOReportCreateSubscription)dlsym(lib, "IOReportCreateSubscription");
    fn_IOReportCreateSamples pCreateSamples = (fn_IOReportCreateSamples)dlsym(lib, "IOReportCreateSamples");
    fn_IOReportCreateSamplesDelta pCreateDelta = (fn_IOReportCreateSamplesDelta)dlsym(lib, "IOReportCreateSamplesDelta");
    fn_IOReportIterate pIterate = (fn_IOReportIterate)dlsym(lib, "IOReportIterate");
    fn_IOReportSimpleGetIntegerValue pGetInt = (fn_IOReportSimpleGetIntegerValue)dlsym(lib, "IOReportSimpleGetIntegerValue");
    fn_IOReportChannelGetChannelName pGetName = (fn_IOReportChannelGetChannelName)dlsym(lib, "IOReportChannelGetChannelName");
    fn_IOReportChannelGetUnitLabel pGetUnit = (fn_IOReportChannelGetUnitLabel)dlsym(lib, "IOReportChannelGetUnitLabel");

    if (!pCopyChannels || !pCreateSub || !pCreateSamples || !pCreateDelta || !pIterate || !pGetInt || !pGetName || !pGetUnit) {
        dlclose(lib);
        return NULL;
    }

    CFDictionaryRef rawChannels = pCopyChannels(CFSTR("Energy Model"), NULL, 0, 0, 0);
    if (!rawChannels) {
        dlclose(lib);
        return NULL;
    }

    CFMutableDictionaryRef mutableChannels = CFDictionaryCreateMutableCopy(kCFAllocatorDefault, 0, rawChannels);
    CFRelease(rawChannels);
    if (!mutableChannels) {
        dlclose(lib);
        return NULL;
    }

    CFMutableDictionaryRef subbedChannels = NULL;
    CFTypeRef sub = pCreateSub(NULL, mutableChannels, &subbedChannels, 0, NULL);
    CFRelease(mutableChannels);
    if (!sub || !subbedChannels) {
        if (sub) CFRelease(sub);
        if (subbedChannels) CFRelease(subbedChannels);
        dlclose(lib);
        return NULL;
    }

    tessel_ioreport_ctx *ctx = (tessel_ioreport_ctx *)calloc(1, sizeof(tessel_ioreport_ctx));
    if (!ctx) {
        CFRelease(sub);
        CFRelease(subbedChannels);
        dlclose(lib);
        return NULL;
    }

    ctx->lib = lib;
    ctx->pCreateSamples = pCreateSamples;
    ctx->pCreateDelta = pCreateDelta;
    ctx->pIterate = pIterate;
    ctx->pGetInt = pGetInt;
    ctx->pGetName = pGetName;
    ctx->pGetUnit = pGetUnit;
    ctx->subscription = sub;
    ctx->channels = subbedChannels;
    ctx->prev_sample = pCreateSamples(sub, subbedChannels, NULL);
    ctx->prev_time_ns = (uint64_t)((double)mach_absolute_time() * mach_ticks_to_ns_factor());
    return ctx;
}

void tessel_ioreport_destroy(tessel_ioreport_ctx *ctx) {
    if (!ctx) return;
    if (ctx->prev_sample) CFRelease(ctx->prev_sample);
    if (ctx->channels) CFRelease(ctx->channels);
    if (ctx->subscription) CFRelease(ctx->subscription);
    if (ctx->lib) dlclose(ctx->lib);
    free(ctx);
}

static double energy_to_joules(int64_t val, NSString *unit) {
    if (val <= 0) return 0.0;
    if ([unit isEqualToString:@"nJ"]) return (double)val / 1e9;
    if ([unit isEqualToString:@"uJ"]) return (double)val / 1e6;
    if ([unit isEqualToString:@"mJ"]) return (double)val / 1e3;
    return (double)val / 1e3;
}

void tessel_ioreport_sample_delta(tessel_ioreport_ctx *ctx, tessel_ioreport_sample *out_sample) {
    if (!out_sample) return;
    memset(out_sample, 0, sizeof(*out_sample));
    if (!ctx || !ctx->subscription || !ctx->channels) return;

    uint64_t now_ns = (uint64_t)((double)mach_absolute_time() * mach_ticks_to_ns_factor());
    CFDictionaryRef current = ctx->pCreateSamples(ctx->subscription, ctx->channels, NULL);
    if (!current) return;

    double dt_sec = (now_ns > ctx->prev_time_ns) ? ((double)(now_ns - ctx->prev_time_ns) / 1e9) : 0.0;

    if (ctx->prev_sample && dt_sec >= 0.05) {
        CFDictionaryRef delta = ctx->pCreateDelta(ctx->prev_sample, current, NULL);
        if (delta) {
            out_sample->available = true;
            __block double cpu_j = 0.0;
            __block double gpu_j = 0.0;
            __block double ane_j = 0.0;
            __block double dram_j = 0.0;
            __block bool saw_cpu = false;
            __block bool saw_gpu = false;
            __block bool saw_ane = false;
            __block bool saw_dram = false;

            @autoreleasepool {
                ctx->pIterate(delta, ^int(CFDictionaryRef ch) {
                    CFStringRef nameRef = ctx->pGetName(ch);
                    CFStringRef unitRef = ctx->pGetUnit(ch);
                    if (!nameRef) return 0;
                    NSString *name = (__bridge NSString *)nameRef;
                    NSString *unit = unitRef ? (__bridge NSString *)unitRef : @"mJ";
                    int64_t raw = ctx->pGetInt(ch, 0);
                    double joules = energy_to_joules(raw, unit);

                    if ([name isEqualToString:@"CPU Energy"]) {
                        cpu_j += joules;
                        saw_cpu = true;
                    } else if ([name isEqualToString:@"GPU Energy"]) {
                        gpu_j += joules;
                        saw_gpu = true;
                    } else if ([name hasPrefix:@"ANE"]) {
                        ane_j += joules;
                        saw_ane = true;
                    } else if ([name isEqualToString:@"DRAM"]) {
                        dram_j += joules;
                        saw_dram = true;
                    }
                    return 0;
                });
            }

            if (saw_cpu) {
                out_sample->cpu_watts = cpu_j / dt_sec;
                out_sample->has_cpu_watts = true;
            }
            if (saw_gpu) {
                out_sample->gpu_watts = gpu_j / dt_sec;
                out_sample->has_gpu_watts = true;
            }
            if (saw_ane) {
                out_sample->ane_watts = ane_j / dt_sec;
                out_sample->has_ane_watts = true;
            }
            if (saw_dram) {
                out_sample->dram_watts = dram_j / dt_sec;
                out_sample->has_dram_watts = true;
            }
            CFRelease(delta);
        }
    }

    if (ctx->prev_sample) CFRelease(ctx->prev_sample);
    ctx->prev_sample = current;
    ctx->prev_time_ns = now_ns;
}

// MARK: - Per-Process Telemetry (libproc + IOAccelerator AppUsage)

int32_t tessel_list_pids(int32_t *out_pids, int32_t max_pids) {
    if (!out_pids || max_pids <= 0) return 0;
    int count = proc_listallpids(out_pids, (int)(max_pids * (int32_t)sizeof(int32_t)));
    if (count <= 0) return 0;
    return count > max_pids ? max_pids : count;
}

bool tessel_read_process(int32_t pid, tessel_proc_raw *out_proc) {
    if (!out_proc || pid < 0) return false;
    memset(out_proc, 0, sizeof(*out_proc));
    out_proc->pid = pid;

    struct proc_taskallinfo task_all;
    memset(&task_all, 0, sizeof(task_all));
    int ret = proc_pidinfo(pid, PROC_PIDTASKALLINFO, 0, &task_all, (int)sizeof(task_all));

    if (ret == (int)sizeof(task_all)) {
        out_proc->has_detailed_metrics = true;
        out_proc->parent_pid = (int32_t)task_all.pbsd.pbi_ppid;
        out_proc->has_parent_pid = true;
        const char *name = task_all.pbsd.pbi_name[0] != '\0' ? task_all.pbsd.pbi_name : task_all.pbsd.pbi_comm;
        copy_cstr(out_proc->name, sizeof(out_proc->name), name);

        double factor = mach_ticks_to_ns_factor();
        out_proc->cpu_time_ns = (uint64_t)((double)(task_all.ptinfo.pti_total_user + task_all.ptinfo.pti_total_system) * factor);
        out_proc->resident_bytes = (int64_t)task_all.ptinfo.pti_resident_size;
        out_proc->phys_footprint_bytes = (int64_t)task_all.ptinfo.pti_resident_size;
        out_proc->thread_count = task_all.ptinfo.pti_threadnum;
        out_proc->fd_count = (int32_t)task_all.pbsd.pbi_nfiles;
        out_proc->create_time_epoch_sec = (double)task_all.pbsd.pbi_start_tvsec + ((double)task_all.pbsd.pbi_start_tvusec / 1e6);
        out_proc->has_create_time = task_all.pbsd.pbi_start_tvsec > 0;

        // Supplement exact Activity Monitor phys_footprint and Disk I/O bytes via proc_pid_rusage
        struct rusage_info_v4 rusage;
        memset(&rusage, 0, sizeof(rusage));
        if (proc_pid_rusage(pid, RUSAGE_INFO_V4, (rusage_info_t *)&rusage) == 0) {
            if (rusage.ri_phys_footprint > 0) {
                out_proc->phys_footprint_bytes = (int64_t)rusage.ri_phys_footprint;
            }
            out_proc->disk_io_bytes = rusage.ri_diskio_bytesread + rusage.ri_diskio_byteswritten;
        }
        return true;
    }

    // Fallback for restricted root/system daemons: basic BSD info works unprivileged
    struct proc_bsdinfo bsd;
    memset(&bsd, 0, sizeof(bsd));
    if (proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &bsd, (int)sizeof(bsd)) == (int)sizeof(bsd)) {
        out_proc->parent_pid = (int32_t)bsd.pbi_ppid;
        out_proc->has_parent_pid = true;
        const char *name = bsd.pbi_name[0] != '\0' ? bsd.pbi_name : bsd.pbi_comm;
        copy_cstr(out_proc->name, sizeof(out_proc->name), name);
        out_proc->create_time_epoch_sec = (double)bsd.pbi_start_tvsec + ((double)bsd.pbi_start_tvusec / 1e6);
        out_proc->has_create_time = bsd.pbi_start_tvsec > 0;
        return true;
    }

    char namebuf[256] = {0};
    if (proc_name(pid, namebuf, sizeof(namebuf)) > 0) {
        copy_cstr(out_proc->name, sizeof(out_proc->name), namebuf);
        return true;
    }

    return false;
}

int32_t tessel_read_gpu_usage_by_pid(int32_t *out_pids, uint64_t *out_gpu_time_ns, int32_t max_entries) {
    if (!out_pids || !out_gpu_time_ns || max_entries <= 0) return 0;

    int32_t count = 0;
    @autoreleasepool {
        CFMutableDictionaryRef matching = IOServiceMatching("IOAccelerator");
        if (!matching) return 0;

        io_iterator_t iterator = IO_OBJECT_NULL;
        if (IOServiceGetMatchingServices(MACH_PORT_NULL, matching, &iterator) != KERN_SUCCESS) {
            return 0;
        }

        NSMutableDictionary<NSNumber *, NSNumber *> *gpuByPid = [NSMutableDictionary dictionary];
        io_registry_entry_t accel = IO_OBJECT_NULL;
        while ((accel = IOIteratorNext(iterator)) != IO_OBJECT_NULL) {
            io_iterator_t children = IO_OBJECT_NULL;
            if (IORegistryEntryGetChildIterator(accel, kIOServicePlane, &children) == KERN_SUCCESS) {
                io_registry_entry_t child = IO_OBJECT_NULL;
                while ((child = IOIteratorNext(children)) != IO_OBJECT_NULL) {
                    CFTypeRef creatorRef = IORegistryEntryCreateCFProperty(child, CFSTR("IOUserClientCreator"), kCFAllocatorDefault, 0);
                    CFTypeRef usageRef = IORegistryEntryCreateCFProperty(child, CFSTR("AppUsage"), kCFAllocatorDefault, 0);

                    if (creatorRef && usageRef &&
                        CFGetTypeID(creatorRef) == CFStringGetTypeID() &&
                        CFGetTypeID(usageRef) == CFArrayGetTypeID()) {
                        NSString *creator = (__bridge NSString *)creatorRef;
                        // Format: "pid 1234, WindowServer"
                        int pid = -1;
                        if (sscanf([creator UTF8String], "pid %d", &pid) == 1 && pid > 0) {
                            uint64_t totalNs = 0;
                            for (id entry in (__bridge NSArray *)usageRef) {
                                if ([entry isKindOfClass:[NSDictionary class]]) {
                                    NSNumber *ns = ((NSDictionary *)entry)[@"accumulatedGPUTime"];
                                    if ([ns isKindOfClass:[NSNumber class]]) {
                                        totalNs += [ns unsignedLongLongValue];
                                    }
                                }
                            }
                            if (totalNs > 0) {
                                NSNumber *key = @(pid);
                                uint64_t existing = [gpuByPid[key] unsignedLongLongValue];
                                gpuByPid[key] = @(existing + totalNs);
                            }
                        }
                    }

                    if (creatorRef) CFRelease(creatorRef);
                    if (usageRef) CFRelease(usageRef);
                    IOObjectRelease(child);
                }
                IOObjectRelease(children);
            }
            IOObjectRelease(accel);
        }
        IOObjectRelease(iterator);

        for (NSNumber *pidKey in gpuByPid) {
            if (count >= max_entries) break;
            out_pids[count] = [pidKey intValue];
            out_gpu_time_ns[count] = [gpuByPid[pidKey] unsignedLongLongValue];
            count++;
        }
    }
    return count;
}
