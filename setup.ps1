# Downloads the speech and AI parts, checks each one against a known fingerprint, and builds Barnaby.
# Everything goes into this folder; nothing is installed into Windows and no administrator rights are needed.
#   -Brain small    1.1 GB, Apache 2.0 license (the default)
#   -Brain large    2.1 GB, smarter, but its license allows non-commercial use only
#   -Brain none     no AI for free questions; every built-in command still works
#   -Shortcut       also puts a shortcut on the desktop
param([ValidateSet('small', 'large', 'none')][string]$Brain = 'small', [switch]$Shortcut)
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot 'app'
$store = Join-Path $PSScriptRoot 'downloads'
$hub = 'https://huggingface.co'
New-Item -ItemType Directory -Force $app, $store | Out-Null

# Returns the path of a downloaded file, or stops if it is not exactly the expected one.
function Get-Part([string]$Name, [string]$Url, [string]$Sha256) {
  $path = Join-Path $store $Name
  if (-not (Test-Path $path)) {
    Write-Host "Downloading $Name"
    # A partial file is carried on with, so an interrupted setup can simply be run again.
    & curl.exe --location --fail --silent --show-error --retry 3 --continue-at - --output "$path.part" $Url
    if ($LASTEXITCODE -ne 0) { throw "Downloading $Name failed. Check the internet connection and run setup again." }
    Move-Item "$path.part" $path
  }
  if ((Get-FileHash $path -Algorithm SHA256).Hash -ne $Sha256) {
    Remove-Item $path
    throw "$Name is not the file this setup expects, so it was thrown away. Run setup again; if it keeps happening, please open an issue."
  }
  $path
}

# Unpacks one folder of a zip into app\<To>.
function Expand-Part([string]$Zip, [string]$From, [string]$To) {
  $temp = Join-Path $store ('unpack-' + $To)
  if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [IO.Compression.ZipFile]::ExtractToDirectory($Zip, $temp)
  New-Item -ItemType Directory -Force "$app\$To" | Out-Null
  Copy-Item (Join-Path $temp $From) "$app\$To" -Recurse -Force
  Remove-Item $temp -Recurse -Force
}

# The speech and AI programs need Microsoft's C++ runtime. Use the copy Windows already has, if any.
function Add-Runtime([string]$Folder, [string[]]$Files) {
  $missing = $Files | Where-Object { -not (Test-Path "$env:WINDIR\System32\$_") -and -not (Test-Path "$app\$Folder\$_") }
  if (-not $missing) { return $true }
  $package = Get-AppxPackage Microsoft.VCLibs.140.00.UWPDesktop | Where-Object Architecture -eq 'X64' | Select-Object -First 1
  if (-not $package) { return $false }
  foreach ($file in $missing) {
    $from = Join-Path $package.InstallLocation $file
    if (-not (Test-Path $from)) { return $false }
    Copy-Item $from "$app\$Folder"
  }
  $true
}

# Fast listening: Vosk, and its small English model
if (-not (Test-Path "$app\vosk\libvosk.dll")) {
  $zip = Get-Part 'vosk.zip' 'https://api.nuget.org/v3-flatcontainer/vosk/0.3.38/vosk.0.3.38.nupkg' 'd01f96e306f3b6abd68bd0eef6d8aacb15c870b7873a74074c775b13dd50397f'
  Expand-Part $zip 'build\lib\win-x64\*.dll' 'vosk'
}
if (-not (Test-Path "$app\model\am\final.mdl")) {
  $zip = Get-Part 'vosk-model.zip' 'https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip' '30f26242c4eb449f948e42cb302dd7a686cb29a3423a8367f99ff41780942498'
  Expand-Part $zip 'vosk-model-small-en-us-0.15\*' 'model'
}

