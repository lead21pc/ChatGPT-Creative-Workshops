param([ValidateSet('dev','build','test','check')][string]$Action='dev')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $taskRoot
$env:CARGO_HOME=Join-Path $taskRoot '.local\cargo-home'
$env:CARGO_TARGET_DIR=Join-Path $taskRoot 'src-tauri\target'
$env:TEMP=Join-Path $taskRoot '.local\tmp'
$env:TMP=$env:TEMP
$env:RUSTUP_NO_UPDATE_CHECK='1'
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
switch($Action){
  'test' { cargo test --manifest-path src-tauri/Cargo.toml }
  'check' { cargo check --manifest-path src-tauri/Cargo.toml }
  'build' { node node_modules/@tauri-apps/cli/tauri.js build --debug --no-bundle }
  'dev' { node node_modules/@tauri-apps/cli/tauri.js dev }
}
exit $LASTEXITCODE
