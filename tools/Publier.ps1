<#
.SYNOPSIS
  Construit un paquet portable Release : dist\WinMedic_NET_<VERSION>\ (exe + moteur .dll + bibliothèque OLDS .dll + licences).
  Lance d'abord les tests du moteur ; s'arrête s'ils échouent. Ne touche à aucune autre version.
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$root = Split-Path $here -Parent
$version = ([IO.File]::ReadAllText((Join-Path $root 'VERSION'))).Trim()
Push-Location $root
try {
    dotnet test tests\OfbridgeLab.WinMedic.Engine.Tests\OfbridgeLab.WinMedic.Engine.Tests.csproj -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Tests du moteur en échec : paquet non construit.' }
    dotnet build src\OfbridgeLab.WinMedic.App\OfbridgeLab.WinMedic.App.csproj -c Release -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Compilation Release en échec.' }
    $bin = Join-Path $root 'src\OfbridgeLab.WinMedic.App\bin\Release\net48'
    $dest = Join-Path $root "dist\WinMedic_NET_$version"
    if (Test-Path -LiteralPath $dest) { throw "Le paquet $dest existe déjà : changer VERSION ou le supprimer à la main." }
    [void][IO.Directory]::CreateDirectory($dest)
    foreach ($f in @('WinMedic.exe', 'WinMedic.exe.config', 'OfbridgeLab.WinMedic.Engine.dll', 'OfbridgeLab.Olds.Wpf.dll')) {
        Copy-Item -LiteralPath (Join-Path $bin $f) -Destination $dest
    }
    Copy-Item -LiteralPath (Join-Path $bin 'licenses') -Destination $dest -Recurse
    Get-ChildItem -LiteralPath $dest -Recurse -File | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.FullName.Substring($dest.Length + 1)
    } | Set-Content -LiteralPath (Join-Path $dest 'SHA256SUMS.txt') -Encoding ASCII
    Write-Host "Paquet : $dest"
}
finally { Pop-Location }
