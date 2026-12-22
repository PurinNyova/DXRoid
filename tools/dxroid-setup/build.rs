fn main() {
    let logo = "../../assets/dxroid.svg";
    println!("cargo:rerun-if-changed={logo}");
    std::fs::copy(logo, "ui/dxroid.svg").expect("Failed to copy DXRoid logo");
    tauri_build::build()
}
