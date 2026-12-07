//! Osampim POS desktop shell.
//!
//! Phase 1: a window around the web app. Later phases add Tauri commands for
//! ESC/POS receipt printing, cash-drawer kick, kiosk mode and a second
//! customer-facing window.

#[tauri::command]
fn app_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

/// Placeholder for Phase 2: raw ESC/POS bytes to a Windows printer by name.
#[tauri::command]
fn print_raw(printer: String, _data: Vec<u8>) -> Result<(), String> {
    Err(format!("Raw printing to '{printer}' is implemented in Phase 2"))
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_opener::init())
        .invoke_handler(tauri::generate_handler![app_version, print_raw])
        .run(tauri::generate_context!())
        .expect("error while running Osampim POS");
}
