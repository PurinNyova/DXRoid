#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
use std::ffi::OsString;
use std::io::Read;
use std::os::windows::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};
use std::sync::Mutex;
use tauri::{AppHandle, Emitter, Manager};

const NO_WINDOW: u32 = 0x0800_0000;
const SCRIPTS: [&str; 3] = ["fetch_toolchain", "build_all", "make_data_folder"];

struct Running(Mutex<Option<u32>>);

fn repo_root() -> Result<PathBuf, String> {
    let starts = [std::env::current_exe().ok(), std::env::current_dir().ok()];
    for s in starts.into_iter().flatten() {
        if let Some(d) = s.ancestors().find(|d| d.join("tools").join("build_all.ps1").exists()) {
            return Ok(d.to_path_buf());
        }
    }
    Err("Put dxroid-setup.exe inside the DXRoid build kit folder (the one with tools\\ in it).".into())
}

fn ps(root: &Path, script: &str, args: &[String]) -> Command {
    // fetch_toolchain runs before PowerShell 7 may exist, so it uses the built-in Windows PowerShell.
    let local = root.join("work").join("pwsh").join("pwsh.exe");
    let exe: OsString = if script == "fetch_toolchain" {
        "powershell.exe".into()
    } else if local.exists() {
        local.into()
    } else {
        "pwsh".into()
    };
    let mut c = Command::new(exe);
    c.current_dir(root)
        .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File"])
        .arg(root.join("tools").join(format!("{script}.ps1")))
        .args(args)
        .creation_flags(NO_WINDOW);
    c
}

// Streams output as lines; a line ended by a bare \r (progress bars) is flagged so the UI overwrites it.
fn pump(app: AppHandle, mut r: impl Read) {
    let (mut line, mut cr, mut b) = (Vec::new(), false, [0u8; 4096]);
    let emit = |l: &mut Vec<u8>, cr: bool| {
        let _ = app.emit("log", serde_json::json!({ "line": String::from_utf8_lossy(l), "cr": cr }));
        l.clear();
    };
    while let Ok(n) = r.read(&mut b) {
        if n == 0 {
            break;
        }
        for &c in &b[..n] {
            if cr && c != b'\n' {
                emit(&mut line, true);
            }
            cr = c == b'\r';
            match c {
                b'\n' => emit(&mut line, false),
                b'\r' => {}
                _ => line.push(c),
            }
        }
    }
    if !line.is_empty() {
        emit(&mut line, false);
    }
}

#[tauri::command]
fn root() -> Result<String, String> {
    Ok(repo_root()?.display().to_string())
}

#[tauri::command]
async fn check(il2cpp: bool) -> Result<serde_json::Value, String> {
    let root = repo_root()?;
    let mut args = vec!["-Check".to_string()];
    if il2cpp {
        args.push("-Il2cpp".into());
    }
    let out = ps(&root, "fetch_toolchain", &args).output().map_err(|e| e.to_string())?;
    serde_json::from_slice(&out.stdout)
        .map_err(|_| format!("toolchain check failed: {}", String::from_utf8_lossy(&out.stderr)))
}

/// Runs the scripts in order, stopping at the first failure. Returns the failing exit code or 0.
#[tauri::command]
async fn run(app: AppHandle, jobs: Vec<(String, Vec<String>)>) -> Result<i32, String> {
    let root = repo_root()?;
    if let Some((bad, _)) = jobs.iter().find(|(s, _)| !SCRIPTS.contains(&s.as_str())) {
        return Err(format!("unknown script {bad}"));
    }
    tauri::async_runtime::spawn_blocking(move || {
        for (script, args) in jobs {
            let _ = app.emit("log", serde_json::json!({ "line": format!(">> {script}.ps1 {}", args.join(" ")), "cr": false }));
            let mut child = ps(&root, &script, &args)
                .stdin(Stdio::null())
                .stdout(Stdio::piped())
                .stderr(Stdio::piped())
                .spawn()
                .map_err(|e| format!("cannot start PowerShell: {e}"))?;
            *app.state::<Running>().0.lock().unwrap() = Some(child.id());
            let (a, b) = (app.clone(), app.clone());
            let (out, err) = (child.stdout.take().unwrap(), child.stderr.take().unwrap());
            let t1 = std::thread::spawn(move || pump(a, out));
            let t2 = std::thread::spawn(move || pump(b, err));
            let status = child.wait().map_err(|e| e.to_string())?;
            let _ = (t1.join(), t2.join());
            *app.state::<Running>().0.lock().unwrap() = None;
            if !status.success() {
                return Ok(status.code().unwrap_or(-1));
            }
        }
        Ok(0)
    })
    .await
    .map_err(|e| e.to_string())?
}

#[tauri::command]
fn cancel(state: tauri::State<Running>) {
    if let Some(pid) = *state.0.lock().unwrap() {
        // /T: the scripts spawn dotnet, java, curl and so on.
        let _ = Command::new("taskkill").args(["/T", "/F", "/PID", &pid.to_string()]).creation_flags(NO_WINDOW).status();
    }
}

#[tauri::command]
fn open_dir(path: String) -> Result<(), String> {
    let root = repo_root()?;
    let p = root.join(&path); // relative paths are under the kit; absolute ones replace root
    std::fs::create_dir_all(&p).map_err(|e| e.to_string())?;
    Command::new("explorer.exe").arg(p).spawn().map_err(|e| e.to_string())?;
    Ok(())
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .manage(Running(Mutex::new(None)))
        .invoke_handler(tauri::generate_handler![root, check, run, cancel, open_dir])
        .run(tauri::generate_context!())
        .expect("error while running DXRoid Setup");
}
