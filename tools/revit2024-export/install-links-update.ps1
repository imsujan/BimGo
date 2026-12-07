$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$source = Join-Path $root 'artifacts\revit2024-links-package'
$baseline = Join-Path $root 'artifacts\revit2024-export-package\BimGo2024Export.addin'
$addinRoot = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024'
$target = Join-Path $addinRoot 'BimGo2024Export-Links'
$manifest = Join-Path $addinRoot 'BimGo2024Export.addin'
$backup = Join-Path $root 'artifacts\revit2024-links-package\previous-BimGo2024Export.addin'
$pending = Join-Path $addinRoot 'BimGo2024Export.addin.pending'
if (Test-Path -LiteralPath $target) { throw "Target already exists: $target" }
if ((Test-Path -LiteralPath $backup) -or (Test-Path -LiteralPath $pending)) { throw 'A previous update or backup already exists; inspect it first.' }
if (-not (Test-Path -LiteralPath $manifest)) { throw 'Existing manifest missing.' }
if ((Get-FileHash -LiteralPath $manifest).Hash -ne (Get-FileHash -LiteralPath $baseline).Hash) { throw 'Existing manifest differs from the installed baseline.' }
foreach ($file in @('BimGo2024Export.dll', 'writer\Writer.exe', 'writer\Writer.dll', 'writer\BimGo.Core.dll', 'BimGo2024Export.addin')) {
    if (-not (Test-Path -LiteralPath (Join-Path $source $file) -PathType Leaf)) { throw "Missing package file: $file" }
}
New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item -LiteralPath (Join-Path $source 'BimGo2024Export.dll') -Destination $target
Copy-Item -LiteralPath (Join-Path $source 'writer') -Destination $target -Recurse
$files = @(Get-ChildItem -LiteralPath $target -File -Recurse)
foreach ($item in $files) {
    $relative = [IO.Path]::GetRelativePath($target, $item.FullName)
    if ((Get-FileHash -LiteralPath $item.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source $relative)).Hash) { throw "Hash mismatch: $relative" }
}
Copy-Item -LiteralPath (Join-Path $source 'BimGo2024Export.addin') -Destination $pending
if ((Get-FileHash -LiteralPath $pending).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source 'BimGo2024Export.addin')).Hash) { throw 'Staged manifest mismatch.' }
if ((Get-FileHash -LiteralPath $manifest).Hash -ne (Get-FileHash -LiteralPath $baseline).Hash) { throw 'Existing manifest changed during staging.' }
[IO.File]::Replace($pending, $manifest, $backup)
if ((Get-FileHash -LiteralPath $manifest).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source 'BimGo2024Export.addin')).Hash) { throw 'Installed manifest mismatch.' }
[pscustomobject]@{Installed=$target; Manifest=$manifest; PreviousManifestBackup=$backup; VerifiedFiles=$files.Count; RequiresRevitRestart=$true} | ConvertTo-Json
