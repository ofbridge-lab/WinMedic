<#
.SYNOPSIS
  Captures de recette (aperçu : aucune commande de diagnostic ni de réparation, pas d'élévation).
  Produit tests\captures\<thème>_<vue>.png pour les deux thèmes.
#>
[CmdletBinding()]
param([string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$root = Split-Path $here -Parent
$exe = Join-Path $root "src\OfbridgeLab.WinMedic.App\bin\$Configuration\net48\WinMedic.exe"
if (-not (Test-Path -LiteralPath $exe)) { throw "Exécutable absent : $exe (compiler d'abord)." }
$out = Join-Path $root 'tests\captures'
[void][IO.Directory]::CreateDirectory($out)
$vues = @(
    @{ Nom = 'guidee';  Args = @('--page', 'guidee') },
    @{ Nom = 'outils';  Args = @('--page', 'outils') },
    @{ Nom = 'journal'; Args = @('--page', 'outils', '--vue', 'journal') },
    @{ Nom = 'progression'; Args = @('--page', 'guidee', '--vue', 'progression') },
    @{ Nom = 'progression_journal'; Args = @('--page', 'guidee', '--vue', 'progression-journal') },
    @{ Nom = 'rapport'; Args = @('--page', 'guidee', '--vue', 'rapport') },
    @{ Nom = 'apropos'; Args = @('--page', 'guidee', '--vue', 'apropos') }
)
foreach ($theme in @('Dark', 'Light')) {
    foreach ($v in $vues) {
        $png = Join-Path $out ("{0}_{1}.png" -f $(if ($theme -eq 'Dark') { 'sombre' } else { 'clair' }), $v.Nom)
        $p = Start-Process -FilePath $exe -ArgumentList (@('--theme', $theme, '--capture', "`"$png`"") + $v.Args) -PassThru -Wait
        if ($p.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $png)) { Write-Warning "Capture absente : $png (code $($p.ExitCode))" }
        else { Write-Host "OK $png" }
    }
}
