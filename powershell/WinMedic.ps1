#Requires -Version 5.1
<#
.SYNOPSIS
    WinMedic — Assistant Réparation Windows Pro
.DESCRIPTION
    Outil de diagnostic et réparation Windows (CHKDSK, DISM, SFC, WinSxS)
    Page 1 : Séquence automatique 4 étapes.
    Page 2 : Outils individuels.
.NOTES
    Version : 1.3.0
    Date    : 2026-09-29
    Auteur  : © ofbridge_lab
    Basé sur AssistantReparationWindows v2.8.2 (version stable)

    Historique des versions :

    v1.3.0
      - Lecteur et dossier système détectés automatiquement
        ($env:SystemDrive / $env:SystemRoot) au lieu de C: et
        C:\Windows\System32 écrits en dur.
      - Séquence auto : si CHKDSK signale une erreur, le technicien choisit
        de continuer vers DISM/SFC ou d'arrêter (plus d'enchaînement aveugle).
      - CHKDSK : codes de retour interprétés (2 = nettoyage mineur,
        3 = erreurs détectées → réparation /f /r conseillée).
      - Mode ISO : prise en charge de install.esd en plus de install.wim ;
        sélection automatique de l'index correspondant à l'édition installée
        (Home / Pro...) au lieu de l'index 1 ; avertissement si le build de
        l'ISO diffère du Windows installé.
      - Journal : précise que /Online répare le Windows démarré, l'ISO ne
        servant que de source de fichiers.
      - DISM ScanHealth : le message « aucun problème » (trompeur, le code 0
        ne garantit pas l'absence de corruption) devient « terminé ».
      - Correctif : la boîte « erreur CHKDSK » est affichée par le timer de
        surveillance (thread UI) et non plus via Invoke depuis le runspace,
        ce qui figeait l'interface.
      - SFC / CHKDSK : pourcentage d'avancement affiché sur la ligne d'étape
        (séquence auto) ou dans la barre d'état (outils individuels) ;
        « en cours depuis N min » tant que l'outil n'écrit rien (SFC).
      - Correctif : lecture asynchrone de la sortie des outils. SFC n'écrit
        rien avant la fin quand il est redirigé : ARRÊTER et le timeout
        étaient sans effet pendant tout SFC.
      - Correctif : fermer WinMedic pendant une opération arrête vraiment
        SFC / CHKDSK / DISM (le fichier stop était supprimé aussitôt créé,
        laissant l'outil et WinMedic tourner sans fenêtre).
      - SFC : verdict lu dans le message final (FR/EN) car son code de retour
        est 0 même quand des fichiers corrompus ne sont pas réparés. Nouveaux
        états dans le rapport : « OK (fichiers réparés) », « Fichiers non
        réparables », « Non exécuté (redémarrer) ».
      - Fin de séquence : « arrêtée » (ARRÊTER ou refus après erreur CHKDSK)
        n'affiche plus « terminée — redémarrage recommandé » ; si des étapes
        ont échoué, message d'avertissement + nombre d'étapes en échec.
      - DISM : lignes de progression « [==== 64 % ====] » retirées du journal
        (pourcentage sur la ligne d'étape / barre d'état).
      - DISM : code 3010 (redémarrage requis) reconnu comme -2146498554.
      - Correctif : « Réparer le disque » en console UTF-8 (chcp 65001) —
        un BOM précédait la réponse « O » envoyée à CHKDSK, qui la refusait.

    v1.2.1
      - Corrige un plantage bloquant (toutes les fonctions échouaient en
        code -999) : la suppression des octets nuls utilisait un appel
        .Replace invalide à l'exécution.
      - Rétablit le BOM UTF-8 (accents corrects, script exécutable en PS 5.1).

    v1.2.0
      - Anti-veille : le système ET l'écran restent allumés pendant une
        opération (CHKDSK/DISM/SFC) via SetThreadExecutionState.
      - SFC lu en UTF-16 : corrige les caractères illisibles dans le
        journal et le rapport ; lignes de progression « % » filtrées.
      - CHKDSK streamé en direct (fini l'écran figé), annulable, réponse
        O/Y à l'invite de planification envoyée via stdin.
      - Bouton ARRETER sur la page Outils : DISM / SFC / CHKDSK annulables.
      - Watchdog : l'interface ne reste plus figée « en cours » si le
        traitement de fond s'interrompt sans signaler sa fin.
      - Mode ISO : erreurs explicites si l'ISO est introuvable, montage
        protégé, démontage fiable (y compris à la fermeture).
      - Vérification de connexion Internet en arrière-plan (démarrage
        non bloquant).
      - Bandeau indiquant l'étape en cours (« Étape N/4 »).
      - Fichier enregistré en UTF-8 avec BOM (accents corrects en PS 5.1).

    v1.0.0
      - Version initiale WinMedic (renommage, icône embarquée, tooltips)
        sur base AssistantReparationWindows v2.8.2.
#>

# ============================================================
# VERIFICATION ADMIN
# ============================================================
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

# ============================================================
# ANTI-VEILLE
# Empeche la mise en veille du systeme pendant les operations
# longues (CHKDSK / DISM / SFC). Sans cela, la veille suspend
# l'operation jusqu'au reveil/deverrouillage du PC.
# ============================================================
if (-not ([System.Management.Automation.PSTypeName]'WinMedic.Power').Type) {
    Add-Type -Namespace WinMedic -Name Power -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
public static extern uint SetThreadExecutionState(uint esFlags);
public static void KeepAwake() {
    // ES_CONTINUOUS (0x80000000) | ES_SYSTEM_REQUIRED (0x00000001) | ES_DISPLAY_REQUIRED (0x00000002)
    // Garde le systeme ET l'ecran allumes pendant l'operation.
    SetThreadExecutionState(0x80000000 | 0x00000001 | 0x00000002);
}
public static void AllowSleep() {
    // ES_CONTINUOUS seul : retablit le comportement de veille normal
    SetThreadExecutionState(0x80000000);
}
'@
}

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    # Relancement automatique en administrateur
    Start-Process powershell -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    exit
}

# ============================================================
# PALETTE
# ============================================================
$clrBg = [System.Drawing.Color]::FromArgb(11, 12, 20)
$clrPanel = [System.Drawing.Color]::FromArgb(16, 17, 30)
$clrPanelAlt = [System.Drawing.Color]::FromArgb(20, 21, 38)
$clrAccent = [System.Drawing.Color]::FromArgb(0, 212, 255)
$clrViolet = [System.Drawing.Color]::FromArgb(123, 79, 255)
$clrAmber = [System.Drawing.Color]::FromArgb(255, 140, 0)
$clrGreen = [System.Drawing.Color]::FromArgb(50, 220, 120)
$clrRed = [System.Drawing.Color]::FromArgb(220, 60, 60)
$clrText = [System.Drawing.Color]::FromArgb(208, 216, 240)
$clrTextDim = [System.Drawing.Color]::FromArgb(85, 90, 128)
$clrTextMid = [System.Drawing.Color]::FromArgb(136, 144, 181)
$clrLogBg = [System.Drawing.Color]::FromArgb(7, 8, 14)
$clrBorder = [System.Drawing.Color]::FromArgb(30, 32, 53)
$clrNavInactive = [System.Drawing.Color]::FromArgb(16, 17, 30)

# ============================================================
# POLICES
# ============================================================
$fntTitle = New-Object System.Drawing.Font("Consolas", 11, [System.Drawing.FontStyle]::Bold)
$fntSubTitle = New-Object System.Drawing.Font("Consolas", 9, [System.Drawing.FontStyle]::Bold)
$fntNormal = New-Object System.Drawing.Font("Consolas", 9, [System.Drawing.FontStyle]::Regular)
$fntSmall = New-Object System.Drawing.Font("Consolas", 7, [System.Drawing.FontStyle]::Regular)
$fntNav = New-Object System.Drawing.Font("Consolas", 9, [System.Drawing.FontStyle]::Bold)
$fntLog = New-Object System.Drawing.Font("Consolas", 8, [System.Drawing.FontStyle]::Regular)
$fntBtn = New-Object System.Drawing.Font("Consolas", 9, [System.Drawing.FontStyle]::Bold)

# ============================================================
# ETAT GLOBAL
# ============================================================
$script:isRunning = $false
$script:stopRequested = $false
$script:activeLogBox = $null
$script:mountedISOPath = $null
$script:spinnerChars = @("[ >...  ]", "[ .>..  ]", "[ ..>.  ]", "[ ...>  ]")
$script:spinnerIdx = 0
$script:opStartTime = $null
$script:stepResults = @{}
$script:timeoutMinutes = 60
$script:sentinelFile = ""
$script:stopFile = ""
$script:indivStopFile = ""

# ============================================================
# FENETRE PRINCIPALE
# ============================================================
$form = New-Object System.Windows.Forms.Form
$form.Text = "WinMedic — Assistant Reparation Windows  © ofbridge_lab"
$form.ClientSize = New-Object System.Drawing.Size(720, 820)
$form.MinimumSize = New-Object System.Drawing.Size(736, 859)
$form.StartPosition = "CenterScreen"
$form.BackColor = $clrBg
$form.ForeColor = $clrText
$form.Font = $fntNormal
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::FixedSingle
$form.MaximizeBox = $false

# Icône intégrée en Base64 — aucun fichier externe requis
$icoBase64 = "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"
try {
    $icoBytes = [System.Convert]::FromBase64String($icoBase64)
    $icoStream = New-Object System.IO.MemoryStream(, $icoBytes)
    $form.Icon = New-Object System.Drawing.Icon($icoStream)
    $icoStream.Dispose()
}
catch {}

# ============================================================
# LAYOUT
# ============================================================
$headerH = 80
$navH = 42
$statusH = 22
$contentH = 820 - $headerH - $navH - $statusH
$contentY = $headerH + $navH

# ============================================================
# STATUS STRIP
# ============================================================
$statusStrip = New-Object System.Windows.Forms.StatusStrip
$statusStrip.BackColor = $clrPanel
$statusStrip.SizingGrip = $false
$statusStrip.Font = $fntSmall

$statusLabel = New-Object System.Windows.Forms.ToolStripStatusLabel
$statusLabel.Text = "  Pret"
$statusLabel.Spring = $true
$statusLabel.TextAlign = [System.Drawing.ContentAlignment]::MiddleLeft
$statusLabel.ForeColor = $clrTextDim
$statusLabel.Font = $fntSmall

$statusTime = New-Object System.Windows.Forms.ToolStripStatusLabel
$statusTime.Text = (Get-Date).ToString("HH:mm:ss")
$statusTime.ForeColor = $clrTextDim
$statusTime.Font = $fntSmall

$statusSep = New-Object System.Windows.Forms.ToolStripSeparator

$statusCopy = New-Object System.Windows.Forms.ToolStripStatusLabel
$statusCopy.Text = "© ofbridge_lab  "
$statusCopy.ForeColor = $clrTextDim
$statusCopy.Font = $fntSmall
$statusCopy.Alignment = [System.Windows.Forms.ToolStripItemAlignment]::Right

$statusStrip.Items.AddRange(@($statusLabel, $statusTime, $statusSep, $statusCopy))
$form.Controls.Add($statusStrip)

# ============================================================
# HEADER
# ============================================================
$pnlHeader = New-Object System.Windows.Forms.Panel
$pnlHeader.Location = New-Object System.Drawing.Point(0, 0)
$pnlHeader.Size = New-Object System.Drawing.Size(720, $headerH)
$pnlHeader.BackColor = $clrPanel
$form.Controls.Add($pnlHeader)

$pnlHeader.Add_Paint({
        param($s, $e)
        $pen = New-Object System.Drawing.Pen($clrAccent, 1)
        $e.Graphics.DrawLine($pen, 0, $pnlHeader.Height - 1, $pnlHeader.Width, $pnlHeader.Height - 1)
        $pen.Dispose()
    })

$lblTitle = New-Object System.Windows.Forms.Label
$lblTitle.Text = "WINMEDIC"
$lblTitle.Font = $fntTitle
$lblTitle.ForeColor = $clrAccent
$lblTitle.Location = New-Object System.Drawing.Point(15, 10)
$lblTitle.AutoSize = $true
$pnlHeader.Controls.Add($lblTitle)

$lblVersion = New-Object System.Windows.Forms.Label
$lblVersion.Text = "v1.3.0  |  Assistant Reparation Windows"
$lblVersion.Font = $fntSmall
$lblVersion.ForeColor = $clrTextDim
$lblVersion.Location = New-Object System.Drawing.Point(17, 34)
$lblVersion.AutoSize = $true
$pnlHeader.Controls.Add($lblVersion)
 
$lblSysInfo = New-Object System.Windows.Forms.Label
$lblSysInfo.Text = "Chargement des informations systeme..."
$lblSysInfo.Font = $fntSmall
$lblSysInfo.ForeColor = $clrTextMid
$lblSysInfo.Location = New-Object System.Drawing.Point(17, 52)
$lblSysInfo.AutoSize = $true
$pnlHeader.Controls.Add($lblSysInfo)

# ============================================================
# NAVIGATION
# ============================================================
$pnlNav = New-Object System.Windows.Forms.Panel
$pnlNav.Location = New-Object System.Drawing.Point(0, $headerH)
$pnlNav.Size = New-Object System.Drawing.Size(720, $navH)
$pnlNav.BackColor = $clrPanel
$form.Controls.Add($pnlNav)

$script:activeNavBtn = $null

$pnlNav.Add_Paint({
        param($s, $e)
        $pen = New-Object System.Drawing.Pen($clrBorder, 1)
        $e.Graphics.DrawLine($pen, 0, $pnlNav.Height - 1, $pnlNav.Width, $pnlNav.Height - 1)
        $pen.Dispose()
        if ($null -ne $script:activeNavBtn) {
            $penA = New-Object System.Drawing.Pen($clrAccent, 2)
            $e.Graphics.DrawLine($penA,
                $script:activeNavBtn.Left, $pnlNav.Height - 2,
                $script:activeNavBtn.Left + $script:activeNavBtn.Width, $pnlNav.Height - 2)
            $penA.Dispose()
        }
    })

function New-NavButton {
    param($text, $x)
    $btn = New-Object System.Windows.Forms.Button
    $btn.Text = $text; $btn.Size = New-Object System.Drawing.Size(220, $navH)
    $btn.Location = New-Object System.Drawing.Point($x, 0)
    $btn.FlatStyle = "Flat"; $btn.FlatAppearance.BorderSize = 0
    $btn.BackColor = $clrNavInactive; $btn.ForeColor = $clrTextDim
    $btn.Font = $fntNav; $btn.Cursor = [System.Windows.Forms.Cursors]::Hand
    $pnlNav.Controls.Add($btn); return $btn
}

$btnNavAuto = New-NavButton "[ REPARATION AUTO ]"    0
$btnNavIndiv = New-NavButton "[ OUTILS INDIVIDUELS ]" 221

# ============================================================
# CONTENU
# ============================================================
$pnlContent = New-Object System.Windows.Forms.Panel
$pnlContent.Location = New-Object System.Drawing.Point(0, $contentY)
$pnlContent.Size = New-Object System.Drawing.Size(720, $contentH)
$pnlContent.BackColor = $clrBg
$form.Controls.Add($pnlContent)

# ============================================================
# HELPERS UI
# ============================================================
function Set-Status {
    param($text, $type = "info")
    $clr = switch ($type) { "ok" { $clrGreen }"warn" { $clrAmber }"error" { $clrRed }default { $clrTextDim } }
    $statusLabel.ForeColor = $clr
    $statusLabel.Text = "  $text"
}

function Write-Log {
    param($message, $type = "info")
    $clr = switch ($type) {
        "ok" { $clrGreen }"warn" { $clrAmber }"error" { $clrRed }
        "title" { $clrAccent }"sep" { $clrBorder }default { $clrText }
    }
    if ($null -eq $script:activeLogBox) { return }
    $box = $script:activeLogBox
    $ts = (Get-Date).ToString("HH:mm:ss")
    $act = [Action] {
        $box.SelectionStart = $box.TextLength
        $box.SelectionLength = 0
        $box.SelectionColor = $clr
        $box.AppendText("[$ts]  $message`n")
        $box.ScrollToCaret()
    }
    if ($box.InvokeRequired) { $box.Invoke($act) } else { $act.Invoke() }
}

function Write-Sep { Write-Log "--------------------------------------" "sep" }

function New-StyledButton {
    param([string]$text, [int]$x, [int]$y, [int]$w = 270, [int]$h = 38,
        [System.Windows.Forms.Control]$parent, [System.Drawing.Color]$borderColor)
    if (-not $borderColor) { $borderColor = $clrAccent }
    $btn = New-Object System.Windows.Forms.Button
    $btn.Text = $text; $btn.Size = New-Object System.Drawing.Size($w, $h)
    $btn.Location = New-Object System.Drawing.Point($x, $y); $btn.FlatStyle = "Flat"
    $btn.FlatAppearance.BorderColor = $borderColor; $btn.FlatAppearance.BorderSize = 1
    $btn.BackColor = $clrPanelAlt; $btn.ForeColor = $clrText; $btn.Font = $fntBtn
    $btn.Cursor = [System.Windows.Forms.Cursors]::Hand; $btn.Tag = $borderColor
    $btn.Add_MouseEnter({ $this.BackColor = [System.Drawing.Color]::FromArgb(20, 40, 60); $this.ForeColor = $this.Tag })
    $btn.Add_MouseLeave({ $this.BackColor = $clrPanelAlt; $this.ForeColor = $clrText })
    $parent.Controls.Add($btn); return $btn
}

# ============================================================
# TOOLTIP — instance partagée pour tous les boutons
# ============================================================
$toolTip = New-Object System.Windows.Forms.ToolTip
$toolTip.AutoPopDelay = 8000
$toolTip.InitialDelay = 500
$toolTip.ReshowDelay = 300
$toolTip.ShowAlways = $true

# ============================================================
# LOCK UI
# ============================================================
$script:indivButtons = $null

function Lock-UI {
    param([bool]$lock)
    $script:isRunning = $lock
    $en = -not $lock
    if ($lock) { $btnAuto.BackColor = [System.Drawing.Color]::FromArgb(0, 30, 40) }
    else { $btnAuto.BackColor = [System.Drawing.Color]::FromArgb(0, 50, 30) }
    if ($btnAuto.InvokeRequired) { $btnAuto.Invoke([Action] { $btnAuto.Enabled = $en }) }
    else { $btnAuto.Enabled = $en }
    if ($null -ne $script:indivButtons) {
        foreach ($b in $script:indivButtons) {
            $bRef = $b
            if ($bRef.InvokeRequired) { $bRef.Invoke([Action] { $bRef.Enabled = $en }) }
            else { $bRef.Enabled = $en }
        }
    }
}

function Reset-UI {
    param($duration = "")
    $progressBar.Style = "Continuous"
    $progressBar.Value = 0
    $progressBar.Visible = $false
    $btnStop.Visible = $false
    $btnStop.Enabled = $true
    if ($duration -ne "") { $lblStep.Text = "Sequence terminee — Duree : $duration" }
    else { $lblStep.Text = "Operation terminee." }
    Lock-UI $false
}

# ============================================================
# PAGE 1 — REPARATION AUTOMATIQUE
# ============================================================
$pageAuto = New-Object System.Windows.Forms.Panel
$pageAuto.Location = New-Object System.Drawing.Point(0, 0)
$pageAuto.Size = New-Object System.Drawing.Size(720, $contentH)
$pageAuto.BackColor = $clrBg; $pageAuto.Visible = $true
$pnlContent.Controls.Add($pageAuto)

# Panel remplace le GroupBox pour un rendu fiable en thème sombre
$gbISO = New-Object System.Windows.Forms.Panel
$gbISO.Location = New-Object System.Drawing.Point(10, 8)
$gbISO.Size = New-Object System.Drawing.Size(700, 96)
$gbISO.BackColor = $clrPanel
$pageAuto.Controls.Add($gbISO)

# Titre du panneau SOURCE DE REPARATION
$lblISOTitle = New-Object System.Windows.Forms.Label
$lblISOTitle.Text = " SOURCE DE REPARATION "
$lblISOTitle.Font = New-Object System.Drawing.Font("Consolas", 7, [System.Drawing.FontStyle]::Bold)
$lblISOTitle.ForeColor = $clrAccent
$lblISOTitle.BackColor = $clrPanel
$lblISOTitle.AutoSize = $true
$lblISOTitle.Location = New-Object System.Drawing.Point(8, 3)
$gbISO.Controls.Add($lblISOTitle)

$gbISO.Add_Paint({ param($s, $e)
        $pen = New-Object System.Drawing.Pen($clrAccent, 1)
        # Bord gauche, bas, droite (le titre couvre le haut)
        $e.Graphics.DrawLine($pen, 1, 14, 1, $gbISO.Height - 2)  # gauche
        $e.Graphics.DrawLine($pen, 1, $gbISO.Height - 2, $gbISO.Width - 2, $gbISO.Height - 2)  # bas
        $e.Graphics.DrawLine($pen, $gbISO.Width - 2, 14, $gbISO.Width - 2, $gbISO.Height - 2)  # droite
        # Haut : deux segments autour du titre
        $titleW = 150
        $e.Graphics.DrawLine($pen, 1, 14, 6, 14)  # haut gauche (petit bout)
        $e.Graphics.DrawLine($pen, $titleW, 14, $gbISO.Width - 2, 14)  # haut droite (après titre)
        $pen.Dispose()
    })

$cbForceISO = New-Object System.Windows.Forms.CheckBox
$cbForceISO.Text = "Forcer la reparation via une image ISO  (recommande si hors-ligne)"
$cbForceISO.Font = $fntNormal; $cbForceISO.ForeColor = $clrText
$cbForceISO.Location = New-Object System.Drawing.Point(12, 22)
$cbForceISO.Size = New-Object System.Drawing.Size(670, 20)
$gbISO.Controls.Add($cbForceISO)

$txtISOPath = New-Object System.Windows.Forms.TextBox
$txtISOPath.Location = New-Object System.Drawing.Point(12, 52)
$txtISOPath.Size = New-Object System.Drawing.Size(490, 22)
$txtISOPath.BackColor = $clrLogBg; $txtISOPath.ForeColor = $clrTextDim
$txtISOPath.BorderStyle = "FixedSingle"; $txtISOPath.Font = $fntNormal
$txtISOPath.Text = "Aucun ISO selectionne..."; $txtISOPath.Enabled = $false
$gbISO.Controls.Add($txtISOPath)

$btnBrowseISO = New-StyledButton "[ PARCOURIR ]" 510 50 178 26 $gbISO $clrAccent
$btnBrowseISO.Font = $fntSmall

$lblStatus = New-Object System.Windows.Forms.Label
$lblStatus.Text = "Verification connexion..."; $lblStatus.Font = $fntSubTitle
$lblStatus.ForeColor = $clrAmber
$lblStatus.Location = New-Object System.Drawing.Point(10, 106)
$lblStatus.Size = New-Object System.Drawing.Size(700, 20)
$pageAuto.Controls.Add($lblStatus)

$sepAutoTop = New-Object System.Windows.Forms.Panel
$sepAutoTop.Location = New-Object System.Drawing.Point(10, 128)
$sepAutoTop.Size = New-Object System.Drawing.Size(700, 1)
$sepAutoTop.BackColor = $clrBorder
$pageAuto.Controls.Add($sepAutoTop)

$btnAuto = New-Object System.Windows.Forms.Button
$btnAuto.Text = "[ DEMARRER LA REPARATION COMPLETE ]"
$btnAuto.Size = New-Object System.Drawing.Size(440, 44)
$btnAuto.Location = New-Object System.Drawing.Point(140, 136)
$btnAuto.FlatStyle = "Flat"
$btnAuto.FlatAppearance.BorderColor = $clrAccent
$btnAuto.FlatAppearance.BorderSize = 1
$btnAuto.BackColor = [System.Drawing.Color]::FromArgb(0, 50, 70)
$btnAuto.ForeColor = $clrAccent; $btnAuto.Font = $fntSubTitle
$btnAuto.Cursor = [System.Windows.Forms.Cursors]::Hand; $btnAuto.Enabled = $false
$btnAuto.Add_MouseEnter({ $this.BackColor = [System.Drawing.Color]::FromArgb(0, 80, 100) })
$btnAuto.Add_MouseLeave({ $this.BackColor = [System.Drawing.Color]::FromArgb(0, 50, 70) })
$pageAuto.Controls.Add($btnAuto)

$lblStep = New-Object System.Windows.Forms.Label
$lblStep.Text = ""; $lblStep.Font = $fntSmall; $lblStep.ForeColor = $clrTextMid
$lblStep.Location = New-Object System.Drawing.Point(10, 188)
$lblStep.Size = New-Object System.Drawing.Size(700, 14)
$lblStep.TextAlign = [System.Drawing.ContentAlignment]::MiddleCenter
$pageAuto.Controls.Add($lblStep)

$progressBar = New-Object System.Windows.Forms.ProgressBar
$progressBar.Location = New-Object System.Drawing.Point(10, 206)
$progressBar.Size = New-Object System.Drawing.Size(700, 10)
$progressBar.Minimum = 0; $progressBar.Maximum = 100; $progressBar.Value = 0
$progressBar.Style = "Continuous"; $progressBar.Visible = $false
$pageAuto.Controls.Add($progressBar)

$btnStop = New-Object System.Windows.Forms.Button
$btnStop.Text = "[ ARRETER ]"; $btnStop.Size = New-Object System.Drawing.Size(130, 24)
$btnStop.Location = New-Object System.Drawing.Point(295, 222)
$btnStop.FlatStyle = "Flat"
$btnStop.FlatAppearance.BorderColor = $clrRed; $btnStop.FlatAppearance.BorderSize = 1
$btnStop.BackColor = [System.Drawing.Color]::FromArgb(50, 10, 10)
$btnStop.ForeColor = $clrRed; $btnStop.Font = $fntSmall
$btnStop.Cursor = [System.Windows.Forms.Cursors]::Hand; $btnStop.Visible = $false
$btnStop.Add_MouseEnter({ $this.BackColor = [System.Drawing.Color]::FromArgb(80, 15, 15) })
$btnStop.Add_MouseLeave({ $this.BackColor = [System.Drawing.Color]::FromArgb(50, 10, 10) })
$pageAuto.Controls.Add($btnStop)

$lblLogTitle1 = New-Object System.Windows.Forms.Label
$lblLogTitle1.Text = "-- JOURNAL D'OPERATION --"; $lblLogTitle1.Font = $fntSubTitle
$lblLogTitle1.ForeColor = $clrAccent; $lblLogTitle1.Location = New-Object System.Drawing.Point(10, 237)
$lblLogTitle1.AutoSize = $true; $pageAuto.Controls.Add($lblLogTitle1)

$logBoxAuto = New-Object System.Windows.Forms.RichTextBox
$logBoxAuto.Location = New-Object System.Drawing.Point(10, 256)
$logBoxAuto.Size = New-Object System.Drawing.Size(700, 250)
$logBoxAuto.BackColor = $clrLogBg; $logBoxAuto.ForeColor = $clrText
$logBoxAuto.Font = $fntLog; $logBoxAuto.ReadOnly = $true
$logBoxAuto.BorderStyle = "FixedSingle"; $logBoxAuto.ScrollBars = "Vertical"
$logBoxAuto.WordWrap = $false
$pageAuto.Controls.Add($logBoxAuto)

# ============================================================
# PANNEAU RAPPORT
# ============================================================
$pnlReport = New-Object System.Windows.Forms.Panel
$pnlReport.Location = New-Object System.Drawing.Point(10, 510)
$pnlReport.Size = New-Object System.Drawing.Size(700, 82)
$pnlReport.BackColor = [System.Drawing.Color]::FromArgb(12, 14, 24)
$pnlReport.Visible = $false
$pageAuto.Controls.Add($pnlReport)

$pnlReport.Add_Paint({ param($s, $e)
        $pen = New-Object System.Drawing.Pen($clrAccent, 1)
        $rect = [System.Drawing.Rectangle]::new(0, 0, $pnlReport.Width - 1, $pnlReport.Height - 1)
        $e.Graphics.DrawRectangle($pen, $rect); $pen.Dispose()
    })

$lblReportTitle = New-Object System.Windows.Forms.Label
$lblReportTitle.Text = "RAPPORT DE REPARATION"; $lblReportTitle.Font = $fntSubTitle
$lblReportTitle.ForeColor = $clrAccent
$lblReportTitle.Location = New-Object System.Drawing.Point(4, 4)
$lblReportTitle.Size = New-Object System.Drawing.Size(400, 18)
$pnlReport.Controls.Add($lblReportTitle)

$lblReportBody = New-Object System.Windows.Forms.Label
$lblReportBody.Text = ""; $lblReportBody.Font = $fntSmall; $lblReportBody.ForeColor = $clrText
$lblReportBody.Location = New-Object System.Drawing.Point(4, 24)
$lblReportBody.Size = New-Object System.Drawing.Size(510, 54)
$pnlReport.Controls.Add($lblReportBody)

$lblReportDuration = New-Object System.Windows.Forms.Label
$lblReportDuration.Text = ""; $lblReportDuration.Font = $fntSmall; $lblReportDuration.ForeColor = $clrTextMid
$lblReportDuration.Location = New-Object System.Drawing.Point(522, 24)
$lblReportDuration.Size = New-Object System.Drawing.Size(172, 54)
$pnlReport.Controls.Add($lblReportDuration)

function Show-Report {
    param($duration)
    $order = @("CHKDSK", "DISM ScanHealth", "DISM RestoreHealth", "SFC", "WinSxS Nettoyage")
    $lines = foreach ($step in $order) {
        if ($script:stepResults.ContainsKey($step)) {
            $r = $script:stepResults[$step]
            if ($r.Ok) {
                $icon = "[OK]"; $status = if ($r.Code -eq 9000) { "OK (fichiers repares)" } else { "OK" }
            }
            elseif ($r.Code -eq -2146498554 -or $r.Code -eq 3010) {
                $icon = "[>>]"; $status = "Redemarrage requis"
            }
            elseif ($step -eq "CHKDSK" -and $r.Code -eq 3) {
                $icon = "[!!]"; $status = "Erreurs disque detectees"
            }
            elseif ($step -eq "SFC" -and $r.Code -eq 9001) {
                $icon = "[!!]"; $status = "Fichiers non reparables"
            }
            elseif ($step -eq "SFC" -and $r.Code -eq 9002) {
                $icon = "[!!]"; $status = "Non execute (redemarrer)"
            }
            else {
                $icon = "[!!]"; $status = "Erreur $($r.Code)"
            }
            "  $icon  $($step.PadRight(20)) $status"
        }
    }
    $body = $lines -join "`n"
    $act = [Action] {
        $lblReportBody.Text = $body
        $lblReportDuration.Text = "Duree totale :`n$duration"
        $pnlReport.Visible = $true
    }
    if ($pnlReport.InvokeRequired) { $pnlReport.Invoke($act) } else { $act.Invoke() }
}

$btnExportLog1 = New-StyledButton "[ EXPORTER LOG ]" 550 606 150 22 $pageAuto $clrTextDim
$btnExportLog1.Font = $fntSmall; $btnExportLog1.ForeColor = $clrTextMid
$btnExportLog1.FlatAppearance.BorderColor = $clrTextDim

# ============================================================
# SPINNER TIMER
# ============================================================
$timerSpinner = New-Object System.Windows.Forms.Timer
$timerSpinner.Interval = 300
$timerSpinner.Add_Tick({
        if ($script:isRunning -and -not $script:stopRequested) {
            $script:spinnerIdx = ($script:spinnerIdx + 1) % 4
            $cur = $lblStep.Text
            if ($cur -match "^\[") {
                $lblStep.Text = $cur -replace "^\[.*?\]", $script:spinnerChars[$script:spinnerIdx]
            }
        }
    })

# ============================================================
# PAGE 2 — OUTILS INDIVIDUELS
# ============================================================
$pageIndiv = New-Object System.Windows.Forms.Panel
$pageIndiv.Location = New-Object System.Drawing.Point(0, 0)
$pageIndiv.Size = New-Object System.Drawing.Size(720, $contentH)
$pageIndiv.BackColor = $clrBg; $pageIndiv.Visible = $false
$pnlContent.Controls.Add($pageIndiv)

$lblColDiag = New-Object System.Windows.Forms.Label
$lblColDiag.Text = "-- DIAGNOSTIC & REPARATION --"; $lblColDiag.Font = $fntSubTitle
$lblColDiag.ForeColor = $clrAccent; $lblColDiag.Location = New-Object System.Drawing.Point(10, 10)
$lblColDiag.AutoSize = $true; $pageIndiv.Controls.Add($lblColDiag)

$sepLeft = New-Object System.Windows.Forms.Panel; $sepLeft.Location = New-Object System.Drawing.Point(10, 32)
$sepLeft.Size = New-Object System.Drawing.Size(330, 1); $sepLeft.BackColor = $clrAccent
$pageIndiv.Controls.Add($sepLeft)

$btnCHK = New-StyledButton "[ CHKDSK  -- Diagnostic disque ]"   10  40 330 38 $pageIndiv $clrAccent
$btnCHKRepair = New-StyledButton "[ CHKDSK  -- Reparer le disque ]"   10  86 330 38 $pageIndiv $clrAmber
$btnDISMScan = New-StyledButton "[ DISM    -- ScanHealth ]"           10 132 330 38 $pageIndiv $clrAccent
$btnDISM = New-StyledButton "[ DISM    -- RestoreHealth ]"        10 178 330 38 $pageIndiv $clrAccent
$btnSFC = New-StyledButton "[ SFC     -- Verif. fichiers sys. ]" 10 224 330 38 $pageIndiv $clrAccent

$lblColOpt = New-Object System.Windows.Forms.Label
$lblColOpt.Text = "-- OPTIMISATION WinSxS --"; $lblColOpt.Font = $fntSubTitle
$lblColOpt.ForeColor = $clrViolet; $lblColOpt.Location = New-Object System.Drawing.Point(365, 10)
$lblColOpt.AutoSize = $true; $pageIndiv.Controls.Add($lblColOpt)

$sepRight = New-Object System.Windows.Forms.Panel; $sepRight.Location = New-Object System.Drawing.Point(365, 32)
$sepRight.Size = New-Object System.Drawing.Size(345, 1); $sepRight.BackColor = $clrViolet
$pageIndiv.Controls.Add($sepRight)

$btnDISMAnalyze = New-StyledButton "[ DISM  -- Analyser WinSxS ]"  365  40 345 38 $pageIndiv $clrViolet
$btnDISMCleanup = New-StyledButton "[ DISM  -- Nettoyer WinSxS ]"  365  86 345 38 $pageIndiv $clrViolet

foreach ($b in @($btnDISMAnalyze, $btnDISMCleanup)) {
    $b.Add_MouseEnter({ $this.BackColor = [System.Drawing.Color]::FromArgb(30, 10, 60); $this.ForeColor = $clrViolet })
    $b.Add_MouseLeave({ $this.BackColor = $clrPanelAlt; $this.ForeColor = $clrText })
}

# ============================================================
# TOOLTIPS — boutons individuels
# ============================================================
$toolTip.SetToolTip($btnCHK,
    "CHKDSK — Diagnostic disque (lecture seule)" + [Environment]::NewLine +
    "Verifie l'integrite du systeme de fichiers." + [Environment]::NewLine +
    "Aucune reparation effectuee.")

$toolTip.SetToolTip($btnCHKRepair,
    "CHKDSK /f /r — Reparation disque" + [Environment]::NewLine +
    "Recherche les secteurs defectueux et corrige les erreurs." + [Environment]::NewLine +
    "Analyse longue — redemarrage souvent necessaire.")

$toolTip.SetToolTip($btnDISMScan,
    "DISM /ScanHealth — Analyse image systeme" + [Environment]::NewLine +
    "Detecte les corruptions dans l'image Windows." + [Environment]::NewLine +
    "Diagnostic uniquement — aucune correction effectuee.")

$toolTip.SetToolTip($btnDISM,
    "DISM /RestoreHealth — Reparation image systeme" + [Environment]::NewLine +
    "Repare les fichiers systeme corrompus." + [Environment]::NewLine +
    "Utilise Windows Update ou une source locale (ISO/WIM).")

$toolTip.SetToolTip($btnSFC,
    "SFC /scannow — Verification fichiers systeme" + [Environment]::NewLine +
    "Verifie et repare les fichiers systeme Windows corrompus." + [Environment]::NewLine +
    "A executer apres une reparation DISM.")

$toolTip.SetToolTip($btnDISMAnalyze,
    "DISM /AnalyzeComponentStore — Analyse WinSxS" + [Environment]::NewLine +
    "Estime l'espace disque recuperable dans le magasin WinSxS." + [Environment]::NewLine +
    "Aucune suppression — analyse uniquement.")

$toolTip.SetToolTip($btnDISMCleanup,
    "DISM /StartComponentCleanup — Nettoyage WinSxS" + [Environment]::NewLine +
    "Supprime les anciennes versions de mises a jour Windows." + [Environment]::NewLine +
    "Libere de l'espace disque — action irreversible." + [Environment]::NewLine +
    "Conseil : sauvegarde recommandee avant utilisation.")

# ============================================================
# SUITE PAGE 2
# ============================================================
$sepH = New-Object System.Windows.Forms.Panel; $sepH.Location = New-Object System.Drawing.Point(10, 280)
$sepH.Size = New-Object System.Drawing.Size(700, 1); $sepH.BackColor = $clrBorder
$pageIndiv.Controls.Add($sepH)

$lblLogTitle2 = New-Object System.Windows.Forms.Label
$lblLogTitle2.Text = "-- JOURNAL D'OPERATION --"; $lblLogTitle2.Font = $fntSubTitle
$lblLogTitle2.ForeColor = $clrAccent; $lblLogTitle2.Location = New-Object System.Drawing.Point(10, 285)
$lblLogTitle2.AutoSize = $true; $pageIndiv.Controls.Add($lblLogTitle2)

$logBoxIndiv = New-Object System.Windows.Forms.RichTextBox
$logBoxIndiv.Location = New-Object System.Drawing.Point(10, 302)
$logBoxIndiv.Size = New-Object System.Drawing.Size(700, 270)
$logBoxIndiv.BackColor = $clrLogBg; $logBoxIndiv.ForeColor = $clrText
$logBoxIndiv.Font = $fntLog; $logBoxIndiv.ReadOnly = $true
$logBoxIndiv.BorderStyle = "FixedSingle"; $logBoxIndiv.ScrollBars = "Vertical"
$logBoxIndiv.WordWrap = $false; $pageIndiv.Controls.Add($logBoxIndiv)

$btnExportLog2 = New-StyledButton "[ EXPORTER LOG ]" 550 580 150 22 $pageIndiv $clrTextDim
$btnExportLog2.Font = $fntSmall; $btnExportLog2.ForeColor = $clrTextMid
$btnExportLog2.FlatAppearance.BorderColor = $clrTextDim

# Bouton ARRETER de la page Outils (masque hors operation)
$btnStopIndiv = New-Object System.Windows.Forms.Button
$btnStopIndiv.Text = "[ ARRETER ]"; $btnStopIndiv.Size = New-Object System.Drawing.Size(140, 20)
$btnStopIndiv.Location = New-Object System.Drawing.Point(570, 282)
$btnStopIndiv.FlatStyle = "Flat"
$btnStopIndiv.FlatAppearance.BorderColor = $clrRed; $btnStopIndiv.FlatAppearance.BorderSize = 1
$btnStopIndiv.BackColor = [System.Drawing.Color]::FromArgb(50, 10, 10)
$btnStopIndiv.ForeColor = $clrRed; $btnStopIndiv.Font = $fntSmall
$btnStopIndiv.Cursor = [System.Windows.Forms.Cursors]::Hand; $btnStopIndiv.Visible = $false
$btnStopIndiv.Add_MouseEnter({ $this.BackColor = [System.Drawing.Color]::FromArgb(80, 15, 15) })
$btnStopIndiv.Add_MouseLeave({ $this.BackColor = [System.Drawing.Color]::FromArgb(50, 10, 10) })
$pageIndiv.Controls.Add($btnStopIndiv)

$script:indivButtons = @($btnCHK, $btnCHKRepair, $btnDISMScan, $btnDISM, $btnSFC, $btnDISMAnalyze, $btnDISMCleanup)

# ============================================================
# NAVIGATION
# ============================================================
function Set-NavActive {
    param($aBtn, $iBtn, $aPanel, $iPanel)
    $aBtn.BackColor = [System.Drawing.Color]::FromArgb(0, 30, 40); $aBtn.ForeColor = $clrAccent
    $aBtn.FlatAppearance.BorderSize = 0
    $iBtn.BackColor = $clrNavInactive; $iBtn.ForeColor = $clrTextDim
    $iBtn.FlatAppearance.BorderSize = 0
    $aPanel.Visible = $true; $iPanel.Visible = $false
    $script:activeNavBtn = $aBtn; $pnlNav.Invalidate()
    $script:activeLogBox = if ($aPanel -eq $pageAuto) { $logBoxAuto }else { $logBoxIndiv }
}

$btnNavAuto.Add_Click({ if (-not $script:isRunning) { Set-NavActive $btnNavAuto $btnNavIndiv $pageAuto $pageIndiv } })
$btnNavIndiv.Add_Click({ if (-not $script:isRunning) { Set-NavActive $btnNavIndiv $btnNavAuto $pageIndiv $pageAuto } })

# ============================================================
# TIMERS
# ============================================================
$timerClock = New-Object System.Windows.Forms.Timer
$timerClock.Interval = 1000
$timerClock.Add_Tick({ $statusTime.Text = (Get-Date).ToString("HH:mm:ss") })
$timerClock.Start()

# ============================================================
# EXPORT / BROWSE / STOP
# ============================================================
function Export-Log {
    $sfd = New-Object System.Windows.Forms.SaveFileDialog
    $sfd.Filter   = "Fichier texte (*.txt)|*.txt"
    $sfd.FileName = "winmedic_log_$(Get-Date -Format 'yyyyMMdd_HHmmss').txt"
    $sfd.Title    = "Exporter le journal - WinMedic"
    if ($sfd.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
        $box     = $script:activeLogBox
        $content = if ($box.Lines.Count -gt 0) { $box.Lines -join "`r`n" } else { $box.Text }
        # UTF-8 avec BOM — assure l'affichage correct des accents dans tout editeur
        $utf8Bom = New-Object System.Text.UTF8Encoding($true)
        [System.IO.File]::WriteAllText($sfd.FileName, $content, $utf8Bom)
        Write-Log "Journal exporte : $($sfd.FileName)" "ok"
        Set-Status "Log exporte" "ok"
    }
}
$btnExportLog1.Add_Click({ $script:activeLogBox = $logBoxAuto; Export-Log })
$btnExportLog2.Add_Click({ $script:activeLogBox = $logBoxIndiv; Export-Log })

$btnStopIndiv.Add_Click({
        if (-not [string]::IsNullOrEmpty($script:indivStopFile)) {
            try { "" | Out-File -FilePath $script:indivStopFile -Encoding UTF8 -ErrorAction SilentlyContinue } catch {}
        }
        Write-Log "Arret demande par l'utilisateur." "warn"
        Set-Status "Arret en cours..." "warn"
        $btnStopIndiv.Enabled = $false
    })

$btnBrowseISO.Add_Click({
        $fd = New-Object System.Windows.Forms.OpenFileDialog
        $fd.Filter = "Image Windows (*.iso)|*.iso"
        $fd.Title = "Selectionner une image ISO Windows"
        if ($fd.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
            $txtISOPath.Text = $fd.FileName; $txtISOPath.ForeColor = $clrText
            $cbForceISO.Checked = $true
            Write-Log "ISO selectionne : $($fd.FileName)" "ok"
        }
    })

$cbForceISO.Add_CheckedChanged({
        if (-not $cbForceISO.Checked) {
            $txtISOPath.Text = "Aucun ISO selectionne..."
            $txtISOPath.ForeColor = $clrTextDim
        }
    })

$btnStop.Add_Click({
        $script:stopRequested = $true
        if (-not [string]::IsNullOrEmpty($script:stopFile)) {
            try { "" | Out-File -FilePath $script:stopFile -Encoding UTF8 -ErrorAction SilentlyContinue } catch {}
        }
        Write-Log "Arret demande par l'utilisateur." "warn"
        Set-Status "Arret en cours..." "warn"
        $btnStop.Enabled = $false
    })

# ============================================================
# BOUTON AUTO — SEQUENCE COMPLETE
# ============================================================
$btnAuto.Add_Click({
        if ($script:isRunning) { Write-Log "Operation deja en cours." "warn"; return }

        $pnlReport.Visible = $false
        $script:stepResults = @{}
        $script:stopRequested = $false
        $script:opStartTime = Get-Date

        $script:sentinelFile = $env:TEMP + "\" + [System.Guid]::NewGuid().ToString() + ".sentinel"
        $script:stopFile = $env:TEMP + "\" + [System.Guid]::NewGuid().ToString() + ".stop"

        # Memorise l'ISO a monter pour pouvoir le demonter si l'app est fermee en pleine operation
        if ($cbForceISO.Checked -and $txtISOPath.Text -ne "Aucun ISO selectionne..." -and $txtISOPath.Text -ne "") {
            $script:mountedISOPath = $txtISOPath.Text
        }
        else { $script:mountedISOPath = $null }

        Lock-UI $true
        $progressBar.Style = "Marquee"
        $progressBar.Visible = $true
        $btnStop.Visible = $true
        $btnStop.Enabled = $true
        $timerSpinner.Start()
        $script:activeLogBox = $logBoxAuto
        $lblStep.Text = "[ >... ] Sequence en cours..."

        Write-Log "======================================" "title"
        Write-Log "  DEMARRAGE SEQUENCE AUTOMATIQUE"       "title"
        Write-Log "======================================" "title"

        $RS_LogBox = $logBoxAuto
        $RS_CbISO = $cbForceISO
        $RS_TxtISO = $txtISOPath
        $RS_Timeout = $script:timeoutMinutes
        $RS_Sentinel = $script:sentinelFile
        $RS_StopFile = $script:stopFile
        $RS_G = $clrGreen; $RS_A = $clrAmber; $RS_R = $clrRed
        $RS_Ac = $clrAccent; $RS_T = $clrText; $RS_B = $clrBorder
        $RS_Step = $lblStep
        # Question posee par le runspace (erreur CHKDSK) : affichee par timerWatch sur le thread UI.
        # Ne PAS afficher de MessageBox via Control.Invoke depuis le runspace : l'UI gele.
        $script:tw_Ask = [hashtable]::Synchronized(@{ Pending = $false; Msg = ""; Title = ""; Answer = $null; Declined = $false })
        $RS_Ask = $script:tw_Ask

        $runspace = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
        $runspace.ApartmentState = "STA"
        $runspace.ThreadOptions = "ReuseThread"
        $runspace.Open()

        $varMap = @{
            logBoxAuto = $RS_LogBox
            cbForceISO = $RS_CbISO; txtISOPath = $RS_TxtISO
            timeoutMinutes = $RS_Timeout
            sentinelFile = $RS_Sentinel; stopFile = $RS_StopFile
            clrGreen = $RS_G; clrAmber = $RS_A; clrRed = $RS_R
            clrAccent = $RS_Ac; clrText = $RS_T; clrBorder = $RS_B
            lblStep = $RS_Step
            askBox = $RS_Ask
        }
        foreach ($kv in $varMap.GetEnumerator()) {
            $runspace.SessionStateProxy.SetVariable($kv.Key, $kv.Value)
        }

        $ps = [System.Management.Automation.PowerShell]::Create()
        $ps.Runspace = $runspace

        $ps.AddScript({

                $oemCP = [System.Text.Encoding]::GetEncoding(
                    [System.Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage
                )

                function RS-Log {
                    param($msg, $type = "info")
                    $clr = switch ($type) {
                        "ok" { $clrGreen }
                        "warn" { $clrAmber }
                        "error" { $clrRed }
                        "title" { $clrAccent }
                        "sep" { $clrBorder }
                        default { $clrText }
                    }
                    $logBoxAuto.Invoke([Action] {
                            $logBoxAuto.SelectionStart = $logBoxAuto.TextLength
                            $logBoxAuto.SelectionLength = 0
                            $logBoxAuto.SelectionColor = $clr
                            $logBoxAuto.AppendText("[$((Get-Date).ToString('HH:mm:ss'))]  $msg`n")
                            $logBoxAuto.ScrollToCaret()
                        })
                }

                function RS-StopRequested { return (Test-Path $stopFile) }

                function RS-Step {
                    param($msg)
                    $script:RS_StepBase = $msg
                    $lblStep.Invoke([Action] { $lblStep.Text = "[ >... ] $msg" })
                }

                # Avancement (SFC / CHKDSK en mode silencieux) affiche sur la ligne d'etape
                function RS-Progress {
                    param($info)
                    $txt = "[ >... ] $($script:RS_StepBase) — $info"
                    $lblStep.Invoke([Action] { $lblStep.Text = $txt })
                }

                $results = @{}
                function RS-Record {
                    param($name, [bool]$ok, $code = 0)
                    $results[$name] = @{Ok = $ok; Code = $code }
                }

                function RS-RunCmd {
                    param($exe, $cmdArgs, $enc = $oemCP, [bool]$quietProgress = $false)
                    $script:RS_LastExit = -999
                    $script:RS_Out = New-Object System.Text.StringBuilder   # sortie hors "%" (verdict SFC)
                    $pRef = $null
                    try {
                        $psi = New-Object System.Diagnostics.ProcessStartInfo
                        $psi.FileName = $exe
                        $psi.Arguments = $cmdArgs
                        $psi.RedirectStandardOutput = $true
                        $psi.RedirectStandardError = $true
                        $psi.UseShellExecute = $false
                        $psi.CreateNoWindow = $true
                        $psi.StandardOutputEncoding = $enc
                        $psi.StandardErrorEncoding = $enc
                        $proc = New-Object System.Diagnostics.Process
                        $pRef = $proc
                        $proc.StartInfo = $psi
                        $proc.Start() | Out-Null
                        $dl = (Get-Date).AddMinutes($timeoutMinutes)
                        $prevLine = $null; $prevPct = $null
                        $t0 = Get-Date; $lastBeat = $t0
                        # Lecture asynchrone : SFC n'ecrit rien avant la fin quand sa sortie est
                        # redirigee ; un ReadLine() bloquant empechait alors ARRETER et le timeout.
                        $task = $null
                        while ($true) {
                            if (RS-StopRequested) {
                                RS-Log "Arret demande — arret du processus." "warn"
                                try { $proc.Kill() } catch {}
                                $script:RS_LastExit = -2
                                return
                            }
                            if ((Get-Date) -gt $dl) {
                                RS-Log "TIMEOUT ($timeoutMinutes min)." "error"
                                try { $proc.Kill() } catch {}
                                $script:RS_LastExit = -1
                                return
                            }
                            if ($null -eq $task) { $task = $proc.StandardOutput.ReadLineAsync() }
                            if (-not $task.Wait(500)) {
                                # Aucune sortie : signe de vie (duree ecoulee) tant qu'aucun % n'a ete recu
                                if ($quietProgress -and $null -eq $prevPct -and ((Get-Date) - $lastBeat).TotalSeconds -ge 15) {
                                    $lastBeat = Get-Date
                                    RS-Progress ("en cours depuis {0} min" -f [int][math]::Floor(((Get-Date) - $t0).TotalMinutes))
                                }
                                continue
                            }
                            $raw = $task.Result; $task = $null
                            if ($null -eq $raw) { break }   # fin du flux
                            $raw = $raw.Replace(([char]0).ToString(), '')
                            if (-not [string]::IsNullOrWhiteSpace($raw)) {
                                $t = $raw.Trim()
                                # Mode silencieux (SFC/CHKDSK) : lignes "N %" hors journal, affichees sur la ligne d'etape
                                # (dernier % de la ligne = total pour chkdsk "Etape : x % ; Total : y %")
                                if ($quietProgress -and $t -match '\d+\s*%') {
                                    $ms = [regex]::Matches($t, '(\d+(?:[.,]\d+)?)\s*%')
                                    $pct = $ms[$ms.Count - 1].Groups[1].Value
                                    if ($pct -ne $prevPct) { RS-Progress "$pct %"; $prevPct = $pct }
                                    continue
                                }
                                if ($t -ne $prevLine) { RS-Log $t; $prevLine = $t; [void]$script:RS_Out.AppendLine($t) }
                            }
                        }
                        $proc.WaitForExit(60000) | Out-Null
                        $errRaw = $proc.StandardError.ReadToEnd()
                        if (-not [string]::IsNullOrWhiteSpace($errRaw)) {
                            foreach ($el in ($errRaw -split "`r`n|`n")) {
                                if (-not [string]::IsNullOrWhiteSpace($el)) { RS-Log $el.Trim() "warn" }
                            }
                        }
                        $script:RS_LastExit = [int]$proc.ExitCode
                    }
                    catch {
                        RS-Log "ERREUR RS-RunCmd : $($_.Exception.Message)" "error"
                        $script:RS_LastExit = -999
                    }
                    finally {
                        if ($null -ne $pRef) {
                            try { if (-not $pRef.HasExited) { $pRef.Kill() } } catch {}
                        }
                    }
                }

                # DISM : -2146498554 (0x800F0806) et 3010 = redemarrage requis
                $REBOOT_CODES = @(-2146498554, 3010)

                # SFC renvoie 0 meme s'il n'a pas pu tout reparer : le verdict est lu dans son
                # message final (FR/EN ; '.' = lettre accentuee ou apostrophe typographique).
                function RS-SfcVerdict {
                    param($text)
                    if ($text -match 'unable to fix|pas pu en r.parer|pas pu r.parer') { return "unrepaired" }
                    if ($text -match 'repair pending|r.paration du syst.me est en attente') { return "pending" }
                    if ($text -match 'could not perform|could not start|pas pu effectuer|pas pu d.marrer') { return "failed" }
                    if ($text -match 'successfully repaired|les a r.par.s') { return "repaired" }
                    if ($text -match 'did not find any integrity|aucune violation') { return "clean" }
                    return "unknown"
                }

                try {
                    [WinMedic.Power]::KeepAwake()
                    if (RS-StopRequested) { return }
                    # Lecteur / dossier du Windows DEMARRE (pas forcement C:)
                    $sysDrive = if ($env:SystemDrive) { $env:SystemDrive } else { "C:" }
                    $sysRoot  = if ($env:SystemRoot)  { $env:SystemRoot }  else { "$sysDrive\Windows" }
                    $sys32    = Join-Path $sysRoot "System32"
                    RS-Log ""; RS-Log "[ ETAPE 0 ] Verification $sys32" "title"
                    if (-not (Test-Path $sys32)) {
                        RS-Log "ERREUR : $sys32 introuvable. Abandon." "error"; return
                    }
                    RS-Log "OK  $sys32 trouve (Windows sur $sysDrive)." "ok"

                    if (RS-StopRequested) { return }
                    RS-Log ""; RS-Log "[ ETAPE 1 ] CHKDSK — Diagnostic $sysDrive (lecture seule)" "title"
                    RS-Step "Etape 1/4 — CHKDSK (diagnostic disque)"
                    RS-RunCmd "chkdsk.exe" $sysDrive $oemCP $true
                    $chkX = $script:RS_LastExit
                    # Codes chkdsk : 0 = OK, 2 = nettoyage mineur, 3 = erreurs detectees (sans /f)
                    RS-Record "CHKDSK" ($chkX -eq 0 -or $chkX -eq 2) $chkX
                    if ($chkX -eq 0) { RS-Log "OK  CHKDSK termine, aucune erreur." "ok" }
                    elseif ($chkX -eq 2) { RS-Log "OK  CHKDSK termine (nettoyage mineur possible, pas d'erreur de fichiers)." "ok" }
                    elseif ($chkX -eq -2) { RS-Log "CHKDSK interrompu." "warn" }
                    else {
                        $chkWhy = switch ($chkX) {
                            3       { "Des erreurs du systeme de fichiers ont ete detectees.`nConseil : planifier CHKDSK /f /r (page Outils) et redemarrer AVANT de reparer Windows." }
                            -1      { "CHKDSK a depasse le delai maximum (timeout)." }
                            default { "CHKDSK n'a pas pu verifier le disque (code $chkX)." }
                        }
                        RS-Log "ERREUR CHKDSK code $chkX." "error"
                        foreach ($l in ($chkWhy -split "`n")) { RS-Log $l "warn" }

                        # Le technicien decide : continuer (DISM/SFC) ou arreter pour traiter le disque.
                        # Boite affichee sur le thread UI (meme mecanisme que les autres Invoke).
                        RS-Step "En attente de la decision du technicien (erreur CHKDSK)"
                        $chkMsg = "CHKDSK a signale un probleme sur $sysDrive (code $chkX).`n`n$chkWhy`n`n" +
                                  "OUI : continuer quand meme (DISM, SFC, WinSxS)`n" +
                                  "NON : arreter la sequence et consulter le journal"
                        # Demande deposee dans askBox ; timerWatch (thread UI) affiche la boite et
                        # renvoie la reponse. On attend ici sans bloquer l'interface.
                        $askBox.Answer = $null
                        $askBox.Msg = $chkMsg
                        $askBox.Title = "CHKDSK — erreur detectee"
                        $askBox.Pending = $true
                        while ($askBox.Pending -and -not (RS-StopRequested)) { Start-Sleep -Milliseconds 300 }
                        $askBox.Pending = $false
                        $answer = $askBox.Answer
                        if ("$answer" -ne "Yes") {
                            $askBox.Declined = $true
                            RS-Log "Sequence arretee par le technicien apres l'erreur CHKDSK." "warn"
                            return
                        }
                        RS-Log "Le technicien a choisi de continuer malgre l'erreur CHKDSK." "warn"
                        RS-Step "Etape 1/4 — CHKDSK termine avec erreur, poursuite"
                    }

                    if (RS-StopRequested) { return }
                    RS-Log ""; RS-Log "[ ETAPE 2 ] DISM — ScanHealth" "title"
                    RS-Step "Etape 2/4 — DISM (image systeme)"
                    RS-Log "Cette etape peut prendre plusieurs minutes..." "warn"

                    $isoForce = $cbForceISO.Invoke([Func[object]] { $cbForceISO.Checked })
                    $isoPath2 = $txtISOPath.Invoke([Func[object]] { $txtISOPath.Text })

                    if ($isoForce -and $isoPath2 -ne "Aucun ISO selectionne..." -and $isoPath2 -ne "") {
                        RS-Log "Mode ISO force." "warn"
                        $isoMounted = $false
                        try {
                            if (-not (Test-Path $isoPath2)) {
                                RS-Log "ERREUR : fichier ISO introuvable : $isoPath2" "error"
                                RS-Record "DISM RestoreHealth" $false -1
                            }
                            else {
                                $diskImg = Mount-DiskImage -ImagePath $isoPath2 -PassThru -ErrorAction Stop
                                $isoMounted = $true
                                $letter = ($diskImg | Get-Volume).DriveLetter

                                # Source : install.wim (ISO Microsoft classique) ou install.esd (Media Creation Tool)
                                $src = $null
                                foreach ($cand in @(@{ F = "install.wim"; T = "wim" }, @{ F = "install.esd"; T = "esd" })) {
                                    $p = "${letter}:\sources\$($cand.F)"
                                    if (Test-Path $p) { $src = @{ Path = $p; Type = $cand.T; File = $cand.F }; break }
                                }

                                if (-not $src) {
                                    RS-Log "ERREUR : ni install.wim ni install.esd dans l'ISO (${letter}:\sources)." "error"
                                    RS-Record "DISM RestoreHealth" $false -1
                                }
                                else {
                                    RS-Log "Source trouvee : $($src.File)" "ok"

                                    # Windows installe (celui qui sera repare)
                                    $cv = Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion" -ErrorAction SilentlyContinue
                                    $locEdition = [string]$cv.EditionID
                                    $locBuild   = 0; [int]::TryParse([string]$cv.CurrentBuildNumber, [ref]$locBuild) | Out-Null
                                    RS-Log "Windows installe : edition $locEdition, build $locBuild." "info"

                                    # Choix de l'index : meme edition que le Windows installe (Home = Core, Pro = Professional...)
                                    $idx = 1; $chosen = $null; $editions = @()
                                    try {
                                        foreach ($im in @(Get-WindowsImage -ImagePath $src.Path -ErrorAction Stop)) {
                                            $d = Get-WindowsImage -ImagePath $src.Path -Index $im.ImageIndex -ErrorAction SilentlyContinue
                                            if (-not $d) { continue }
                                            $editions += "$($d.ImageIndex)=$($d.EditionId)"
                                            if (-not $chosen -and $d.EditionId -eq $locEdition) { $chosen = $d }
                                        }
                                    }
                                    catch { RS-Log "WARN  Lecture des editions de l'ISO impossible : $($_.Exception.Message)" "warn" }

                                    if ($chosen) {
                                        $idx = $chosen.ImageIndex
                                        RS-Log "OK  Index $idx : $($chosen.ImageName) ($($chosen.EditionId))." "ok"
                                        # L'objet Get-WindowsImage n'a pas de propriete Version : le build est dans .Build (UInt32)
                                        $imgBuild = [int]$chosen.Build
                                        if ($imgBuild -gt 0 -and $locBuild -gt 0 -and $imgBuild -ne $locBuild) {
                                            RS-Log "WARN  Build de l'ISO ($imgBuild) different du Windows installe ($locBuild)." "warn"
                                            RS-Log "      DISM peut refuser la source : utiliser un ISO de la meme version de Windows." "warn"
                                        }
                                    }
                                    else {
                                        RS-Log "WARN  Edition '$locEdition' absente de l'ISO (editions : $($editions -join ', '))." "warn"
                                        RS-Log "      Index 1 utilise par defaut : reparation possiblement incomplete ou refusee." "warn"
                                    }

                                    RS-Log "Repare le Windows DEMARRE (/Online) ; l'ISO sert uniquement de source de fichiers." "info"
                                    RS-RunCmd "DISM.exe" "/Online /Cleanup-Image /RestoreHealth /Source:$($src.Type):`"$($src.Path)`":$idx /LimitAccess" $oemCP $true
                                    $xISO = $script:RS_LastExit
                                    RS-Record "DISM RestoreHealth" ($xISO -eq 0) $xISO
                                    if ($xISO -eq 0) { RS-Log "OK  DISM via ISO reussi." "ok" }
                                    elseif ($REBOOT_CODES -contains $xISO) { RS-Log "WARN  DISM ISO : redemarrage requis." "warn" }
                                    else { RS-Log "ERREUR DISM ISO code $xISO." "error" }
                                }
                            }
                        }
                        catch {
                            RS-Log "ERREUR montage/DISM ISO : $($_.Exception.Message)" "error"
                            RS-Record "DISM RestoreHealth" $false -1
                        }
                        finally {
                            if ($isoMounted) {
                                try { Dismount-DiskImage -ImagePath $isoPath2 -ErrorAction SilentlyContinue | Out-Null } catch {}
                            }
                        }
                    }
                    else {
                        RS-RunCmd "DISM.exe" "/Online /Cleanup-Image /ScanHealth" $oemCP $true
                        $scanX = $script:RS_LastExit
                        RS-Record "DISM ScanHealth" ($scanX -eq 0) $scanX
                        if ($scanX -eq 0) {
                            RS-Log "OK  ScanHealth termine." "ok"
                            if (-not (RS-StopRequested)) {
                                RS-Log ""; RS-Log "[ ETAPE 2.1 ] DISM — RestoreHealth" "title"
                                RS-RunCmd "DISM.exe" "/Online /Cleanup-Image /RestoreHealth" $oemCP $true
                                $restX = $script:RS_LastExit
                                RS-Record "DISM RestoreHealth" ($restX -eq 0) $restX
                                if ($restX -eq 0) { RS-Log "OK  RestoreHealth termine." "ok" }
                                elseif ($REBOOT_CODES -contains $restX) { RS-Log "WARN  RestoreHealth : redemarrage requis." "warn" }
                                else { RS-Log "ERREUR RestoreHealth code $restX." "error" }
                            }
                        }
                        else {
                            RS-Log "ERREUR ScanHealth code $scanX." "error"
                            RS-Record "DISM RestoreHealth" $false $scanX
                        }
                    }

                    if (RS-StopRequested) { return }
                    RS-Log ""; RS-Log "[ ETAPE 3 ] SFC — Verification fichiers systeme" "title"
                    RS-Step "Etape 3/4 — SFC (fichiers systeme)"
                    RS-RunCmd "sfc.exe" "/scannow" ([System.Text.Encoding]::Unicode) $true
                    $sfcX = $script:RS_LastExit
                    $cbsLog = Join-Path $sysRoot "Logs\CBS\CBS.log"
                    if ($sfcX -ne 0) {
                        RS-Record "SFC" $false $sfcX
                        if ($sfcX -eq -2) { RS-Log "SFC interrompu." "warn" }
                        else { RS-Log "ERREUR SFC code $sfcX." "error" }
                    }
                    else {
                        switch (RS-SfcVerdict $script:RS_Out.ToString()) {
                            "clean" { RS-Record "SFC" $true 0; RS-Log "OK  SFC termine : aucune violation d'integrite." "ok" }
                            "repaired" {
                                RS-Record "SFC" $true 9000
                                RS-Log "OK  SFC a repare des fichiers corrompus. Redemarrage recommande." "ok"
                            }
                            "unrepaired" {
                                RS-Record "SFC" $false 9001
                                RS-Log "ERREUR SFC : des fichiers corrompus n'ont PAS pu etre repares." "error"
                                RS-Log "Conseil : redemarrer puis relancer SFC ; details ([SR]) : $cbsLog" "warn"
                            }
                            "pending" {
                                RS-Record "SFC" $false 9002
                                RS-Log "ERREUR SFC : une reparation est en attente. Redemarrer puis relancer." "error"
                            }
                            "failed" {
                                RS-Record "SFC" $false 9002
                                RS-Log "ERREUR SFC : l'operation demandee n'a pas pu etre effectuee." "error"
                                RS-Log "Conseil : verifier DISM RestoreHealth puis relancer ; details : $cbsLog" "warn"
                            }
                            default {
                                RS-Record "SFC" $true 0
                                RS-Log "WARN  SFC termine (code 0) mais resultat non reconnu : lire le message ci-dessus ou $cbsLog" "warn"
                            }
                        }
                    }

                    if (RS-StopRequested) { return }
                    RS-Log ""; RS-Log "[ ETAPE 4 ] DISM — Nettoyage WinSxS" "title"
                    RS-Step "Etape 4/4 — Nettoyage WinSxS"
                    RS-Log "Operation longue — veuillez patienter..." "warn"
                    RS-RunCmd "DISM.exe" "/Online /Cleanup-Image /StartComponentCleanup" $oemCP $true
                    $wxX = $script:RS_LastExit
                    RS-Record "WinSxS Nettoyage" ($wxX -eq 0 -or ($REBOOT_CODES -contains $wxX)) $wxX
                    if ($wxX -eq 0) { RS-Log "OK  WinSxS termine." "ok" }
                    elseif ($REBOOT_CODES -contains $wxX) { RS-Log "WARN  WinSxS : redemarrage requis avant nettoyage." "warn" }
                    else { RS-Log "ERREUR WinSxS code $wxX." "error" }

                    RS-Log ""; RS-Log "======================================" "title"
                    RS-Log "  SEQUENCE TERMINEE" "title"
                    RS-Log "  Redemarrage recommande." "title"
                    RS-Log "======================================" "title"

                }
                finally {
                    try { [WinMedic.Power]::AllowSleep() } catch {}
                    try {
                        $lines = @()
                        foreach ($kv in $results.GetEnumerator()) { $lines += "$($kv.Key)|$($kv.Value.Ok)|$($kv.Value.Code)" }
                        $lines | Out-File -FilePath $sentinelFile -Encoding UTF8 -ErrorAction Stop
                    }
                    catch {
                        try { "" | Out-File -FilePath $sentinelFile -Encoding UTF8 } catch {}
                    }
                }

            }) | Out-Null

        $ps.BeginInvoke() | Out-Null

        $script:tw_Sentinel = $script:sentinelFile
        $script:tw_StartTime = $script:opStartTime
        $script:tw_PS = $ps
        $script:tw_RS = $runspace
        $script:tw_GraceTicks = 0

        $timerWatch = New-Object System.Windows.Forms.Timer
        $timerWatch.Interval = 800
        $timerWatch.Add_Tick({
                param($sender, $e)
                if ([string]::IsNullOrEmpty($script:tw_Sentinel)) { return }

                # Question du runspace (erreur CHKDSK) : boite affichee ici, sur le thread UI.
                # Timer arrete pendant l'affichage pour eviter une reentree du tick.
                if ($script:tw_Ask -and $script:tw_Ask.Pending) {
                    $sender.Stop()
                    $r = [System.Windows.Forms.MessageBox]::Show($form, $script:tw_Ask.Msg, $script:tw_Ask.Title,
                        [System.Windows.Forms.MessageBoxButtons]::YesNo,
                        [System.Windows.Forms.MessageBoxIcon]::Warning)
                    $script:tw_Ask.Answer = [string]$r
                    $script:tw_Ask.Pending = $false
                    $sender.Start()
                    return
                }

                $sentinelReady = Test-Path $script:tw_Sentinel

                # Filet de securite : detecter aussi la fin REELLE du runspace.
                # Si le script de fond se termine (ou echoue) sans avoir ecrit la
                # sentinelle, l'UI ne doit pas rester bloquee "en cours" indefiniment.
                $psEnded = $false
                try {
                    $st = [string]$script:tw_PS.InvocationStateInfo.State
                    $psEnded = $st -in @("Completed", "Failed", "Stopped", "Disconnected")
                }
                catch { $psEnded = $true }

                # Toujours en cours : on attend le prochain tick.
                if (-not $sentinelReady -and -not $psEnded) { $script:tw_GraceTicks = 0; return }

                # Runspace termine mais sentinelle absente : court delai de grace
                # (~3 ticks ≈ 2,4 s) pour laisser le fichier s'ecrire, sinon on
                # bascule en mode "interrompu" plutot que de figer l'interface.
                if (-not $sentinelReady) {
                    $script:tw_GraceTicks++
                    if ($script:tw_GraceTicks -lt 3) { return }
                }

                $sender.Stop(); $sender.Dispose()
                $timerSpinner.Stop()

                try { $script:tw_PS.Stop() } catch {}
                try { $script:tw_PS.Dispose() } catch {}
                try { $script:tw_RS.Close() } catch {}
                try { $script:tw_RS.Dispose() } catch {}

                if ($sentinelReady) {
                    try {
                        $lines = Get-Content $script:tw_Sentinel -Encoding UTF8 -ErrorAction SilentlyContinue
                        foreach ($line in $lines) {
                            $parts = $line -split "\|"
                            if ($parts.Count -eq 3) {
                                $script:stepResults[$parts[0]] = @{ Ok = ($parts[1] -eq "True"); Code = [int]$parts[2] }
                            }
                        }
                        Remove-Item $script:tw_Sentinel -Force -ErrorAction SilentlyContinue
                    }
                    catch {}
                }
                else {
                    Write-Log "ERREUR : la sequence s'est interrompue de maniere inattendue." "error"
                    Write-Log "Le processus de fond s'est arrete sans produire de rapport. Relancez la reparation." "warn"
                }

                try { Remove-Item $script:stopFile -Force -ErrorAction SilentlyContinue } catch {}
                $script:mountedISOPath = $null

                $elapsed = (Get-Date) - $script:tw_StartTime
                $duration = "{0}m {1}s" -f [int]$elapsed.TotalMinutes, $elapsed.Seconds

                if ($sentinelReady) {
                    # Arretee (bouton ARRETER ou refus apres erreur CHKDSK) ou terminee avec etapes en echec ?
                    $stopped = $script:stopRequested -or ($script:tw_Ask -and $script:tw_Ask.Declined)
                    $nbFail = @($script:stepResults.Values | Where-Object { -not $_.Ok -and $_.Code -ne -2146498554 -and $_.Code -ne 3010 }).Count

                    Reset-UI $duration
                    Show-Report $duration
                    if ($stopped) {
                        $lblStep.Text = "Sequence arretee — Duree : $duration"
                        Set-Status "Sequence arretee — voir le journal et le rapport" "warn"
                    }
                    elseif ($nbFail -gt 0) {
                        Set-Status "Sequence terminee avec $nbFail etape(s) en echec — voir le rapport" "warn"
                        [System.Windows.Forms.MessageBox]::Show(
                            "Sequence terminee, mais $nbFail etape(s) ont echoue ou signalent un probleme.`nConsultez le rapport et le journal.`nDuree : $duration",
                            "Termine avec des erreurs — WinMedic  © ofbridge_lab",
                            [System.Windows.Forms.MessageBoxButtons]::OK,
                            [System.Windows.Forms.MessageBoxIcon]::Warning)
                    }
                    else {
                        Set-Status "Sequence terminee — Redemarrage recommande" "ok"
                        [System.Windows.Forms.MessageBox]::Show(
                            "Sequence de reparation terminee.`nDuree : $duration`n`nUn redemarrage est recommande.",
                            "Termine — WinMedic  © ofbridge_lab",
                            [System.Windows.Forms.MessageBoxButtons]::OK,
                            [System.Windows.Forms.MessageBoxIcon]::Information)
                    }
                }
                else {
                    Reset-UI
                    Set-Status "Sequence interrompue — voir le journal" "error"
                    [System.Windows.Forms.MessageBox]::Show(
                        "La sequence s'est interrompue de maniere inattendue.`nAucun rapport n'a ete genere. Consultez le journal puis relancez.",
                        "Interrompu — WinMedic",
                        [System.Windows.Forms.MessageBoxButtons]::OK,
                        [System.Windows.Forms.MessageBoxIcon]::Warning)
                }
            })
        $timerWatch.Start()
    })

# ============================================================
# RUN-INDIVOP
# ============================================================
function Run-IndivOp {
    param($title, [scriptblock]$userBlock)
    if ($script:isRunning) { Write-Log "Operation deja en cours." "warn"; return }

    $script:activeLogBox = $logBoxIndiv
    Lock-UI $true
    $timerSpinner.Start()
    $btnStopIndiv.Visible = $true
    $btnStopIndiv.Enabled = $true
    Write-Sep
    Write-Log "-- $title" "title"

    $indivSentinel = $env:TEMP + "\" + [System.Guid]::NewGuid().ToString() + ".sentinel"
    $indivStopFile = $env:TEMP + "\" + [System.Guid]::NewGuid().ToString() + ".stop"
    $script:indivStopFile = $indivStopFile
    $blockCode = $userBlock.ToString()

    $IV_LogBox = $logBoxIndiv
    $IV_Timeout = $script:timeoutMinutes
    $IV_Sentinel = $indivSentinel
    $IV_G = $clrGreen; $IV_A = $clrAmber; $IV_R = $clrRed
    $IV_Ac = $clrAccent; $IV_T = $clrText; $IV_B = $clrBorder

    $runspace2 = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
    $runspace2.ApartmentState = "STA"; $runspace2.ThreadOptions = "ReuseThread"
    $runspace2.Open()

    $varMap2 = @{
        logBoxIndiv = $IV_LogBox; timeoutMinutes = $IV_Timeout
        sentinelFile = $IV_Sentinel; stopFile = $indivStopFile
        clrGreen = $IV_G; clrAmber = $IV_A; clrRed = $IV_R
        clrAccent = $IV_Ac; clrText = $IV_T; clrBorder = $IV_B
        statusLabel = $statusLabel; opTitle = $title
    }
    foreach ($kv in $varMap2.GetEnumerator()) {
        $runspace2.SessionStateProxy.SetVariable($kv.Key, $kv.Value)
    }

    $ps2 = [System.Management.Automation.PowerShell]::Create()
    $ps2.Runspace = $runspace2

    $fullScript = @"
`$oemCP = [System.Text.Encoding]::GetEncoding(
    [System.Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage
)

function IRS-Log { param(`$msg, `$type="info")
    `$clr = switch(`$type){
        "ok"    { `$clrGreen  }
        "warn"  { `$clrAmber  }
        "error" { `$clrRed    }
        "title" { `$clrAccent }
        "sep"   { `$clrBorder }
        default { `$clrText   }
    }
    `$logBoxIndiv.Invoke([Action]{
        `$logBoxIndiv.SelectionStart  = `$logBoxIndiv.TextLength
        `$logBoxIndiv.SelectionLength = 0
        `$logBoxIndiv.SelectionColor  = `$clr
        `$logBoxIndiv.AppendText("[`$((Get-Date).ToString('HH:mm:ss'))]  `$msg``n")
        `$logBoxIndiv.ScrollToCaret()
    })
}

function IRS-StopRequested { return (Test-Path `$stopFile) }

# DISM : -2146498554 (0x800F0806) et 3010 = redemarrage requis
`$REBOOT_CODES = @(-2146498554, 3010)

# SFC renvoie 0 meme s'il n'a pas pu tout reparer : verdict lu dans son message final
# (FR/EN ; '.' = lettre accentuee ou apostrophe typographique).
function IRS-SfcVerdict { param(`$text)
    if (`$text -match 'unable to fix|pas pu en r.parer|pas pu r.parer') { return "unrepaired" }
    if (`$text -match 'repair pending|r.paration du syst.me est en attente') { return "pending" }
    if (`$text -match 'could not perform|could not start|pas pu effectuer|pas pu d.marrer') { return "failed" }
    if (`$text -match 'successfully repaired|les a r.par.s') { return "repaired" }
    if (`$text -match 'did not find any integrity|aucune violation') { return "clean" }
    return "unknown"
}

# Avancement (SFC / CHKDSK en mode silencieux) affiche dans la barre d'etat
function IRS-Progress { param(`$info)
    `$txt = "  `$opTitle — `$info"
    `$statusLabel.Invoke([Action]{ `$statusLabel.Text = `$txt })
}

function IRS-RunCmd { param(`$exe, `$cmdArgs, `$enc = `$oemCP, [bool]`$quietProgress = `$false, `$stdinLines = `$null)
    `$script:IRS_LastExit = -999
    `$script:IRS_Out = New-Object System.Text.StringBuilder   # sortie hors "%" (verdict SFC)
    `$pRef = `$null
    try {
        `$psi = New-Object System.Diagnostics.ProcessStartInfo
        `$psi.FileName               = `$exe
        `$psi.Arguments              = `$cmdArgs
        `$psi.RedirectStandardOutput = `$true
        `$psi.RedirectStandardError  = `$true
        `$psi.UseShellExecute        = `$false
        `$psi.CreateNoWindow         = `$true
        # .NET Framework cree stdin avec [Console]::InputEncoding : en console UTF-8 (chcp 65001)
        # un BOM precede la 1re reponse ("O" devient "BOM+O", invalide pour chkdsk).
        # Encodage OEM (sans BOM) force le temps du Start().
        `$prevInEnc = `$null
        if (`$null -ne `$stdinLines) {
            `$psi.RedirectStandardInput = `$true
            try { `$prevInEnc = [Console]::InputEncoding; [Console]::InputEncoding = `$enc } catch { `$prevInEnc = `$null }
        }
        `$psi.StandardOutputEncoding = `$enc
        `$psi.StandardErrorEncoding  = `$enc
        `$proc = New-Object System.Diagnostics.Process
        `$pRef = `$proc
        `$proc.StartInfo = `$psi
        try { `$proc.Start() | Out-Null }
        finally { if (`$null -ne `$prevInEnc) { try { [Console]::InputEncoding = `$prevInEnc } catch {} } }
        if (`$null -ne `$stdinLines) {
            foreach (`$sl in `$stdinLines) { `$proc.StandardInput.WriteLine(`$sl) }
            `$proc.StandardInput.Close()
        }
        `$dl = (Get-Date).AddMinutes(`$timeoutMinutes)
        `$prevLine = `$null; `$prevPct = `$null
        `$t0 = Get-Date; `$lastBeat = `$t0
        # Lecture asynchrone : SFC n'ecrit rien avant la fin quand sa sortie est
        # redirigee ; un ReadLine() bloquant empechait alors ARRETER et le timeout.
        `$task = `$null
        while (`$true) {
            if (IRS-StopRequested) {
                IRS-Log "Arret demande — arret du processus." "warn"
                try { `$proc.Kill() } catch {}
                `$script:IRS_LastExit = -2
                return
            }
            if ((Get-Date) -gt `$dl) {
                IRS-Log "TIMEOUT (`$timeoutMinutes min)." "error"
                try { `$proc.Kill() } catch {}
                `$script:IRS_LastExit = -1
                return
            }
            if (`$null -eq `$task) { `$task = `$proc.StandardOutput.ReadLineAsync() }
            if (-not `$task.Wait(500)) {
                if (`$quietProgress -and `$null -eq `$prevPct -and ((Get-Date) - `$lastBeat).TotalSeconds -ge 15) {
                    `$lastBeat = Get-Date
                    IRS-Progress ("en cours depuis {0} min" -f [int][math]::Floor(((Get-Date) - `$t0).TotalMinutes))
                }
                continue
            }
            `$raw = `$task.Result; `$task = `$null
            if (`$null -eq `$raw) { break }
            `$raw = `$raw.Replace(([char]0).ToString(), '')
            if (-not [string]::IsNullOrWhiteSpace(`$raw)) {
                `$t = `$raw.Trim()
                if (`$quietProgress -and `$t -match '\d+\s*%') {
                    `$ms  = [regex]::Matches(`$t, '(\d+(?:[.,]\d+)?)\s*%')
                    `$pct = `$ms[`$ms.Count - 1].Groups[1].Value
                    if (`$pct -ne `$prevPct) { IRS-Progress "`$pct %"; `$prevPct = `$pct }
                    continue
                }
                if (`$t -ne `$prevLine) { IRS-Log `$t; `$prevLine = `$t; [void]`$script:IRS_Out.AppendLine(`$t) }
            }
        }
        `$proc.WaitForExit(60000) | Out-Null
        `$errRaw = `$proc.StandardError.ReadToEnd()
        if (-not [string]::IsNullOrWhiteSpace(`$errRaw)) {
            foreach (`$el in (`$errRaw -split "``r``n|``n")) {
                if (-not [string]::IsNullOrWhiteSpace(`$el)) { IRS-Log `$el.Trim() "warn" }
            }
        }
        `$script:IRS_LastExit = [int]`$proc.ExitCode
    } catch {
        IRS-Log "ERREUR IRS-RunCmd : `$(`$_.Exception.Message)" "error"
        `$script:IRS_LastExit = -999
    } finally {
        if (`$null -ne `$pRef) {
            try { if (-not `$pRef.HasExited) { `$pRef.Kill() } } catch {}
        }
    }
}

try {
    [WinMedic.Power]::KeepAwake()
    $blockCode
} catch {
    IRS-Log "ERREUR : `$(`$_.Exception.Message)" "error"
} finally {
    try { [WinMedic.Power]::AllowSleep() } catch {}
    try { "" | Out-File -FilePath `$sentinelFile -Encoding UTF8 } catch {}
}
"@

    $ps2.AddScript($fullScript) | Out-Null
    $ps2.BeginInvoke() | Out-Null

    $script:tw2_Sentinel = $indivSentinel
    $script:tw2_PS = $ps2
    $script:tw2_RS = $runspace2
    $script:tw2_GraceTicks = 0

    $timerW2 = New-Object System.Windows.Forms.Timer
    $timerW2.Interval = 600
    $timerW2.Add_Tick({
            param($sender, $e)
            if ([string]::IsNullOrEmpty($script:tw2_Sentinel)) { return }

            $sentinelReady = Test-Path $script:tw2_Sentinel

            # Filet de securite (comme la sequence auto) : detecter aussi la fin
            # reelle du runspace pour ne jamais rester bloque "en cours".
            $psEnded = $false
            try {
                $st = [string]$script:tw2_PS.InvocationStateInfo.State
                $psEnded = $st -in @("Completed", "Failed", "Stopped", "Disconnected")
            }
            catch { $psEnded = $true }

            if (-not $sentinelReady -and -not $psEnded) { $script:tw2_GraceTicks = 0; return }
            if (-not $sentinelReady) {
                $script:tw2_GraceTicks++
                if ($script:tw2_GraceTicks -lt 4) { return }
            }

            $sender.Stop(); $sender.Dispose()
            $timerSpinner.Stop()

            try { $script:tw2_PS.Stop() } catch {}
            try { $script:tw2_PS.Dispose() } catch {}
            try { $script:tw2_RS.Close() } catch {}
            try { $script:tw2_RS.Dispose() } catch {}
            Remove-Item $script:tw2_Sentinel -Force -ErrorAction SilentlyContinue
            try { Remove-Item $script:indivStopFile -Force -ErrorAction SilentlyContinue } catch {}

            $btnStopIndiv.Visible = $false
            Lock-UI $false

            if ($sentinelReady) {
                $lblStep.Text = "Operation terminee."
                Set-Status "Operation terminee" "ok"
            }
            else {
                Write-Log "ERREUR : l'operation s'est interrompue de maniere inattendue." "error"
                $lblStep.Text = "Operation interrompue."
                Set-Status "Operation interrompue — voir le journal" "error"
            }
        })
    $timerW2.Start()
}

# ============================================================
# CLICK HANDLERS — OUTILS INDIVIDUELS
# ============================================================
$btnCHK.Add_Click({
        Set-Status "CHKDSK diagnostic..." "warn"
        Run-IndivOp "CHKDSK — Diagnostic $($env:SystemDrive) (lecture seule)" {
            # Streame en direct (progression "%" filtree) et annulable via le bouton ARRETER.
            IRS-RunCmd "chkdsk.exe" "$env:SystemDrive" $oemCP $true
            $x = $script:IRS_LastExit
            if ($x -eq 0) { IRS-Log "OK  CHKDSK termine, aucune erreur." "ok" }
            elseif ($x -eq 2) { IRS-Log "OK  CHKDSK termine (nettoyage mineur possible, pas d'erreur de fichiers)." "ok" }
            elseif ($x -eq 3) {
                IRS-Log "ERREUR CHKDSK code 3 : erreurs du systeme de fichiers detectees." "error"
                IRS-Log "Conseil : lancer [ CHKDSK -- Reparer le disque ] puis redemarrer." "warn"
            }
            elseif ($x -eq -2) { IRS-Log "CHKDSK interrompu par l'utilisateur." "warn" }
            else { IRS-Log "ERREUR CHKDSK code $x." "error" }
        }
    })

$btnCHKRepair.Add_Click({
        $res = [System.Windows.Forms.MessageBox]::Show(
            "CHKDSK reparation necessite un redemarrage.`nPlanifier au prochain demarrage ?",
            "Confirmation — CHKDSK Reparation",
            [System.Windows.Forms.MessageBoxButtons]::YesNo,
            [System.Windows.Forms.MessageBoxIcon]::Warning)
        if ($res -eq [System.Windows.Forms.DialogResult]::Yes) {
            Set-Status "CHKDSK planification..." "warn"
            Run-IndivOp "CHKDSK — Planification reparation $($env:SystemDrive)" {
                # Le lecteur systeme ne peut pas etre verrouille : chkdsk demande "planifier au prochain
                # demarrage ? (O/N)" et ATTEND une saisie. La reponse est envoyee via stdin
                # ("O" = Oui FR, "Y" = Yes EN) pour ne pas bloquer ; sortie streamee en
                # direct (progression "%" filtree) et annulable via le bouton ARRETER.
                IRS-RunCmd "chkdsk.exe" "$env:SystemDrive /f /r" $oemCP $true @("O", "Y")
                $x = $script:IRS_LastExit
                if ($x -eq 0) { IRS-Log "OK  CHKDSK planifie — Redemarrez pour lancer." "ok" }
                elseif ($x -eq -2) { IRS-Log "CHKDSK interrompu par l'utilisateur." "warn" }
                else { IRS-Log "CHKDSK termine (code $x) — un redemarrage peut etre requis." "warn" }
            }
        }
    })

$btnDISMScan.Add_Click({
        Set-Status "DISM ScanHealth..." "warn"
        Run-IndivOp "DISM — ScanHealth" {
            IRS-RunCmd "DISM.exe" "/Online /Cleanup-Image /ScanHealth" $oemCP $true
            $x = $script:IRS_LastExit
            if ($x -eq 0) { IRS-Log "OK  ScanHealth termine." "ok" }
            else { IRS-Log "ERREUR ScanHealth code $x." "error" }
        }
    })

$btnDISM.Add_Click({
        Set-Status "DISM RestoreHealth..." "warn"
        Run-IndivOp "DISM — RestoreHealth" {
            IRS-RunCmd "DISM.exe" "/Online /Cleanup-Image /RestoreHealth" $oemCP $true
            $x = $script:IRS_LastExit
            if ($x -eq 0) { IRS-Log "OK  RestoreHealth termine." "ok" }
            elseif ($REBOOT_CODES -contains $x) { IRS-Log "WARN  Redemarrage requis." "warn" }
            else { IRS-Log "ERREUR RestoreHealth code $x." "error" }
        }
    })

$btnSFC.Add_Click({
        Set-Status "SFC /scannow..." "warn"
        Run-IndivOp "SFC — Verification fichiers systeme" {
            IRS-RunCmd "sfc.exe" "/scannow" ([System.Text.Encoding]::Unicode) $true
            $x = $script:IRS_LastExit
            $cbsLog = Join-Path $env:SystemRoot "Logs\CBS\CBS.log"
            if ($x -eq -2) { IRS-Log "SFC interrompu par l'utilisateur." "warn" }
            elseif ($x -ne 0) { IRS-Log "ERREUR SFC code $x." "error" }
            else {
                switch (IRS-SfcVerdict $script:IRS_Out.ToString()) {
                    "clean" { IRS-Log "OK  SFC termine : aucune violation d'integrite." "ok" }
                    "repaired" { IRS-Log "OK  SFC a repare des fichiers corrompus. Redemarrage recommande." "ok" }
                    "unrepaired" {
                        IRS-Log "ERREUR SFC : des fichiers corrompus n'ont PAS pu etre repares." "error"
                        IRS-Log "Conseil : DISM RestoreHealth, redemarrer, relancer SFC ; details ([SR]) : $cbsLog" "warn"
                    }
                    "pending" { IRS-Log "ERREUR SFC : une reparation est en attente. Redemarrer puis relancer." "error" }
                    "failed" {
                        IRS-Log "ERREUR SFC : l'operation demandee n'a pas pu etre effectuee." "error"
                        IRS-Log "Conseil : verifier DISM RestoreHealth puis relancer ; details : $cbsLog" "warn"
                    }
                    default { IRS-Log "WARN  SFC termine (code 0) mais resultat non reconnu : lire le message ci-dessus ou $cbsLog" "warn" }
                }
            }
        }
    })

$btnDISMAnalyze.Add_Click({
        Set-Status "Analyse WinSxS..." "warn"
        Run-IndivOp "DISM — Analyse WinSxS" {
            IRS-RunCmd "DISM.exe" "/Online /Cleanup-Image /AnalyzeComponentStore" $oemCP $true
            $x = $script:IRS_LastExit
            if ($x -eq 0) { IRS-Log "OK  Analyse WinSxS terminee." "ok" }
            else { IRS-Log "ERREUR Analyse WinSxS code $x." "error" }
        }
    })

$btnDISMCleanup.Add_Click({
        $res = [System.Windows.Forms.MessageBox]::Show(
            "Le nettoyage WinSxS supprime les anciens composants.`nAction irreversible.`n`nContinuer ?",
            "Confirmation — Nettoyage WinSxS",
            [System.Windows.Forms.MessageBoxButtons]::YesNo,
            [System.Windows.Forms.MessageBoxIcon]::Warning)
        if ($res -eq [System.Windows.Forms.DialogResult]::Yes) {
            Set-Status "Nettoyage WinSxS..." "warn"
            Run-IndivOp "DISM — Nettoyage WinSxS (/StartComponentCleanup /ResetBase)" {
                IRS-RunCmd "DISM.exe" "/Online /Cleanup-Image /StartComponentCleanup /ResetBase" $oemCP $true
                $x = $script:IRS_LastExit
                if ($x -eq 0) { IRS-Log "OK  Nettoyage WinSxS termine." "ok" }
                elseif ($REBOOT_CODES -contains $x) { IRS-Log "WARN  Redemarrage requis avant nettoyage." "warn" }
                else { IRS-Log "ERREUR Nettoyage code $x." "error" }
            }
        }
    })

# ============================================================
# FORM CLOSING
# ============================================================
$form.Add_FormClosing({ param($s, $e)
        if ($script:isRunning) {
            $res = [System.Windows.Forms.MessageBox]::Show(
                "Une operation est en cours.`nForcer la fermeture ?",
                "WinMedic — Operation en cours",
                [System.Windows.Forms.MessageBoxButtons]::YesNo,
                [System.Windows.Forms.MessageBoxIcon]::Warning)
            if ($res -eq [System.Windows.Forms.DialogResult]::No) { $e.Cancel = $true; return }
            $script:stopRequested = $true
            if (-not [string]::IsNullOrEmpty($script:stopFile)) {
                try { "" | Out-File -FilePath $script:stopFile -Encoding UTF8 -ErrorAction SilentlyContinue } catch {}
            }
            if (-not [string]::IsNullOrEmpty($script:indivStopFile)) {
                try { "" | Out-File -FilePath $script:indivStopFile -Encoding UTF8 -ErrorAction SilentlyContinue } catch {}
            }
            # Arret immediat des outils lances par WinMedic (sinon SFC/DISM continuent
            # et le processus WinMedic reste vivant sans fenetre).
            try {
                Get-CimInstance Win32_Process -Filter "ParentProcessId=$PID" -ErrorAction Stop |
                    Where-Object { $_.Name -in @("sfc.exe", "chkdsk.exe", "dism.exe") } |
                    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
            }
            catch {}
        }
        if ($null -ne $script:mountedISOPath -and $script:mountedISOPath -ne "") {
            try { Dismount-DiskImage -ImagePath $script:mountedISOPath -ErrorAction SilentlyContinue | Out-Null } catch {}
        }
        try { Remove-Item $script:sentinelFile  -Force -ErrorAction SilentlyContinue } catch {}
        # Fichiers stop conserves si une operation a ete interrompue : le runspace
        # doit les voir pour ne pas enchainer sur l'etape suivante.
        if (-not $script:stopRequested) {
            try { Remove-Item $script:stopFile      -Force -ErrorAction SilentlyContinue } catch {}
            try { Remove-Item $script:indivStopFile -Force -ErrorAction SilentlyContinue } catch {}
        }
        $timerClock.Stop(); $timerSpinner.Stop()
        $toolTip.Dispose()
    })

# ============================================================
# FORM SHOWN
# ============================================================
$form.Add_Shown({
        Set-NavActive $btnNavAuto $btnNavIndiv $pageAuto $pageIndiv

        try {
            $os = Get-CimInstance Win32_OperatingSystem
            $uptime = (Get-Date) - $os.LastBootUpTime
            $lblSysInfo.Text = "$($os.Caption)  |  Build : $($os.BuildNumber)  |  Uptime : {0}j {1}h {2}m" -f [int]$uptime.TotalDays, $uptime.Hours, $uptime.Minutes
        }
        catch { $lblSysInfo.Text = "Informations systeme indisponibles" }

        Write-Log "======================================" "title"
        Write-Log "  WINMEDIC  v1.3.0" "title"
        Write-Log "  Assistant Reparation Windows" "title"
        Write-Log "  © ofbridge_lab" "title"
        Write-Log "======================================" "title"
        Write-Log ""
        Write-Log "Verification connexion Internet..." "info"
        Set-Status "Verification connexion..." "warn"

        # Le ping s'execute dans un runspace de fond : la fenetre reste reactive
        # meme hors-ligne (sinon les timeouts de Test-Connection gelaient l'UI).
        $script:connResult = [hashtable]::Synchronized(@{ Done = $false; Online = $false })
        $script:connRs = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
        $script:connRs.ApartmentState = "STA"; $script:connRs.Open()
        $script:connRs.SessionStateProxy.SetVariable("connResult", $script:connResult)
        $script:connPs = [System.Management.Automation.PowerShell]::Create()
        $script:connPs.Runspace = $script:connRs
        $script:connPs.AddScript({
                $ok = $false
                try {
                    $ping = New-Object System.Net.NetworkInformation.Ping
                    foreach ($h in @("8.8.8.8", "1.1.1.1")) {
                        try {
                            if ($ping.Send($h, 1500).Status -eq [System.Net.NetworkInformation.IPStatus]::Success) { $ok = $true; break }
                        }
                        catch {}
                    }
                }
                catch {}
                $connResult.Online = $ok
                $connResult.Done = $true
            }) | Out-Null
        $script:connPs.BeginInvoke() | Out-Null

        $timerConn = New-Object System.Windows.Forms.Timer
        $timerConn.Interval = 150
        $timerConn.Add_Tick({
                param($sender, $e)
                if (-not $script:connResult.Done) { return }
                $sender.Stop(); $sender.Dispose()
                try { $script:connPs.Dispose() } catch {}
                try { $script:connRs.Dispose() } catch {}

                if ($script:connResult.Online) {
                    Write-Log "OK  Connexion Internet — Mode Online actif." "ok"
                    $lblStatus.Text = "OK  Pret — Reparation via Windows Update disponible"
                    $lblStatus.ForeColor = $clrGreen
                    $btnAuto.BackColor = [System.Drawing.Color]::FromArgb(0, 50, 30)
                    Set-Status "En ligne — Windows Update disponible" "ok"
                }
                else {
                    Write-Log "WARN  Pas de connexion — Mode ISO requis." "warn"
                    $lblStatus.Text = "WARN  Hors-ligne — Reparation via ISO requise"
                    $lblStatus.ForeColor = $clrAmber
                    $cbForceISO.Checked = $true
                    $btnAuto.BackColor = [System.Drawing.Color]::FromArgb(50, 25, 0)
                    Set-Status "Hors-ligne — ISO requis" "warn"
                }
                $btnAuto.Enabled = $true
            })
        $timerConn.Start()
    })

# ============================================================
# LANCEMENT
# ============================================================
[System.Windows.Forms.Application]::Run($form)