# Careful listening: Whisper
if (-not (Test-Path "$app\whisper\model.bin")) {
  $zip = Get-Part 'whisper.zip' 'https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip' 'ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b'
  Expand-Part $zip 'Release\ggml*.dll' 'whisper'
  Expand-Part $zip 'Release\whisper.dll' 'whisper'
  Expand-Part $zip 'Release\whisper-server.exe' 'whisper'
  $model = Get-Part 'whisper-small.en.bin' "$hub/ggerganov/whisper.cpp/resolve/main/ggml-small.en-q5_1.bin" 'bfdff4894dcb76bbf647d56263ea2a96645423f1669176f4844a1bf8e478ad30'
  Move-Item $model "$app\whisper\model.bin"
}

# Talking: Piper, and a voice made from openly licensed recordings
if (-not (Test-Path "$app\piper\piper.exe")) {
  $zip = Get-Part 'piper.zip' 'https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip' 'f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea'
  Expand-Part $zip 'piper\*' 'piper'
}
$voice = 'northern_english_male'
if (-not (Test-Path "$app\voices\$voice.onnx")) {
  New-Item -ItemType Directory -Force "$app\voices" | Out-Null
  $from = "$hub/rhasspy/piper-voices/resolve/main/en/en_GB/$voice/medium/en_GB-$voice-medium.onnx"
  $sound = Get-Part "$voice.onnx" $from '41199d55776c142c151e018cf77bea80ca5f01b7b834f81cd781df5b751bf2fb'
  $about = Get-Part "$voice.onnx.json" "$from.json" '0159d481609238e47e31114496d004b86d7b49d1f95a81adfb6e5ff758d99013'
  # This Piper release refuses sound names of two letters, and the voice manages without them.
  $text = [IO.File]::ReadAllText($about)
  $text = [regex]::Replace($text, ',\s*"[^"\\]{2}":\s*\[\s*\d+\s*\]', '')
  [IO.File]::WriteAllText("$app\voices\$voice.onnx.json", $text, (New-Object Text.UTF8Encoding $false))
  Move-Item $sound "$app\voices\$voice.onnx"
}

# Thinking: llama.cpp and a small Qwen model
if ($Brain -ne 'none') {
  if (-not (Test-Path "$app\brain\llama-server.exe")) {
    $zip = Get-Part 'llama.zip' 'https://github.com/ggml-org/llama.cpp/releases/download/b13725/llama-b13725-bin-win-vulkan-x64.zip' '93cf3156dadbaaed7759e25ef47632929f73ae99acf8f5161c4c88f4c5c1c531'
    Expand-Part $zip '*.dll' 'brain'
    Expand-Part $zip 'llama-server.exe' 'brain'
    Expand-Part $zip 'LICENSE*' 'brain'
  }
  $have = if (Test-Path "$app\brain\model.txt") { (Get-Content "$app\brain\model.txt" -Raw).Trim() } else { '' }
  if ($have -ne $Brain) {
    if ($Brain -eq 'small') {
      $model = Get-Part 'brain-small.gguf' "$hub/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf" '6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e'
    } else {
      $model = Get-Part 'brain-large.gguf' "$hub/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf" '626b4a6678b86442240e33df819e00132d3ba7dddfe1cdc4fbb18e0a9615c62d'
    }
    Move-Item $model "$app\brain\model.gguf" -Force
    Set-Content "$app\brain\model.txt" $Brain -Encoding ascii
  }
}

$common = 'msvcp140.dll', 'msvcp140_1.dll', 'vcruntime140.dll', 'vcruntime140_1.dll'
$isReady = (Add-Runtime 'piper' $common) -and (Add-Runtime 'whisper' ($common + 'vcomp140.dll'))
if ($Brain -ne 'none') { $isReady = (Add-Runtime 'brain' $common) -and $isReady }

& "$PSScriptRoot\build.ps1"

if ($Shortcut) {
  $link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Barnaby.lnk'))
  $link.TargetPath = "$app\Barnaby.exe"
  $link.WorkingDirectory = $app
  $link.Save()
}
Remove-Item $store -Recurse -Force
if (-not $isReady) {
  Write-Warning "Windows is missing Microsoft's Visual C++ runtime, which the voice and AI need. Install the X64 version from https://aka.ms/vs/17/release/vc_redist.x64.exe"
}
Write-Host "Ready. Open $app\Barnaby.exe"
