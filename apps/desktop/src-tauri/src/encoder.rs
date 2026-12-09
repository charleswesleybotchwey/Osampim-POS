//! Room-lock encoder bridge (Sprint 5.3).
//!
//! Hotel locks are written by their vendor's encoder, in the vendor's own secret format. Osampim does not write cards itself: the desktop app
//! runs the vendor's command-line encoder program, set up on this PC only, in `lock-encoder.json` in the app's config folder:
//!
//! ```json
//! {
//!   "program": "C:\\LockSystem\\encoder.exe",
//!   "issue": ["/issue", "/room={room}", "/from={from:yyyyMMddHHmm}", "/to={until:yyyyMMddHHmm}", "/name={guest}"],
//!   "erase": ["/erase"],
//!   "read": ["/read"],
//!   "cardPrefix": "CARD=",
//!   "timeoutSeconds": 60
//! }
//! ```
//!
//! The web app can only name the action (issue, erase, read) and pass checked values; it can never choose the program or its arguments.
//! The program runs directly (no shell), once per card.

use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct EncoderConfig {
    pub program: String,
    #[serde(default)]
    pub issue: Vec<String>,
    #[serde(default)]
    pub erase: Vec<String>,
    #[serde(default)]
    pub read: Vec<String>,
    #[serde(default)]
    pub card_prefix: Option<String>,
    #[serde(default)]
    pub timeout_seconds: Option<u64>,
}

