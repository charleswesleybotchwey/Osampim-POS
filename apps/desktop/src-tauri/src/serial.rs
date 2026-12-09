//! Serial devices on the till (Sprint 5.3): scales and pole displays on COM ports (USB-serial adapters included).
//! The web app builds the bytes and reads the weight; this only opens the port, writes and reads.

use std::io::{Read, Write};
use std::time::{Duration, Instant};

fn open(port: &str, baud: u32) -> Result<Box<dyn serialport::SerialPort>, String> {
    if port.is_empty() || port.len() > 64 { return Err("No serial port given".into()); }
    serialport::new(port, baud)
        .timeout(Duration::from_millis(100))
        .open()
        .map_err(|e| format!("Cannot open {port}: {e}"))
}

#[tauri::command]
pub fn serial_ports() -> Result<Vec<String>, String> {
    serialport::available_ports().map(|ps| ps.into_iter().map(|p| p.port_name).collect()).map_err(|e| format!("Cannot list serial ports: {e}"))
}

/// Writes `send` (may be empty), then reads for `wait_ms` (at most 4 KB). Used for scales: some stream their weight, some answer a request.
#[tauri::command(async)]
pub fn serial_exchange(port: String, baud: u32, send: Vec<u8>, wait_ms: u64) -> Result<Vec<u8>, String> {
    let mut p = open(&port, baud)?;
    let _ = p.clear(serialport::ClearBuffer::Input);
    if !send.is_empty() { p.write_all(&send).map_err(|e| format!("{port}: {e}"))?; let _ = p.flush(); }
    let deadline = Instant::now() + Duration::from_millis(wait_ms.clamp(50, 3000));
    let mut out = Vec::new();
    let mut buf = [0u8; 256];
    while Instant::now() < deadline && out.len() < 4096 {
        match p.read(&mut buf) {
            Ok(0) => {}
            Ok(n) => out.extend_from_slice(&buf[..n]),
            Err(e) if e.kind() == std::io::ErrorKind::TimedOut => {}
            Err(e) => return Err(format!("{port}: {e}")),
        }
    }
    Ok(out)
}

/// Writes bytes and closes (pole displays).
#[tauri::command(async)]
pub fn serial_write(port: String, baud: u32, data: Vec<u8>) -> Result<(), String> {
    if data.len() > 4096 { return Err("Too much to send".into()); }
    let mut p = open(&port, baud)?;
    p.write_all(&data).map_err(|e| format!("{port}: {e}"))?;
    let _ = p.flush();
    Ok(())
}
