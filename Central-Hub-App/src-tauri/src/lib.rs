mod cli_bridge;
mod fs_hub;
mod http_net;
mod storage;

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .invoke_handler(tauri::generate_handler![
            cli_bridge::check_cli_tool,
            cli_bridge::cli_run_process,
            cli_bridge::cli_codex_turn,
            fs_hub::read_hub_file,
            fs_hub::detect_monorepo_hub_dir,
            storage::get_app_data_dir,
            storage::load_settings,
            storage::save_settings,
            storage::load_sessions,
            storage::save_sessions,
            storage::read_import_file,
            storage::write_export_file,
            storage::set_secret,
            storage::has_secret,
            storage::delete_secret,
            storage::read_ais_cache,
            storage::write_ais_cache,
            storage::clear_ais_cache,
            http_net::http_json_request,
            http_net::http_stream_request,
            http_net::safe_fetch_web_page,
            http_net::brave_web_search,
        ])
        .run(tauri::generate_context!())
        .expect("error while running Central Hub application");
}
