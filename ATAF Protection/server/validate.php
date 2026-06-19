<?php
/**
 * ATAF License Server v1.0 — Validation endpoint
 * 
 * Déploiement :
 *   Uploader ce fichier + licenses.json sur un hébergement PHP (même dossier).
 *   Définir l'URL dans ATAF_Protection.cs : SERVER_URL
 * 
 * Appel : validate.php?id=LICID-XXXXX&mid=MACHINEID&pid=PRODUCT_ID
 * Réponse : OK ou ERROR:message
 */

header('Content-Type: text/plain; charset=utf-8');

$dataFile = __DIR__ . '/licenses.json';
$licenses = [];
if (file_exists($dataFile)) {
    $json = file_get_contents($dataFile);
    $licenses = json_decode($json, true) ?? [];
}

$licenseId = $_GET['id'] ?? '';
$machineId = $_GET['mid'] ?? '';
$productId = $_GET['pid'] ?? '';

if (empty($licenseId) || empty($machineId) || empty($productId)) {
    echo "ERROR:Paramètres manquants";
    exit;
}

if (!isset($licenses[$licenseId])) {
    echo "ERROR:Licence inconnue";
    exit;
}

$lic = $licenses[$licenseId];

// Vérifier expiration
if (!empty($lic['expiry']) && $lic['expiry'] !== 'LIFETIME') {
    if (date('Ymd') > $lic['expiry']) {
        echo "ERROR:Licence expirée";
        exit;
    }
}

// Vérifier produit
if ($lic['product_id'] !== $productId) {
    echo "ERROR:Produit invalide";
    exit;
}

// Vérifier révocation
if (!empty($lic['revoked']) && $lic['revoked'] === true) {
    echo "ERROR:Licence révoquée";
    exit;
}

// Premier contact : lier la licence à cette machine
if (empty($lic['bound_machine'])) {
    $lic['bound_machine'] = $machineId;
    $lic['first_seen'] = date('Y-m-d H:i:s');
    $lic['last_seen'] = date('Y-m-d H:i:s');
    $lic['activation_count'] = 1;
    $licenses[$licenseId] = $lic;
    file_put_contents($dataFile, json_encode($licenses, JSON_PRETTY_PRINT));
    echo "OK:Licence activée";
    exit;
}

// Vérifier machine
if ($lic['bound_machine'] !== $machineId) {
    echo "ERROR:Cette licence est liée à une autre machine";
    exit;
}

// Mise à jour stats
$lic['last_seen'] = date('Y-m-d H:i:s');
$lic['activation_count'] = ($lic['activation_count'] ?? 0) + 1;
$licenses[$licenseId] = $lic;
file_put_contents($dataFile, json_encode($licenses, JSON_PRETTY_PRINT));

echo "OK:Licence valide";
