#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
use std::ffi::OsString;
use std::fs;
use std::io::Read;
use std::os::windows::process::CommandExt;
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};
use std::sync::{Mutex, OnceLock};
use tauri::{AppHandle, Emitter, Manager};

const NO_WINDOW: u32 = 0x0800_0000;
const SCRIPTS: [&str; 3] = ["fetch_toolchain", "build_all", "make_data_folder"];

struct Running(Mutex<Option<u32>>);

const KIT: &[(&str, &[u8])] = include!(concat!(env!("OUT_DIR"), "/kit.rs"));

fn prepare(root: &Path) -> std::io::Result<fs::File> {
    fs::create_dir_all(root)?;
    let lock = fs::File::options().create(true).truncate(false).write(true).open(root.join("setup.lock"))?;
    lock.try_lock()?;
    for &(name, bytes) in KIT {
        let path = root.join(name);
        if fs::read(&path).as_deref().ok() != Some(bytes) {
            fs::create_dir_all(path.parent().unwrap())?;
            fs::write(path, bytes)?;
        }
    }
    Ok(lock)
}

fn repo_root() -> Result<PathBuf, String> {
    // Keep the workspace locked while Setup uses its scripts, tools and signing key.
    static WORKSPACE: OnceLock<Result<(PathBuf, fs::File), String>> = OnceLock::new();
    match WORKSPACE.get_or_init(|| {
        let base = std::env::var_os("LOCALAPPDATA").map(PathBuf::from)
            .filter(|p| p.is_absolute()).ok_or("Cannot locate Local AppData")?;
        let root = base.join("DXRoid");
        let lock = prepare(&root).map_err(|e| format!("Cannot prepare {}: {e}. Close other Setup windows and retry.", root.display()))?;
        Ok((root, lock))
    }) {
        Ok((root, _)) => Ok(root.clone()),
        Err(e) => Err(e.clone()),
    }
}

fn ps(root: &Path, script: &str, args: &[String]) -> Command {
    // fetch_toolchain runs before PowerShell 7 may exist, so it uses the built-in Windows PowerShell.
    let local = root.join("work").join("pwsh").join("pwsh.exe");
    let exe: OsString = if script == "fetch_toolchain" {
        PathBuf::from(std::env::var_os("SystemRoot").unwrap()).join(r"System32\WindowsPowerShell\v1.0\powershell.exe").into()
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

#[test]
fn standalone_setup() {
    let work = Path::new(env!("CARGO_MANIFEST_DIR")).ancestors().nth(2).unwrap().join("work");
    fs::create_dir_all(&work).unwrap();
    let sandbox = work.join(format!("setup-test-{}", std::process::id()));
    fs::create_dir(&sandbox).unwrap();
    let downloads = sandbox.join("Downloads");
    fs::create_dir(&downloads).unwrap();
    let root = sandbox.join("Local AppData/DXRoid");
    let lock = prepare(&root).unwrap();
    assert!(prepare(&root).is_err());
    drop(lock);
    let key = root.join("work/apk/debug.keystore");
    fs::create_dir_all(key.parent().unwrap()).unwrap();
    fs::write(&key, "test").unwrap();
    fs::remove_file(root.join("tools/local_tools.ps1")).unwrap();
    let out = Command::new(std::env::current_exe().unwrap())
        .current_dir(&downloads)
        .env("LOCALAPPDATA", root.parent().unwrap())
        .args(["--ignored", "--exact", "check_workspace"])
        .output().unwrap();
    assert!(out.status.success(), "{}", String::from_utf8_lossy(&out.stdout));
    assert_eq!(fs::read_to_string(key).unwrap(), "test");
    for name in ["tools/restore.bat", "tools/build_all.ps1", "tools/make_data_folder.ps1", "tools/local_tools.ps1", "src/PortRuntime/PortRuntime.csproj"] {
        assert!(root.join(name).is_file(), "missing {name}");
    }
    assert_eq!(fs::read_dir(downloads).unwrap().count(), 0);
    fs::remove_dir_all(sandbox).unwrap();
}

#[test]
#[ignore = "run by standalone_setup with isolated Local AppData"]
fn check_workspace() {
    let root = repo_root().unwrap();
    assert_eq!(root, std::env::current_dir().unwrap().parent().unwrap().join("Local AppData/DXRoid"));
    let out = ps(&root, "fetch_toolchain", &["-Check".into(), "-Il2cpp".into()]).output().unwrap();
    assert!(out.status.success(), "{}", String::from_utf8_lossy(&out.stderr));
    let items: Vec<serde_json::Value> = serde_json::from_slice(&out.stdout).unwrap();
    assert!(items.iter().any(|i| i["name"] == "Android SDK" && i["ok"] == false));
}

fn main() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .manage(Running(Mutex::new(None)))
        .invoke_handler(tauri::generate_handler![root, check, run, cancel, open_dir])
        .run(tauri::generate_context!())
        .expect("error while running DXRoid Setup");
}
