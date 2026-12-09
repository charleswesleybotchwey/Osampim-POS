//! Sprint 5.4 — finds Osampim servers on the local network. The server answers a UDP broadcast on port 5001 with its name, id and web
//! port (see Osampim.Infrastructure.Onboarding.Discovery), so a till never needs the server's address typed in, and finds it again
//! when the server PC gets a new address.

use serde::Serialize;
use std::collections::HashMap;
use std::net::{IpAddr, Ipv4Addr, SocketAddr, UdpSocket};
use std::time::{Duration, Instant};

const PROBE: &[u8] = b"OSAMPIM-DISCOVER-1";
const PORT: u16 = 5001;

#[derive(Serialize, Clone)]
pub struct FoundServer {
    name: String,
    id: String,
    url: String,
    version: String,
}

#[tauri::command]
pub async fn discover_servers(timeout_ms: Option<u64>) -> Result<Vec<FoundServer>, String> {
    let ms = timeout_ms.unwrap_or(1500).clamp(300, 5000);
    tauri::async_runtime::spawn_blocking(move || scan(ms))
        .await
        .map_err(|e| e.to_string())?
}

/// The address this PC uses to reach the network (no packet is sent: "connecting" a UDP socket only picks the route).
fn local_ipv4() -> Option<Ipv4Addr> {
    let s = UdpSocket::bind("0.0.0.0:0").ok()?;
    s.connect("8.8.8.8:80").ok()?;
    match s.local_addr().ok()?.ip() {
        IpAddr::V4(ip) if !ip.is_loopback() => Some(ip),
        _ => None,
    }
}

fn targets() -> Vec<SocketAddr> {
    let mut t = vec![
        SocketAddr::from((Ipv4Addr::BROADCAST, PORT)),
        SocketAddr::from((Ipv4Addr::LOCALHOST, PORT)),
    ];
    // Windows sends 255.255.255.255 out of one adapter only; the subnet's own broadcast address (assuming the usual /24) reaches the rest.
    if let Some(ip) = local_ipv4() {
        let o = ip.octets();
        t.push(SocketAddr::from((Ipv4Addr::new(o[0], o[1], o[2], 255), PORT)));
    }
    t
}

fn scan(ms: u64) -> Result<Vec<FoundServer>, String> {
    let sock = UdpSocket::bind("0.0.0.0:0").map_err(|e| e.to_string())?;
    sock.set_broadcast(true).map_err(|e| e.to_string())?;
    sock.set_read_timeout(Some(Duration::from_millis(150))).map_err(|e| e.to_string())?;
    let targets = targets();
    let start = Instant::now();
    let deadline = start + Duration::from_millis(ms);
    let mut sent = 0;
    // id -> (server, answered over loopback)
    let mut found: HashMap<String, (FoundServer, bool)> = HashMap::new();
    let mut buf = [0u8; 2048];
    while Instant::now() < deadline {
        // Ask three times over the window: a broadcast can be lost on a busy Wi-Fi network.
        if sent < 3 && start.elapsed() >= Duration::from_millis(ms / 3 * sent) {
            for t in &targets {
                let _ = sock.send_to(PROBE, t);
            }
            sent += 1;
        }
        let (n, from) = match sock.recv_from(&mut buf) {
            Ok(x) => x,
            Err(_) => continue,
        };
        let Ok(v) = serde_json::from_slice::<serde_json::Value>(&buf[..n]) else { continue };
        if v.get("app").and_then(|a| a.as_str()) != Some("osampim") {
            continue;
        }
        let (Some(id), Some(port)) = (v.get("id").and_then(|x| x.as_str()), v.get("port").and_then(|x| x.as_u64())) else { continue };
        let IpAddr::V4(ip) = from.ip() else { continue };
        let loopback = ip.is_loopback();
        let server = FoundServer {
            name: v.get("name").and_then(|x| x.as_str()).unwrap_or("Osampim").chars().take(120).collect(),
            id: id.chars().take(64).collect(),
            url: format!("http://{}:{}", ip, port),
            version: v.get("version").and_then(|x| x.as_str()).unwrap_or("").chars().take(32).collect(),
        };
        // The server on this same PC is best reached as localhost, which never changes.
        let keep_existing = match found.get(&server.id) {
            Some((_, true)) => true,
            Some(_) => !loopback,
            None => false,
        };
        if !keep_existing {
            found.insert(server.id.clone(), (server, loopback));
        }
    }
    let mut list: Vec<FoundServer> = found.into_values().map(|(s, _)| s).collect();
    list.sort_by(|a, b| a.name.cmp(&b.name));
    Ok(list)
}
