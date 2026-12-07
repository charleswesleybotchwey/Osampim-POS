//! Osampim POS desktop shell: a window around the web app plus native printing (see printing.rs).

mod printing;

#[tauri::command]
fn app_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_opener::init())
        .invoke_handler(tauri::generate_handler![app_version, printing::print_tcp, printing::print_raw])
        .run(tauri::generate_context!())
        .expect("error while running Osampim POS");
}
