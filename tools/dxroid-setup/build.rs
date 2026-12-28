fn main() {
    // Only tracked build inputs: never package work/, local binaries or game files.
    let files = std::process::Command::new("git")
        .args(["-C", "../..", "ls-files", "-z", "--", "LICENSE", "THIRD_PARTY_NOTICES.md",
               "src", "tools", ":!tools/dxroid-setup"])
        .output().expect("Git is required to build Setup");
    assert!(files.status.success(), "Build Setup from a Git checkout");
    println!("cargo:rerun-if-changed=../../.git/index");
    let mut kit = String::from("&[\n");
    for name in std::str::from_utf8(&files.stdout).unwrap().split_terminator('\0') {
        let path = std::fs::canonicalize(format!("../../{name}")).unwrap();
        println!("cargo:rerun-if-changed=../../{name}");
        kit.push_str(&format!("({name:?}, include_bytes!({path:?}) as &[u8]),\n"));
    }
    kit.push(']');
    let out = std::path::PathBuf::from(std::env::var_os("OUT_DIR").unwrap());
    std::fs::write(out.join("kit.rs"), kit).unwrap();

    let logo = "../../assets/dxroid.svg";
    println!("cargo:rerun-if-changed={logo}");
    std::fs::copy(logo, "ui/dxroid.svg").expect("Failed to copy DXRoid logo");
    tauri_build::build()
}
