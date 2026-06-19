/**
 * ATAF License Server v1.0 — Node.js/Express
 * 
 * Déploiement :
 *   1. npm install express
 *   2. node server.js
 *   3. Définir l'URL dans ATAF_Protection.cs : SERVER_URL
 * 
 * Alternative (gratuit) : déployer sur Render, Railway, ou Fly.io
 */

const express = require('express');
const fs = require('fs');
const path = require('path');

const app = express();
const PORT = process.env.PORT || 3000;
const DATA_FILE = path.join(__dirname, 'licenses.json');

function loadLicenses() {
    try {
        return JSON.parse(fs.readFileSync(DATA_FILE, 'utf8'));
    } catch { return {}; }
}

function saveLicenses(data) {
    fs.writeFileSync(DATA_FILE, JSON.stringify(data, null, 2), 'utf8');
}

app.get('/validate', (req, res) => {
    res.set('Content-Type', 'text/plain');

    const { id: licenseId, mid: machineId, pid: productId } = req.query;

    if (!licenseId || !machineId || !productId) {
        return res.send('ERROR:Paramètres manquants');
    }

    const licenses = loadLicenses();
    const lic = licenses[licenseId];

    if (!lic) return res.send('ERROR:Licence inconnue');

    // Expiration
    if (lic.expiry && lic.expiry !== 'LIFETIME') {
        const now = new Date().toISOString().slice(0, 10).replace(/-/g, '');
        if (now > lic.expiry) return res.send('ERROR:Licence expirée');
    }

    // Produit
    if (lic.product_id !== productId) return res.send('ERROR:Produit invalide');

    // Révoquée
    if (lic.revoked) return res.send('ERROR:Licence révoquée');

    // Premier contact : lier la machine
    if (!lic.bound_machine) {
        lic.bound_machine = machineId;
        lic.first_seen = new Date().toISOString();
        lic.last_seen = new Date().toISOString();
        lic.activation_count = 1;
        licenses[licenseId] = lic;
        saveLicenses(licenses);
        return res.send('OK:Licence activée');
    }

    // Vérifier machine
    if (lic.bound_machine !== machineId) {
        return res.send('ERROR:Cette licence est liée à une autre machine');
    }

    // Stats
    lic.last_seen = new Date().toISOString();
    lic.activation_count = (lic.activation_count || 0) + 1;
    licenses[licenseId] = lic;
    saveLicenses(licenses);

    res.send('OK:Licence valide');
});

app.get('/admin', (req, res) => {
    res.set('Content-Type', 'application/json');
    const licenses = loadLicenses();
    const summary = {};
    for (const [id, lic] of Object.entries(licenses)) {
        summary[id] = {
            product: lic.product_id,
            expiry: lic.expiry,
            machine: lic.bound_machine ? lic.bound_machine.slice(0, 8) + '...' : 'non activée',
            activations: lic.activation_count || 0,
            lastSeen: lic.last_seen || 'jamais',
            revoked: lic.revoked || false
        };
    }
    res.json(summary);
});

app.listen(PORT, () => {
    console.log(`Serveur ATAF démarré sur http://localhost:${PORT}`);
    console.log(`Endpoint validation : http://localhost:${PORT}/validate`);
    console.log(`Admin (stats) : http://localhost:${PORT}/admin`);
});
