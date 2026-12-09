//! Osampim POS desktop shell: a window around the web app plus native printing (printing.rs), serial scales and pole displays (serial.rs),
//! the room-lock encoder bridge (encoder.rs), the customer display window (hardware.rs) and finding the server on the network (discovery.rs).

mod discovery;
mod encoder;
mod hardware;
mod printing;
mod serial;

#[tauri::command]
fn app_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_opener::init())
        .invoke_handler(tauri::generate_handler![
            app_version,
            discovery::discover_servers,
            printing::print_tcp,
            printing::print_raw,
            serial::serial_ports,
            serial::serial_exchange,
            serial::serial_write,
            hardware::encoder_status,
            hardware::encoder_run,
            hardware::open_customer_display
        ])
        .run(tauri::generate_context!())
        .expect("error while running Osampim POS");
}
