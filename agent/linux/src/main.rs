use std::path::PathBuf;
use std::sync::Arc;
use tessel_agent::identity::{default_config_dir, load_or_create_identity};
use tessel_agent::mdns::{MdnsAdvertisement, MdnsResponder};
use tessel_agent::protocol::DEFAULT_PORT;
use tessel_agent::server::{run_server, LiveLinuxTelemetrySource};
use tokio::net::TcpListener;
use tokio::sync::watch;

struct CliOptions {
    bind: String,
    port: u16,
    token: Option<String>,
    config_dir: PathBuf,
    no_mdns: bool,
    status_only: bool,
}

fn parse_args() -> Result<CliOptions, String> {
    let mut opts = CliOptions {
        bind: "0.0.0.0".to_string(),
        port: std::env::var("TESSEL_AGENT_PORT")
            .ok()
            .and_then(|v| v.parse::<u16>().ok())
            .unwrap_or(DEFAULT_PORT),
        token: std::env::var("TESSEL_AGENT_TOKEN").ok(),
        config_dir: std::env::var("TESSEL_AGENT_CONFIG_DIR")
            .ok()
            .map(PathBuf::from)
            .unwrap_or_else(default_config_dir),
        no_mdns: false,
        status_only: false,
    };

    let mut args = std::env::args().skip(1);
    while let Some(arg) = args.next() {
        match arg.as_str() {
            "status" => opts.status_only = true,
            "--bind" => {
                opts.bind = args.next().ok_or("Missing value for --bind")?;
            }
            "--port" => {
                let raw = args.next().ok_or("Missing value for --port")?;
                opts.port = raw.parse::<u16>().map_err(|_| format!("Invalid port: {raw}"))?;
            }
            "--token" => {
                opts.token = Some(args.next().ok_or("Missing value for --token")?);
            }
            "--config-dir" => {
                opts.config_dir = PathBuf::from(args.next().ok_or("Missing value for --config-dir")?);
            }
            "--no-mdns" => opts.no_mdns = true,
            "-h" | "--help" => {
                println!(
                    "tessel-agent {} (tessel-wire/1)\n\nUSAGE:\n  tessel-agent [status] [--bind 0.0.0.0] [--port 7483] [--token <token>] [--config-dir <path>] [--no-mdns]",
                    env!("CARGO_PKG_VERSION")
                );
                std::process::exit(0);
            }
            other => return Err(format!("Unknown argument: {other}")),
        }
    }
    Ok(opts)
}

#[tokio::main]
async fn main() {
    let opts = match parse_args() {
        Ok(o) => o,
        Err(e) => {
            eprintln!("error: {e}");
            std::process::exit(2);
        }
    };

    let identity = match load_or_create_identity(&opts.config_dir, opts.token.as_deref()) {
        Ok(id) => id,
        Err(e) => {
            eprintln!("error: {e}");
            std::process::exit(1);
        }
    };

    println!("Tessel Agent {} (tessel-wire/1)", env!("CARGO_PKG_VERSION"));
    println!("  Hostname:    {}", identity.hostname);
    println!("  Agent ID:    {}", identity.agent_id);
    println!("  Listen:      {}:{}", opts.bind, opts.port);
    println!("  Fingerprint: {}", identity.fingerprint_sha256);
    println!("  Token:       {}", identity.token);

    if opts.status_only {
        return;
    }

    let listener = match TcpListener::bind((opts.bind.as_str(), opts.port)).await {
        Ok(l) => l,
        Err(e) => {
            eprintln!("error: failed to bind {}:{}: {e}", opts.bind, opts.port);
            std::process::exit(1);
        }
    };

    let _mdns = if !opts.no_mdns {
        MdnsResponder::try_start(MdnsAdvertisement {
            agent_id: identity.agent_id.clone(),
            hostname: identity.hostname.clone(),
            os_kind: "linux".to_string(),
            fingerprint_prefix: identity.fingerprint_prefix.clone(),
            port: opts.port,
        })
    } else {
        None
    };

    let source = Arc::new(LiveLinuxTelemetrySource::new());
    let (shutdown_tx, shutdown_rx) = watch::channel(false);

    tokio::spawn(async move {
        let _ = tokio::signal::ctrl_c().await;
        let _ = shutdown_tx.send(true);
    });

    if let Err(e) = run_server(listener, identity, source, shutdown_rx).await {
        eprintln!("error: server exited with error: {e}");
        std::process::exit(1);
    }
}
