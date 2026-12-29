use rand::Rng;
use rcgen::{CertificateParams, DistinguishedName, DnType, KeyPair, SanType};
use rustls::pki_types::{CertificateDer, PrivateKeyDer};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::fs;
use std::io::BufReader;
use std::path::{Path, PathBuf};
use std::sync::Arc;

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AgentConfigFile {
    pub agent_id: String,
    pub token: String,
}

#[derive(Clone)]
pub struct AgentIdentity {
    pub agent_id: String,
    pub hostname: String,
    pub token: String,
    pub fingerprint_sha256: String,
    pub fingerprint_prefix: String,
    pub tls_config: Arc<rustls::ServerConfig>,
}

/// Loads or generates the agent's self-signed TLS identity (`cert.pem`/`key.pem`) and pairing token (`config.json`).
pub fn load_or_create_identity(
    config_dir: &Path,
    token_override: Option<&str>,
) -> Result<AgentIdentity, String> {
    // Build TLS 1.3 ServerConfig explicitly with aws-lc-rs crypto provider (no global default needed)

    fs::create_dir_all(config_dir)
        .map_err(|e| format!("Failed to create config dir {}: {e}", config_dir.display()))?;

    let hostname = read_hostname();
    let cfg_path = config_dir.join("config.json");
    let cert_path = config_dir.join("cert.pem");
    let key_path = config_dir.join("key.pem");

    let mut cfg = if cfg_path.exists() {
        let raw = fs::read_to_string(&cfg_path)
            .map_err(|e| format!("Failed to read {}: {e}", cfg_path.display()))?;
        serde_json::from_str::<AgentConfigFile>(&raw)
            .map_err(|e| format!("Invalid JSON in {}: {e}", cfg_path.display()))?
    } else {
        let created = AgentConfigFile {
            agent_id: generate_agent_id(),
            token: generate_pairing_token(),
        };
        let json = serde_json::to_string_pretty(&created)
            .map_err(|e| format!("Failed to serialize config: {e}"))?;
        write_owner_only(&cfg_path, json.as_bytes())?;
        created
    };

    if let Some(ov) = token_override {
        if !ov.trim().is_empty() {
            cfg.token = ov.trim().to_string();
        }
    }

    if !cert_path.exists() || !key_path.exists() {
        generate_self_signed_cert(&hostname, &cert_path, &key_path)?;
    }

    let (certs, key) = load_pem_identity(&cert_path, &key_path)?;
    let leaf_der = certs
        .first()
        .ok_or_else(|| "Certificate PEM contains no leaf certificate".to_string())?;
    let fingerprint_sha256 = format_sha256_fingerprint(leaf_der.as_ref());
    let compact_hex: String = fingerprint_sha256.chars().filter(|c| *c != ':').collect();
    let fingerprint_prefix = compact_hex.chars().take(16).collect();

    let provider = Arc::new(rustls::crypto::aws_lc_rs::default_provider());
    let server_cfg = rustls::ServerConfig::builder_with_provider(provider)
        .with_safe_default_protocol_versions()
        .map_err(|e| format!("Failed to configure TLS protocol versions: {e}"))?
        .with_no_client_auth()
        .with_single_cert(certs, key)
        .map_err(|e| format!("Failed to build rustls ServerConfig: {e}"))?;

    Ok(AgentIdentity {
        agent_id: cfg.agent_id,
        hostname,
        token: cfg.token,
        fingerprint_sha256,
        fingerprint_prefix,
        tls_config: Arc::new(server_cfg),
    })
}

pub fn default_config_dir() -> PathBuf {
    if let Ok(xdg) = std::env::var("XDG_CONFIG_HOME") {
        if !xdg.trim().is_empty() {
            return PathBuf::from(xdg).join("tessel-agent");
        }
    }
    if let Ok(home) = std::env::var("HOME") {
        if !home.trim().is_empty() {
            return PathBuf::from(home).join(".config").join("tessel-agent");
        }
    }
    PathBuf::from("/var/lib/tessel-agent")
}

