//! Receipt printing for the desktop shell.
//!
//! Two transports:
//! * `print_tcp`  – raw bytes to a network printer (ESC/POS over port 9100). Works on every OS.
//! * `print_raw`  – raw bytes to a Windows printer queue by name (USB/serial printers installed with the
//!                  vendor driver or the generic "Generic / Text Only" driver). Uses the spooler RAW datatype.
//!
//! Both are invoked from the web app with the ESC/POS bytes it builds (apps/web/src/lib/escpos.ts).

use std::io::Write;
use std::net::{TcpStream, ToSocketAddrs};
use std::time::Duration;

#[tauri::command]
pub fn print_tcp(host: String, port: u16, data: Vec<u8>) -> Result<(), String> {
    let addr = (host.as_str(), port)
        .to_socket_addrs()
        .map_err(|e| format!("Bad printer address {host}:{port}: {e}"))?
        .next()
        .ok_or_else(|| format!("Printer address {host}:{port} did not resolve"))?;
    let mut stream = TcpStream::connect_timeout(&addr, Duration::from_secs(3))
        .map_err(|e| format!("Cannot reach printer {host}:{port}: {e}"))?;
    stream.set_write_timeout(Some(Duration::from_secs(5))).ok();
    stream.write_all(&data).map_err(|e| format!("Printer {host}:{port} rejected the job: {e}"))?;
    stream.flush().ok();
    Ok(())
}

#[cfg(windows)]
#[tauri::command]
pub fn print_raw(printer: String, data: Vec<u8>) -> Result<(), String> {
    use windows_sys::Win32::Foundation::HANDLE;
    use windows_sys::Win32::Graphics::Printing::{
        ClosePrinter, EndDocPrinter, EndPagePrinter, OpenPrinterW, StartDocPrinterW, StartPagePrinter, WritePrinter, DOC_INFO_1W,
    };

    fn wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }

    unsafe {
        let mut handle: HANDLE = 0 as HANDLE;
        let name = wide(&printer);
        if OpenPrinterW(name.as_ptr() as _, &mut handle, std::ptr::null()) == 0 {
            return Err(format!("Printer '{printer}' not found or not accessible"));
        }
        let doc_name = wide("Osampim receipt");
        let datatype = wide("RAW");
        let info = DOC_INFO_1W {
            pDocName: doc_name.as_ptr() as _,
            pOutputFile: std::ptr::null_mut(),
            pDatatype: datatype.as_ptr() as _,
        };
        if StartDocPrinterW(handle, 1, &info as *const DOC_INFO_1W as _) == 0 {
            ClosePrinter(handle);
            return Err(format!("Printer '{printer}' refused the document"));
        }
        if StartPagePrinter(handle) == 0 {
            EndDocPrinter(handle);
            ClosePrinter(handle);
            return Err("StartPagePrinter failed".into());
        }
        let mut written: u32 = 0;
        let ok = WritePrinter(handle, data.as_ptr() as _, data.len() as u32, &mut written);
        EndPagePrinter(handle);
        EndDocPrinter(handle);
        ClosePrinter(handle);
        if ok == 0 || written as usize != data.len() {
            return Err(format!("Printer '{printer}' accepted {written} of {} bytes", data.len()));
        }
    }
    Ok(())
}

#[cfg(not(windows))]
#[tauri::command]
pub fn print_raw(printer: String, _data: Vec<u8>) -> Result<(), String> {
    Err(format!("Direct spooler printing to '{printer}' is only available on Windows; use a network printer (TCP) here"))
}
