# Compila "DigitalHUD" e la installa nella cartella Mods di Torpedia.
#
# Da PowerShell, dentro questa cartella (gioco chiuso):
#   powershell -ExecutionPolicy Bypass -File .\compila.ps1
#
# Se le librerie del gioco o TorpediaML stanno altrove, indicalo cosi':
#   powershell -ExecutionPolicy Bypass -File .\compila.ps1 -Refs "D:\TorpediaRefs" -TorpediaML "D:\Giochi\TorpediaML"

param(
    # Cartella creata da: TorpediaML.exe --extract-refs <cartella>
    [string]$Refs = "$env:USERPROFILE\Desktop\TorpediaRefs",
    # Cartella che contiene TorpediaML.exe
    [string]$TorpediaML = "C:\Program Files\Ahwoo\Games\TorpediaML"
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

Write-Host "1/3  Copio le librerie del gioco e di TorpediaML in refs\ ..."
$refsDir = Join-Path $root 'refs'
New-Item -ItemType Directory -Force $refsDir | Out-Null
foreach ($file in 'Torpedia.dll', 'Brutal.ImGui.dll', 'Brutal.Numerics.dll') {
    $source = Join-Path $Refs $file
    if (-not (Test-Path $source)) { throw "Non trovo $source. Lancia prima TorpediaML.exe --extract-refs, oppure indica la cartella con -Refs." }
    Copy-Item $source $refsDir -Force
}
Copy-Item (Join-Path $Refs 'Brutal.*.dll') $refsDir -Force
foreach ($file in 'TorpediaML.Loader.dll', '0Harmony.dll') {
    $source = Join-Path $TorpediaML "TorpediaML\$file"
    if (-not (Test-Path $source)) { throw "Non trovo $source. Indica la cartella di TorpediaML con -TorpediaML." }
    Copy-Item $source $refsDir -Force
}

Write-Host "2/3  Compilo ..."
dotnet build (Join-Path $root 'src\DigitalHUD\DigitalHUD.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw "La compilazione non e' riuscita: copia i messaggi in rosso qui sopra e mandali a Claude." }

Write-Host "3/3  Installo in Documenti\My Games\Torpedia\Mods ..."
$mods = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\Torpedia\Mods'
New-Item -ItemType Directory -Force $mods | Out-Null
$target = Join-Path $mods 'DigitalHUD'
# La mod prima si chiamava VesselData: via la vecchia copia, se no girano tutte e due.
$old = Join-Path $mods 'VesselData'
if (Test-Path (Join-Path $old 'mod.toml')) { Remove-Item $old -Recurse -Force; Write-Host "Tolta la vecchia VesselData da Mods." }
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
Copy-Item (Join-Path $root 'mod') $target -Recurse

# Pacchetto da pubblicare: la mod compilata e i sorgenti. Mai refs\, che contiene le librerie del gioco.
$version = [regex]::Match([IO.File]::ReadAllText((Join-Path $root 'mod\mod.toml')), '(?m)^version = "([^"]+)"').Groups[1].Value
$package = Join-Path $root "DigitalHUD-$version-forum.zip"
try {
    if (Test-Path $package) { Remove-Item $package -Force }
    $files = [ordered]@{ 'README.md' = 'README.md'; 'LICENSE' = 'LICENSE' }
    foreach ($name in 'README.md', 'LICENSE', 'compila.ps1') { $files["Source/$name"] = $name }
    foreach ($name in 'mod.toml', 'LICENSE', 'Data/DigitalHUD.xml') {
        $files["DigitalHUD/$name"] = "mod/$name"
        $files["Source/mod/$name"] = "mod/$name"
    }
    $files['DigitalHUD/Code/DigitalHUD.dll'] = 'mod/Code/DigitalHUD.dll'
    foreach ($file in Get-ChildItem (Join-Path $root 'src/DigitalHUD') -File | Where-Object { $_.Extension -in '.cs', '.csproj' }) {
        $files["Source/src/DigitalHUD/$($file.Name)"] = "src/DigitalHUD/$($file.Name)"
    }
    # A mano, non con Compress-Archive: quello scrive i percorsi con la barra di Windows, che altrove rompe le cartelle.
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::Open($package, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $root $entry.Value), $entry.Key)
        }
    } finally { $zip.Dispose() }
    Write-Host "Pacchetto da pubblicare: $package" -ForegroundColor Green
} catch {
    Write-Host "La mod e' installata, ma il pacchetto da pubblicare non e' riuscito: $_" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "Fatto. Mod installata in $target" -ForegroundColor Green
Write-Host "Avvia il gioco con TorpediaML.exe e attiva 'DigitalHUD' nella lista delle mod."