pub fn format_sha256_fingerprint(der: &[u8]) -> String {
    let digest = Sha256::digest(der);
    digest
        .iter()
        .map(|b| format!("{b:02X}"))
        .collect::<Vec<_>>()
        .join(":")
}

fn generate_self_signed_cert(
    hostname: &str,
    cert_path: &Path,
    key_path: &Path,
) -> Result<(), String> {
    let mut params = CertificateParams::default();
    let mut dn = DistinguishedName::new();
    dn.push(DnType::CommonName, format!("Tessel Agent ({hostname})"));
    params.distinguished_name = dn;
    params.subject_alt_names = vec![
        SanType::DnsName(
            hostname
                .try_into()
                .unwrap_or_else(|_| "localhost".try_into().unwrap()),
        ),
        SanType::DnsName("localhost".try_into().unwrap()),
        SanType::IpAddress(std::net::IpAddr::V4(std::net::Ipv4Addr::LOCALHOST)),
    ];

    let key_pair = KeyPair::generate().map_err(|e| format!("Key generation failed: {e}"))?;
    let cert = params
        .self_signed(&key_pair)
        .map_err(|e| format!("Self-signed cert creation failed: {e}"))?;

    write_owner_only(cert_path, cert.pem().as_bytes())?;
    write_owner_only(key_path, key_pair.serialize_pem().as_bytes())?;
    Ok(())
}

fn load_pem_identity(
    cert_path: &Path,
    key_path: &Path,
) -> Result<(Vec<CertificateDer<'static>>, PrivateKeyDer<'static>), String> {
    let cert_file = fs::File::open(cert_path)
        .map_err(|e| format!("Failed to open {}: {e}", cert_path.display()))?;
    let mut cert_reader = BufReader::new(cert_file);
    let certs: Vec<CertificateDer<'static>> = rustls_pemfile::certs(&mut cert_reader)
        .collect::<Result<Vec<_>, _>>()
        .map_err(|e| format!("Failed to parse {}: {e}", cert_path.display()))?;

    let key_file = fs::File::open(key_path)
        .map_err(|e| format!("Failed to open {}: {e}", key_path.display()))?;
    let mut key_reader = BufReader::new(key_file);
    let key = rustls_pemfile::private_key(&mut key_reader)
        .map_err(|e| format!("Failed to parse {}: {e}", key_path.display()))?
        .ok_or_else(|| format!("No private key found in {}", key_path.display()))?;

    Ok((certs, key))
}

fn write_owner_only(path: &Path, bytes: &[u8]) -> Result<(), String> {
    fs::write(path, bytes).map_err(|e| format!("Failed to write {}: {e}", path.display()))?;
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        let perms = fs::Permissions::from_mode(0o600);
        let _ = fs::set_permissions(path, perms);
    }
    Ok(())
}

fn generate_agent_id() -> String {
    let mut rng = rand::thread_rng();
    let bytes: [u8; 8] = rng.gen();
    let hex: String = bytes.iter().map(|b| format!("{b:02x}")).collect();
    format!("linux-{hex}")
}

fn generate_pairing_token() -> String {
    const ALPHABET: &[u8] = b"ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    let mut rng = rand::thread_rng();
    let mut groups = Vec::with_capacity(4);
    for _ in 0..4 {
        let g: String = (0..4)
            .map(|_| ALPHABET[rng.gen_range(0..ALPHABET.len())] as char)
            .collect();
        groups.push(g);
    }
    format!("TESL-{}", groups.join("-"))
}

pub fn read_hostname() -> String {
    if let Ok(name) = fs::read_to_string("/etc/hostname") {
        let trimmed = name.trim();
        if !trimmed.is_empty() {
            return trimmed.to_string();
        }
    }
    std::env::var("HOSTNAME").unwrap_or_else(|_| "linux-host".to_string())
}
