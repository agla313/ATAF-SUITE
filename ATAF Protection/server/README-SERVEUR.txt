╔══════════════════════════════════════════════════════════════╗
║   ATAF LICENSE SERVER — GUIDE D'INSTALLATION                ║
║   Validation online des licences ATAF SUITE                 ║
╚══════════════════════════════════════════════════════════════╝

═══════════════════════════════════════════════════════════════
PRINCIPE
═══════════════════════════════════════════════════════════════

Quand l'indicateur Pulse_OF démarre, il contacte votre serveur
pour vérifier que la licence est toujours valide (non révoquée,
non expirée, pas utilisée sur une autre machine).

Si le serveur est injoignable, la licence fonctionne en mode
dégradé (offline) avec la signature RSA.

═══════════════════════════════════════════════════════════════
OPTION 1 : HÉBERGEMENT PHP (GRATUIT / SIMPLE)
═══════════════════════════════════════════════════════════════

  Fournisseurs gratuits recommandés :
    • InfinityFree (https://infinityfree.com) — PHP + MySQL
    • 000WebHost (https://000webhost.com) — PHP gratuit
    • Votre propre hébergement mutualisé (OVH, Ionos, etc.)

  Étapes :
    1. Uploader validate.php + licenses.json sur votre serveur
       (dans le même dossier)

    2. Créer un fichier licenses.json avec vos licences
       (voir licenses.json.example pour le format)

    3. Tester l'URL dans un navigateur :
       https://votre-serveur.com/validate.php?id=LICID-XXX&mid=TEST&pid=PULSE_OF_V31_JIGSAW
       → Doit répondre "OK:Licence activée" (première fois)
       → Puis "OK:Licence valide" (fois suivantes)

    4. Modifier ATAF_Protection.cs :
       private const string SERVER_URL = "https://votre-serveur.com/validate.php";

    5. Recompiler l'indicateur Pulse_OF

═══════════════════════════════════════════════════════════════
OPTION 2 : HÉBERGEMENT NODE.JS (GRATUIT)
═══════════════════════════════════════════════════════════════

  Plateformes gratuites recommandées :
    • Render (https://render.com) — Web Service gratuit
    • Railway (https://railway.app) — 500h/mois gratuites
    • Fly.io (https://fly.io) — 3 VMs gratuites

  Étapes :
    1. Créer un compte sur Render/Railway/Fly.io

    2. Créer un nouveau repo GitHub avec :
       - server.js
       - licenses.json
       - package.json :
         {
           "name": "ataf-license-server",
           "version": "1.0.0",
           "scripts": { "start": "node server.js" },
           "dependencies": { "express": "^4.18.0" }
         }

    3. Connecter le repo à Render/Railway/Fly.io

    4. Récupérer l'URL du service (ex: https://ataf-licence.onrender.com)

    5. Tester :
       https://ataf-licence.onrender.com/validate?id=LICID-XXX&mid=TEST&pid=PULSE_OF_V31_JIGSAW

    6. Modifier ATAF_Protection.cs :
       private const string SERVER_URL = "https://ataf-licence.onrender.com/validate";

    7. Interface admin :
       https://ataf-licence.onrender.com/admin
       → Voir le statut de toutes les licences

═══════════════════════════════════════════════════════════════
GÉNÉRER UN LICENSE ID
═══════════════════════════════════════════════════════════════

  Depuis PowerShell :
    "LICID-" + [System.Guid]::NewGuid().ToString("N").Substring(0,13).ToUpper()

  Depuis le générateur (License-Studio) :
    Cliquer sur "Générer" à côté du champ "License ID"

═══════════════════════════════════════════════════════════════
AJOUTER UNE LICENCE DANS LA BASE
═══════════════════════════════════════════════════════════════

  1. Générez un License ID (ex: LICID-A7F3B29C41E6D)

  2. Ajoutez cette entrée dans licenses.json :

     "LICID-A7F3B29C41E6D": {
       "product_id": "PULSE_OF_V31_JIGSAW",
       "expiry": "LIFETIME",
       "bound_machine": "",
       "first_seen": "",
       "last_seen": "",
       "activation_count": 0,
       "revoked": false
     }

  3. Générez la licence avec le même License ID
     (dans License-Studio, mettez LICID-A7F3B29C41E6D dans le champ)

  4. Uploader licenses.json sur le serveur

═══════════════════════════════════════════════════════════════
RÉVOQUER UNE LICENCE
═══════════════════════════════════════════════════════════════

  Mettre "revoked": true dans licenses.json pour cette licence.
  Le client perdra l'accès au prochain démarrage (max 60 min de cache).

═══════════════════════════════════════════════════════════════
SÉCURITÉ SUPPLÉMENTAIRE (RECOMMANDÉ)
═══════════════════════════════════════════════════════════════

  • Mettre le fichier licenses.json en dehors du dossier web
    (modifier le chemin dans validate.php)

  • Ajouter un secret partagé (token) dans la requête :
    validate.php?id=X&mid=Y&pid=Z&token=MON_SECRET
    Et vérifier le token côté serveur

  • Activer HTTPS (obligatoire — Let's Encrypt est gratuit)

  • Pour une solution plus robuste, utiliser MySQL au lieu
    du fichier JSON (plus fiable pour la concurrence)
