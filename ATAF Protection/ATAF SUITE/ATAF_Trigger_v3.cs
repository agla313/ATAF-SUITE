#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
using System.Text;
using System.Security.Cryptography;
using System.Management;
using System.Threading.Tasks;
using ATAF.Protection;
#endregion

// ═══════════════════════════════════════════════════════════════════════════════
//  ATAF TRIGGER — Machine à états Order Flow
//  Version 1.0 — 2026
//
//  Rôle : détecter le moment exact où le rapport de forces T/M bascule de façon
//  irréversible, en s'appuyant sur les métriques calculées par ATAF_PowerMeter.
//
//  Machine à états :
//    NEUTRE → SIGNAL_HAUSSIER ou SIGNAL_BAISSIER → INVALIDATION → NEUTRE
//
//  Règle absolue : jamais de signal opposé direct. Toujours NEUTRE entre deux
//  signaux de sens contraire. Jamais de doublon dans le même sens.
// ═══════════════════════════════════════════════════════════════════════════════

namespace NinjaTrader.NinjaScript.Indicators
{
    internal static class TriggerLicenseManager
    {
        private const string PRODUCT_ID = "ATAF_TRIGGER_V31";
        private const string LICENSE_FILE = "ATAF_Trigger_License.lic";
        private const string LICENSE_ID_PREFIX = "LICID";

        private static string GetPublicKeyXml()
        {
            string[] parts = new string[] {
                "<RSAKeyValue><Modulus>rtJPXt+sVQyaw5FpMkKm0TTVK76eLjgttSN",
                "uZ1KuRvZhIfM8cCWxD4SNQ4NhVn/x5gpKRRGAQJ7oCcltlzJQ",
                "/UsA4EyZh+r2lrGE66nMX3bn/hXMKA52nQKnb+6PDmm+ckkJ",
                "Fjvnci+3cY28rG0AYudyeSs/+qwIz6J/mxsWOcvTIcZ9zJ1Yk",
                "Nr9hcuFTtNtFEIY+3ed1ubDAuUTSOzg5w3sW/dXzjCsKIwM7M",
                "P7nj8sfaGVZA15CjC+TeolAItxdrY6+L8Ij1ZoRncObXxV7b9",
                "Y6xCrburr8Olo0OXUAJvnCh8ZLsudF0QDh4/nYg7aJY3AX5xh",
                "nTk83XS6E1LdfQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>"
            };
            int[] order = new int[] { 0, 1, 2, 3, 4, 5, 6, 7 };
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < order.Length; i++) sb.Append(parts[order[i]]);
            return sb.ToString();
        }

