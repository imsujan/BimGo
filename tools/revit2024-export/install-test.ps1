$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$source = Join-Path $root 'artifacts\revit2024-export-package'
$addinRoot = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024'
$target = Join-Path $addinRoot 'BimGo2024Export'
$manifest = Join-Path $addinRoot 'BimGo2024Export.addin'
foreach ($process in @(Get-Process Revit -ErrorAction SilentlyContinue)) {
    if ($process.Path -like '*\Revit 2024\Revit.exe') { throw 'Close Revit 2024 before installing.' }
}
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $manifest)) { throw 'An existing experimental installation was found; inspect it before replacing.' }
foreach ($required in 'BimGo2024Export.dll', 'BimGo2024Export.addin', 'writer\Writer.exe', 'writer\BimGo.Core.dll') {
    if (-not (Test-Path -LiteralPath (Join-Path $source $required) -PathType Leaf)) { throw "Missing package file: $required" }
}
New-Item -ItemType Directory -Path $addinRoot -Force | Out-Null
New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item -LiteralPath (Join-Path $source 'BimGo2024Export.dll') -Destination $target
Copy-Item -LiteralPath (Join-Path $source 'writer') -Destination $target -Recurse
foreach ($item in Get-ChildItem -LiteralPath $target -File -Recurse) {
    $relative = [IO.Path]::GetRelativePath($target, $item.FullName)
    if ((Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source $relative) -Algorithm SHA256).Hash) { throw "Hash mismatch: $relative" }
}
Copy-Item -LiteralPath (Join-Path $source 'BimGo2024Export.addin') -Destination $manifest
if ((Get-FileHash -LiteralPath $manifest).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source 'BimGo2024Export.addin')).Hash) { throw 'Manifest verification failed.' }
Write-Output "Installed experimental exporter at $target"
