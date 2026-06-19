[README.md](https://github.com/user-attachments/files/29147728/README.md)
# ATAF SUITE — Licence & Protection

## Objectif
Protection anti-cracking de la suite ATAF (7 indicateurs) avec validation RSA-2048, anti-débug, anti-date, Machine ID combinée.

## Structure
- `ATAF Protection/ATAF_Protection.cs` — Module partagé (antidebug, intégrité SHA256, anti-date HTTP, AES-256, validation online)
- `ATAF Protection/ATAF SUITE/` — 6 indicateurs modifiés avec leur LicenseManager
- `ATAF Protection/server/` — Serveur de validation (Node.js et PHP)
- `ATAF Protection/ATAF-License-Studio.exe` — Générateur graphique
- `ATAF Protection/ATAF-License-Generator.exe` — Générateur console (besoin de products.json + RSA_PRIVATE_KEY.xml)
- `ATAF Protection/setup.ps1` — Script d'installation

## Produits sous licence
| Fichier | LicenseManager | Product ID | Fichier .lic |
|---|---|---|---|
| ATAFDepth.cs | DepthLicenseManager | ATAF_DEPTH_V31 | ATAF_DEPTH_License.lic |
| ATAFDOM_fixed.cs | DOMLicenseManager | ATAF_DOM_V31 | ATAF_DOM_License.lic |
| ATAFPowerMeter_v5.cs | PowerMeterLicenseManager | ATAF_PM_V31 | ATAF_PM_License.lic |
| ATAFTape_v3.cs | TapeLicenseManager | ATAF_TAPE_V31 | ATAF_TAPE_License.lic |
| ATAF_GEX_v7.cs | GEXLicenseManager | ATAF_GEX_V31 | ATAF_GEX_License.lic |
| ATAF_Trigger_v3.cs | TriggerLicenseManager | ATAF_TRIGGER_V31 | ATAF_Trigger_License.lic |
| PulseOFV32JigsawEnterprise.cs | PulseOfLicenseManager | PULSE_OF_V31_JIGSAW | ATAF_PULSE_License.lic |

## Clé privée RSA
- Chemin : `C:\Users\agla\Desktop\ATAF_License\RSA_PRIVATE_KEY.xml`
- La clé publique est splitée en 8 morceaux dans chaque LicenseManager

## Machine ID
- Combinée : UUID BIOS + CPU + Disk Serial + MAC + MachineName
- Hashée via SHA256 → 32 caractères hex
- Machine ID de ce PC : `AA44330B678B2DB139993682EE349733`

## Serveur de validation (optionnel)
- Node.js disponible dans `server/server.js`
- PHP disponible dans `server/validate.php`
- Déploiement prévu sur Render.com ou hébergement PHP
- Non déployé pour l'instant — les licences fonctionnent en offline

## Déploiement
1. Copier tous les `.cs` dans `Documents\NinjaTrader 8\bin\Custom\Indicators\`
2. Copier les `.lic` dans `Documents\NinjaTrader 8\templates\`
3. Compiler F11 dans NinjaTrader 8
4. Chaque indicateur vérifie la licence au démarrage

## Génération des licences
Pour générer de nouvelles licences (nouveau PC client) :
```
powershell -ExecutionPolicy Bypass -File gen-licenses.ps1
```
Ou utiliser ATAF-License-Studio.exe (graphique) avec la Machine ID du client.

## Compte GitHub
- Dépôt : https://github.com/agla313/ATAF-SUITE
- Backup central de tout le projet
