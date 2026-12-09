//! Tauri commands for the lock encoder bridge and the customer display window (Sprint 5.3).

use std::io::Read;
use std::path::PathBuf;
use std::process::{Command, Stdio};
use std::time::{Duration, Instant};

use tauri::{AppHandle, Manager, WebviewUrl, WebviewWindowBuilder};

use crate::encoder::{args_for, expand, find_card, EncodeValues, EncoderConfig, EncoderResult, EncoderStatus};

fn config_path(app: &AppHandle) -> Result<PathBuf, String> {
    Ok(app.path().app_config_dir().map_err(|e| e.to_string())?.join("lock-encoder.json"))
}

fn load(app: &AppHandle) -> Result<(EncoderConfig, PathBuf), String> {
    let path = config_path(app)?;
    let text = std::fs::read_to_string(&path).map_err(|_| format!("The lock encoder is not set up on this computer ({} is missing).", path.display()))?;
    let cfg: EncoderConfig = serde_json::from_str(&text).map_err(|e| format!("{} cannot be read: {e}", path.display()))?;
    Ok((cfg, path))
}

#[tauri::command]
pub fn encoder_status(app: AppHandle) -> EncoderStatus {
    let path = config_path(&app).map(|p| p.display().to_string()).unwrap_or_default();
    match load(&app) {
        Ok((cfg, _)) => {
            let found = std::path::Path::new(&cfg.program).is_file();
            let actions = [("issue", &cfg.issue), ("erase", &cfg.erase), ("read", &cfg.read)].iter().filter(|(_, a)| !a.is_empty()).map(|(n, _)| n.to_string()).collect();
            EncoderStatus { configured: true, program_found: found, actions, config_path: path,
                problem: if found { None } else { Some(format!("The encoder program {} was not found.", cfg.program)) } }
        }
        Err(e) => EncoderStatus { configured: false, program_found: false, actions: vec![], config_path: path, problem: Some(e) },
    }
}

/// Runs the encoder once: issue (cut a key), erase or read. Blocks until it finishes or its time runs out.
#[tauri::command(async)]
pub fn encoder_run(app: AppHandle, action: String, values: EncodeValues) -> Result<EncoderResult, String> {
    let (cfg, _) = load(&app)?;
    let args = expand(args_for(&cfg, &action)?, &values)?;
    let mut child = Command::new(&cfg.program)
        .args(&args)
        .stdin(Stdio::null()).stdout(Stdio::piped()).stderr(Stdio::piped())
        .spawn()
        .map_err(|e| format!("Cannot start the encoder program: {e}"))?;
    let limit = Duration::from_secs(cfg.timeout_seconds.unwrap_or(60).clamp(5, 300));
    let started = Instant::now();
    let status = loop {
        if let Some(s) = child.try_wait().map_err(|e| e.to_string())? { break s; }
        if started.elapsed() > limit {
            let _ = child.kill();
            let _ = child.wait();
            return Err(format!("The encoder did not finish within {} seconds (is a card on the encoder?).", limit.as_secs()));
        }
        std::thread::sleep(Duration::from_millis(100));
    };
    let mut out = String::new();
    if let Some(mut o) = child.stdout.take() { let _ = o.read_to_string(&mut out); }
    if let Some(mut e) = child.stderr.take() { let mut err = String::new(); let _ = e.read_to_string(&mut err); if !err.trim().is_empty() { out.push('\n'); out.push_str(&err); } }
    let output: String = out.trim().chars().take(2000).collect();
    Ok(EncoderResult { ok: status.success(), card: find_card(&output, cfg.card_prefix.as_deref()), output })
}

/// Opens (or brings back) the customer-facing window, full screen on a second monitor when there is one.
#[tauri::command]
pub fn open_customer_display(app: AppHandle) -> Result<(), String> {
    if let Some(w) = app.get_webview_window("display") {
        let _ = w.show();
        let _ = w.set_focus();
        return Ok(());
    }
    let window = WebviewWindowBuilder::new(&app, "display", WebviewUrl::App("display".into()))
        .title("Customer display")
        .inner_size(1024.0, 600.0)
        .build()
        .map_err(|e| e.to_string())?;
    if let Ok(monitors) = window.available_monitors() {
        if monitors.len() > 1 {
            let second = &monitors[1];
            let _ = window.set_position(*second.position());
            let _ = window.set_fullscreen(true);
        }
    }
    Ok(())
}