        public static bool IsLicenseValid(out string machineId, out string message)
        {
            machineId = GetMachineId();

            if (ATAF_Protector.IsTampered || ATAF_Protector.IsDebuggerAttached())
            {
                ATAF_Protector.TriggerTamperResponse();
                message = "ERREUR : Environnement de débogage détecté";
                return false;
            }
            if (!ATAF_Protector.CheckAssemblyIntegrity())
            {
                ATAF_Protector.TriggerTamperResponse();
                message = "ERREUR : Intégrité compromise";
                return false;
            }
            if (!ATAF_Protector.CheckSystemDate())
            {
                message = "ERREUR : Date système invalide";
                return false;
            }
            ATAF_Protector.RandomDelay();

            string licPath = System.IO.Path.Combine(NinjaTrader.Core.Globals.UserDataDir, "templates", LICENSE_FILE);
            if (!System.IO.File.Exists(licPath))
            {
                message = "Fichier de licence manquant.\nPlacez " + LICENSE_FILE + " dans Documents/NinjaTrader 8/templates/";
                return false;
            }

            try
            {
                string raw = System.IO.File.ReadAllText(licPath, Encoding.UTF8).Trim();
                string[] parts = raw.Split('|');
                if (parts.Length < 4) throw new Exception("Format invalide");

                int idx = 0;
                string licenseId = "";
                if (parts[idx].StartsWith(LICENSE_ID_PREFIX)) { licenseId = parts[idx]; idx++; }

                string product = parts[idx++];
                string fileMachineId = parts[idx++];
                string expiry = parts[idx++];
                string signatureB64 = parts[idx];

                if (!product.Equals(PRODUCT_ID, StringComparison.Ordinal))
                    throw new Exception("Produit incorrect");
                if (!fileMachineId.Equals(machineId, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("ID Machine ne correspond pas");

                string signedData = string.IsNullOrEmpty(licenseId)
                    ? string.Format("{0}|{1}|{2}", product, fileMachineId, expiry)
                    : string.Format("{0}|{1}|{2}|{3}", licenseId, product, fileMachineId, expiry);

                if (!VerifyRsaSignature(signedData, signatureB64))
                    throw new Exception("Signature invalide");

                if (!expiry.Equals("LIFETIME", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime expDate = DateTime.ParseExact(expiry, "yyyyMMdd", null);
                    if (DateTime.Today > expDate) throw new Exception("Licence expirée");
                }

                if (!string.IsNullOrEmpty(licenseId))
                {
                    try
                    {
                        bool onlineOk = Task.Run(async () =>
                            await ATAF_OnlineValidator.ValidateOnline(licenseId, machineId, PRODUCT_ID)
                        ).GetAwaiter().GetResult();
                        if (!onlineOk) { message = "LICENCE RÉVOQUÉE"; return false; }
                    }
                    catch { }
                }

                message = "OK";
                return true;
            }
            catch (Exception ex)
            {
                message = "ERREUR : " + ex.Message;
                return false;
            }
        }

        public static string GetMachineId()
        {
            StringBuilder raw = new StringBuilder();
            try
            {
                using (var mc = new ManagementClass("Win32_ComputerSystemProduct"))
                using (var moc = mc.GetInstances())
                    foreach (ManagementObject mo in moc)
                    {
                        string uuid = mo["UUID"]?.ToString() ?? "";
                        if (!string.IsNullOrEmpty(uuid) && uuid != "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")
                            raw.Append(uuid.ToUpperInvariant());
                    }
            }
            catch { }
            try
            {
                using (var mc = new ManagementClass("Win32_Processor"))
                using (var moc = mc.GetInstances())
                    foreach (ManagementObject mo in moc)
                    { raw.Append("|CPU:").Append(mo["ProcessorId"]?.ToString() ?? ""); break; }
            }
            catch { }
            try
            {
                using (var mc = new ManagementClass("Win32_DiskDrive"))
                using (var moc = mc.GetInstances())
                    foreach (ManagementObject mo in moc)
                    {
                        string serial = mo["SerialNumber"]?.ToString()?.Trim() ?? "";
                        if (!string.IsNullOrEmpty(serial) && serial != "00000000000000000000000000000000")
                        { raw.Append("|DSK:").Append(serial); break; }
                    }
            }
            catch { }
            try
            {
                using (var mc = new ManagementClass("Win32_NetworkAdapterConfiguration"))
                using (var moc = mc.GetInstances())
                    foreach (ManagementObject mo in moc)
                    {
                        string mac = mo["MACAddress"]?.ToString() ?? "";
                        if (!string.IsNullOrEmpty(mac) && (bool)(mo["IPEnabled"] ?? false))
                        { raw.Append("|MAC:").Append(mac.Replace(":", "")); break; }
                    }
            }
            catch { }
            raw.Append("|").Append(Environment.MachineName);
            string combined = raw.ToString();
            if (string.IsNullOrEmpty(combined) || combined == "|" + Environment.MachineName)
            {
                try
                {
                    using (var mc = new ManagementClass("Win32_Processor"))
                    using (var moc = mc.GetInstances())
                        foreach (ManagementObject mo in moc)
                        { combined = Environment.MachineName + "|" + (mo["ProcessorId"]?.ToString() ?? ""); break; }
                }
                catch { combined = Environment.MachineName; }
            }
            return ATAF_Protector.SanitizeMachineId(combined);
        }

        private static bool VerifyRsaSignature(string data, string signatureBase64)
        {
            using (var rsa = new RSACryptoServiceProvider(2048))
            {
                rsa.FromXmlString(GetPublicKeyXml());
                byte[] dataBytes = Encoding.UTF8.GetBytes(data);
                byte[] signature = Convert.FromBase64String(signatureBase64);
                return rsa.VerifyData(dataBytes, CryptoConfig.MapNameToOID("SHA256"), signature);
            }
        }
    }

    // ── Enum : état interne de la machine ────────────────────────────────────
    public enum TriggerState
    {
        Neutre,          // Repos — surveillance sans signal actif
        SignalHaussier,  // Signal haussier émis — verrou anti-doublon actif
        SignalBaissier,  // Signal baissier émis — verrou anti-doublon actif
        Invalidation     // Phase tampon avant retour en Neutre — anti flip-flop
    }

    public class ATAF_Trigger : Indicator
    {
        private bool isAuthorized = false;
        private string _cachedMachineId = null;

        private bool CheckLicense()
        {
            string msg;
            bool result = TriggerLicenseManager.IsLicenseValid(out _cachedMachineId, out msg);
            return result;
        }

        // ══════════════════════════════════════════════════════════════════════
        #region Variables privées

        // ── Machine à états ──────────────────────────────────────────────────
        private TriggerState _etat              = TriggerState.Neutre;
        private TriggerState _directionInvalide = TriggerState.Neutre; // direction du signal en cours d'invalidation
        private int          _confirmationCounter = 0; // ticks consécutifs satisfaisant les conditions
        private int          _cooldownCounter     = 0; // ticks restants avant nouveau signal autorisé
        private int          _invalidationCounter = 0; // ticks écoulés en phase Invalidation

        // ── Historique T−M pour calcul de la dérivée ─────────────────────────
        // La dérivée mesure la VITESSE du changement de domination — info de timing
        private readonly Queue<double> _diffHistory = new Queue<double>();

        // ── Référence au Power Meter (source des métriques T, M, T−M) ────────
        private ATAF_PowerMeter _powerMeter = null;
        private readonly object _pmLock     = new object();

        // ── Dernières métriques lues du Power Meter ───────────────────────────
        private double _lastDiff       = 0;
        private double _lastDelta      = 0;
        private double _lastLambda     = 0;
        private string _lastPMState    = "NEUTRE";
        private bool   _lastAbsorption = false;

        // ── Compteur de signaux émis (pour le log et le debug) ───────────────
        private int _signalCount = 0;

        // ── Référence au GEX (filtre structurel — 4ème pièce du puzzle) ──────
        private ATAF_GEX    _gex    = null;
        private readonly object _gexLock = new object();

        // ── Dernières métriques GEX lues ──────────────────────────────────────
        private ContexteGEX  _lastContexteGEX  = ContexteGEX.Inconnu;
        private bool         _lastNearCW        = false;
        private bool         _lastNearPW        = false;
        private bool         _lastAboveZG       = false;
        private bool         _lastBelowZG       = false;
        private bool         _gexDispo          = false; // données GEX chargées ?

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region OnStateChange

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "ATAF Trigger — Machine à états Order Flow + filtre GEX structurel. " +
                              "Requiert ATAF_PowerMeter et optionnellement ATAF_GEX sur le même graphique.";
                Name        = "ATAF_Trigger";
                Calculate   = Calculate.OnEachTick;
                IsOverlay   = true;
                IsSuspendedWhileInactive = true;

                // ── Plots ────────────────────────────────────────────────────
                AddPlot(new Stroke(Brushes.Transparent, 1), PlotStyle.Line, "DiffTM");
                AddPlot(new Stroke(Brushes.Transparent, 1), PlotStyle.Line, "DeriveeDiff");

                // ── Seuils de déclenchement ──────────────────────────────────
                SeuilBreakoutHaussier  =  30.0;
                SeuilBreakoutBaissier  = -30.0;
                SeuilInvalidationHaut  =  10.0;
                SeuilInvalidationBas   = -10.0;

                // ── Filtres de qualité ────────────────────────────────────────
                TicksConfirmation      = 3;
                DeriveeFenetre         = 5;
                SeuilDeriveeMin        = 2.0;

                // ── Cooldown et invalidation ─────────────────────────────────
                CooldownTicks          = 10;
                InvalidationTicks      = 5;

                // ── Filtre GEX ────────────────────────────────────────────────
                // Si ATAF_GEX est absent, le Trigger fonctionne sans filtre GEX
                // (mode dégradé — signal Order Flow seul)
                ActiverFiltreGEX       = true;   // activer le filtre structurel GEX
                ToleranceMurTicks      = 30;     // ticks de garde avant CW/PW — ne pas entrer si trop proche
                AutoriserSansGEX       = true;   // si GEX non disponible, laisser passer le signal quand même

                // ── Affichage ─────────────────────────────────────────────────
                CouleurHaussier        = Brushes.LimeGreen;
                CouleurBaissier        = Brushes.Red;
                TailleFlèche           = 12;
                AfficherDot            = true;
                AfficherTexteEtat      = false;
                AlerteSon              = false;
                FichierSonHaussier     = "Alert1.wav";
                FichierSonBaissier     = "Alert2.wav";
                isAuthorized           = false;
            }
            else if (State == State.Configure)
            {
                isAuthorized = CheckLicense();
                Print("ATAF Trigger: Licence " + (isAuthorized ? "VALIDÉE" : "ABSENTE/INVALIDE"));
                if (!isAuthorized)
                {
                    Print("-----------------------------------------------------------");
                    Print("ATAF Trigger: LICENCE NON TROUVÉE OU INVALIDE");
                    Print("ID Machine à nous envoyer : " + _cachedMachineId);
                    Print("Placez ATAF_Trigger_License.lic dans Documents/NinjaTrader 8/templates/");
                    Print("-----------------------------------------------------------");
                }
            }
            else if (State == State.DataLoaded)
            {
                if (!isAuthorized) return;
                // Chercher les deux indicateurs dépendants sur le même graphique
                TrouverPowerMeter();
                TrouverGEX();
            }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region TrouverPowerMeter

        // Cherche l'indicateur ATAF_PowerMeter parmi les indicateurs du graphique.
        // Appelé au chargement et re-tenté si null lors du premier tick.
        private void TrouverPowerMeter()
        {
            if (ChartControl == null) return;
            try
            {
                ChartControl.Dispatcher.InvokeAsync(() =>
                {
                    foreach (var ind in ChartControl.Indicators)
                    {
                        ATAF_PowerMeter pm = ind as ATAF_PowerMeter;
                        if (pm != null)
                        {
                            lock (_pmLock) { _powerMeter = pm; }
                            Print("ATAF Trigger: Power Meter trouvé — " + pm.Name);
                            return;
                        }
                    }
                    Print("ATAF Trigger: Power Meter non trouvé. Charger ATAF_PowerMeter sur le même graphique.");
                });
            }
            catch { /* Silencieux au chargement */ }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region TrouverGEX

        // Cherche ATAF_GEX parmi les indicateurs du graphique.
        // ATAF_GEX est optionnel — si absent, le Trigger fonctionne en mode
        // Order Flow seul, sans filtre structurel GEX (comportement AutoriserSansGEX).
        private void TrouverGEX()
        {
            if (ChartControl == null) return;
            try
            {
                ChartControl.Dispatcher.InvokeAsync(() =>
                {
                    foreach (var ind in ChartControl.Indicators)
                    {
                        ATAF_GEX g = ind as ATAF_GEX;
                        if (g != null)
                        {
                            lock (_gexLock) { _gex = g; }
                            Print("ATAF Trigger: GEX trouvé — " + g.SymboleCBOE);
                            return;
                        }
                    }
                    Print("ATAF Trigger: GEX absent — mode Order Flow seul (AutoriserSansGEX=" + AutoriserSansGEX + ")");
                });
            }
            catch { }
        }

        // ── Lire les métriques GEX courantes ──────────────────────────────────
        // Appelé à chaque tick, après LirePowerMeter.
        // Thread-safe : les propriétés du GEX sont sous _gexLock côté GEX.
        private void LireGEX()
        {
            ATAF_GEX g;
            lock (_gexLock) { g = _gex; }

            if (g == null || !g.DonneesDisponibles())
            {
                _gexDispo = false;
                return;
            }

            try
            {
                // GetGEXSnapshot() encapsule le lock _gexLock côté GEX.
                // Le Trigger ne tient jamais de lock externe sur un autre indicateur.
                var snap         = g.GetGEXSnapshot(ToleranceMurTicks);
                _gexDispo        = snap.Disponible;
                _lastContexteGEX = snap.Contexte;
                _lastAboveZG     = snap.AboveZeroGamma;
                _lastBelowZG     = snap.BelowZeroGamma;
                _lastNearCW      = snap.NearCW;
                _lastNearPW      = snap.NearPW;
            }
            catch
            {
                _gexDispo = false;
            }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region OnMarketData

        protected override void OnMarketData(MarketDataEventArgs e)
        {
            if (e.MarketDataType != MarketDataType.Last) return;
            if (State != State.Realtime && State != State.Historical) return;

            // ── Re-tenter de trouver les indicateurs dépendants si absents ────
            lock (_pmLock)
            {
                if (_powerMeter == null)
                {
                    TrouverPowerMeter();
                    return;
                }
            }
            lock (_gexLock)
            {
                if (_gex == null) TrouverGEX();
            }

            // ── Lire les métriques du Power Meter et du GEX ──────────────────
            LirePowerMeter();
            if (ActiverFiltreGEX) LireGEX();

            // ── Mettre à jour l'historique de la Différence ──────────────────
            _diffHistory.Enqueue(_lastDiff);
            if (_diffHistory.Count > Math.Max(DeriveeFenetre + 1, 20))
                _diffHistory.Dequeue();

            // ── Calculer la dérivée de T−M ────────────────────────────────────
            double derivee = CalculerDerivee();

            // ── Plots (pour stratégies et backtesting) ────────────────────────
            Values[0][0] = _lastDiff;
            Values[1][0] = derivee;

            // ── Décrémenter les compteurs ────────────────────────────────────
            if (_cooldownCounter > 0) _cooldownCounter--;

            // ── Évaluer la machine à états ───────────────────────────────────
            EvaluerMachineEtats(derivee);

            // ── Affichage debug de l'état courant ────────────────────────────
            if (AfficherTexteEtat)
                AfficherDebug(derivee);
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region LirePowerMeter

        // Lit les métriques du Power Meter sous son propre dataLock.
        // GetSnapshot() encapsule le lock dataLock côté PowerMeter.
        // Le Trigger ne touche jamais directement aux champs internes.
        private void LirePowerMeter()
        {
            ATAF_PowerMeter pm;
            lock (_pmLock) { pm = _powerMeter; }
            if (pm == null) return;

            try
            {
                var snap        = pm.GetSnapshot();
                _lastDiff       = snap.Difference;
                _lastDelta      = snap.Delta;
                _lastLambda     = snap.Lambda;
                _lastPMState    = snap.State;
                _lastAbsorption = snap.AbsorptionDetected;
            }
            catch { /* PowerMeter en réinitialisation — passer ce tick */ }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region CalculerDerivee

        // Dérivée discrète de T−M sur une fenêtre de DeriveeFenetre ticks.
        // Mesure la VITESSE du changement de domination — cœur du timing.
        // Valeur positive → T−M accélère vers le haut (Takers prennent le dessus)
        // Valeur négative → T−M accélère vers le bas (Makers reprennent le dessus)
        private double CalculerDerivee()
        {
            double[] arr = _diffHistory.ToArray();
            if (arr.Length < DeriveeFenetre + 1) return 0;
            return arr[arr.Length - 1] - arr[arr.Length - 1 - DeriveeFenetre];
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region EvaluerMachineEtats — CŒUR DE LA LOGIQUE

        private void EvaluerMachineEtats(double derivee)
        {
            switch (_etat)
            {
                case TriggerState.Neutre:
                    EvaluerDepuisNeutre(derivee);
                    break;

                case TriggerState.SignalHaussier:
                    EvaluerDepuisSignalHaussier();
                    break;

                case TriggerState.SignalBaissier:
                    EvaluerDepuisSignalBaissier();
                    break;

                case TriggerState.Invalidation:
                    EvaluerDepuisInvalidation();
                    break;
            }
        }

        // ── État NEUTRE : surveiller les conditions de déclenchement ─────────
        private void EvaluerDepuisNeutre(double derivee)
        {
            // Vérifier conditions haussières
            if (ConditionsHaussieresRemplies(derivee))
            {
                _confirmationCounter++;
                if (_confirmationCounter >= TicksConfirmation && _cooldownCounter == 0)
                {
                    // Conditions validées sur N ticks consécutifs + cooldown expiré
                    _confirmationCounter = 0;
                    Transitionner(TriggerState.SignalHaussier);
                    EmettreSignal(true);
                }
            }
            // Vérifier conditions baissières
            else if (ConditionsBaissieresRemplies(derivee))
            {
                _confirmationCounter++;
                if (_confirmationCounter >= TicksConfirmation && _cooldownCounter == 0)
                {
                    _confirmationCounter = 0;
                    Transitionner(TriggerState.SignalBaissier);
                    EmettreSignal(false);
                }
            }
            else
            {
                // Conditions non remplies → reset du compteur de confirmation
                // Ne pas penaliser un seul tick hors condition — laisser 1 tick de tolérance
                if (_confirmationCounter > 0) _confirmationCounter--;
            }
        }

        // ── État SIGNAL HAUSSIER : surveiller l'invalidation ─────────────────
        private void EvaluerDepuisSignalHaussier()
        {
            if (ConditionsInvalidationHaussier())
            {
                _directionInvalide = TriggerState.SignalHaussier;
                _invalidationCounter = 0;
                Transitionner(TriggerState.Invalidation);
            }
            // Pas de transition directe vers SignalBaissier — la machine à états l'interdit
        }

        // ── État SIGNAL BAISSIER : surveiller l'invalidation ─────────────────
        private void EvaluerDepuisSignalBaissier()
        {
            if (ConditionsInvalidationBaissier())
            {
                _directionInvalide = TriggerState.SignalBaissier;
                _invalidationCounter = 0;
                Transitionner(TriggerState.Invalidation);
            }
        }

        // ── État INVALIDATION : tampon anti flip-flop avant retour en Neutre ─
        private void EvaluerDepuisInvalidation()
        {
            _invalidationCounter++;
            if (_invalidationCounter >= InvalidationTicks)
            {
                _invalidationCounter = 0;
                _directionInvalide   = TriggerState.Neutre;
                Transitionner(TriggerState.Neutre);
            }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region Conditions de déclenchement et d'invalidation

        // ── Conditions haussières — TOUTES doivent être vraies ───────────────
        //
        // Couche 1 — Order Flow (T/M/dérivée) :
        //   1. T−M dépasse le seuil de breakout haussier
        //   2. Dérivée positive et suffisante (accélération réelle)
        //   3. Power Meter en état TA (Takers dominent)
        //   4. Pas d'absorption (filtre Cas 5 — piège acheteur)
        //
        // Couche 2 — GEX structurel (si ActiverFiltreGEX et données disponibles) :
        //   5. Contexte GEX cohérent avec le sens (GEXPositif ou ZoneTransition)
        //   6. Pas en proximité immédiate du Call Wall (résistance ultime)
        //
        // Si GEX indisponible et AutoriserSansGEX=true → couche 2 ignorée
        private bool ConditionsHaussieresRemplies(double derivee)
        {
            // ── Couche 1 : Order Flow (toujours actif) ────────────────────────
            bool orderFlow = _lastDiff    > SeuilBreakoutHaussier
                          && derivee      > SeuilDeriveeMin
                          && _lastPMState == "TA"
                          && !_lastAbsorption;

            if (!orderFlow) return false;

            // ── Couche 2 : GEX structurel (optionnel) ─────────────────────────
            if (!ActiverFiltreGEX) return true;
            if (!_gexDispo)        return AutoriserSansGEX;

            // Signal haussier autorisé si :
            //   - Prix > ZG (régime GEX positif = MM couvrent les baisses → soutien)
            //     OU ZoneTransition (proche du ZG — breakout potentiel)
            //   - ET pas trop proche du CW (résistance ultime des MM)
            bool contexteOK = _lastContexteGEX == ContexteGEX.GEXPositif
                           || _lastContexteGEX == ContexteGEX.ZoneTransition;
            bool murOK      = !_lastNearCW;

            return contexteOK && murOK;
        }

        // ── Conditions baissières — TOUTES doivent être vraies ───────────────
        private bool ConditionsBaissieresRemplies(double derivee)
        {
            // ── Couche 1 : Order Flow ─────────────────────────────────────────
            bool orderFlow = _lastDiff    < SeuilBreakoutBaissier
                          && derivee      < -SeuilDeriveeMin
                          && _lastPMState == "MA"
                          && !_lastAbsorption;

            if (!orderFlow) return false;

            // ── Couche 2 : GEX structurel ─────────────────────────────────────
            if (!ActiverFiltreGEX) return true;
            if (!_gexDispo)        return AutoriserSansGEX;

            // Signal baissier autorisé si :
            //   - Prix < ZG (régime GEX négatif = accélération baissière attendue)
            //     OU ZoneTransition (proche du ZG — breakdown potentiel)
            //   - ET pas trop proche du PW (support ultime des MM)
            bool contexteOK = _lastContexteGEX == ContexteGEX.GEXNegatif
                           || _lastContexteGEX == ContexteGEX.ZoneTransition;
            bool murOK      = !_lastNearPW;

            return contexteOK && murOK;
        }

        // ── Invalidation haussière — UNE condition suffit ────────────────────
        //
        // En plus des conditions Order Flow classiques, invalider aussi si :
        //   - Le contexte GEX devient défavorable (on passe sous le ZG)
        //   - On approche du CW (résistance = prendre profit, pas ajouter)
        private bool ConditionsInvalidationHaussier()
        {
            // Order Flow
            bool orderFlowInvalide = _lastDiff    < SeuilInvalidationHaut
                                  || _lastPMState != "TA"
                                  || _lastAbsorption;

            if (orderFlowInvalide) return true;

            // GEX : invalider si le contexte devient franchement défavorable
            if (ActiverFiltreGEX && _gexDispo)
            {
                // Retournement sous le ZG → invalidation immédiate du signal haussier
                if (_lastContexteGEX == ContexteGEX.GEXNegatif) return true;
                // Approche du CW → ne plus tenir la position longue
                if (_lastNearCW) return true;
            }

            return false;
        }

        // ── Invalidation baissière — UNE condition suffit ────────────────────
        private bool ConditionsInvalidationBaissier()
        {
            // Order Flow
            bool orderFlowInvalide = _lastDiff    > SeuilInvalidationBas
                                  || _lastPMState != "MA"
                                  || _lastAbsorption;

            if (orderFlowInvalide) return true;

            // GEX : invalider si le contexte redevient positif
            if (ActiverFiltreGEX && _gexDispo)
            {
                if (_lastContexteGEX == ContexteGEX.GEXPositif) return true;
                if (_lastNearPW) return true;
            }

            return false;
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region Transitionner

        // Enregistre la transition d'état et imprime le log si debug activé.
        private void Transitionner(TriggerState nouvelEtat)
        {
            if (AfficherTexteEtat)
                Print(string.Format("[ATAF Trigger] {0:HH:mm:ss.fff}  {1} → {2}  |  T−M={3:F1}  |  PM={4}",
                    DateTime.Now, _etat, nouvelEtat, _lastDiff, _lastPMState));
            _etat = nouvelEtat;
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region EmettreSignal

        private void EmettreSignal(bool haussier)
        {
            _signalCount++;
            string tag = "TRG_" + _signalCount + "_" + CurrentBar;

            // ── Flèche directionnelle sur le graphique ────────────────────────
            if (haussier)
            {
                Draw.ArrowUp(this, tag + "_arrow", true, 0,
                    Low[0] - (TickSize * TailleFlèche),
                    CouleurHaussier);
            }
            else
            {
                Draw.ArrowDown(this, tag + "_arrow", true, 0,
                    High[0] + (TickSize * TailleFlèche),
                    CouleurBaissier);
            }

            // ── Dot optionnel au prix de clôture ─────────────────────────────
            if (AfficherDot)
            {
                Brush dotColor = haussier ? CouleurHaussier : CouleurBaissier;
                Draw.Dot(this, tag + "_dot", true, 0, Close[0], dotColor);
            }

            // ── Alerte sonore ─────────────────────────────────────────────────
            if (AlerteSon)
            {
                string fichier = haussier ? FichierSonHaussier : FichierSonBaissier;
                string chemin  = NinjaTrader.Core.Globals.InstallDir
                               + System.IO.Path.DirectorySeparatorChar + "sounds"
                               + System.IO.Path.DirectorySeparatorChar + fichier;
                try { PlaySound(chemin); } catch { /* Son manquant — non bloquant */ }
            }

            // ── Démarrer le cooldown ──────────────────────────────────────────
            _cooldownCounter = CooldownTicks;

            // ── Log enrichi avec contexte GEX ────────────────────────────────
            string gexInfo = _gexDispo
                ? string.Format("GEX={0}  ZG={1}  CW={2}  PW={3}",
                    _lastContexteGEX,
                    _lastAboveZG ? "above" : "below",
                    _lastNearCW  ? "PROCHE!" : "ok",
                    _lastNearPW  ? "PROCHE!" : "ok")
                : "GEX=absent";

            Print(string.Format(
                "[ATAF Trigger] SIGNAL #{0} {1} @ {2:HH:mm:ss}  |  T={3:F0}  M={4:F0}  T−M={5:F1}  PM={6}  |  {7}",
                _signalCount,
                haussier ? "▲ HAUSSIER" : "▼ BAISSIER",
                DateTime.Now,
                _lastDelta, _lastLambda, _lastDiff, _lastPMState,
                gexInfo));
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region AfficherDebug

        private void AfficherDebug(double derivee)
        {
            string etatStr = _etat == TriggerState.Neutre        ? "NEUTRE"
                           : _etat == TriggerState.SignalHaussier ? "SIG ▲"
                           : _etat == TriggerState.SignalBaissier ? "SIG ▼"
                                                                  : "INVAL";

            string gexStr = !ActiverFiltreGEX ? "GEX:OFF"
                          : !_gexDispo        ? "GEX:--"
                          : string.Format("GEX:{0}  ZG:{1}  {2}{3}",
                                _lastContexteGEX == ContexteGEX.GEXPositif   ? "POS" :
                                _lastContexteGEX == ContexteGEX.GEXNegatif   ? "NEG" :
                                _lastContexteGEX == ContexteGEX.ZoneTransition? "ZT"  : "?",
                                _lastAboveZG ? "↑" : "↓",
                                _lastNearCW  ? "⚠CW" : "",
                                _lastNearPW  ? "⚠PW" : "");

            string txt = string.Format(
                "État: {0}  |  T−M: {1:F1}  |  dT−M: {2:F1}  |  Conf: {3}/{4}  |  CD: {5}  |  PM: {6}  |  Abs: {7}  |  {8}",
                etatStr, _lastDiff, derivee,
                _confirmationCounter, TicksConfirmation,
                _cooldownCounter, _lastPMState,
                _lastAbsorption ? "OUI" : "non",
                gexStr);

            Draw.TextFixed(this, "TRG_debug", txt, TextPosition.BottomRight,
                Brushes.Yellow, new SimpleFont("Consolas", 9),
                Brushes.Transparent, Brushes.Transparent, 0);
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region Propriétés exposées dans NinjaTrader

        [Display(Name = "── SEUILS DE DÉCLENCHEMENT ──", GroupName = "1. Seuils", Order = 0)]
        public string _separateur1 { get; set; } = "";

        [NinjaScriptProperty]
        [Range(1.0, 500.0)]
        [Display(Name = "Seuil Breakout Haussier",
                 GroupName = "1. Seuils", Order = 1,
                 Description = "T−M doit dépasser ce seuil pour déclencher un signal haussier. Défaut : 30. Augmenter pour moins de signaux, baisser pour plus de sensibilité.")]
        public double SeuilBreakoutHaussier { get; set; }

        [NinjaScriptProperty]
        [Range(-500.0, -1.0)]
        [Display(Name = "Seuil Breakout Baissier",
                 GroupName = "1. Seuils", Order = 2,
                 Description = "T−M doit descendre sous ce seuil pour déclencher un signal baissier. Défaut : -30.")]
        public double SeuilBreakoutBaissier { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 499.0)]
        [Display(Name = "Seuil Invalidation Haussier",
                 GroupName = "1. Seuils", Order = 3,
                 Description = "T−M doit retomber sous ce seuil pour invalider le signal haussier. Défaut : 10. Doit être inférieur au Seuil Breakout.")]
        public double SeuilInvalidationHaut { get; set; }

        [NinjaScriptProperty]
        [Range(-499.0, 0.0)]
        [Display(Name = "Seuil Invalidation Baissier",
                 GroupName = "1. Seuils", Order = 4,
                 Description = "T−M doit remonter sur ce seuil pour invalider le signal baissier. Défaut : -10.")]
        public double SeuilInvalidationBas { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 100.0)]
        [Display(Name = "Seuil Dérivée Minimum",
                 GroupName = "1. Seuils", Order = 5,
                 Description = "Vitesse minimale de T−M requise pour déclencher. Filtre les breakouts lents. Défaut : 2.0.")]
        public double SeuilDeriveeMin { get; set; }

        [Display(Name = "── FILTRES QUALITÉ ──", GroupName = "2. Filtres", Order = 0)]
        public string _separateur2 { get; set; } = "";

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "Ticks de Confirmation",
                 GroupName = "2. Filtres", Order = 1,
                 Description = "Nombre de ticks consécutifs où les conditions doivent être vraies avant déclenchement. Défaut : 3. Plus élevé = moins de faux signaux.")]
        public int TicksConfirmation { get; set; }

        [NinjaScriptProperty]
        [Range(2, 30)]
        [Display(Name = "Fenêtre Dérivée (ticks)",
                 GroupName = "2. Filtres", Order = 2,
                 Description = "Nombre de ticks sur lesquels la dérivée de T−M est calculée. Défaut : 5. Plus grand = dérivée plus lisse mais plus lente.")]
        public int DeriveeFenetre { get; set; }

        [Display(Name = "── FILTRE GEX ──", GroupName = "3. GEX", Order = 0)]
        public string _separateurGEX { get; set; } = "";

        [Display(Name = "Activer filtre GEX",
                 GroupName = "3. GEX", Order = 1,
                 Description = "Active le filtre structurel GEX. Requiert ATAF_GEX sur le même graphique. Si désactivé, le Trigger fonctionne sur Order Flow seul.")]
        public bool ActiverFiltreGEX { get; set; }

        [Range(5, 200)]
        [Display(Name = "Tolérance murs (ticks)",
                 GroupName = "3. GEX", Order = 2,
                 Description = "Distance minimale en ticks des niveaux CW/PW pour autoriser un signal. Un signal trop proche d'un mur GEX est bloqué. Défaut : 30 ticks.")]
        public int ToleranceMurTicks { get; set; }

        [Display(Name = "Autoriser sans GEX",
                 GroupName = "3. GEX", Order = 3,
                 Description = "Si true et que ATAF_GEX est absent ou sans données, laisser passer les signaux Order Flow sans filtrage GEX. Si false, bloquer tous les signaux jusqu'au chargement GEX.")]
        public bool AutoriserSansGEX { get; set; }

        [Display(Name = "── COOLDOWN ET INVALIDATION ──", GroupName = "4. Timing", Order = 0)]
        public string _separateur3 { get; set; } = "";

        [NinjaScriptProperty]
        [Range(0, 100)]
        [Display(Name = "Cooldown entre signaux (ticks)",
                 GroupName = "4. Timing", Order = 1,
                 Description = "Silence obligatoire en ticks après chaque signal. Défaut : 10. Empêche la rafale de signaux sur une zone d'indécision.")]
        public int CooldownTicks { get; set; }

        [NinjaScriptProperty]
        [Range(1, 50)]
        [Display(Name = "Durée Invalidation (ticks)",
                 GroupName = "4. Timing", Order = 2,
                 Description = "Durée en ticks de la phase tampon entre l'invalidation d'un signal et le retour en Neutre. Défaut : 5. Anti flip-flop.")]
        public int InvalidationTicks { get; set; }

        [Display(Name = "── AFFICHAGE ──", GroupName = "5. Affichage", Order = 0)]
        public string _separateur4 { get; set; } = "";

        [XmlIgnore]
        [Display(Name = "Couleur Signal Haussier", GroupName = "5. Affichage", Order = 1)]
        public Brush CouleurHaussier { get; set; }
        [Browsable(false)]
        public string CouleurHaussierSerialize
        { get { return Serialize.BrushToString(CouleurHaussier); } set { CouleurHaussier = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "Couleur Signal Baissier", GroupName = "5. Affichage", Order = 2)]
        public Brush CouleurBaissier { get; set; }
        [Browsable(false)]
        public string CouleurBaissierSerialize
        { get { return Serialize.BrushToString(CouleurBaissier); } set { CouleurBaissier = Serialize.StringToBrush(value); } }

        [NinjaScriptProperty]
        [Range(4, 40)]
        [Display(Name = "Taille Flèche (en ticks)",
                 GroupName = "5. Affichage", Order = 3,
                 Description = "Distance en ticks entre le prix et la flèche directionnelle. Défaut : 12.")]
        public int TailleFlèche { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Afficher Dot au prix",
                 GroupName = "5. Affichage", Order = 4,
                 Description = "Affiche un point coloré au prix de clôture en plus de la flèche.")]
        public bool AfficherDot { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Afficher Texte Debug",
                 GroupName = "5. Affichage", Order = 5,
                 Description = "Affiche l'état interne en bas à droite du graphique. Activer pendant les tests pour valider le comportement.")]
        public bool AfficherTexteEtat { get; set; }

        [Display(Name = "── ALERTES SONORES ──", GroupName = "6. Alertes", Order = 0)]
        public string _separateur5 { get; set; } = "";

        [NinjaScriptProperty]
        [Display(Name = "Activer Alertes Son",
                 GroupName = "6. Alertes", Order = 1)]
        public bool AlerteSon { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Fichier Son Haussier",
                 GroupName = "6. Alertes", Order = 2,
                 Description = "Fichier .wav dans le dossier NinjaTrader/sounds/. Défaut : Alert1.wav")]
        public string FichierSonHaussier { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Fichier Son Baissier",
                 GroupName = "6. Alertes", Order = 3,
                 Description = "Fichier .wav dans le dossier NinjaTrader/sounds/. Défaut : Alert2.wav")]
        public string FichierSonBaissier { get; set; }

        #endregion
    }
}

// ═══════════════════════════════════════════════════════════════════════════════
//  NOTE SUR L'ACCÈS AUX MÉTRIQUES ATAF_PowerMeter
// ═══════════════════════════════════════════════════════════════════════════════
//
//  Le Trigger accède directement aux champs internal de ATAF_PowerMeter :
//    pm.dataLock          → object de synchronisation
//    pm.currentDifference → T − M
//    pm.currentDelta      → T (Takers)
//    pm.currentLambda     → M (Makers)
//    pm.currentState      → "TA" / "MA" / "NEUTRE"
//    pm.absorptionDetected → bool (Cas 5 / Cas 6 actif)
//
//  Ces champs sont déclarés internal dans ATAFPowerMeter_v4.cs.
//  Les deux fichiers doivent être compilés ensemble dans NinjaTrader.
// ═══════════════════════════════════════════════════════════════════════════════


