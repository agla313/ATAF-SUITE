# ═══════════════════════════════════════════════════════════════
#  ATAF Protection — Script d'installation automatique
#  ⚠️  À exécuter dans PowerShell (clic droit → Exécuter avec PowerShell)
# ═══════════════════════════════════════════════════════════════

Write-Host "╔════════════════════════════════════════════════════╗" -ForegroundColor Cyan
Write-Host "║     ATAF PROTECTION - INSTALLATION AUTOMATIQUE   ║" -ForegroundColor Cyan
Write-Host "╚════════════════════════════════════════════════════╝" -ForegroundColor Cyan
Write-Host ""

$ntDir = "$env:USERPROFILE\Documents\NinjaTrader 8"
$indicatorsDir = "$ntDir\bin\Custom\Indicators"
$sourceDir = "C:\Users\agla\Desktop\ATAF SUITE\ATAF Protection"
$serverDir = "$sourceDir\server"

# ── Étape 1 : Vérifier que NinjaTrader est installé ──
Write-Host "[1/5] Vérification de NinjaTrader 8..." -ForegroundColor Yellow
if (Test-Path "$ntDir\bin\Custom\Indicators") {
    Write-Host "  ✅ NinjaTrader 8 trouvé dans : $ntDir" -ForegroundColor Green
}
else {
    Write-Host "  ❌ NinjaTrader 8 introuvable à : $ntDir" -ForegroundColor Red
    Write-Host "  Le chemin par défaut est différent sur votre machine."
    Write-Host "  Modifiez la variable `$ntDir` en haut de ce script."
    exit 1
}

# ── Étape 2 : Copier les fichiers de protection ──
Write-Host "[2/5] Copie des fichiers de protection dans NT8..." -ForegroundColor Yellow
try {
    Copy-Item -LiteralPath "$sourceDir\ATAF_Protection.cs" -Destination "$indicatorsDir\" -Force
    Copy-Item -LiteralPath "$sourceDir\PulseOFV32JigsawEnterprise.cs" -Destination "$indicatorsDir\" -Force
    Write-Host "  ✅ Fichiers copiés :" -ForegroundColor Green
    Write-Host "     • $indicatorsDir\ATAF_Protection.cs"
    Write-Host "     • $indicatorsDir\PulseOFV32JigsawEnterprise.cs"
}
catch {
    Write-Host "  ❌ Erreur lors de la copie : $_" -ForegroundColor Red
    exit 1
}

# ── Étape 3 : Vérifier les générateurs compilés ──
Write-Host "[3/5] Vérification des générateurs..." -ForegroundColor Yellow
if (Test-Path "$sourceDir\ATAF-License-Generator.exe") {
    Write-Host "  ✅ ATAF-License-Generator.exe : OK" -ForegroundColor Green
}
else {
    Write-Host "  ❌ ATAF-License-Generator.exe manquant" -ForegroundColor Red
}

if (Test-Path "$sourceDir\ATAF-License-Studio.exe") {
    Write-Host "  ✅ ATAF-License-Studio.exe : OK" -ForegroundColor Green
}
else {
    Write-Host "  ❌ ATAF-License-Studio.exe manquant" -ForegroundColor Red
}

# ── Étape 4 : Vérifier le serveur ──
Write-Host "[4/5] Vérification des fichiers serveur..." -ForegroundColor Yellow
if (Test-Path "$serverDir\validate.php") {
    Write-Host "  ✅ validate.php : OK" -ForegroundColor Green
}
else {
    Write-Host "  ❌ validate.php manquant" -ForegroundColor Red
}
if (Test-Path "$serverDir\licenses.json") {
    Write-Host "  ✅ licenses.json : OK" -ForegroundColor Green
}
else {
    Write-Host "  ❌ licenses.json manquant" -ForegroundColor Red
}

# ── Étape 5 : Vérifier l'URL du serveur ──
Write-Host "[5/5] Vérification de l'URL du serveur..." -ForegroundColor Yellow
$content = Get-Content "$sourceDir\ATAF_Protection.cs" -Raw
if ($content -match 'votre-serveur\.com') {
    Write-Host "  ⚠️  L'URL du serveur n'a PAS été modifiée !" -ForegroundColor Yellow
    Write-Host "     Éditez ATAF_Protection.cs ligne ~198" -ForegroundColor Yellow
    Write-Host "     et remplacez : https://votre-serveur.com/validate.php" -ForegroundColor Yellow
    Write-Host "     par votre vraie URL." -ForegroundColor Yellow
}
else {
    Write-Host "  ✅ URL du serveur modifiée" -ForegroundColor Green
}

Write-Host ""
Write-Host "════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "INSTALLATION TERMINÉE" -ForegroundColor Green
Write-Host "════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host ""
Write-Host "Prochaines étapes :" -ForegroundColor White
Write-Host "  1. Ouvrez NinjaTrader 8" -ForegroundColor White
Write-Host "  2. Allez dans Outils → Éditeur d'indicateurs (F11)" -ForegroundColor White
Write-Host "  3. Cliquez sur Compiler" -ForegroundColor White
Write-Host "  4. Redémarrez NinjaTrader" -ForegroundColor White
Write-Host ""
Write-Host "Pour générer une licence :" -ForegroundColor White
Write-Host "  Lancez : $sourceDir\ATAF-License-Studio.exe" -ForegroundColor White
Write-Host ""
Write-Host "Dossier serveur : $serverDir" -ForegroundColor White
Write-Host "  Uploader validate.php + licenses.json sur votre hébergement" -ForegroundColor White
Read-Host "Appuyez sur Entrée pour quitter"
