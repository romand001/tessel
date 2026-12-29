use crate::protocol::MDNS_FULL_SERVICE_NAME;
use socket2::{Domain, Protocol, Socket, Type};
use std::net::{Ipv4Addr, SocketAddr, SocketAddrV4, UdpSocket};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::thread;
use std::time::Duration;

const MDNS_MULTICAST_V4: Ipv4Addr = Ipv4Addr::new(224, 0, 0, 251);
const MDNS_PORT: u16 = 5353;

#[derive(Debug, Clone)]
pub struct MdnsAdvertisement {
    pub agent_id: String,
    pub hostname: String,
    pub os_kind: String,
    pub fingerprint_prefix: String,
    pub port: u16,
}

/// Lightweight zero-dependency RFC 6762 mDNS responder advertising `_tessel._tcp.local.`
/// without ever transmitting authentication tokens.
pub struct MdnsResponder {
    stop_flag: Arc<AtomicBool>,
    handle: Option<thread::JoinHandle<()>>,
}

impl MdnsResponder {
    /// Starts responding to `_tessel._tcp.local.` PTR queries and sending periodic unsolicited announcements.
    /// Fails softly (returns `None`) if multicast is blocked by the host network or container sandbox.
    pub fn try_start(ad: MdnsAdvertisement) -> Option<Self> {
        let socket = Socket::new(Domain::IPV4, Type::DGRAM, Some(Protocol::UDP)).ok()?;
        let _ = socket.set_reuse_address(true);
        #[cfg(unix)]
        let _ = socket.set_reuse_port(true);

        let bind_addr = SocketAddrV4::new(Ipv4Addr::UNSPECIFIED, MDNS_PORT);
        socket.bind(&bind_addr.into()).ok()?;
        let udp: UdpSocket = socket.into();
        let _ = udp.join_multicast_v4(&MDNS_MULTICAST_V4, &Ipv4Addr::UNSPECIFIED);
        let _ = udp.set_multicast_loop_v4(true);
        let _ = udp.set_read_timeout(Some(Duration::from_millis(400)));

        let stop_flag = Arc::new(AtomicBool::new(false));
        let stop_clone = stop_flag.clone();

        let handle = thread::spawn(move || {
            let packet = build_mdns_announcement(&ad);
            let mcast = SocketAddr::V4(SocketAddrV4::new(MDNS_MULTICAST_V4, MDNS_PORT));
            let _ = udp.send_to(&packet, mcast);

            let mut buf = [0u8; 1500];
            let mut ticks = 0u32;
            while !stop_clone.load(Ordering::Relaxed) {
                match udp.recv_from(&mut buf) {
                    Ok((len, _)) if len >= 12 => {
                        let is_query = (buf[2] & 0x80) == 0;
                        if is_query && contains_tessel_service(&buf[..len]) {
                            let _ = udp.send_to(&packet, mcast);
                        }
                    }
                    _ => {}
                }
                ticks = ticks.wrapping_add(1);
                if ticks % 150 == 0 {
                    let _ = udp.send_to(&packet, mcast);
                }
            }
        });

        Some(Self {
            stop_flag,
            handle: Some(handle),
        })
    }
}

impl Drop for MdnsResponder {
    fn drop(&mut self) {
        self.stop_flag.store(true, Ordering::Relaxed);
        if let Some(h) = self.handle.take() {
            let _ = h.join();
        }
    }
}

/// Builds a compact RFC 6762 DNS response containing PTR, SRV, and TXT records (never containing auth tokens).
pub fn build_mdns_announcement(ad: &MdnsAdvertisement) -> Vec<u8> {
    let instance_name = format!(
        "{}.{}",
        sanitize_label(&ad.hostname),
        MDNS_FULL_SERVICE_NAME
    );
    let host_fqdn = format!("{}.local.", sanitize_label(&ad.hostname));

    let mut pkt = Vec::with_capacity(256);
    // DNS Header: ID=0, Flags=0x8400 (Response + Authoritative), QD=0, AN=3, NS=0, AR=0
    pkt.extend_from_slice(&[0x00, 0x00, 0x84, 0x00, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00, 0x00]);

    // 1. PTR: _tessel._tcp.local. -> <instance>._tessel._tcp.local.
    write_dns_name(&mut pkt, MDNS_FULL_SERVICE_NAME);
    pkt.extend_from_slice(&12u16.to_be_bytes()); // TYPE PTR
    pkt.extend_from_slice(&1u16.to_be_bytes()); // CLASS IN
    pkt.extend_from_slice(&120u32.to_be_bytes()); // TTL 120s
    let mut ptr_rdata = Vec::new();
    write_dns_name(&mut ptr_rdata, &instance_name);
    pkt.extend_from_slice(&(ptr_rdata.len() as u16).to_be_bytes());
    pkt.extend_from_slice(&ptr_rdata);

    // 2. SRV: <instance> -> priority=0, weight=0, port, target=<host>.local.
    write_dns_name(&mut pkt, &instance_name);
    pkt.extend_from_slice(&33u16.to_be_bytes()); // TYPE SRV
    pkt.extend_from_slice(&0x8001u16.to_be_bytes()); // CLASS IN + cache flush
    pkt.extend_from_slice(&120u32.to_be_bytes());
    let mut srv_rdata = Vec::new();
    srv_rdata.extend_from_slice(&0u16.to_be_bytes());
    srv_rdata.extend_from_slice(&0u16.to_be_bytes());
    srv_rdata.extend_from_slice(&ad.port.to_be_bytes());
    write_dns_name(&mut srv_rdata, &host_fqdn);
    pkt.extend_from_slice(&(srv_rdata.len() as u16).to_be_bytes());
    pkt.extend_from_slice(&srv_rdata);

    // 3. TXT: metadata only (v, os, id, fp, host — strictly zero auth tokens)
    write_dns_name(&mut pkt, &instance_name);
    pkt.extend_from_slice(&16u16.to_be_bytes()); // TYPE TXT
    pkt.extend_from_slice(&0x8001u16.to_be_bytes());
    pkt.extend_from_slice(&120u32.to_be_bytes());
    let txt_items = [
        "v=1".to_string(),
        format!("os={}", ad.os_kind),
        format!("id={}", ad.agent_id),
        format!("fp={}", ad.fingerprint_prefix),
        format!("host={}", ad.hostname),
    ];
    let mut txt_rdata = Vec::new();
    for item in &txt_items {
        let b = item.as_bytes();
        let len = b.len().min(255);
        txt_rdata.push(len as u8);
        txt_rdata.extend_from_slice(&b[..len]);
    }
    pkt.extend_from_slice(&(txt_rdata.len() as u16).to_be_bytes());
    pkt.extend_from_slice(&txt_rdata);

    pkt
}

fn write_dns_name(out: &mut Vec<u8>, fqdn: &str) {
    for label in fqdn.trim_end_matches('.').split('.') {
        if label.is_empty() {
            continue;
        }
        let b = label.as_bytes();
        let len = b.len().min(63);
        out.push(len as u8);
        out.extend_from_slice(&b[..len]);
    }
    out.push(0);
}

fn sanitize_label(raw: &str) -> String {
    let cleaned: String = raw
        .chars()
        .filter(|c| c.is_ascii_alphanumeric() || *c == '-')
        .take(48)
        .collect();
    if cleaned.is_empty() {
        "tessel-node".to_string()
    } else {
        cleaned
    }
}

fn contains_tessel_service(packet: &[u8]) -> bool {
    let needle = b"_tessel";
    packet.windows(needle.len()).any(|w| w.eq_ignore_ascii_case(needle))
}