/// Values the web app passes for one card. Times are local, `yyyy-MM-ddTHH:mm`.
#[derive(Debug, Clone, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct EncodeValues {
    #[serde(default)]
    pub room: String,
    #[serde(default)]
    pub from: String,
    #[serde(default)]
    pub until: String,
    #[serde(default)]
    pub guest: String,
    #[serde(default)]
    pub card: String,
    #[serde(default)]
    pub count: u32,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct EncoderResult {
    pub ok: bool,
    pub card: Option<String>,
    pub output: String,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct EncoderStatus {
    pub configured: bool,
    pub program_found: bool,
    pub actions: Vec<String>,
    pub config_path: String,
    pub problem: Option<String>,
}

fn is_room(s: &str) -> bool {
    !s.is_empty() && s.len() <= 10 && s.chars().all(|c| c.is_ascii_alphanumeric() || c == '-')
}

fn is_card(s: &str) -> bool {
    !s.is_empty() && s.len() <= 64 && s.chars().all(|c| c.is_ascii_alphanumeric() || c == '-' || c == ':')
}

/// Letters, digits, spaces and . ' - only (ASCII), at most 24 characters.
pub fn clean_guest(s: &str) -> String {
    let kept: String = s.chars().filter(|c| c.is_ascii_alphanumeric() || matches!(c, ' ' | '.' | '\'' | '-')).collect();
    let squeezed = kept.split_whitespace().collect::<Vec<_>>().join(" ");
    squeezed.chars().take(24).collect::<String>().trim_end().to_string()
}

/// Splits `yyyy-MM-ddTHH:mm` into its numbers (checked ranges).
pub fn parse_time(s: &str) -> Option<(u32, u32, u32, u32, u32)> {
    let b = s.as_bytes();
    if b.len() != 16 || b[4] != b'-' || b[7] != b'-' || b[10] != b'T' || b[13] != b':' { return None; }
    let num = |a: usize, z: usize| -> Option<u32> { s.get(a..z)?.parse::<u32>().ok() };
    let (y, mo, d, h, mi) = (num(0, 4)?, num(5, 7)?, num(8, 10)?, num(11, 13)?, num(14, 16)?);
    if !(2000..=2099).contains(&y) || !(1..=12).contains(&mo) || !(1..=31).contains(&d) || h > 23 || mi > 59 { return None; }
    Some((y, mo, d, h, mi))
}

/// Formats a time with the tokens yyyy, yy, MM, dd, HH, mm (anything else is copied).
pub fn format_time(t: (u32, u32, u32, u32, u32), fmt: &str) -> String {
    let (y, mo, d, h, mi) = t;
    let mut out = String::new();
    let mut rest = fmt;
    while !rest.is_empty() {
        let (token, value) = if rest.starts_with("yyyy") { (4, format!("{y:04}")) }
            else if rest.starts_with("yy") { (2, format!("{:02}", y % 100)) }
            else if rest.starts_with("MM") { (2, format!("{mo:02}")) }
            else if rest.starts_with("dd") { (2, format!("{d:02}")) }
            else if rest.starts_with("HH") { (2, format!("{h:02}")) }
            else if rest.starts_with("mm") { (2, format!("{mi:02}")) }
            else { let c = rest.chars().next().unwrap(); (c.len_utf8(), c.to_string()) };
        out.push_str(&value);
        rest = &rest[token..];
    }
    out
}

/// Fills the configured arguments: {room} {guest} {count} {card} {from:FORMAT} {until:FORMAT} (FORMAT defaults to yyyyMMddHHmm).
/// A placeholder needing a value that is missing or not acceptable is an error, so nothing half-filled reaches the encoder.
pub fn expand(args: &[String], v: &EncodeValues) -> Result<Vec<String>, String> {
    let mut out = Vec::with_capacity(args.len());
    for arg in args {
        let mut s = String::new();
        let mut rest = arg.as_str();
        while let Some(open) = rest.find('{') {
            s.push_str(&rest[..open]);
            let close = rest[open..].find('}').ok_or_else(|| format!("Unclosed {{ in \"{arg}\""))? + open;
            let token = &rest[open + 1..close];
            let (name, fmt) = match token.split_once(':') { Some((n, f)) => (n, f), None => (token, "yyyyMMddHHmm") };
            let value = match name {
                "room" => { if !is_room(&v.room) { return Err("The room number is not one the encoder can take.".into()); } v.room.clone() }
                "guest" => clean_guest(&v.guest),
                "count" => { if !(1..=9).contains(&v.count) { return Err("Cut 1 to 9 cards at a time.".into()); } v.count.to_string() }
                "card" => { if !is_card(&v.card) { return Err("The card number is not one the encoder can take.".into()); } v.card.clone() }
                "from" => format_time(parse_time(&v.from).ok_or("The start time is not valid.")?, fmt),
                "until" => format_time(parse_time(&v.until).ok_or("The end time is not valid.")?, fmt),
                other => return Err(format!("Unknown placeholder {{{other}}} in lock-encoder.json")),
            };
            s.push_str(&value);
            rest = &rest[close + 1..];
        }
        s.push_str(rest);
        out.push(s);
    }
    Ok(out)
}

/// The card number in the encoder's output: what follows the prefix, up to the end of the word.
pub fn find_card(output: &str, prefix: Option<&str>) -> Option<String> {
    let prefix = prefix?;
    if prefix.is_empty() { return None; }
    let at = output.find(prefix)? + prefix.len();
    let card: String = output[at..].chars().take_while(|c| c.is_ascii_alphanumeric() || *c == '-' || *c == ':').collect();
    if card.is_empty() { None } else { Some(card) }
}

pub fn args_for<'a>(cfg: &'a EncoderConfig, action: &str) -> Result<&'a [String], String> {
    let list = match action { "issue" => &cfg.issue, "erase" => &cfg.erase, "read" => &cfg.read, _ => return Err("Unknown encoder action.".into()) };
    if list.is_empty() { return Err(format!("The encoder is not set up to {action} cards (lock-encoder.json).")); }
    Ok(list)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn vals() -> EncodeValues {
        EncodeValues { room: "204".into(), from: "2026-12-17T14:05".into(), until: "2026-12-19T12:00".into(), guest: "Ama  Mensah; rm -rf /".into(), card: "".into(), count: 2 }
    }

    #[test]
    fn fills_placeholders_with_formats() {
        let args: Vec<String> = ["/issue", "/room={room}", "/from={from:yyyyMMddHHmm}", "/to={until:dd/MM/yy HH:mm}", "/n={guest}", "{count}"].iter().map(|s| s.to_string()).collect();
        let out = expand(&args, &vals()).unwrap();
        assert_eq!(out, vec!["/issue", "/room=204", "/from=202612171405", "/to=19/12/26 12:00", "/n=Ama Mensah rm -rf", "2"]);
    }

    #[test]
    fn refuses_bad_values() {
        let args = vec!["{room}".to_string()];
        let mut v = vals();
        v.room = "2 04".into();
        assert!(expand(&args, &v).is_err());
        v.room = "204".into();
        v.from = "2026-13-01T00:00".into();
        assert!(expand(&vec!["{from}".to_string()], &v).is_err());
        assert!(expand(&vec!["{shell}".to_string()], &v).is_err());
        assert!(expand(&vec!["{card}".to_string()], &v).is_err());
        v.count = 12;
        assert!(expand(&vec!["{count}".to_string()], &v).is_err());
    }

    #[test]
    fn reads_card_numbers() {
        assert_eq!(find_card("OK\r\nCARD=04A1B2C3 written", Some("CARD=")), Some("04A1B2C3".into()));
        assert_eq!(find_card("done", Some("CARD=")), None);
        assert_eq!(find_card("CARD=1234", None), None);
    }

    #[test]
    fn guest_names_are_cleaned() {
        assert_eq!(clean_guest("Kwame \"K\" Owusu-Ansah & Sons Ltd Ghana"), "Kwame K Owusu-Ansah Sons");
    }
}
