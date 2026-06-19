/*
 * ═══════════════════════════════════════════════════════════════════════════
 *                    Pulse_OF V3.2 - JIGSAW COMPLET ENTERPRISE
 *              Analyse Dynamique des Évolutions (Δ, λ, F)
 *                    + 13 Scénarios Order Flow Complets
 *                    + INTÉGRATION DES CUMULS ATAF
 *                    + GEX (Gamma Exposure CBOE) avec détection Flip
 *                    + Signal croisé OF×GEX avec seuil Delta neutre
 *                    + Alertes Fake Breakout / Absorption Trap / Stop Hunt
 *                    + Dashboard avec lecture Jigsaw + panneau GEX
 *                    + CUMULS ATAF (ΣΔ, Σλ, ΣF) avec RESET
 *                    + ML V2.3 avec normalisation renforcée
 * ═══════════════════════════════════════════════════════════════════════════
 *
 * V3.2 ENTERPRISE — CORRECTIONS & AMÉLIORATIONS :
 *   [FIX-01] Signal croisé : seuil tolérance Delta neutre (±50)
 *   [FIX-02] Détection Flip GEX avec alerte sonore et log dashboard
 *   [FIX-03] Division par zéro dans ParseGexData() — guard totalOI <= 0
 *   [FIX-04] Guard null sur gexPanelBorder avant UpdateGex()
 *   [FIX-05] currentScenario réinitialisé en début de ClasserScenario()
 *   [FIX-06] Timer GEX → Task.Run() pour éviter blocage thread UI
 *   [FIX-07] Intervalle minimum dynamique basé sur GexIntervalSecondes
 *   [FIX-08] Normalisation ML renforcée avec clamp et guard div/0
 *   [FIX-09] Buffers pré-alloués pour AnalyserEvolutionsDynamiques()
 *   [FIX-10] Paramètre DashboardAlwaysOnTop exposé dans NT8
 *   [FIX-11] Height dashboard initial réduit à 800px
 *   [FIX-12] Newtonsoft.Json pour parsing CBOE si disponible
 *
 * ═══════════════════════════════════════════════════════════════════════════
 */

#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Xml.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.NinjaScript.DrawingTools;
using System.IO;
using System.Net;
using System.Threading;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Management;
using Newtonsoft.Json;
using ATAF.Protection;
#endregion
    // ═══════════════════════════════════════════════════════════════════

    // ═══════════════════════════════════════════════════════════════════
    //  TELEGRAM LOG LEVEL ENUM  —  Déclaré en dehors de la classe principale
    // ═══════════════════════════════════════════════════════════════════
    public enum TelegramLogLevel
    {
        [System.ComponentModel.DataAnnotations.Display(Name = "Tous les logs")]
        Tous,
        [System.ComponentModel.DataAnnotations.Display(Name = "Signaux uniquement")]
        SignauxOnly,
        [System.ComponentModel.DataAnnotations.Display(Name = "Alertes uniquement")]
        AlertesOnly,
        [System.ComponentModel.DataAnnotations.Display(Name = "Scénarios uniquement")]
        ScenariosOnly
    }
namespace NinjaTrader.NinjaScript.Indicators.ATAFFlow
{
    // ═══════════════════════════════════════════════════════════════════
    //  PULSE_OF LICENSE MANAGER v3.0  —  RSA-2048 + AES + Online
    //  Protection renforcée contre le cracking
    // ═══════════════════════════════════════════════════════════════════
    internal static class PulseOfLicenseManager
    {
        private const string PRODUCT_ID   = "PULSE_OF_V31_JIGSAW";
        private const string LICENSE_FILE = "PulseOF_License.lic";
        private const string LICENSE_ID_PREFIX = "LICID";

        private static bool?   _cachedResult   = null;
        private static string  _cachedMessage  = "";
        private static DateTime _cacheExpiry   = DateTime.MinValue;
        private const  int     CACHE_MINUTES   = 15;

        // ── Reconstruction de la clé publique (anti-extraction automatique) ──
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
            for (int i = 0; i < order.Length; i++)
                sb.Append(parts[order[i]]);
            return sb.ToString();
        }

        // ───────────────────────────────────────────────────────────────
        //  Point d'entrée principal
        // ───────────────────────────────────────────────────────────────
        public static bool IsLicenseValid(out string message)
        {
            // ── Anti-débogueur + Intégrité ────────────────────────────
            if (ATAF_Protector.IsTampered || ATAF_Protector.IsDebuggerAttached())
            {
                ATAF_Protector.TriggerTamperResponse();
                message = "⛔ ERREUR DE LICENCE\n\nEnvironnement de débogage détecté.\nContactez l'auteur :\n→  agla3131@gmail.com";
                return false;
            }

            if (!ATAF_Protector.CheckAssemblyIntegrity())
            {
                ATAF_Protector.TriggerTamperResponse();
                message = "⛔ ERREUR DE LICENCE\n\nIntégrité de l'assembly compromise.\nContactez l'auteur :\n→  agla3131@gmail.com";
                return false;
            }

            // ── Vérification date système ────────────────────────────
            if (!ATAF_Protector.CheckSystemDate())
            {
                message = "⛔ ERREUR DE LICENCE\n\nDate système invalide ou modifiée.\nContactez l'auteur :\n→  agla3131@gmail.com";
                return false;
            }

            // ── Cache avec anti-recul ─────────────────────────────────
            if (_cachedResult.HasValue && DateTime.Now < _cacheExpiry)
            {
                if (DateTime.Now < _cacheExpiry.AddHours(-1))
                {
                    _cachedResult = null;
                    _cacheExpiry  = DateTime.MinValue;
                }
                else
                {
                    message = _cachedMessage;
                    return _cachedResult.Value;
                }
            }

            ATAF_Protector.RandomDelay();

            string licPath = GetLicensePath();
            if (!File.Exists(licPath))
            {
                message = _cachedMessage = BuildError("LICENCE INTROUVABLE",
                    "Aucun fichier de licence détecté.\nChemin attendu :\n" + licPath);
                _cachedResult = false;
                _cacheExpiry  = DateTime.Now.AddMinutes(5);
                return false;
            }

            try
            {
                string raw = File.ReadAllText(licPath, Encoding.UTF8).Trim();
                string[] parts = raw.Split('|');
                if (parts.Length < 4)
                    throw new FormatException("Format de fichier invalide.");

                int idx = 0;
                string licenseId = "";
                if (parts[idx].StartsWith(LICENSE_ID_PREFIX))
                {
                    licenseId = parts[idx];
                    idx++;
                }

                string product   = parts[idx++];
                string machineId = parts[idx++];
                string expiry    = parts[idx++];
                string signature = parts[idx];

                if (!product.Equals(PRODUCT_ID, StringComparison.Ordinal))
                    throw new InvalidOperationException("Licence invalide pour ce produit.");

                string localMachineId = GetMachineId();
                if (!machineId.Equals(localMachineId, StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException(
                        "Cette licence n'est pas associée à cette machine.");

                string payload = string.Format("{0}|{1}|{2}", product, machineId, expiry);
                if (!VerifyRsaSignature(payload, signature))
                    throw new InvalidOperationException("Signature de licence invalide.");

                if (!expiry.Equals("LIFETIME", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime expDate = DateTime.ParseExact(expiry, "yyyyMMdd", null);
                    if (DateTime.Today > expDate)
                        throw new InvalidOperationException(
                            string.Format("Licence expirée le {0:dd/MM/yyyy}.", expDate));
                }

                ATAF_Protector.RandomDelay();

                // ── Validation online (thread pool, pas de blocage UI) ──
                if (!string.IsNullOrEmpty(licenseId))
                {
                    try
                    {
                        bool onlineOk = Task.Run(async () =>
                            await ATAF_OnlineValidator.ValidateOnline(licenseId, localMachineId, PRODUCT_ID)
                        ).GetAwaiter().GetResult();
                        if (!onlineOk)
                        {
                            message = "⛔ LICENCE RÉVOQUÉE\n\nLa licence a été révoquée.\nContactez l'auteur.";
                            _cachedResult = false;
                            _cacheExpiry = DateTime.Now.AddMinutes(5);
                            return false;
                        }
                    }
                    catch { }
                }

                string expiryLabel = expiry.Equals("LIFETIME", StringComparison.OrdinalIgnoreCase)
                    ? "À VIE"
                    : string.Format("jusqu'au {0:dd/MM/yyyy}", DateTime.ParseExact(expiry, "yyyyMMdd", null));

                string suffix = string.IsNullOrEmpty(licenseId) ? "" : " [Online]";
                message = _cachedMessage = string.Format("✅ Licence valide — Pulse_OF V3.2 ENTERPRISE ({0}){1}", expiryLabel, suffix);
                _cachedResult = true;
                _cacheExpiry  = DateTime.Now.AddMinutes(CACHE_MINUTES);
                return true;
            }
            catch (Exception ex)
            {
                message = _cachedMessage = BuildError("ERREUR DE LICENCE", ex.Message);
                _cachedResult = false;
                _cacheExpiry  = DateTime.Now.AddMinutes(5);
                return false;
            }
        }

        private static string BuildError(string title, string detail)
        {
            return string.Format("⛔ {0}\n\n{1}\n\nContactez l'auteur :\n→  agla3131@gmail.com", title, detail);
        }

        // ── Machine ID combinée (UUID + CPU + Disk + MAC) ─────────────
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
                    {
                        string cpu = mo["ProcessorId"]?.ToString() ?? "";
                        raw.Append("|CPU:").Append(cpu);
                        break;
                    }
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
                    string cpu = "";
                    using (var mc = new ManagementClass("Win32_Processor"))
                    using (var moc = mc.GetInstances())
                        foreach (ManagementObject mo in moc)
                        { cpu = mo["ProcessorId"]?.ToString() ?? ""; break; }
                    combined = Environment.MachineName + "|" + cpu;
                }
                catch { combined = Environment.MachineName; }
            }
            return ATAF_Protector.SanitizeMachineId(combined);
        }

        public static string GenerateLicense(string machineId, string expiryYYYYMMDD = "LIFETIME")
        {
            string payload = string.Format("{0}|{1}|{2}", PRODUCT_ID, machineId, expiryYYYYMMDD);
            return string.Format("{0}|PLACEHOLDER_RSA_SIGNATURE", payload);
        }

        public static string GetLicensePath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "NinjaTrader 8", "Pulse_OF_Data");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, LICENSE_FILE);
        }

        private static bool VerifyRsaSignature(string data, string signature)
        {
            try
            {
                using (var rsa = new RSACryptoServiceProvider(2048))
                {
                    rsa.FromXmlString(GetPublicKeyXml());
                    byte[] dataBytes = Encoding.UTF8.GetBytes(data);
                    byte[] signatureBytes = Convert.FromBase64String(signature);
                    return rsa.VerifyData(dataBytes, CryptoConfig.MapNameToOID("SHA256"), signatureBytes);
                }
            }
            catch { return false; }
        }
    }

    // ── Contexte GEX exposé au Trigger (conforme ATAF SUITE) ─────────────
    public enum ContexteGEX
    {
        Inconnu,
        GEXPositif,
        GEXNegatif,
        ZoneTransition
    }

    // ═══════════════════════════════════════════════════════════════════

    public class Pulse_OF_V3_1_JigsawComplet : Indicator
    {
        public override string DisplayName { get { return "Pulse_OF V3.2 Jigsaw Enterprise"; } }
        #region Enums
        public enum MarketRegime
        {
            TrendUp,
            TrendDown,
            MeanReverting,
            VolatileOpen,
            Choppy,
            Unknown
        }

        public enum OrderFlowScenario
        {
            CleanTrendBull,          // 🚀 1. Trend haussier propre
            CleanTrendBear,          // 🔻 2. Trend baissier propre
            UnstableEquilibrium,     // ⚖️ 3. Équilibre instable
            AbsorptionTrap,          // ❌ 4. Piège à acheteurs/vendeurs
            FakeBreakout,            // 💀 5. Fake breakout
            WeakMarket,              // 💤 6. Marché mou
            PureAbsorption,          // 🧱 7. Mur massif
            StopHunt,                // 🎯 8. Chasse aux stops
            MomentumContinuation,    // 📈 9. Accélération de tendance
            AbsorptionExhaustion,    // 🔄 10. Absorption qui s'épuise
            AbsorptionFlip,          // 🔁 11. Flip d'absorption
            TimePressure,            // ⏱️ 12. Pression temporelle
            IcebergOrder,            // 🧊 13. Ordre iceberg
            DivergenceWarning        // ⚠️ Divergence pré-retournement
        }
        #endregion

        #region Variables
        private readonly object dataLock = new object();

        // ── Licence ────────────────────────────────────────────────────
        private bool _licenseValid = false;
        private string _licenseMessage = "";
        // ──────────────────────────────────────────────────────────────

        // [FIX-09] Buffers pré-alloués pour AnalyserEvolutionsDynamiques()
        // Evite les allocations répétées à chaque tick (GC pressure)
        private readonly double[] _deltaBuffer  = new double[3];
        private readonly double[] _lambdaBuffer = new double[3];
        private readonly double[] _forceBuffer  = new double[3];

        // ── GEX (Gamma Exposure) ───────────────────────────────────────
        private static readonly System.Net.Http.HttpClient _gexHttpClient = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly System.Text.RegularExpressions.Regex _gexOiRegex = new System.Text.RegularExpressions.Regex(
            @"(?i)""open_interest""\s*:\s*""?([\d.]+)""?",
            System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex _gexTypeRegex = new System.Text.RegularExpressions.Regex(
            @"(?i)""option""\s*:\s*""([A-Z]+)(\d{6})([CP])(\d{8})""",
            System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex _gexTypeAltRegex = new System.Text.RegularExpressions.Regex(
            @"(?i)""(?:option_type|type)""\s*:\s*""?([CP]|CALL|PUT)""?",
            System.Text.RegularExpressions.RegexOptions.Compiled);
        private double   _gexCallPct     = 50.0;
        private double   _gexPutPct      = 50.0;
        private bool     _gexLoaded      = false;
        private bool     _gexFetching    = false;
        private DateTime _gexLastUpdate  = DateTime.MinValue;
        private System.Threading.Timer _gexTimer;
        // [FIX-02] Détection Flip GEX
        private bool     _previousGexRegime     = true;   // true = Long Gamma
        private bool     _gexRegimeInitialised   = false;  // premier fetch ignoré pour le flip
        private DateTime _lastFlipAlert          = DateTime.MinValue;
        private const int FLIP_ALERT_COOLDOWN_S  = 30;    // anti-spam flip
        // ── GEX Avancé — Niveaux ──────────────────────────────────────
        private double _gexCallWall    = 0;   // CW  : résistance gamma max
        private double _gexPutWall     = 0;   // PW  : support gamma max
        private double _gexZeroGamma   = 0;   // ZG  : pivot Long/Short
        private double _gexLargeGamma  = 0;   // LG  : strike |GEX| maximal
        private double _gexCallBridge  = 0;   // CB  : strike OI total maximal
        private double _gexVtCall      = 0;   // VT-C : volume call maximal
        private double _gexVtPut       = 0;   // VT-P : volume put maximal
        private double _gexVtRatio     = 1.0; // ratio VT-C / VT-P
        private bool   _gexLevelsReady = false;
        // ──────────────────────────────────────────────────────────────

        // Fenêtre indépendante
        private PulseOfDashboardWindow dashboardWindow;
        private double maxGaugeValue = 10;

        // Accumulateurs Pulse_OF
        private double deltaCumul;
        private double passifBidCumul;
        private double passifAskCumul;
        private double dernierBid, dernierAsk;
        private bool bidAskValide;
        private int indexBarreEnCours = -1;

        // Carnet d'ordres (contexte)
        private Dictionary<double, long> bidDepth = new Dictionary<double, long>();
        private Dictionary<double, long> askDepth = new Dictionary<double, long>();
        private long currentBidVolume = 0;
        private long currentAskVolume = 0;

        // Tape Reading (contexte)
        private Queue<long> recentVolumes = new Queue<long>();
        private Queue<DateTime> recentTicks = new Queue<DateTime>();
        private const int VOLUME_HISTORY_SIZE = 100;
        private const int TICK_HISTORY_SIZE = 50;
        private long averageVolume = 0;
        private double tickFrequency = 0;
        private double acceleration = 0;

        // ML V3 - Market Regimes
        private List<MarketRegimeCluster> _regimeHistory = new List<MarketRegimeCluster>();
        private const int MAX_REGIME_HISTORY = 100;
        private MarketRegime _currentRegime = MarketRegime.Unknown;
        private double _regimeConfidence = 0.0;
        private string _regimeAdvice = "";
        private RegimeClassifierV3 regimeClassifier;

        private Queue<SequenceResult> historiqueSequences;
        private List<SequenceResult> toutesSequences;
        private const int MAX_HISTORIQUE = 50;

        // Métriques courantes
        private double deltaCourant = 0;
        private double lambdaCourant = 0;
        private double forceCourante = 0;
        private long volumeCourant = 0;

        // Lecture dynamique
        private double convictionLecture = 0;
        private string lectureFinale = "En attente de données...";
        private string lectureDynamique = "";
        private int forceLecture = 0;

        // Évolutions
        private string evolutionDelta = "STABLE";
        private string evolutionLambda = "STABLE";
        private string evolutionForce = "STABLE";
        private string relationDeltaLambda = "NEUTRE";
        private string momentumForce = "STABLE";

        private DateTime derniereSauvegarde;
        private DateTime dernierSignalTime = DateTime.MinValue;
        private int dernierSignalBar = -1;
        private int dernierLogBar = -1;
        private string dernierLogDominance = "";
        private bool initialise = false;

        private int totalLectures = 0;
        private int dernierBarreSignal = -1;
        
        // Feedback learning
        private Queue<bool> historiqueEfficacite = new Queue<bool>();
        private const int EFFICACITE_HISTORY = 100;
        private double tauxEfficacite = 0.5;

        private string typeForceActuel = "NEUTRE";

        // V2.3 - Fragilités et mémoire
        private Queue<double> historiqueConviction = new Queue<double>();
        private Queue<string> historiqueEvolutionDelta = new Queue<string>();
        private Queue<string> historiqueEvolutionLambda = new Queue<string>();
        private Queue<string> historiqueEvolutionForce = new Queue<string>();
        private const int HISTORIQUE_EVOLUTIONS = 5;
        private DateTime dernierLogCSV = DateTime.MinValue;
        private string csvLogPath;
        private double _previousConviction = 50;
        private bool _hasAlertedFragility = false;
        private bool _hasAlertedViolentReversal = false;
        private double _lastFragilityDrop = 0;

        // Normalisation dashboard
        private Queue<double> recentForces = new Queue<double>();
        private const int FORCE_HISTORY_SIZE = 100;

        // Timers
        private DateTime lastGaugeReset = DateTime.Now;
        
        // DeadZone tracking
        private DateTime dernierSignalTemps = DateTime.MinValue;
        private int dernierSignalNumBarre = -1;
        
        // V3.1 JIGSAW - Scénario Order Flow
        private OrderFlowScenario currentScenario;
        private string scenarioDescription = "";
        private string scenarioAdvice = "";
        private DateTime lastScenarioAlert = DateTime.MinValue;
        private const int SCENARIO_ALERT_COOLDOWN = 60; // secondes

        // ========== V3.3 - SYNTHESIS ENGINE (SILENT ANALYTICS) ==========
        private string synthesisContext = "Analyse initiale du contexte...";
        private string synthesisSituation = "Démarrage du flux de données...";
        private string synthesisAnticipation = "Attente d'un consensus fiable...";
        private double synthesisConfidence = 0.0;
        private DateTime lastSynthesisAlertTime = DateTime.MinValue;
        private const int SYNTHESIS_COOLDOWN_S = 180; // 3 minutes de silence entre résumés complets
        private OrderFlowScenario lastSynthesizedScenario = OrderFlowScenario.DivergenceWarning;
        private MarketRegime lastSynthesizedRegime = MarketRegime.Unknown;
        private int synthesisStabiliyCounter = 0;
        private const int STABILITY_THRESHOLD = 5; // Nombre de bars/sequencès identiques avant synthèse

        // ========== V3.0 - CUMULS ATAF ==========
        private double cumulDelta = 0;
        private double cumulLambda = 0;
        private double cumulForce = 0;
        private DateTime lastCumulReset = DateTime.Now;
        
        // Pour le suivi de l'accélération des cumuls
        private double prevCumulDelta = 0;
        private double prevCumulLambda = 0;
        private double prevCumulForce = 0;
        // [FIX-13] Throttling UI & Optimisation MarketDepth
        private System.Threading.Timer _uiTimer;
        private volatile bool _uiUpdatePending = false;
        private double _lastDeltaPct, _lastLambdaPct, _lastForcePct, _lastPressionPct;
        private string _lastDominance = "";
        private Brush _lastDomColor = Brushes.Gray;
        private string _lastFragilityText = "";
        private string _lastViolentText = "";
        private bool _isGexFlipPending = false;
        private readonly List<double> _bidDepthKeys = new List<double>();
        private readonly List<double> _askDepthKeys = new List<double>();

        // ═══════════════════════════════════════════════════════════════════
        #endregion

        #region Classes ML V2.3
        public class LogEntry
        {
            public string Time { get; set; }
            public string Symbol { get; set; }
            public string Conviction { get; set; }
            public string Message { get; set; }
            public Brush TextColor { get; set; }
        }

        public class PulseOfDashboardWindow : System.Windows.Window
        {
            private TextBlock txtTitleLecture;
            private TextBlock txtDominance;
            
            // Valeurs instantanées Δ, λ, F (Cyber-Precision)
            private System.Windows.Shapes.Path arcDelta, arcLambda, arcForce, arcPression;
            private ArcSegment segDelta, segLambda, segForce, segPression;
            private TextBlock txtDeltaValue, txtLambdaValue, txtForceValue, txtPressionVal;

            // Tachymètre Flux
            private RotateTransform needleRotation;
            private TextBlock txtFlowSpeed;

            private Grid trackDelta;
            private Border fillDelta;
            private ColumnDefinition colFillDelta, colSpaceDelta;
            private TextBlock txtDeltaVal;
            
            private Grid trackLambda;
            private Border fillLambda;
            private ColumnDefinition colFillLambda, colSpaceLambda;
            private TextBlock txtLambdaVal;
            
            private Grid trackForce;
            private Border fillForce;
            private ColumnDefinition colFillForce, colSpaceForce;
            private TextBlock txtForceVal;
            
            private TextBlock txtLecture;
            private TextBlock txtFragility;
            private TextBlock txtViolentReversal;
            
            // JIGSAW - Scénario Order Flow
            private Border scenarioBorder;
            private TextBlock scenarioTitle;
            private TextBlock scenarioDescriptionText;
            private TextBlock scenarioAdviceText;
            
            // V3.0 - Cumuls ATAF
            private Grid trackCumulDelta;
            private Border fillCumulDelta;
            private ColumnDefinition colFillCumulDelta, colSpaceCumulDelta;
            private TextBlock txtCumulDeltaVal;
            
            private Grid trackCumulLambda;
            private Border fillCumulLambda;
            private ColumnDefinition colFillCumulLambda, colSpaceCumulLambda;
            private TextBlock txtCumulLambdaVal;
            
            private Grid trackCumulForce;
            private Border fillCumulForce;
            private ColumnDefinition colFillCumulForce, colSpaceCumulForce;
            private TextBlock txtCumulForceVal;
            
            private TextBlock txtCumulLastReset;
            
            // V3.1 - Compteur scénarios
            private TextBlock txtScenarioCounter;
// [DASH-01] Wrappers de sections — activables/désactivables
private Border sectionScenario;
private Border sectionJauges;
private Border sectionRegime; // V3
private Border sectionCumuls;
private Border sectionFragilite;
private Border sectionLecture;
private Border sectionGex;
private Border sectionLogs;

// Propriétés de visibilité (pilotées par les paramètres utilisateur)
public bool ShowScenario  { get; set; } = true;
public bool ShowGauges    { get; set; } = true;
public bool ShowRegime    { get; set; } = true; // V3
public bool ShowCumuls    { get; set; } = true;
public bool ShowFragility { get; set; } = true;
public bool ShowLecture   { get; set; } = true;
public bool ShowGex       { get; set; } = true;
public bool ShowLogs      { get; set; } = true;

// UI Market Regime
private TextBlock txtRegimeName;
private TextBlock txtRegimeAdvice;
private TextBlock txtRegimeConfidence;
// ── GEX Panel ─────────────────────────────────────────────────
private Border      gexPanelBorder;
private TextBlock   txtGexValue;
private TextBlock   txtGexRegime;
private TextBlock   txtGexBehavior;
private TextBlock   txtGexSignal;
private TextBlock   txtGexLastUpdate;
private TextBlock   txtGexFlip;        // [FIX-02] alerte Flip GEX
//private Grid        gexBarGrid;
private Border      gexBarFill;
// Barres GEX superposées
private ColumnDefinition gexCallsColFill, gexCallsColSpace;
private ColumnDefinition gexPutsColFill, gexPutsColSpace;
private Border gexCallsBarFill, gexPutsBarFill;
private TextBlock   txtGexDelayNote;   // Note délai 15 min
            //private TextBlock   txtGexLevels;      // CW / PW / ZG / LG / CB
            //private TextBlock   txtGexVT;          // VT-C / VT-P / VTR
            private TextBlock txtGexCW, txtGexPW, txtGexZG, txtGexLG, txtGexCB, txtGexVTC, txtGexVTP;
            // ──────────────────────────────────────────────────────────────
            
            private ListView lstLogs;
            private System.Collections.ObjectModel.ObservableCollection<LogEntry> logEntries = new System.Collections.ObjectModel.ObservableCollection<LogEntry>();

            // V3.0 - Événement de reset des cumuls
            public Action OnResetCumulsRequested { get; set; }

            // [FIX-10] Constructeur avec paramètre alwaysOnTop
            public PulseOfDashboardWindow(bool alwaysOnTop = true)
            {
                Title = "Pulse_OF V3.2 - JIGSAW ENTERPRISE";
                Width     = 520;
                Height    = 700;
                MinHeight = 500;
                MinWidth  = 400;
                MaxHeight = 1600;
                MaxWidth  = 750;
                WindowStyle    = WindowStyle.SingleBorderWindow;
                ResizeMode     = ResizeMode.CanResizeWithGrip;
                SizeToContent  = SizeToContent.Manual;
                Background     = Brushes.Black;
                Topmost        = alwaysOnTop; // [FIX-10]

                Grid mainGrid = new Grid();
                mainGrid.RowDefinitions.Add(new RowDefinition() { Height = GridLength.Auto });
                mainGrid.RowDefinitions.Add(new RowDefinition() { Height = GridLength.Auto });
                mainGrid.RowDefinitions.Add(new RowDefinition() { Height = GridLength.Auto });
                mainGrid.RowDefinitions.Add(new RowDefinition() { Height = new GridLength(1, GridUnitType.Star), MinHeight = 100 });

                // Header
                Border headerBorder = new Border() { Background = Brushes.Transparent, Padding = new Thickness(10, 5, 10, 5) };
                Button btnTopmostButton = new Button() { Content = "📌 ON", Padding = new Thickness(5), Background = Brushes.Transparent, Foreground = Brushes.LightGray, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "Always on Top", Cursor = Cursors.Hand };
                bool isTopmost = true;
                btnTopmostButton.Click += (s, e) => { isTopmost = !isTopmost; Topmost = isTopmost; btnTopmostButton.Content = isTopmost ? "📌 ON" : "📌 OFF"; btnTopmostButton.Foreground = isTopmost ? Brushes.LightGray : Brushes.DimGray; };
                headerBorder.Child = btnTopmostButton;
                Grid.SetRow(headerBorder, 0);
                mainGrid.Children.Add(headerBorder);

                // Content
                Grid contentGrid = new Grid() { Margin = new Thickness(10) };
                contentGrid.RowDefinitions.Add(new RowDefinition() { Height = new GridLength(1, GridUnitType.Star) });
                Grid bottomGrid = new Grid() { Margin = new Thickness(0, 10, 0, 0) };
                StackPanel combinedPanel = new StackPanel() { Orientation = Orientation.Vertical };
                
                txtTitleLecture = new TextBlock() { Text = "🎮 PULSE_OF V3.2 - PRECISION COCKPIT", Foreground = Brushes.Cyan, FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.Bold, Margin = new Thickness(0,0,0,10), FontSize = 14, TextWrapping = TextWrapping.Wrap };
                combinedPanel.Children.Add(txtTitleLecture);

                // Compteur de scénarios
                txtScenarioCounter = new TextBlock()
                {
                    Text = "🎯 13/13 SCÉNARIOS ACTIFS + CUMULS ATAF",
                    Foreground = Brushes.Cyan,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10,
                    Margin = new Thickness(0, 0, 0, 10),
                    TextAlignment = TextAlignment.Center
                };
                combinedPanel.Children.Add(txtScenarioCounter);

                // SCÉNARIO ORDER FLOW (Carte principale JIGSAW)
                scenarioBorder = new Border()
                {
                    Background = Brushes.Black,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(50, 55, 65)),
                    BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 4, 0, 10),
                    Padding = new Thickness(10, 8, 10, 8)
                };
                
                StackPanel scenarioPanel = new StackPanel();
                scenarioTitle = new TextBlock() 
                { 
                    Text = "📊 ANALYSE ORDER FLOW", 
                    Foreground = Brushes.Gold, 
                    FontFamily = new FontFamily("Consolas"), 
                    FontSize = 12, 
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                scenarioDescriptionText = new TextBlock() 
                { 
                    Text = "", 
                    Foreground = Brushes.White, 
                    FontFamily = new FontFamily("Consolas"), 
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                scenarioAdviceText = new TextBlock() 
                { 
                    Text = "", 
                    Foreground = Brushes.Cyan, 
                    FontFamily = new FontFamily("Consolas"), 
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap
                };
                scenarioPanel.Children.Add(scenarioTitle);
                scenarioPanel.Children.Add(scenarioDescriptionText);
                scenarioPanel.Children.Add(scenarioAdviceText);
                scenarioBorder.Child = scenarioPanel;

                // Grand affichage retournement violent
                txtViolentReversal = new TextBlock() 
                { 
                    Text = "", 
                    Foreground = Brushes.Red, 
                    FontFamily = new FontFamily("Consolas"), 
                    FontSize = 18,
                    FontWeight = FontWeights.Bold, 
                    Margin = new Thickness(0, 5, 0, 15), 
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    Background = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)),
                    Padding = new Thickness(15, 10, 15, 10)
                };

                // [DASH-01] Wrapper sectionScenario
                sectionScenario = new Border() { Visibility = Visibility.Visible };
                StackPanel spScenario = new StackPanel();
                spScenario.Children.Add(scenarioBorder);
                spScenario.Children.Add(txtViolentReversal);
                sectionScenario.Child = spScenario;
                combinedPanel.Children.Add(sectionScenario);

                // [DASH-01] Wrapper section Jauges (Cyber-Precision)
                sectionJauges = new Border() { Visibility = Visibility.Visible };
                StackPanel spJauges = new StackPanel();

                // Ligne Dominance
                Grid rowDom = new Grid() { Margin = new Thickness(0, 5, 0, 10) };
                rowDom.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                rowDom.ColumnDefinitions.Add(new ColumnDefinition() { Width = GridLength.Auto });
                rowDom.Children.Add(new TextBlock() { Text = "INSTRUMENT COCKPIT", Foreground = new SolidColorBrush(Color.FromRgb(100, 130, 230)), FontFamily = new FontFamily("Consolas"), FontSize = 12, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
                txtDominance = new TextBlock() { Text = "-", Foreground = Brushes.White, FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.Bold, Padding = new Thickness(10, 5, 10, 5), FontSize = 12 };
                Border bDom = new Border() { CornerRadius = new CornerRadius(4), Child = txtDominance, Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
                Grid.SetColumn(bDom, 1);
                rowDom.Children.Add(bDom);
                spJauges.Children.Add(rowDom);

                // --- GRILLE DES JAUGES CIRCULAIRES ---
                Grid gaugesGrid = new Grid() { Margin = new Thickness(0, 10, 0, 10) };
                gaugesGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                gaugesGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                gaugesGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                gaugesGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });

                // Jauge Δ (Delta)
                UIElement gDelta = CreateCircularGauge("Δ TAKERS", out arcDelta, out segDelta, out txtDeltaValue);
                Grid.SetColumn(gDelta, 0);
                gaugesGrid.Children.Add(gDelta);

                // Jauge λ (Lambda)
                UIElement gLambda = CreateCircularGauge("λ MAKERS", out arcLambda, out segLambda, out txtLambdaValue);
                Grid.SetColumn(gLambda, 1);
                gaugesGrid.Children.Add(gLambda);

                // Jauge F (Force)
                UIElement gForce = CreateCircularGauge("F BALANCE", out arcForce, out segForce, out txtForceValue);
                Grid.SetColumn(gForce, 2);
                gaugesGrid.Children.Add(gForce);

                // Jauge P (Pression)
                UIElement gPression = CreateCircularGauge("P PRESSION", out arcPression, out segPression, out txtPressionVal);
                Grid.SetColumn(gPression, 3);
                gaugesGrid.Children.Add(gPression);

                spJauges.Children.Add(gaugesGrid);

                // --- TACHYMÈTRE DE FLUX ---
                spJauges.Children.Add(CreateTachometer(out needleRotation, out txtFlowSpeed));

                sectionJauges.Child = spJauges;
                combinedPanel.Children.Add(sectionJauges);

                // ========== V3.0 - SECTION CUMULS ATAF ==========
                sectionCumuls = new Border() { Visibility = Visibility.Visible };
                StackPanel spCumuls = new StackPanel();

                // Séparateur visuel
                spCumuls.Children.Add(new TextBlock() 
                { 
                    Text = "━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━", 
                    Foreground = new SolidColorBrush(Color.FromRgb(60, 65, 75)), 
                    FontFamily = new FontFamily("Consolas"), 
                    FontSize = 10, 
                    Margin = new Thickness(0, 10, 0, 5),
                    TextAlignment = TextAlignment.Center
                });

                // Titre section Cumuls
                TextBlock txtCumulTitle = new TextBlock()
                {
                    Text = "📡 CUMULS ATAF - TENDANCE LONG TERME",
                    Foreground = Brushes.Cyan,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 5, 0, 10),
                    TextAlignment = TextAlignment.Center
                };
                spCumuls.Children.Add(txtCumulTitle);

                // Ligne Cumul Δ
                Grid rowCumulDelta = new Grid() { Margin = new Thickness(0, 3, 0, 3) };
                rowCumulDelta.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(80) });
                rowCumulDelta.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                rowCumulDelta.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(60) });
                rowCumulDelta.Children.Add(new TextBlock() { Text = "Σ TAKERS", Foreground = Brushes.Gray, FontFamily = new FontFamily("Consolas"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
                trackCumulDelta = new Grid() { Height = 6, Background = new SolidColorBrush(Color.FromRgb(40,45,55)), Margin = new Thickness(10,0,10,0) };
                colFillCumulDelta = new ColumnDefinition() { Width = new GridLength(0, GridUnitType.Star) };
                colSpaceCumulDelta = new ColumnDefinition() { Width = new GridLength(100, GridUnitType.Star) };
                trackCumulDelta.ColumnDefinitions.Add(colFillCumulDelta);
                trackCumulDelta.ColumnDefinitions.Add(colSpaceCumulDelta);
                fillCumulDelta = new Border() { CornerRadius = new CornerRadius(3) };
                Grid.SetColumn(fillCumulDelta, 0);
                trackCumulDelta.Children.Add(fillCumulDelta);
                Grid.SetColumn(trackCumulDelta, 1);
                rowCumulDelta.Children.Add(trackCumulDelta);
                txtCumulDeltaVal = new TextBlock() { Text = "0", FontFamily = new FontFamily("Consolas"), FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
                Grid.SetColumn(txtCumulDeltaVal, 2);
                rowCumulDelta.Children.Add(txtCumulDeltaVal);
                spCumuls.Children.Add(rowCumulDelta);

                // Ligne Cumul λ
                Grid rowCumulLambda = new Grid() { Margin = new Thickness(0, 3, 0, 3) };
                rowCumulLambda.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(80) });
                rowCumulLambda.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                rowCumulLambda.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(60) });
                rowCumulLambda.Children.Add(new TextBlock() { Text = "Σ MAKERS", Foreground = Brushes.Gray, FontFamily = new FontFamily("Consolas"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
                trackCumulLambda = new Grid() { Height = 6, Background = new SolidColorBrush(Color.FromRgb(40,45,55)), Margin = new Thickness(10,0,10,0) };
                colFillCumulLambda = new ColumnDefinition() { Width = new GridLength(0, GridUnitType.Star) };
                colSpaceCumulLambda = new ColumnDefinition() { Width = new GridLength(100, GridUnitType.Star) };
                trackCumulLambda.ColumnDefinitions.Add(colFillCumulLambda);
                trackCumulLambda.ColumnDefinitions.Add(colSpaceCumulLambda);
                fillCumulLambda = new Border() { CornerRadius = new CornerRadius(3) };
                Grid.SetColumn(fillCumulLambda, 0);
                trackCumulLambda.Children.Add(fillCumulLambda);
                Grid.SetColumn(trackCumulLambda, 1);
                rowCumulLambda.Children.Add(trackCumulLambda);
                txtCumulLambdaVal = new TextBlock() { Text = "0", FontFamily = new FontFamily("Consolas"), FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
                Grid.SetColumn(txtCumulLambdaVal, 2);
                rowCumulLambda.Children.Add(txtCumulLambdaVal);
                spCumuls.Children.Add(rowCumulLambda);

                // Ligne Cumul Force
                Grid rowCumulForce = new Grid() { Margin = new Thickness(0, 3, 0, 5) };
                rowCumulForce.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(80) });
                rowCumulForce.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                rowCumulForce.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(60) });
                rowCumulForce.Children.Add(new TextBlock() { Text = "Σ BALANCE", Foreground = Brushes.Gray, FontFamily = new FontFamily("Consolas"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
                trackCumulForce = new Grid() { Height = 6, Background = new SolidColorBrush(Color.FromRgb(40,45,55)), Margin = new Thickness(10,0,10,0) };
                colFillCumulForce = new ColumnDefinition() { Width = new GridLength(0, GridUnitType.Star) };
                colSpaceCumulForce = new ColumnDefinition() { Width = new GridLength(100, GridUnitType.Star) };
                trackCumulForce.ColumnDefinitions.Add(colFillCumulForce);
                trackCumulForce.ColumnDefinitions.Add(colSpaceCumulForce);
                fillCumulForce = new Border() { CornerRadius = new CornerRadius(3) };
                Grid.SetColumn(fillCumulForce, 0);
                trackCumulForce.Children.Add(fillCumulForce);
                Grid.SetColumn(trackCumulForce, 1);
                rowCumulForce.Children.Add(trackCumulForce);
                txtCumulForceVal = new TextBlock() { Text = "0", FontFamily = new FontFamily("Consolas"), FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
                Grid.SetColumn(txtCumulForceVal, 2);
                rowCumulForce.Children.Add(txtCumulForceVal);
                spCumuls.Children.Add(rowCumulForce);

                // Dernier reset
                txtCumulLastReset = new TextBlock()
                {
                    Text = "Reset: --:--:--",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 100, 110)),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 9,
                    Margin = new Thickness(0, 0, 0, 5)
                };
                spCumuls.Children.Add(txtCumulLastReset);

                // Bouton RESET CUMULS
                Button btnResetCumuls = new Button()
                {
                    Content = "🔄 RESET CUMULS",
                    Background = new SolidColorBrush(Color.FromRgb(50, 55, 65)),
                    Foreground = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(80, 85, 95)),
                    BorderThickness = new Thickness(1),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 5, 0, 15),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Cursor = Cursors.Hand
                };
                btnResetCumuls.Click += (s, e) =>
                {
                    if (OnResetCumulsRequested != null)
                        OnResetCumulsRequested.Invoke();
                };
                spCumuls.Children.Add(btnResetCumuls);

                sectionCumuls.Child = spCumuls;
                combinedPanel.Children.Add(sectionCumuls);
                // ========== FIN SECTION CUMULS ==========

                // [DASH-01] Wrapper sectionRegime (ML V3)
                sectionRegime = new Border() { Visibility = Visibility.Visible };
                StackPanel spRegime = new StackPanel();
                
                spRegime.Children.Add(new TextBlock() { Text = "🧠 RÉGIME DE MARCHÉ (ML V3)", Foreground = Brushes.Cyan, FontFamily = new FontFamily("Consolas"), FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 5, 0, 5), TextAlignment = TextAlignment.Center });
                
                txtRegimeName = new TextBlock() { Text = "Classification en cours...", Foreground = Brushes.White, FontFamily = new FontFamily("Consolas"), FontSize = 14, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
                spRegime.Children.Add(txtRegimeName);
                
                txtRegimeAdvice = new TextBlock() { Text = "Attente de données...", Foreground = Brushes.LightGray, FontFamily = new FontFamily("Consolas"), FontSize = 11, FontStyle = FontStyles.Italic, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5) };
                spRegime.Children.Add(txtRegimeAdvice);
                
                txtRegimeConfidence = new TextBlock() { Text = "Confiance : 0%", Foreground = Brushes.Gray, FontFamily = new FontFamily("Consolas"), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
                spRegime.Children.Add(txtRegimeConfidence);
                
                sectionRegime.Child = spRegime;
                combinedPanel.Children.Add(sectionRegime);

                // Fragilité
                txtFragility = new TextBlock() { Text = "", Foreground = Brushes.Orange, FontFamily = new FontFamily("Consolas"), FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0,5,0,5), TextWrapping = TextWrapping.Wrap };
                // [DASH-01] Wrapper sectionFragilite
                sectionFragilite = new Border() { Visibility = Visibility.Visible };
                sectionFragilite.Child = txtFragility;
                combinedPanel.Children.Add(sectionFragilite);

                // Lecture Text & Hide Button
                Grid rowLecture = new Grid() { Margin = new Thickness(0, 0, 0, 10) };
                rowLecture.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                rowLecture.ColumnDefinitions.Add(new ColumnDefinition() { Width = GridLength.Auto });
                
                txtLecture = new TextBlock() { Text = "Analyse en cours...", Foreground = Brushes.LightGray, FontFamily = new FontFamily("Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap, FontStyle = FontStyles.Italic, LineHeight = 20 };
                Grid.SetColumn(txtLecture, 0);
                rowLecture.Children.Add(txtLecture);
                
                Button btnHideLecture = new Button() { Content = "👁️", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.Gray, Cursor = Cursors.Hand, ToolTip = "Masquer/Afficher l'analyse", Padding = new Thickness(5, 0, 5, 0) };
                btnHideLecture.Click += (s, e) => { txtLecture.Visibility = txtLecture.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; };
                Grid.SetColumn(btnHideLecture, 1);
                rowLecture.Children.Add(btnHideLecture);

                // [DASH-01] Wrapper sectionLecture
                sectionLecture = new Border() { Visibility = Visibility.Visible };
                sectionLecture.Child = rowLecture;
                combinedPanel.Children.Add(sectionLecture);

                // ══════════════════════════════════════════════════════════
                // PANNEAU GEX — Gamma Exposure Sentiment
                // [DASH-01] Wrapper sectionGex
                // ══════════════════════════════════════════════════════════
                sectionGex = new Border() { Visibility = Visibility.Visible };
                StackPanel spGex = new StackPanel();

                TextBlock txtGexTitle = new TextBlock()
                {
                    Text        = "⚡ GEX — GAMMA EXPOSURE",
                    Foreground  = new SolidColorBrush(Color.FromRgb(180, 130, 255)),
                    FontFamily  = new FontFamily("Consolas"),
                    FontSize    = 11,
                    FontWeight  = FontWeights.Bold,
                    Margin      = new Thickness(0, 8, 0, 4),
                    TextAlignment = TextAlignment.Center
                };
                spGex.Children.Add(txtGexTitle);

                // Séparateur
                spGex.Children.Add(new Border()
                {
                    Height          = 1,
                    Background      = new SolidColorBrush(Color.FromRgb(60, 50, 90)),
                    Margin          = new Thickness(0, 0, 0, 6)
                });

                // Cadre principal du panneau GEX
                gexPanelBorder = new Border()
                {
                    Background      = Brushes.Black,
                    BorderBrush     = new SolidColorBrush(Color.FromRgb(100, 80, 160)),
                    BorderThickness = new Thickness(1.5),
                    CornerRadius    = new CornerRadius(8),
                    Padding         = new Thickness(10, 8, 10, 8),
                    Margin          = new Thickness(0, 0, 0, 6),
                    Effect          = new System.Windows.Media.Effects.DropShadowEffect() { Color = Colors.BlueViolet, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.4 }
                };

                StackPanel gexInner = new StackPanel() { Orientation = Orientation.Vertical };

                // Ligne 1 : Valeur GEX + Régime
                Grid gexRow1 = new Grid();
                gexRow1.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                gexRow1.ColumnDefinitions.Add(new ColumnDefinition() { Width = GridLength.Auto });

                txtGexValue = new TextBlock()
                {
                    Text       = "GEX : --",
                    FontFamily = new FontFamily("Consolas"),
                    FontSize   = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.Gray
                };
                Grid.SetColumn(txtGexValue, 0);
                gexRow1.Children.Add(txtGexValue);

                txtGexRegime = new TextBlock()
                {
                    Text            = "⏳ EN ATTENTE",
                    FontFamily      = new FontFamily("Consolas"),
                    FontSize        = 11,
                    FontWeight      = FontWeights.Bold,
                    Foreground      = Brushes.Gray,
                    TextAlignment   = TextAlignment.Right
                };
                Grid.SetColumn(txtGexRegime, 1);
                gexRow1.Children.Add(txtGexRegime);

                gexInner.Children.Add(gexRow1);

// ═══════════════════════════════════════════════════════════════════
// BARRES SUPERPOSÉES CALLS (VERT) / PUTS (ROUGE)
// ═══════════════════════════════════════════════════════════════════

// --- Barre CALLS (VERT) ---
Grid callsBarGrid = new Grid() { Margin = new Thickness(0, 2, 0, 2), Height = 8 };
callsBarGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) });
callsBarGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) });

Border callsBg = new Border()
{
    Background   = new SolidColorBrush(Color.FromRgb(30, 35, 30)), // fond vert très foncé
    CornerRadius = new CornerRadius(4)
};
Grid.SetColumnSpan(callsBg, 2);
callsBarGrid.Children.Add(callsBg);

// Colonnes pour Calls
gexCallsColFill  = new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) };
gexCallsColSpace = new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) };
Grid callsFillGrid = new Grid();
callsFillGrid.ColumnDefinitions.Add(gexCallsColFill);
callsFillGrid.ColumnDefinitions.Add(gexCallsColSpace);
gexCallsBarFill = new Border()
{
    Background   = new SolidColorBrush(Color.FromRgb(0, 180, 100)), // VERT
    CornerRadius = new CornerRadius(4)
};
Grid.SetColumn(gexCallsBarFill, 0);
callsFillGrid.Children.Add(gexCallsBarFill);
Grid.SetColumnSpan(callsFillGrid, 2);
callsBarGrid.Children.Add(callsFillGrid);

// --- Barre PUTS (ROUGE) ---
Grid putsBarGrid = new Grid() { Margin = new Thickness(0, 2, 0, 2), Height = 8 };
putsBarGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) });
putsBarGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) });

Border putsBg = new Border()
{
    Background   = new SolidColorBrush(Color.FromRgb(35, 25, 25)), // fond rouge très foncé
    CornerRadius = new CornerRadius(4)
};
Grid.SetColumnSpan(putsBg, 2);
putsBarGrid.Children.Add(putsBg);

// Colonnes pour Puts
gexPutsColFill  = new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) };
gexPutsColSpace = new ColumnDefinition() { Width = new GridLength(50, GridUnitType.Star) };
Grid putsFillGrid = new Grid();
putsFillGrid.ColumnDefinitions.Add(gexPutsColFill);
putsFillGrid.ColumnDefinitions.Add(gexPutsColSpace);
gexPutsBarFill = new Border()
{
    Background   = new SolidColorBrush(Color.FromRgb(220, 60, 60)), // ROUGE
    CornerRadius = new CornerRadius(4)
};
Grid.SetColumn(gexPutsBarFill, 0);
putsFillGrid.Children.Add(gexPutsBarFill);
Grid.SetColumnSpan(putsFillGrid, 2);
putsBarGrid.Children.Add(putsFillGrid);

// Ajout au panneau GEX
gexInner.Children.Add(callsBarGrid);
gexInner.Children.Add(putsBarGrid);

                // Ligne comportement marché
                txtGexBehavior = new TextBlock()
                {
                    Text        = "Comportement : en attente de données CBOE...",
                    FontFamily  = new FontFamily("Consolas"),
                    FontSize    = 10,
                    Foreground  = new SolidColorBrush(Color.FromRgb(160, 150, 190)),
                    TextWrapping = TextWrapping.Wrap,
                    Margin      = new Thickness(0, 2, 0, 2)
                };
                gexInner.Children.Add(txtGexBehavior);

                // Ligne signal croisé OF × GEX
                txtGexSignal = new TextBlock()
                {
                    Text        = "Signal OF×GEX : --",
                    FontFamily  = new FontFamily("Consolas"),
                    FontSize    = 11,
                    FontWeight  = FontWeights.Bold,
                    Foreground  = Brushes.Cyan,
                    TextWrapping = TextWrapping.Wrap,
                    Margin      = new Thickness(0, 4, 0, 2)
                };
                gexInner.Children.Add(txtGexSignal);

                // GEX Avancé — niveaux CW/PW/ZG/LG/CB/VT
                txtGexCW  = CreateGexLevelTextBlock("CW:--");  gexInner.Children.Add(txtGexCW);
                txtGexPW  = CreateGexLevelTextBlock("PW:--");  gexInner.Children.Add(txtGexPW);
                txtGexZG  = CreateGexLevelTextBlock("ZG:--");  gexInner.Children.Add(txtGexZG);
                txtGexLG  = CreateGexLevelTextBlock("LG:--");  gexInner.Children.Add(txtGexLG);
                txtGexCB  = CreateGexLevelTextBlock("CB:--");  gexInner.Children.Add(txtGexCB);
                txtGexVTC = CreateGexLevelTextBlock("VT-C:--"); gexInner.Children.Add(txtGexVTC);
                txtGexVTP = CreateGexLevelTextBlock("VT-P:--"); gexInner.Children.Add(txtGexVTP);

                // Dernière mise à jour
                txtGexLastUpdate = new TextBlock()
                {
                    Text        = "Mise à jour : --",
                    FontFamily  = new FontFamily("Consolas"),
                    FontSize    = 9,
                    Foreground  = new SolidColorBrush(Color.FromRgb(80, 75, 100)),
                    Margin      = new Thickness(0, 4, 0, 0)
                };
                gexInner.Children.Add(txtGexLastUpdate);

                // [FIX-02] Alerte Flip GEX
                txtGexFlip = new TextBlock()
                {
                    Text        = "",
                    FontFamily  = new FontFamily("Consolas"),
                    FontSize    = 11,
                    FontWeight  = FontWeights.Bold,
                    Foreground  = new SolidColorBrush(Color.FromRgb(255, 200, 0)),
                    TextWrapping = TextWrapping.Wrap,
                    Margin      = new Thickness(0, 4, 0, 0),
                    Visibility  = Visibility.Collapsed
                };
                gexInner.Children.Add(txtGexFlip);
// Note délai 15 minutes
txtGexDelayNote = new TextBlock()
{
    Text        = "⏱️ Données CBOE gratuites - Délai de 15 minutes",
    FontFamily  = new FontFamily("Consolas"),
    FontSize    = 8,
    Foreground  = new SolidColorBrush(Color.FromRgb(100, 100, 120)),
    Margin      = new Thickness(0, 2, 0, 0),
    FontStyle   = FontStyles.Italic
};
gexInner.Children.Add(txtGexDelayNote);
                gexPanelBorder.Child = gexInner;
                spGex.Children.Add(gexPanelBorder);
                sectionGex.Child = spGex;
                combinedPanel.Children.Add(sectionGex);
                // ══════════════════════════════════════════════════════════

                Border cardCombined = CreateCard(combinedPanel);
                bottomGrid.Children.Add(cardCombined);
                Grid.SetRow(bottomGrid, 0);
                contentGrid.Children.Add(bottomGrid);
                Grid.SetRow(contentGrid, 1);
                mainGrid.Children.Add(contentGrid);

                GridSplitter splitter = new GridSplitter() { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromRgb(42, 46, 57)), Cursor = Cursors.SizeNS, Margin = new Thickness(0, 2, 0, 2) };
                Grid.SetRow(splitter, 2);
                mainGrid.Children.Add(splitter);

                // Logs Panel — [DASH-01] Wrapper sectionLogs
                lstLogs = new ListView() { Background = Brushes.Black, Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), BorderBrush = new SolidColorBrush(Color.FromRgb(42, 46, 57)), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0), FontFamily = new FontFamily("Consolas"), FontSize = 13, ItemsSource = logEntries };
                ScrollViewer.SetVerticalScrollBarVisibility(lstLogs, ScrollBarVisibility.Auto);
                GridView gridView = new GridView();
                gridView.Columns.Add(CreateColoredColumn("Time", "Time", 80));
                gridView.Columns.Add(CreateColoredColumn("Symbol", "Symbol", 80));
                gridView.Columns.Add(CreateColoredColumn("Conviction", "Conviction", 80));
                gridView.Columns.Add(CreateColoredColumn("Message", "Message", 400));
                lstLogs.View = gridView;
                sectionLogs = new Border() { Visibility = Visibility.Visible };
                sectionLogs.Child = lstLogs;
                Grid.SetRow(sectionLogs, 3);
                mainGrid.Children.Add(sectionLogs);
				ApplySectionVisibility();
            Content = mainGrid;
        }

            public void UpdateSectionsVisibility(bool scenario, bool gauges, bool cumuls, bool regime, bool fragility, bool lecture, bool gex, bool logs)
            {
                ShowScenario  = scenario;
                ShowGauges    = gauges;
                ShowCumuls    = cumuls;
                ShowRegime    = regime;
                ShowFragility = fragility;
                ShowLecture   = lecture;
                ShowGex       = gex;
                ShowLogs      = logs;

                Dispatcher.InvokeAsync(() => {
                    ApplySectionVisibility();
                });
            }

            // ═══════════════════════════════════════════════════════════════════
            // [ÉTAPE 6] Applique la visibilité de chaque section selon les paramètres
            // ═══════════════════════════════════════════════════════════════════
            public void ApplySectionVisibility()
        {
            if (sectionScenario  != null) sectionScenario.Visibility  = ShowScenario  ? Visibility.Visible : Visibility.Collapsed;
            if (sectionJauges    != null) sectionJauges.Visibility    = ShowGauges    ? Visibility.Visible : Visibility.Collapsed;
            if (sectionRegime    != null) sectionRegime.Visibility    = ShowRegime    ? Visibility.Visible : Visibility.Collapsed;
            if (sectionCumuls    != null) sectionCumuls.Visibility    = ShowCumuls    ? Visibility.Visible : Visibility.Collapsed;
            if (sectionFragilite != null) sectionFragilite.Visibility = ShowFragility ? Visibility.Visible : Visibility.Collapsed;
            if (sectionLecture   != null) sectionLecture.Visibility   = ShowLecture   ? Visibility.Visible : Visibility.Collapsed;
            if (sectionGex       != null) sectionGex.Visibility       = ShowGex       ? Visibility.Visible : Visibility.Collapsed;
            if (sectionLogs      != null) sectionLogs.Visibility      = ShowLogs      ? Visibility.Visible : Visibility.Collapsed;
        }
        // ═══════════════════════════════════════════════════════════════════

        private GridViewColumn CreateColoredColumn(string header, string displayMember, int width)
        {
            // ... code existant ...
                GridViewColumn col = new GridViewColumn() { Header = header, Width = width };
                DataTemplate template = new DataTemplate();
                FrameworkElementFactory factory = new FrameworkElementFactory(typeof(TextBlock));
                factory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(displayMember));
                factory.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("TextColor"));
                template.VisualTree = factory;
                col.CellTemplate = template;
                return col;
            }

            private Border CreateCard(UIElement content)
            {
                return new Border() 
                { 
                    Background = Brushes.Black, 
                    BorderBrush = new SolidColorBrush(Color.FromRgb(40, 130, 180)), 
                    BorderThickness = new Thickness(1.5), 
                    CornerRadius = new CornerRadius(10), 
                    Padding = new Thickness(10), 
                    Margin = new Thickness(4), 
                    Child = content,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect() { Color = Colors.Black, BlurRadius = 15, ShadowDepth = 1, Opacity = 0.6 }
                };
            }

            public void AddLog(string time, string symbol, string conviction, string message, Brush textColor)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    logEntries.Insert(0, new LogEntry { Time = time, Symbol = symbol, Conviction = conviction, Message = message, TextColor = textColor });
                    if (logEntries.Count > 200) logEntries.RemoveAt(logEntries.Count - 1);
                });
            }

            // --- HELPERS CYBER-PRECISION ---
            private UIElement CreateCircularGauge(string label, out System.Windows.Shapes.Path arc, out ArcSegment segment, out TextBlock txtVal)
            {
                StackPanel sp = new StackPanel() { Margin = new Thickness(2) };
                TextBlock txtTitle = new TextBlock() { Text = label, Foreground = Brushes.Gray, FontFamily = new FontFamily("Consolas"), FontSize = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) };
                
                Grid container = new Grid() { Width = 60, Height = 60 };
                
                // Fond de l'arc
                System.Windows.Shapes.Path bgPath = new System.Windows.Shapes.Path() { Stroke = new SolidColorBrush(Color.FromRgb(40, 45, 55)), StrokeThickness = 4 };
                PathGeometry bgGeom = new PathGeometry();
                PathFigure bgFig = new PathFigure() { StartPoint = new Point(10, 50), IsClosed = false };
                bgFig.Segments.Add(new ArcSegment() { Point = new Point(50, 50), Size = new Size(20, 20), SweepDirection = SweepDirection.Clockwise });
                bgGeom.Figures.Add(bgFig);
                bgPath.Data = bgGeom;
                container.Children.Add(bgPath);

                // Arc actif
                arc = new System.Windows.Shapes.Path() { StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                arc.Effect = new System.Windows.Media.Effects.DropShadowEffect() { Color = Colors.Cyan, BlurRadius = 6, ShadowDepth = 0, Opacity = 0.7 };
                
                PathGeometry actGeom = new PathGeometry();
                segment = new ArcSegment() { Size = new Size(20, 20), SweepDirection = SweepDirection.Clockwise };
                PathFigure actFig = new PathFigure() { StartPoint = new Point(10, 50), IsClosed = false };
                actFig.Segments.Add(segment);
                actGeom.Figures.Add(actFig);
                arc.Data = actGeom;
                container.Children.Add(arc);

                txtVal = new TextBlock() { Text = "0", Foreground = Brushes.White, FontFamily = new FontFamily("Consolas"), FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                container.Children.Add(txtVal);

                sp.Children.Add(txtTitle);
                sp.Children.Add(container);
                return sp;
            }

            private UIElement CreateTachometer(out RotateTransform needleRot, out TextBlock txtSpeed)
            {
                Border b = new Border() { Background = Brushes.Black, BorderBrush = new SolidColorBrush(Color.FromRgb(42, 46, 57)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(6), Margin = new Thickness(0, 6, 0, 4) };
                Grid g = new Grid() { Height = 70 };
                g.RowDefinitions.Add(new RowDefinition() { Height = new GridLength(1, GridUnitType.Star) });
                g.RowDefinitions.Add(new RowDefinition() { Height = GridLength.Auto });

                Canvas c = new Canvas() { Width = 140, Height = 55, HorizontalAlignment = HorizontalAlignment.Center };
                
                // Track arc du tachymètre
                System.Windows.Shapes.Path track = new System.Windows.Shapes.Path() { StrokeThickness = 3 };
                LinearGradientBrush lgb = new LinearGradientBrush();
                lgb.GradientStops.Add(new GradientStop(Colors.Cyan, 0));
                lgb.GradientStops.Add(new GradientStop(Colors.Yellow, 0.5));
                lgb.GradientStops.Add(new GradientStop(Colors.Red, 1));
                track.Stroke = lgb;
                
                PathGeometry tg = new PathGeometry();
                PathFigure tf = new PathFigure() { StartPoint = new Point(10, 50), IsClosed = false };
                tf.Segments.Add(new ArcSegment() { Point = new Point(130, 50), Size = new Size(60, 60), SweepDirection = SweepDirection.Clockwise, IsLargeArc = false });
                tg.Figures.Add(tf);
                track.Data = tg;
                c.Children.Add(track);

                // Aiguille
                System.Windows.Shapes.Line needle = new System.Windows.Shapes.Line() { X1 = 70, Y1 = 50, X2 = 70, Y2 = 10, Stroke = Brushes.OrangeRed, StrokeThickness = 2, StrokeEndLineCap = PenLineCap.Triangle };
                needleRot = new RotateTransform() { Angle = -70, CenterX = 70, CenterY = 50 };
                needle.RenderTransform = needleRot;
                c.Children.Add(needle);

                Grid.SetRow(c, 0);
                g.Children.Add(c);

                txtSpeed = new TextBlock() { Text = "FLUX: 0.0 ticks/s", Foreground = Brushes.Cyan, FontFamily = new FontFamily("Consolas"), FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
                Grid.SetRow(txtSpeed, 1);
                g.Children.Add(txtSpeed);

                b.Child = g;
                return b;
            }

            public void UpdateMetrics(double deltaPct, double lambdaPct, double forcePct, double pressionPct, double deltaVal, double lambdaVal, double forceVal, double pressionVal, double flowSpeed)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    // Update Arcs
                    UpdateArc(segDelta, arcDelta, deltaPct, deltaVal);
                    UpdateArc(segLambda, arcLambda, lambdaPct, lambdaVal);
                    UpdateArc(segForce, arcForce, forcePct, forceVal);
                    UpdateArc(segPression, arcPression, pressionPct, pressionVal, true);

                    // Update Texts
                    txtDeltaValue.Text = deltaVal.ToString("N0");
                    txtLambdaValue.Text = lambdaVal.ToString("N0");
                    txtForceValue.Text = forceVal.ToString("N0");
                    txtPressionVal.Text = pressionVal.ToString("F0") + "%";

                    // Update Tachometer
                    double angle = -70 + (Math.Min(100, flowSpeed * 10) * 1.4); // Mapping speed to angle
                    needleRotation.Angle = angle;
                    txtFlowSpeed.Text = string.Format("FLUX: {0:F1} ticks/s", flowSpeed);
                    txtFlowSpeed.Foreground = flowSpeed > 5 ? Brushes.OrangeRed : (flowSpeed > 2 ? Brushes.Yellow : Brushes.Cyan);
                });
            }

            private void UpdateArc(ArcSegment seg, System.Windows.Shapes.Path path, double pct, double val, bool isPression = false)
            {
                // CX=30, CY=50, R=20 pour gauges compactes
                double a = 180 - (Math.Min(100, Math.Max(0, pct)) * 1.8);
                double r = 20;
                double cx = 30;
                double cy = 50;
                double radA = a * Math.PI / 180.0;
                seg.Point = new Point(cx + r * Math.Cos(radA), cy - r * Math.Sin(radA));
                
                if (isPression)
                {
                    path.Stroke = pct > 80 ? Brushes.Red : (pct > 50 ? Brushes.Yellow : Brushes.Orange);
                    if (path.Effect is System.Windows.Media.Effects.DropShadowEffect ds) ds.Color = ((SolidColorBrush)path.Stroke).Color;
                }
                else
                {
                    path.Stroke = val > 0 ? Brushes.LimeGreen : (val < 0 ? Brushes.Red : Brushes.Gray);
                    if (path.Effect is System.Windows.Media.Effects.DropShadowEffect ds) ds.Color = ((SolidColorBrush)path.Stroke).Color;
                }
            }

            public void UpdateData(string dominance, Brush domColor, string lectureText, Brush lectureColor, string fragilityText = "", string violentReversalText = "")
            {
                Dispatcher.InvokeAsync(() => 
                {
                    txtTitleLecture.Foreground = lectureColor;
                    txtDominance.Text = dominance;
                    txtDominance.Foreground = domColor;
                    txtLecture.Text = string.IsNullOrEmpty(lectureText) ? "Analyse en cours..." : lectureText;
                    txtLecture.Foreground = lectureColor;
                    txtFragility.Text = fragilityText;
                    txtFragility.Visibility = string.IsNullOrEmpty(fragilityText) ? Visibility.Collapsed : Visibility.Visible;
                    txtViolentReversal.Text = violentReversalText;
                    txtViolentReversal.Visibility = string.IsNullOrEmpty(violentReversalText) ? Visibility.Collapsed : Visibility.Visible;
                });
            }

            // V3.0 - Mise à jour des cumuls ATAF
            public void UpdateCumuls(double cumulDelta, double cumulLambda, double cumulForce, DateTime lastReset)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    double maxAbs = Math.Max(Math.Max(Math.Abs(cumulDelta), Math.Abs(cumulLambda)), Math.Abs(cumulForce));
                    if (maxAbs == 0) maxAbs = 1;

                    double deltaNorm = (Math.Abs(cumulDelta) / maxAbs) * 100;
                    colFillCumulDelta.Width = new GridLength(deltaNorm, GridUnitType.Star);
                    colSpaceCumulDelta.Width = new GridLength(Math.Max(0, 100 - deltaNorm), GridUnitType.Star);
                    Brush deltaColor = cumulDelta > 0 ? Brushes.LimeGreen : (cumulDelta < 0 ? Brushes.Red : Brushes.Gray);
                    txtCumulDeltaVal.Text = cumulDelta.ToString("N0");
                    txtCumulDeltaVal.Foreground = deltaColor;
                    fillCumulDelta.Background = deltaColor;
                    
                    double lambdaNorm = (Math.Abs(cumulLambda) / maxAbs) * 100;
                    colFillCumulLambda.Width = new GridLength(lambdaNorm, GridUnitType.Star);
                    colSpaceCumulLambda.Width = new GridLength(Math.Max(0, 100 - lambdaNorm), GridUnitType.Star);
                    Brush lambdaColor = cumulLambda > 0 ? Brushes.LimeGreen : (cumulLambda < 0 ? Brushes.Red : Brushes.Gray);
                    txtCumulLambdaVal.Text = cumulLambda.ToString("N0");
                    txtCumulLambdaVal.Foreground = lambdaColor;
                    fillCumulLambda.Background = lambdaColor;
                    
                    double forceNorm = (Math.Abs(cumulForce) / maxAbs) * 100;
                    colFillCumulForce.Width = new GridLength(forceNorm, GridUnitType.Star);
                    colSpaceCumulForce.Width = new GridLength(Math.Max(0, 100 - forceNorm), GridUnitType.Star);
                    Brush forceColor = cumulForce > 0 ? Brushes.LimeGreen : (cumulForce < 0 ? Brushes.Red : Brushes.Gray);
                    txtCumulForceVal.Text = cumulForce.ToString("N0");
                    txtCumulForceVal.Foreground = forceColor;
                    fillCumulForce.Background = forceColor;
                    
                    txtCumulLastReset.Text = string.Format("Reset: {0:HH:mm:ss}", lastReset);
                });
            }

            // JIGSAW - Mise à jour du scénario Order Flow avec cumuls
            public void UpdateScenario(string description, string advice, OrderFlowScenario scenario, double cumulDelta, double cumulLambda, double cumulForce)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    string icon = GetScenarioIcon(scenario);
                    string name = GetScenarioName(scenario);
                    scenarioTitle.Text = string.Format("{0} {1}", icon, name);
                    scenarioDescriptionText.Text = description;
                    scenarioAdviceText.Text = string.Format("💡 {0}", advice);
                    
                    // Ajout des cumuls dans l'affichage
                    scenarioDescriptionText.Text += string.Format("\n\n📈 CUMULS ATAF (Long terme) : ΣΔ:{0:N0} | Σλ:{1:N0} | ΣF:{2:N0}", cumulDelta, cumulLambda, cumulForce);
                    
                    Brush color = GetScenarioColor(scenario);
                    scenarioBorder.BorderBrush = new SolidColorBrush(((SolidColorBrush)color).Color);
                scenarioBorder.Background = Brushes.Black;
                    
                    if (scenario == OrderFlowScenario.FakeBreakout || scenario == OrderFlowScenario.AbsorptionTrap || scenario == OrderFlowScenario.StopHunt)
                        scenarioAdviceText.Foreground = Brushes.OrangeRed;
                    else if (scenario == OrderFlowScenario.CleanTrendBull || scenario == OrderFlowScenario.CleanTrendBear || scenario == OrderFlowScenario.MomentumContinuation)
                        scenarioAdviceText.Foreground = Brushes.LimeGreen;
                    else if (scenario == OrderFlowScenario.AbsorptionFlip || scenario == OrderFlowScenario.AbsorptionExhaustion)
                        scenarioAdviceText.Foreground = Brushes.MediumOrchid;
                    else
                        scenarioAdviceText.Foreground = Brushes.Cyan;
                });
            }

            public void UpdateRegime(MarketRegime regime, string advice, double confidence)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    if (txtRegimeName == null) return;
                    txtRegimeName.Text = regime.ToString().ToUpper();
                    txtRegimeAdvice.Text = advice;
                    txtRegimeConfidence.Text = string.Format("Confiance : {0:P0}", confidence);
                    
                    switch (regime)
                    {
                        case MarketRegime.TrendUp: txtRegimeName.Foreground = Brushes.LimeGreen; break;
                        case MarketRegime.TrendDown: txtRegimeName.Foreground = Brushes.Red; break;
                        case MarketRegime.MeanReverting: txtRegimeName.Foreground = Brushes.Cyan; break;
                        case MarketRegime.VolatileOpen: txtRegimeName.Foreground = Brushes.Orange; break;
                        case MarketRegime.Choppy: txtRegimeName.Foreground = Brushes.Gray; break;
                        default: txtRegimeName.Foreground = Brushes.White; break;
                    }
                });
            }

            public void UpdateTitle(string instrumentName)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    txtTitleLecture.Text = string.Format("📖 PULSE_OF V3.2 - JIGSAW ENTERPRISE - {0}", instrumentName);
                    Title = string.Format("Pulse_OF V3.2 - JIGSAW ENTERPRISE - {0}", instrumentName);
                });
            }

            // ── GEX Update ────────────────────────────────────────────────
            /// <summary>
            /// Met à jour le panneau GEX dans le dashboard.
            /// isFlip : true si le régime vient de changer (Flip GEX détecté).
            /// </summary>
            public void UpdateGex(double callPct, double putPct, double deltaValue,
                                  string symbol, DateTime lastUpdate, bool isFlip = false,
                                  double callWall   = 0, double putWall    = 0, double zeroGamma  = 0,
                                  double largeGamma = 0, double callBridge = 0,
                                  double vtCall     = 0, double vtPut      = 0, double vtRatio    = 1.0,
                                  double currentPrice = 0)
            {
                Dispatcher.InvokeAsync(() =>
                {
                    // [FIX-04] Guard null sur les contrôles UI
                    if (txtGexValue == null || gexPanelBorder == null) return;

                    double gexRaw    = callPct - putPct;
                    bool   isLongGamma  = gexRaw >= 0;
                    string regimeIcon   = isLongGamma ? "🟢" : "🔴";
                    string regimeLabel  = isLongGamma ? "LONG GAMMA" : "SHORT GAMMA";

                    // ── Valeur & Régime ────────────────────────────────────
                    txtGexValue.Text = string.Format(
                        "GEX ({0}) : Calls {1:F1}%  /  Puts {2:F1}%", symbol, callPct, putPct);
                    txtGexValue.Foreground = isLongGamma
                        ? new SolidColorBrush(Color.FromRgb(0, 210, 120))
                        : new SolidColorBrush(Color.FromRgb(220, 60, 60));

                    txtGexRegime.Text = string.Format("{0} {1}", regimeIcon, regimeLabel);
                    txtGexRegime.Foreground = txtGexValue.Foreground;

// ═══════════════════════════════════════════════════════════════════
// MISE À JOUR DES DEUX BARRES SUPERPOSÉES
// ═══════════════════════════════════════════════════════════════════

// Barre CALLS (VERT) - remplissage selon callPct
double callNorm = Math.Max(0, Math.Min(100, callPct));
if (gexCallsColFill != null && gexCallsColSpace != null)
{
    gexCallsColFill.Width  = new GridLength(callNorm, GridUnitType.Star);
    gexCallsColSpace.Width = new GridLength(Math.Max(0, 100 - callNorm), GridUnitType.Star);
}
if (gexCallsBarFill != null)
    gexCallsBarFill.Background = new SolidColorBrush(Color.FromRgb(0, 180, 100)); // VERT

// Barre PUTS (ROUGE) - remplissage selon putPct
double putNorm = Math.Max(0, Math.Min(100, putPct));
if (gexPutsColFill != null && gexPutsColSpace != null)
{
    gexPutsColFill.Width  = new GridLength(putNorm, GridUnitType.Star);
    gexPutsColSpace.Width = new GridLength(Math.Max(0, 100 - putNorm), GridUnitType.Star);
}
if (gexPutsBarFill != null)
    gexPutsBarFill.Background = new SolidColorBrush(Color.FromRgb(220, 60, 60)); // ROUGE

                    // ── Comportement marché ────────────────────────────────
                    string behavior = isLongGamma
                        ? "Amortisseur : rebonds sur supports, blocages sur résistances. Volatilité contenue → Scalping / Range."
                        : "Amplificateur : glissements sans liquidité, spirales de vol. Stops serrés fragiles → Suivi de tendance.";
                    txtGexBehavior.Text       = behavior;
                    txtGexBehavior.Foreground = isLongGamma
                        ? new SolidColorBrush(Color.FromRgb(100, 200, 140))
                        : new SolidColorBrush(Color.FromRgb(220, 120, 100));

                    // ── [FIX-01] Signal croisé OF×GEX avec seuil Delta neutre ──
                    string crossSignal;
                    Brush  crossColor;

                    bool deltaNeutre   = Math.Abs(deltaValue) < 50; // [FIX-01] seuil ±50
                    bool deltaPositif  = !deltaNeutre && deltaValue > 0;
                    bool deltaNegatif  = !deltaNeutre && deltaValue < 0;
                    bool deltaDivergent  = (deltaPositif || deltaNegatif) && !isLongGamma;
                    bool deltaConvergent = (deltaPositif || deltaNegatif) && isLongGamma;

                    if (deltaNeutre)
                    {
                        // [FIX-01] Delta neutre : seuil de tolérance réaliste
                        crossSignal = string.Format(
                            "Signal OF×GEX : Delta neutre (|Δ|<50) — Attendre un déséquilibre clair");
                        crossColor = Brushes.Gray;
                    }
                    else if (deltaDivergent)
                    {
                        crossSignal = string.Format(
                            "🎯 SIGNAL FORT : Delta {0} + GEX Négatif → Entrée directionnelle ({1})",
                            deltaPositif ? "haussier" : "baissier",
                            deltaPositif ? "LONG" : "SHORT");
                        crossColor = new SolidColorBrush(Color.FromRgb(255, 165, 0));
                    }
                    else if (deltaConvergent)
                    {
                        crossSignal = string.Format(
                            "🔄 FIN DE MOUVEMENT : Delta {0} + GEX Positif → Retour à la moyenne probable",
                            deltaPositif ? "haussier" : "baissier");
                        crossColor = new SolidColorBrush(Color.FromRgb(100, 180, 255));
                    }
                    else
                    {
                        crossSignal = string.Format(
                            "Signal OF×GEX : Delta {0} aligné avec {1}",
                            deltaPositif ? "haussier" : "baissier", regimeLabel);
                        crossColor = isLongGamma
                            ? new SolidColorBrush(Color.FromRgb(0, 210, 120))
                            : new SolidColorBrush(Color.FromRgb(220, 60, 60));
                    }

                    txtGexSignal.Text       = crossSignal;
                    txtGexSignal.Foreground = crossColor;

                    // ── [FIX-02] Alerte Flip GEX ──────────────────────────
                    if (txtGexFlip != null)
                    {
                        if (isFlip)
                        {
                            string newRegime = isLongGamma ? "LONG GAMMA 🟢" : "SHORT GAMMA 🔴";
                            txtGexFlip.Text = string.Format(
                                "⚡ FLIP GEX DÉTECTÉ → {0}\n" +
                                "Attention : changement de régime instantané.\n" +
                                "Vérifier les strikes massifs — Flash Move possible.",
                                newRegime);
                            txtGexFlip.Foreground = isLongGamma
                                ? new SolidColorBrush(Color.FromRgb(0, 230, 130))
                                : new SolidColorBrush(Color.FromRgb(255, 80, 80));
                            txtGexFlip.Visibility = Visibility.Visible;
                        }
                        else
                        {
                            // Effacer l'alerte Flip après 5 mises à jour
                            // (elle reste visible le temps que l'utilisateur la lise)
                            // On la masque seulement si plus de 5 min se sont écoulées
                            if ((DateTime.Now - lastUpdate).TotalMinutes > 5)
                                txtGexFlip.Visibility = Visibility.Collapsed;
                        }
                    }

                    // ── Bordure panneau selon régime ───────────────────────
                    gexPanelBorder.BorderBrush = isFlip
                        ? new SolidColorBrush(Color.FromRgb(255, 200, 0)) // jaune vif sur flip
                        : (isLongGamma
                            ? new SolidColorBrush(Color.FromRgb(0, 150, 80))
                            : new SolidColorBrush(Color.FromRgb(180, 40, 40)));
                    gexPanelBorder.Background = isLongGamma
                        ? new SolidColorBrush(Color.FromArgb(30, 0, 180, 100))
                        : new SolidColorBrush(Color.FromArgb(30, 200, 40, 40));

                    // ── Horodatage ─────────────────────────────────────────
txtGexLastUpdate.Text = string.Format(
    "Mis à jour : {0:HH:mm:ss} ({1}) - Délai 15 min{2}",
    lastUpdate, symbol, isFlip ? "  ⚡ FLIP" : "");

                    // ── Niveaux GEX avec interprétation ────────────────────
                    UpdateGexLevelsPanel(callWall, putWall, zeroGamma, largeGamma, callBridge, vtCall, vtPut, vtRatio, currentPrice);
                });
            }

            private void UpdateGexLevelsPanel(double cw, double pw, double zg, double lg, double cb, double vtc, double vtp, double vtr, double price)
            {
                if (txtGexCW == null) return;

                txtGexCW.Text  = string.Format("🟢 CW: {0:F0} {1}", cw, GetLevelInterpretation(cw, "CW", price));
                txtGexPW.Text  = string.Format("🔴 PW: {0:F0} {1}", pw, GetLevelInterpretation(pw, "PW", price));
                txtGexZG.Text  = string.Format("🟡 ZG: {0:F0} {1}", zg, GetLevelInterpretation(zg, "ZG", price));
                txtGexLG.Text  = string.Format("🟣 LG: {0:F0}", lg);
                txtGexCB.Text  = string.Format("🔵 CB: {0:F0}", cb);
                
                string vtDir = vtr > 1.5 ? " ▲ CALLS" : vtr < 0.67 ? " ▼ PUTS" : " ≈ EQ";
                txtGexVTC.Text = string.Format("🟢 VT-C: {0:F0}", vtc);
                txtGexVTP.Text = string.Format("🔴 VT-P: {0:F0} (Ratio:{1:F2}{2})", vtp, vtr, vtDir);
            }

            private string GetLevelInterpretation(double level, string levelName, double currentPrice)
            {
                if (level <= 0 || currentPrice <= 0) return "";
                
                if (levelName == "ZG")
                {
                    double diffPct = Math.Abs(currentPrice - level) / level;
                    if (diffPct < 0.0005) return "→ Zone Neutre (indécision)";
                    return currentPrice > level 
                        ? "→ Long Gamma (amortisseur → Range/Scalping)" 
                        : "→ Short Gamma (amplificateur → Tendances franches)";
                }
                
                if (levelName == "CW")
                {
                    double diffPct = Math.Abs(currentPrice - level) / level;
                    if (diffPct <= 0.01) return "→ Attention : Résistance CW imminente";
                }
                
                if (levelName == "PW")
                {
                    double diffPct = Math.Abs(currentPrice - level) / level;
                    if (diffPct <= 0.01) return "→ Attention : Support PW testé";
                }
                
                return "";
            }

            private TextBlock CreateGexLevelTextBlock(string text)
            {
                return new TextBlock()
                {
                    Text         = text,
                    FontFamily   = new FontFamily("Consolas"),
                    FontSize     = 10,
                    Foreground   = new SolidColorBrush(Color.FromRgb(180, 180, 220)),
                    TextWrapping = TextWrapping.Wrap,
                    Margin       = new Thickness(0, 2, 0, 2)
                };
            }
            // ─────────────────────────────────────────────────────────────

            private string GetScenarioIcon(OrderFlowScenario scenario)
            {
                switch (scenario)
                {
                    case OrderFlowScenario.CleanTrendBull: return "🚀";
                    case OrderFlowScenario.CleanTrendBear: return "🔻";
                    case OrderFlowScenario.UnstableEquilibrium: return "⚖️";
                    case OrderFlowScenario.AbsorptionTrap: return "❌";
                    case OrderFlowScenario.FakeBreakout: return "💀";
                    case OrderFlowScenario.WeakMarket: return "💤";
                    case OrderFlowScenario.PureAbsorption: return "🧱";
                    case OrderFlowScenario.StopHunt: return "🎯";
                    case OrderFlowScenario.MomentumContinuation: return "📈";
                    case OrderFlowScenario.AbsorptionExhaustion: return "🔄";
                    case OrderFlowScenario.AbsorptionFlip: return "🔁";
                    case OrderFlowScenario.TimePressure: return "⏱️";
                    case OrderFlowScenario.IcebergOrder: return "🧊";
                    default: return "⚠️";
                }
            }

            private string GetScenarioName(OrderFlowScenario scenario)
            {
                switch (scenario)
                {
                    case OrderFlowScenario.CleanTrendBull: return "TREND HAUSSIER PROPRE";
                    case OrderFlowScenario.CleanTrendBear: return "TREND BAISSIER PROPRE";
                    case OrderFlowScenario.UnstableEquilibrium: return "ÉQUILIBRE INSTABLE";
                    case OrderFlowScenario.AbsorptionTrap: return "PIÈGE / ABSORPTION";
                    case OrderFlowScenario.FakeBreakout: return "FAKE BREAKOUT";
                    case OrderFlowScenario.WeakMarket: return "MARCHÉ MOU";
                    case OrderFlowScenario.PureAbsorption: return "MUR MASSIF";
                    case OrderFlowScenario.StopHunt: return "CHASSE AUX STOPS";
                    case OrderFlowScenario.MomentumContinuation: return "ACCÉLÉRATION MOMENTUM";
                    case OrderFlowScenario.AbsorptionExhaustion: return "ÉPUISEMENT ABSORPTION";
                    case OrderFlowScenario.AbsorptionFlip: return "FLIP ABSORPTION";
                    case OrderFlowScenario.TimePressure: return "PRESSION TEMPORELLE";
                    case OrderFlowScenario.IcebergOrder: return "ICEBERG";
                    default: return "DIVERGENCE";
                }
            }

            private Brush GetScenarioColor(OrderFlowScenario scenario)
            {
                switch (scenario)
                {
                    case OrderFlowScenario.CleanTrendBull: return Brushes.LimeGreen;
                    case OrderFlowScenario.CleanTrendBear: return Brushes.Red;
                    case OrderFlowScenario.UnstableEquilibrium: return Brushes.Orange;
                    case OrderFlowScenario.AbsorptionTrap: return Brushes.OrangeRed;
                    case OrderFlowScenario.FakeBreakout: return Brushes.DarkRed;
                    case OrderFlowScenario.WeakMarket: return Brushes.Gray;
                    case OrderFlowScenario.PureAbsorption: return Brushes.Purple;
                    case OrderFlowScenario.StopHunt: return Brushes.DeepPink;
                    case OrderFlowScenario.MomentumContinuation: return Brushes.MediumSpringGreen;
                    case OrderFlowScenario.AbsorptionExhaustion: return Brushes.DarkOrange;
                    case OrderFlowScenario.AbsorptionFlip: return Brushes.MediumOrchid;
                    case OrderFlowScenario.TimePressure: return Brushes.Gold;
                    case OrderFlowScenario.IcebergOrder: return Brushes.CornflowerBlue;
                    default: return Brushes.Yellow;
                }
            }
        }
        #endregion

        #region Classes ML V3 - Market Regimes
        public class MarketRegimeCluster
        {
            public MarketRegime Regime { get; set; }
            public double Confidence { get; set; }
            public double[] Signature { get; set; }
            public DateTime Timestamp { get; set; }

            public MarketRegimeCluster()
            {
                Timestamp = DateTime.Now;
            }

            public double GetSimilarity(double[] otherSignature)
            {
                if (Signature == null || otherSignature == null || Signature.Length != otherSignature.Length)
                    return 0;

                double sumSquaredDiff = 0;
                for (int i = 0; i < Signature.Length; i++)
                {
                    double diff = Signature[i] - otherSignature[i];
                    sumSquaredDiff += diff * diff;
                }

                double distance = Math.Sqrt(sumSquaredDiff);
                // Normalisation : on suppose que chaque dimension est entre 0 et 1 (8 dimensions max)
                double maxDistance = Math.Sqrt(Signature.Length);
                return Math.Max(0, 1 - (distance / maxDistance));
            }
        }

        public class RegimeClassifierV3
        {
            private Pulse_OF_V3_1_JigsawComplet _parent;
            private List<double[]> _history = new List<double[]>();

            public RegimeClassifierV3(Pulse_OF_V3_1_JigsawComplet parent)
            {
                _parent = parent;
            }

            public double[] ExtractSignature()
            {
                // Signature [6] : DeltaMean, LambdaMean, ForceStd, Volatility, TickFreq, RangePercent
                double[] signature = new double[6];
                
                // Normalisation simplifiée pour le clustering
                signature[0] = Math.Max(-1, Math.Min(1, _parent.deltaCourant / 1000.0));
                signature[1] = Math.Max(-1, Math.Min(1, _parent.lambdaCourant / 1000.0));
                
                double avgForce = _parent.recentForces.Count > 0 ? _parent.recentForces.Average() : 0;
                double sumSq = _parent.recentForces.Sum(f => Math.Pow(f - avgForce, 2));
                double stdForce = _parent.recentForces.Count > 0 ? Math.Sqrt(sumSq / _parent.recentForces.Count) : 0;
                signature[2] = Math.Max(0, Math.Min(1, stdForce / 500.0));
                
                signature[3] = Math.Max(0, Math.Min(1, _parent.tickFrequency / 20.0));
                signature[4] = signature[3]; // Utilisation de tickFrequency pour les deux par simplicité si TickFreq n'est pas séparé
                
                double range = _parent.High[0] - _parent.Low[0];
                double rangePct = _parent.Close[0] > 0 ? (range / _parent.Close[0]) * 100 : 0;
                signature[5] = Math.Max(0, Math.Min(1, rangePct / 2.0));

                return signature;
            }

            public MarketRegime ClassifyRegime(double[] sig)
            {
                double d = sig[0];
                double l = sig[1];
                double fStd = sig[2];
                double freq = sig[3];
                double rPct = sig[5];

                if (d > 0.1 && l < -0.1 && fStd < 0.3 && rPct > 0.5) return MarketRegime.TrendUp;
                if (d < -0.1 && l > 0.1 && fStd < 0.3 && rPct > 0.5) return MarketRegime.TrendDown;
                if (Math.Abs(d) < 0.2 && Math.Abs(l) > 0.4 && fStd > 0.5 && rPct < 0.3) return MarketRegime.MeanReverting;
                if (freq > 0.6 && fStd > 0.7 && rPct > 1.0) return MarketRegime.VolatileOpen;
                if (Math.Abs(d) < 0.1 && Math.Abs(l) < 0.1 && rPct < 0.15) return MarketRegime.Choppy;

                return MarketRegime.Unknown;
            }

            public void UpdateHistory(double[] signature)
            {
                _history.Add(signature);
                if (_history.Count > 100) _history.RemoveAt(0);
            }
        }
        #endregion

        #region Classes internes Pulse_OF
        [Serializable]
        public class SequenceResult
        {
            public string SequenceType { get; set; }
            public string SequenceCategory { get; set; }
            public double Confidence { get; set; }
            public string Direction { get; set; }
            public DateTime Timestamp { get; set; }
            public double Delta { get; set; }
            public double Lambda { get; set; }
            public double Force { get; set; }
            public long Volume { get; set; }
            public int BarIndex { get; set; }
            public string ForceType { get; set; }
            public SequenceResult() { Timestamp = DateTime.Now; }
        }
        #endregion

        #region Paramètres utilisateur V3.1 JIGSAW COMPLET
        [NinjaScriptProperty] [Display(Name = "Activer Lecture Pulse_OF", Order = 1, GroupName = "Paramètres")] public bool ActiverLecture { get; set; }
        [NinjaScriptProperty] [Range(1, 100)] [Display(Name = "Seuil Conviction", Order = 2, GroupName = "Paramètres")] public int SeuilConviction { get; set; }
        [NinjaScriptProperty] [Display(Name = "Profondeur d'Analyse", Order = 3, GroupName = "Paramètres")] [Range(3, 10)] public int ProfondeurAnalyse { get; set; }
        [NinjaScriptProperty] [Display(Name = "Activer Sauvegarde Auto", Order = 4, GroupName = "Paramètres")] public bool ActiverSauvegardeAuto { get; set; }
        [NinjaScriptProperty] [Range(1, 240)] [Display(Name = "Intervalle Sauvegarde (min)", Order = 5, GroupName = "Paramètres")] public int IntervalleSauvegarde { get; set; }
        [NinjaScriptProperty] [Display(Name = "Afficher Historique", Order = 6, GroupName = "Affichage")] public bool AfficherHistorique { get; set; }
        [NinjaScriptProperty] [Display(Name = "Alertes Sonores", Order = 7, GroupName = "Paramètres")] public bool ActiverAlertesSonores { get; set; }
        [NinjaScriptProperty] [Display(Name = "Afficher Analyse Flux", Order = 8, GroupName = "Affichage")] public bool AfficherAnalyseFlux { get; set; }
        [NinjaScriptProperty] [Range(1, 20)] [Display(Name = "Niveaux Profondeur", Order = 9, GroupName = "Paramètres")] public int DepthLevels { get; set; }
        [NinjaScriptProperty] [Display(Name = "Mode Debug", Order = 10, GroupName = "Paramètres")] public bool DebugMode { get; set; }
        
        [NinjaScriptProperty] [Range(0, 60)] [Display(Name = "Dead Zone (secondes)", Order = 11, GroupName = "Filtres")] public int DeadZoneSecondes { get; set; }
        [NinjaScriptProperty] [Range(0, 1000000)] [Display(Name = "Seuil Volume Séquence", Order = 12, GroupName = "Filtres")] public int SeuilVolumeSequence { get; set; }
        [NinjaScriptProperty] [Range(0, 200)] [Display(Name = "Seuil Force Moyenne", Order = 13, GroupName = "Filtres")] public int SeuilForceMoyenne { get; set; }
        [NinjaScriptProperty] [Range(1, 50)] [Display(Name = "Dead Zone Barres", Order = 14, GroupName = "Filtres")] public int DeadZoneBarres { get; set; }
        
        [NinjaScriptProperty] [Display(Name = "Activer Classification Régime (ML V3)", Order = 15, GroupName = "Machine Learning")] public bool ActiverRegimeML { get; set; }
        
        [NinjaScriptProperty] [Display(Name = "Activer Tape Reading", Order = 17, GroupName = "Contexte")] public bool ActiverTapeReading { get; set; }
        [NinjaScriptProperty] [Range(1, 10)] [Display(Name = "Seuil Volume Anormal", Order = 18, GroupName = "Contexte")] public double SeuilVolumeAnormal { get; set; }
        
        [NinjaScriptProperty] [Display(Name = "Afficher Philosophie", Order = 22, GroupName = "Affichage")] public bool AfficherPhilosophie { get; set; }
        [NinjaScriptProperty] [Display(Name = "Afficher Contexte", Order = 23, GroupName = "Affichage")] public bool AfficherContexte { get; set; }
        [NinjaScriptProperty] [Display(Name = "Afficher Lecture", Order = 24, GroupName = "Affichage")] public bool AfficherLecture { get; set; }
        [NinjaScriptProperty] [Display(Name = "Afficher Statistiques", Order = 25, GroupName = "Affichage")] public bool AfficherStats { get; set; }
        
        [NinjaScriptProperty] [Display(Name = "Activer Logger CSV", Order = 26, GroupName = "V2 - Logs")] public bool ActiverLoggerCSV { get; set; }
        [NinjaScriptProperty] [Display(Name = "Activer Détection Fragilité", Order = 27, GroupName = "V2 - Fragilité")] public bool ActiverDetectionFragilite { get; set; }
        [NinjaScriptProperty] [Range(20, 80)] [Display(Name = "Seuil Chute Conviction (%)", Order = 28, GroupName = "V2 - Fragilité")] public int SeuilChuteConviction { get; set; }
        
        [NinjaScriptProperty] [Range(40, 90)] [Display(Name = "Seuil Retournement Violent (%)", Order = 29, GroupName = "V2.3 - Retournement")] public int SeuilRetournementViolent { get; set; }
        [NinjaScriptProperty] [Range(60, 95)] [Display(Name = "Seuil Haute Conviction (%)", Order = 30, GroupName = "V2.3 - Lecture")] public int SeuilHauteConviction { get; set; }
        
        [NinjaScriptProperty] [Range(1, 100)] [Display(Name = "Seuil Minimum Log", Order = 31, GroupName = "Logs")] public int SeuilMinimumLog { get; set; }
        [NinjaScriptProperty] [Range(1, 100)] [Display(Name = "Seuil Conviction Couleur", Order = 32, GroupName = "Logs")] public int SeuilConvictionLogColor { get; set; }
        [XmlIgnore] [Display(Name = "Couleur Log Haussier", Order = 33, GroupName = "Logs")] public Brush CouleurLogHaussier { get; set; }
        [XmlIgnore] [Display(Name = "Couleur Log Baissier", Order = 34, GroupName = "Logs")] public Brush CouleurLogBaissier { get; set; }

        // ── GEX Properties ────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Display(Name = "Activer GEX (CBOE)", Order = 40, GroupName = "GEX - Gamma Exposure")]
        public bool ActiverGex { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Symbole CBOE", Order = 41, GroupName = "GEX - Gamma Exposure",
                 Description = "NDX, SPX, SPY ou QQQ — doit correspondre à l'instrument analysé")]
        public string CboeSymbol { get; set; }

[NinjaScriptProperty]
[Range(60, 3600)]  // Minimum 1 minute, maximum 1 heure
[Display(Name = "Intervalle GEX (secondes)", Order = 42, GroupName = "GEX - Gamma Exposure",
         Description = "Données CBOE gratuites = délai 15 min. Intervalle conseillé : 900s (15 min)")]
public int GexIntervalSecondes { get; set; }

        // [FIX-10] Paramètre DashboardAlwaysOnTop exposé dans NT8
        [NinjaScriptProperty]
        [Display(Name = "Dashboard toujours au premier plan", Order = 43, GroupName = "GEX - Gamma Exposure",
                 Description = "Si désactivé, le dashboard peut passer derrière d'autres fenêtres")]
        public bool DashboardAlwaysOnTop { get; set; }

        // ── GEX Avancé ────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Display(Name = "Afficher niveaux GEX sur graphique", Order = 52, GroupName = "GEX Avancé",
                 Description = "Trace CW/PW/ZG/LG/CB/VT-C/VT-P comme lignes horizontales")]
        public bool GexShowLevelsOnChart { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Activer filtre Zero Gamma", Order = 53, GroupName = "GEX Avancé",
                 Description = "Filtre les signaux selon la position du prix vs Zero Gamma")]
        public bool GexZeroGammaFilter { get; set; }

        [NinjaScriptProperty]
        [Range(0.5, 10.0)]
        [Display(Name = "Taux Risk-Free (%)", Order = 54, GroupName = "GEX Avancé",
                 Description = "Taux sans risque pour calcul Black-Scholes (ex: 5.25)")]
        public double GexRiskFreeRate { get; set; }

        [NinjaScriptProperty]
        [Range(0, 365)]
        [Display(Name = "Jours à expiration (DTE)", Order = 55, GroupName = "GEX Avancé",
                 Description = "Jours restants jusqu'à l'expiration principale (0 = 0DTE, 7 = hebdo)")]
        public int GexDte { get; set; }
        // ──────────────────────────────────────────────────────────────
		// ═══════════════════════════════════════════════════════════════════
// PARAMÈTRES D'AFFICHAGE DES SECTIONS DU DASHBOARD
// ═══════════════════════════════════════════════════════════════════

[NinjaScriptProperty]
[Display(Name = "Afficher Scénario OF", Order = 44, GroupName = "Dashboard - Sections")]
public bool ShowScenario { get; set; }

[NinjaScriptProperty]
[Display(Name = "Afficher Jauges (Δ/λ/F)", Order = 45, GroupName = "Dashboard - Sections")]
public bool ShowGauges { get; set; }

[NinjaScriptProperty]
[Display(Name = "Afficher Cumuls ATAF", Order = 46, GroupName = "Dashboard - Sections")]
public bool ShowCumuls { get; set; }

[NinjaScriptProperty]
[Display(Name = "Afficher Régime de Marché (ML V3)", Order = 46, GroupName = "Dashboard - Sections")]
public bool ShowRegime { get; set; }

[NinjaScriptProperty]
[Display(Name = "Afficher Fragilité/Retournement", Order = 48, GroupName = "Dashboard - Sections")]
public bool ShowFragility { get; set; }

[NinjaScriptProperty]
[Display(Name = "Afficher Lecture IA", Order = 49, GroupName = "Dashboard - Sections")]
public bool ShowLecture { get; set; }

[NinjaScriptProperty]
[Display(Name = "Afficher GEX", Order = 50, GroupName = "Dashboard - Sections")]
public bool ShowGex { get; set; }

[NinjaScriptProperty]
[Display(Name = "Afficher Logs", Order = 51, GroupName = "Dashboard - Sections")]
public bool ShowLogs { get; set; }

        // ── Alertes Telegram ──────────────────────────────────────────
        [NinjaScriptProperty]
        [Display(Name = "Activer Alertes Telegram", Order = 56, GroupName = "Alertes Telegram")]
        public bool ActiverTelegram { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Token du Bot Telegram", Order = 57, GroupName = "Alertes Telegram",
                 Description = "Token fourni par @BotFather — ex: 123456789:ABCdef...")]
        public string TelegramToken { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Chat ID Telegram", Order = 58, GroupName = "Alertes Telegram",
                 Description = "Un ou plusieurs Chat IDs séparés par des virgules")]
        public string TelegramChatId { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Niveau de log Telegram", Order = 59, GroupName = "Alertes Telegram")]
        public TelegramLogLevel TelegramNiveauLog { get; set; }
        // ──────────────────────────────────────────────────────────────
        // ──────────────────────────────────────────────────────────────────
        
        [Browsable(false)] public string CouleurLogHaussierSerialize { get { return Serialize.BrushToString(CouleurLogHaussier); } set { CouleurLogHaussier = Serialize.StringToBrush(value); } }
        [Browsable(false)] public string CouleurLogBaissierSerialize { get { return Serialize.BrushToString(CouleurLogBaissier); } set { CouleurLogBaissier = Serialize.StringToBrush(value); } }
        
        [XmlIgnore] [Display(Name = "Couleur Haussier", Order = 35, GroupName = "Couleurs")] public Brush CouleurHaussier { get; set; }
        [XmlIgnore] [Display(Name = "Couleur Baissier", Order = 36, GroupName = "Couleurs")] public Brush CouleurBaissier { get; set; }
        [XmlIgnore] [Display(Name = "Couleur Neutre", Order = 37, GroupName = "Couleurs")] public Brush CouleurNeutre { get; set; }
        [XmlIgnore] [Display(Name = "Couleur Fragilité", Order = 38, GroupName = "Couleurs")] public Brush CouleurFragilite { get; set; }
        [XmlIgnore] [Display(Name = "Couleur Retournement", Order = 39, GroupName = "Couleurs")] public Brush CouleurRetournement { get; set; }
        
        [Browsable(false)] public string CouleurHaussierSerialize { get { return Serialize.BrushToString(CouleurHaussier); } set { CouleurHaussier = Serialize.StringToBrush(value); } }
        [Browsable(false)] public string CouleurBaissierSerialize { get { return Serialize.BrushToString(CouleurBaissier); } set { CouleurBaissier = Serialize.StringToBrush(value); } }
        [Browsable(false)] public string CouleurNeutreSerialize { get { return Serialize.BrushToString(CouleurNeutre); } set { CouleurNeutre = Serialize.StringToBrush(value); } }
        [Browsable(false)] public string CouleurFragiliteSerialize { get { return Serialize.BrushToString(CouleurFragilite); } set { CouleurFragilite = Serialize.StringToBrush(value); } }
        [Browsable(false)] public string CouleurRetournementSerialize { get { return Serialize.BrushToString(CouleurRetournement); } set { CouleurRetournement = Serialize.StringToBrush(value); } }
        #endregion

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "Pulse_OF V3.2 JIGSAW ENTERPRISE - 13 Scénarios + Cumuls ATAF + GEX Flip Detection";
                Name = "Pulse_OF_V3_2_JigsawEnterprise";
                Calculate = Calculate.OnEachTick;
                IsOverlay = true;
                DisplayInDataBox = true;
                DrawOnPricePanel = true;

                // ── Initialisation de la protection ─────────────────────
                ATAF_Protector.Init();
                // ────────────────────────────────────────────────────────

                // ── Vérification de la licence ──────────────────────────
                _licenseValid = PulseOfLicenseManager.IsLicenseValid(out _licenseMessage);
                // ────────────────────────────────────────────────────────

                ActiverLecture = true;
                SeuilConviction = 70;
                ProfondeurAnalyse = 5;
                ActiverSauvegardeAuto = true;
                IntervalleSauvegarde = 30;
                AfficherHistorique = false;
                ActiverAlertesSonores = true;
                AfficherAnalyseFlux = true;
                DepthLevels = 5;
                DebugMode = false;
                DeadZoneSecondes = 10;
                SeuilVolumeSequence = 50000;
                SeuilForceMoyenne = 30;
                DeadZoneBarres = 2;
                ActiverRegimeML = true;
                ActiverTapeReading = true;
                SeuilVolumeAnormal = 2.0;
                AfficherPhilosophie = true;
                AfficherContexte = true;
                AfficherLecture = true;
                AfficherStats = true;
                
                ActiverLoggerCSV = true;
                ActiverDetectionFragilite = true;
                SeuilChuteConviction = 30;
                SeuilRetournementViolent = 60;
                SeuilHauteConviction = 70;
                SeuilMinimumLog = 30;
                SeuilConvictionLogColor = 60;
                CouleurLogHaussier = Brushes.LimeGreen;
                CouleurLogBaissier = Brushes.Red;
                CouleurHaussier = Brushes.LimeGreen;
                CouleurBaissier = Brushes.Red;
                CouleurNeutre = Brushes.Gray;
                CouleurFragilite = Brushes.Orange;
                CouleurRetournement = Brushes.DarkRed;

                // ── GEX defaults ──────────────────────────────────────────
                ActiverGex          = true;
                CboeSymbol          = "NDX";
                GexIntervalSecondes = 900; // 15 minutes = 900 secondes
                DashboardAlwaysOnTop = true; // [FIX-10]
                // GEX Avancé
                GexShowLevelsOnChart = true;
                GexZeroGammaFilter   = true;
                GexRiskFreeRate      = 5.25;
                GexDte               = 7;
                // Alertes Telegram
                ActiverTelegram    = false;
                TelegramToken      = "";
                TelegramChatId     = "";
                TelegramNiveauLog  = TelegramLogLevel.SignauxOnly;
				// Par défaut, toutes les sections sont visibles
ShowScenario  = true;
ShowGauges    = true;
ShowCumuls    = true;
ShowRegime    = true;
ShowFragility = true;
ShowLecture   = true;
ShowGex       = true;
ShowLogs      = true;
                // ─────────────────────────────────────────────────────────
            }
            else if (State == State.Configure)
            {
                // ── Blocage si licence invalide ─────────────────────────
                if (!_licenseValid)
                {
                    // Rafraîchit le check au cas où le fichier aurait été ajouté
                    _licenseValid = PulseOfLicenseManager.IsLicenseValid(out _licenseMessage);
                    if (!_licenseValid)
                    {
                        Print("[Pulse_OF V3.1] " + _licenseMessage.Replace("\n", " | "));
                        // On s'arrête ici : le reste du Configure ne s'exécute pas
                        return;
                    }
                }
                // ────────────────────────────────────────────────────────

                regimeClassifier = new RegimeClassifierV3(this);
                
                string docsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string saveDir = System.IO.Path.Combine(docsPath, "NinjaTrader 8", "Pulse_OF_Data");
                Directory.CreateDirectory(saveDir);
                
                historiqueSequences = new Queue<SequenceResult>();
                toutesSequences = new List<SequenceResult>();
                historiqueEfficacite = new Queue<bool>();

                derniereSauvegarde = DateTime.Now;
                initialise = true;

                deltaCumul = 0;
                passifBidCumul = 0;
                passifAskCumul = 0;
                bidAskValide = false;
                indexBarreEnCours = -1;

                cumulDelta = 0;
                cumulLambda = 0;
                cumulForce = 0;
                prevCumulDelta = 0;
                prevCumulLambda = 0;
                prevCumulForce = 0;
                lastCumulReset = DateTime.Now;

                if (ActiverLoggerCSV)
                {
                    string logDir = System.IO.Path.Combine(docsPath, "NinjaTrader 8", "Pulse_OF_Logs");
                    Directory.CreateDirectory(logDir);
                    csvLogPath = System.IO.Path.Combine(logDir, string.Format("Pulse_OF_{0}_{1:yyyyMMdd}.csv", Instrument.FullName.Replace(" ", "_"), DateTime.Now));
                    
                    if (!File.Exists(csvLogPath))
                    {
                       File.WriteAllText(csvLogPath, "Date;Heure;Direction;Conviction;TAKERS;MAKERS;BALANCE;RegimeConfidence;Volatilite;TickFrequency;FragilityDrop;Scenario;ScenarioAdvice;EvolutionDelta;EvolutionLambda;EvolutionForce;Relation;Momentum;Prix;CumulTAKERS;CumulMAKERS;CumulBALANCE\n");
                    }
                }

                if (DebugMode) Print("=== Pulse_OF V3.2 JIGSAW ENTERPRISE INITIALISÉ ===");
            }
            else if (State == State.DataLoaded)
            {
                // ── Blocage complet si licence invalide ─────────────────
                if (!_licenseValid)
                {
                    if (ChartControl != null)
                    {
                        string msg = _licenseMessage;
                        ChartControl.Dispatcher.InvokeAsync(() =>
                        {
                            MessageBox.Show(
                                msg,
                                "Pulse_OF V3.1 — Licence requise",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                        });
                    }
                    return;
                }
                // ────────────────────────────────────────────────────────

                if (CouleurHaussier != null && CouleurHaussier.CanFreeze) CouleurHaussier.Freeze();
                if (CouleurBaissier != null && CouleurBaissier.CanFreeze) CouleurBaissier.Freeze();
                if (CouleurNeutre != null && CouleurNeutre.CanFreeze) CouleurNeutre.Freeze();
                if (CouleurLogHaussier != null && CouleurLogHaussier.CanFreeze) CouleurLogHaussier.Freeze();
                if (CouleurLogBaissier != null && CouleurLogBaissier.CanFreeze) CouleurLogBaissier.Freeze();
                if (CouleurFragilite != null && CouleurFragilite.CanFreeze) CouleurFragilite.Freeze();
                if (CouleurRetournement != null && CouleurRetournement.CanFreeze) CouleurRetournement.Freeze();

                if (ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() =>
                    {
                        if (dashboardWindow == null)
                {
                    dashboardWindow = new PulseOfDashboardWindow(DashboardAlwaysOnTop);
                    dashboardWindow.UpdateSectionsVisibility(ShowScenario, ShowGauges, ShowCumuls, ShowRegime, ShowFragility, ShowLecture, ShowGex, ShowLogs);
                    dashboardWindow.OnResetCumulsRequested = () => ResetCumulsATAF();
                    dashboardWindow.Closed += (s, ev) => dashboardWindow = null;
                    dashboardWindow.Show();
                    dashboardWindow.UpdateTitle(Instrument.FullName);
                    _uiUpdatePending = true;
                }
                    });
                }

                // Affiche le statut de licence dans le journal NinjaTrader
                Print("[Pulse_OF V3.1] " + _licenseMessage);

                // ── Démarrage du timer GEX synchronisé ──────────────────
                if (ActiverGex)
                {
                    DateTime now = DateTime.Now;
                    int minutesUntilNext = 15 - (now.Minute % 15);
                    if (minutesUntilNext == 0) minutesUntilNext = 15;
                    int initialDelay = minutesUntilNext * 60 * 1000;

                    _gexTimer = new System.Threading.Timer((state) => {
                        Task.Run(async () => {
                            try { await FetchGexDataAsync(); }
                            catch (Exception ex) { Print(string.Format("[GEX] Erreur timer : {0}", ex.Message)); }
                        });
                    }, null, initialDelay, 900000); // 15 min period
                }
                
                // ── [FIX-13] Timer de rafraîchissement UI dashboard ──
                _uiTimer = new System.Threading.Timer((state) => {
                    try
                    {
                        if (_uiUpdatePending && dashboardWindow != null)
                        {
                            _uiUpdatePending = false;
                            
                            // Capture des variables locales pour éviter les conflits d'accès inter-thread
                            double d = deltaCourant, l = lambdaCourant, f = forceCourante;
                            double dp = _lastDeltaPct, lp = _lastLambdaPct, fp = _lastForcePct, pp = _lastPressionPct;
                            double tf = tickFrequency;
                            double cd = cumulDelta, cl = cumulLambda, cf = cumulForce;
                            DateTime lr = lastCumulReset;
                            string dom = _lastDominance; Brush col = _lastDomColor;
                            string lect = lectureFinale, frag = _lastFragilityText, vio = _lastViolentText;
                            MarketRegime reg = _currentRegime; string radv = _regimeAdvice; double rconf = _regimeConfidence;
                            string sdesc = scenarioDescription, sadv = scenarioAdvice; OrderFlowScenario sscen = currentScenario;

                            dashboardWindow.Dispatcher.InvokeAsync(() => {
                                try {
                                    if (dashboardWindow == null) return;
                                    
                                    dashboardWindow.UpdateMetrics(dp, lp, fp, pp, d, l, f, pp, tf);
                                    dashboardWindow.UpdateData(dom, col, (string.IsNullOrEmpty(lect) ? "Analyse en cours..." : lect), col, frag, vio);
                                    dashboardWindow.UpdateCumuls(cd, cl, cf, lr);
                                    dashboardWindow.UpdateRegime(reg, radv, rconf);
                                    dashboardWindow.UpdateScenario(sdesc, sadv, sscen, cd, cl, cf);

                                    if (ActiverGex && _gexLoaded)
                                    {
                                        dashboardWindow.UpdateGex(
                                            _gexCallPct, _gexPutPct, d,
                                            CboeSymbol ?? "NDX", _gexLastUpdate, _isGexFlipPending,
                                            _gexCallWall, _gexPutWall, _gexZeroGamma,
                                            _gexLargeGamma, _gexCallBridge,
                                            _gexVtCall, _gexVtPut, _gexVtRatio);
                                        _isGexFlipPending = false;
                                    }
                                } catch { }
                            });
                        }
                    }
                    catch { /* Empêche le crash du thread pool */ }
                }, null, 150, 150);
                // ─────────────────────────────────────────────────────────
            }
            else if (State == State.Historical)
            {
                if (ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() =>
                    {
                        RemoveDrawObject("GEX_CW"); RemoveDrawObject("GEX_CW_TXT");
                        RemoveDrawObject("GEX_PW"); RemoveDrawObject("GEX_PW_TXT");
                        RemoveDrawObject("GEX_ZG"); RemoveDrawObject("GEX_ZG_TXT");
                        RemoveDrawObject("GEX_LG"); RemoveDrawObject("GEX_LG_TXT");
                        RemoveDrawObject("GEX_CB"); RemoveDrawObject("GEX_CB_TXT");
                        RemoveDrawObject("GEX_VTC"); RemoveDrawObject("GEX_VTC_TXT");
                        RemoveDrawObject("GEX_VTP"); RemoveDrawObject("GEX_VTP_TXT");
                    });
                }
            }
            else if (State == State.Terminated)
            {
                // [FIX-13] Nettoyage UI timer
                if (_uiTimer != null)
                {
                    _uiTimer.Dispose();
                    _uiTimer = null;
                }
                if (_gexTimer != null)
                {
                    _gexTimer.Dispose();
                    _gexTimer = null;
                }
                // ─────────────────────────────────────────────────────────

                if (ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() =>
                    {
                        RemoveDrawObject("GEX_CW"); RemoveDrawObject("GEX_CW_TXT");
                        RemoveDrawObject("GEX_PW"); RemoveDrawObject("GEX_PW_TXT");
                        RemoveDrawObject("GEX_ZG"); RemoveDrawObject("GEX_ZG_TXT");
                        RemoveDrawObject("GEX_LG"); RemoveDrawObject("GEX_LG_TXT");
                        RemoveDrawObject("GEX_CB"); RemoveDrawObject("GEX_CB_TXT");
                        RemoveDrawObject("GEX_VTC"); RemoveDrawObject("GEX_VTC_TXT");
                        RemoveDrawObject("GEX_VTP"); RemoveDrawObject("GEX_VTP_TXT");
                    });
                }

                if (dashboardWindow != null)
                {
                    dashboardWindow.Dispatcher.InvokeAsync(() =>
                    {
                        dashboardWindow.Close();
                        dashboardWindow = null;
                    });
                }

                if (ActiverSauvegardeAuto && initialise)
                {
                    if (DebugMode) Print("=== SESSION TERMINÉE ===");
                }
            }
        }

        // ═══════════════════════════════════════════════════════════════
        //  TELEGRAM — Envoi de messages
        // ═══════════════════════════════════════════════════════════════
        private void SendTelegramMessage(string message, TelegramLogLevel level)
        {
            if (!ActiverTelegram) return;
            if (string.IsNullOrEmpty(TelegramToken) || string.IsNullOrEmpty(TelegramChatId)) return;

            // Filtre selon le niveau configuré
            if (TelegramNiveauLog == TelegramLogLevel.SignauxOnly   && level != TelegramLogLevel.SignauxOnly)   return;
            if (TelegramNiveauLog == TelegramLogLevel.AlertesOnly   && level == TelegramLogLevel.ScenariosOnly) return;
            if (TelegramNiveauLog == TelegramLogLevel.ScenariosOnly && level != TelegramLogLevel.ScenariosOnly) return;

            string[] chatIds = TelegramChatId.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string chatId in chatIds)
            {
                string trimmedId = chatId.Trim();
                if (string.IsNullOrEmpty(trimmedId)) continue;

                // Capture locale pour le Task.Run
                string token   = TelegramToken;
                string id      = trimmedId;
                string msg     = message;

                Task.Run(() =>
                {
                    try
                    {
                        string url = string.Format(
                            "https://api.telegram.org/bot{0}/sendMessage?chat_id={1}&text={2}&parse_mode=HTML",
                            token, id, Uri.EscapeDataString(msg));
                        using (var client = new System.Net.WebClient())
                        {
                            client.DownloadString(url);
                        }
                    }
                    catch (Exception ex)
                    {
                        Print(string.Format("[Telegram] Erreur envoi: {0}", ex.Message));
                    }
                });
            }
        }
        // ═══════════════════════════════════════════════════════════════

        protected override void OnMarketData(MarketDataEventArgs e)
        {
            if (!_licenseValid) return;
            if (e.MarketDataType == MarketDataType.Bid)
            {
                lock (dataLock) { dernierBid = e.Price; bidAskValide = true; }
            }
            else if (e.MarketDataType == MarketDataType.Ask)
            {
                lock (dataLock) { dernierAsk = e.Price; bidAskValide = true; }
            }
            else if (e.MarketDataType == MarketDataType.Last)
            {
                lock (dataLock)
                {
                    if (!bidAskValide) return;
                    double prixTrade = e.Price;
                    long volume = e.Volume;
                    
                    if (ActiverTapeReading)
                    {
                        lock (recentVolumes)
                        {
                            recentVolumes.Enqueue(volume);
                            if (recentVolumes.Count > VOLUME_HISTORY_SIZE) recentVolumes.Dequeue();
                            averageVolume = (long)recentVolumes.Average();
                        }
                        
                        lock (recentTicks)
                        {
                            recentTicks.Enqueue(e.Time);
                            if (recentTicks.Count > TICK_HISTORY_SIZE) recentTicks.Dequeue();
                            
                            if (recentTicks.Count >= 2)
                            {
                                var first = recentTicks.First();
                                var last = recentTicks.Last();
                                double seconds = (last - first).TotalSeconds;
                                if (seconds > 0) tickFrequency = recentTicks.Count / seconds;
                            }
                            
                            if (recentTicks.Count >= TICK_HISTORY_SIZE)
                            {
                                var middle = recentTicks.Skip(TICK_HISTORY_SIZE / 2).First();
                                double firstHalf = (middle - recentTicks.First()).TotalSeconds;
                                double secondHalf = (recentTicks.Last() - middle).TotalSeconds;
                                double freqFirst = (TICK_HISTORY_SIZE / 2) / Math.Max(0.001, firstHalf);
                                double freqSecond = (TICK_HISTORY_SIZE / 2) / Math.Max(0.001, secondHalf);
                                acceleration = (freqSecond - freqFirst) / Math.Max(0.001, freqFirst);
                            }
                        }
                    }
                    
                    if (prixTrade >= dernierAsk - TickSize * 0.5)
                    {
                        deltaCumul += volume;
                        passifAskCumul += volume;
                    }
                    else if (prixTrade <= dernierBid + TickSize * 0.5)
                    {
                        deltaCumul -= volume;
                        passifBidCumul += volume;
                    }
                }
            }
        }

        protected override void OnMarketDepth(MarketDepthEventArgs args)
        {
            if (!_licenseValid) return;
            if (!ActiverTapeReading) return;
            
            lock (dataLock)
            {
                try
                {
                    if (args.MarketDataType == MarketDataType.Bid)
                    {
                        if (args.Operation == Operation.Add)
                        {
                            if (!bidDepth.ContainsKey(args.Price)) bidDepth[args.Price] = args.Volume;
                            else bidDepth[args.Price] += args.Volume;
                        }
                        else if (args.Operation == Operation.Update)
                        {
                            if (bidDepth.ContainsKey(args.Price)) bidDepth[args.Price] = args.Volume;
                        }
                        else if (args.Operation == Operation.Remove) bidDepth.Remove(args.Price);
                        
                        // [FIX-13] Optimisation : plus efficace que OrderBy().Take().Sum()
                        currentBidVolume = 0;
                        int count = 0;
                        _bidDepthKeys.Clear();
                        _bidDepthKeys.AddRange(bidDepth.Keys);
                        _bidDepthKeys.Sort();
                        for (int i = _bidDepthKeys.Count - 1; i >= 0 && count < DepthLevels; i--)
                        {
                            currentBidVolume += bidDepth[_bidDepthKeys[i]];
                            count++;
                        }
                    }
                    else if (args.MarketDataType == MarketDataType.Ask)
                    {
                        if (args.Operation == Operation.Add)
                        {
                            if (!askDepth.ContainsKey(args.Price)) askDepth[args.Price] = args.Volume;
                            else askDepth[args.Price] += args.Volume;
                        }
                        else if (args.Operation == Operation.Update)
                        {
                            if (askDepth.ContainsKey(args.Price)) askDepth[args.Price] = args.Volume;
                        }
                        else if (args.Operation == Operation.Remove) askDepth.Remove(args.Price);
                        
                        // [FIX-13] Optimisation
                        currentAskVolume = 0;
                        int count = 0;
                        _askDepthKeys.Clear();
                        _askDepthKeys.AddRange(askDepth.Keys);
                        _askDepthKeys.Sort();
                        for (int i = 0; i < _askDepthKeys.Count && count < DepthLevels; i++)
                        {
                            currentAskVolume += askDepth[_askDepthKeys[i]];
                            count++;
                        }
                    }
                }
                catch (Exception ex) { if (DebugMode) Print("Erreur OnMarketDepth: " + ex.Message); }
            }
        }

        protected override void OnBarUpdate()
        {
            if (CurrentBar < 1) return;
            if (!initialise) return;
            // ── Garde licence ──────────────────────────────────────────
            if (!_licenseValid) return;
            // ──────────────────────────────────────────────────────────

            // ── Vérification périodique anti-tamper ────────────────────
            if (!ATAF_Protector.PeriodicCheck(_licenseValid))
            {
                _licenseValid = false;
                Print("[Pulse_OF] Alerte de sécurité - indicateur désactivé");
                return;
            }
            // ──────────────────────────────────────────────────────────

            lock (dataLock)
            {
                try
                {
                    deltaCourant = deltaCumul;
                    long imbalance = currentBidVolume - currentAskVolume;
                    lambdaCourant = imbalance - deltaCourant;
                    CalculerForce();
                    typeForceActuel = DetecterTypeForce();

                    // Mise à jour des cumuls ATAF
                    cumulDelta += deltaCourant;
                    cumulLambda += lambdaCourant;
                    cumulForce += forceCourante;

                    if (indexBarreEnCours != CurrentBar)
                    {
                        if (indexBarreEnCours >= 0)
                        {
                            volumeCourant = (CurrentBar >= 1) ? (long)Volume[1] : 0;
                            AnalyserSequenceCourante();
                            ProcessMarketRegimeV3();
                            VerifierSauvegardeAuto();
                        }
                        deltaCumul = 0;
                        passifBidCumul = 0;
                        passifAskCumul = 0;
                        indexBarreEnCours = CurrentBar;
                        
                        deltaCourant = 0;
                        lambdaCourant = 0;
                        forceCourante = 0;
                        typeForceActuel = "NEUTRE";
                    }

                    if (historiqueSequences.Count >= 3)
                    {
                        AnalyserEvolutionsDynamiques();
                    }

                    GenererLectureDynamique();
                    AfficherLectures();
                    
                    // Classification JIGSAW avec cumuls
                    ClassifierScenarioOrderFlow();
                    
                    if ((DateTime.Now - lastGaugeReset).TotalMinutes > 60)
                    {
                        maxGaugeValue = 10;
                        lastGaugeReset = DateTime.Now;
                    }
                }
                catch (Exception ex) { if (DebugMode) Print("Erreur OnBarUpdate: " + ex.Message); }
            }
        }

        #region Méthodes ATAF
        private void CalculerForce()
        {
            double absDelta = Math.Abs(deltaCourant);
            double absLambda = Math.Abs(lambdaCourant);
            if (absDelta > absLambda)
                forceCourante = (absDelta - absLambda) * Math.Sign(deltaCourant);
            else if (absLambda > absDelta)
                forceCourante = (absLambda - absDelta) * Math.Sign(lambdaCourant);
            else
                forceCourante = 0;
        }

        private string DetecterTypeForce()
        {
            double absDelta = Math.Abs(deltaCourant);
            double absLambda = Math.Abs(lambdaCourant);
            if (absDelta == 0 && absLambda == 0) return "NEUTRE";
            if (absDelta > absLambda) return deltaCourant > 0 ? "FA+" : "FA-";
            else if (absLambda > absDelta) return lambdaCourant > 0 ? "FP+" : "FP-";
            else return "NEUTRE";
        }

        private void AnalyserSequenceCourante()
        {
            string typeSequence = typeForceActuel;
            string direction = typeForceActuel.Contains("+") ? "Haussier" : typeForceActuel.Contains("-") ? "Baissier" : "Neutre";
            double confianceSequence = CalculerConfianceSequence();
            var sequence = new SequenceResult
            {
                SequenceType = typeSequence,
                SequenceCategory = GetCategorieSequence(typeSequence),
                Confidence = confianceSequence,
                Direction = direction,
                Timestamp = DateTime.Now,
                Delta = deltaCourant,
                Lambda = lambdaCourant,
                Force = forceCourante,
                Volume = volumeCourant,
                BarIndex = CurrentBar,
                ForceType = typeForceActuel
            };
            historiqueSequences.Enqueue(sequence);
            toutesSequences.Add(sequence);
            // t3
            
            if (historiqueSequences.Count >= 2 && CurrentBar >= 1)
            {
                var prevSeq = historiqueSequences.ToArray()[historiqueSequences.Count - 2];
                bool efficace = false;
                
                if (prevSeq.ForceType.Contains("+") && Close[0] > prevSeq.Force * 0.01) efficace = true;
                if (prevSeq.ForceType.Contains("-") && Close[0] < -prevSeq.Force * 0.01) efficace = true;
                if (prevSeq.ForceType == "NEUTRE") efficace = true;
                
                historiqueEfficacite.Enqueue(efficace);
                while (historiqueEfficacite.Count > EFFICACITE_HISTORY) historiqueEfficacite.Dequeue();
                tauxEfficacite = historiqueEfficacite.Count > 0 ? historiqueEfficacite.Count(b => b) / (double)historiqueEfficacite.Count : 0.5;
            }
            
            while (historiqueSequences.Count > ProfondeurAnalyse) historiqueSequences.Dequeue();
            if (toutesSequences.Count > MAX_HISTORIQUE) toutesSequences = toutesSequences.Skip(toutesSequences.Count - MAX_HISTORIQUE).ToList();
        }

        private string GetCategorieSequence(string typeSequence)
        {
            var mapping = new Dictionary<string, string> { 
                { "FA+", "Initiative Acheteuse" }, { "FA-", "Initiative Vendeuse" }, 
                { "FP+", "Absorption Acheteuse" }, { "FP-", "Absorption Vendeuse" }, 
                { "NEUTRE", "Équilibre" } 
            };
            return mapping.ContainsKey(typeSequence) ? mapping[typeSequence] : "Inconnu";
        }

        private double CalculerConfianceSequence()
        {
            double baseConfiance = 60.0;
            if (Math.Abs(deltaCourant) > 500) baseConfiance += 15;
            if (Math.Abs(lambdaCourant) > 400) baseConfiance += 15;
            if (Math.Abs(forceCourante) > 300) baseConfiance += 10;
            if (volumeCourant > 100000) baseConfiance += 10;
            return Math.Min(baseConfiance, 95.0);
        }

        private double CalculerVolatilite()
        {
            if (historiqueSequences.Count < 10) return 0;
            var forces = new List<double>();
            var liste = historiqueSequences.ToArray();
            for (int i = Math.Max(0, liste.Length - 10); i < liste.Length; i++)
                forces.Add(Math.Abs(liste[i].Force));
            double moyenne = forces.Average();
            double variance = 0;
            for (int i = 0; i < forces.Count; i++)
                variance += Math.Pow(forces[i] - moyenne, 2);
            variance /= forces.Count;
            return Math.Sqrt(variance);
        }

        private void ProcessMarketRegimeV3()
        {
            if (regimeClassifier == null) return;

            double[] currentSig = regimeClassifier.ExtractSignature();
            MarketRegime newRegime = regimeClassifier.ClassifyRegime(currentSig);
            
            // Calcul de la confiance par similarité avec l'historique récent
            double confidence = 0.5; // Valeur par défaut
            if (_regimeHistory.Count > 0)
            {
                double sumSim = 0;
                int count = 0;
                foreach (var cluster in _regimeHistory)
                {
                    if (cluster.Regime == newRegime)
                    {
                        sumSim += cluster.GetSimilarity(currentSig);
                        count++;
                    }
                }
                if (count > 0) confidence = sumSim / count;
            }

            // Mise à jour de l'état
            if (newRegime != _currentRegime)
            {
                _currentRegime = newRegime;
                _regimeConfidence = confidence;
                _regimeAdvice = GetRegimeAdvice(newRegime);
                
                // [V3.3] Silence noisy telegram regime change - handled by synthesis
                /*
                if (ActiverTelegram && !string.IsNullOrEmpty(TelegramChatId))
                {
                    string msg = string.Format("⚠️ CHANGEMENT DE RÉGIME : {0}\nConseil : {1}\nConfiance : {2:P0}", _currentRegime.ToString().ToUpper(), _regimeAdvice, _regimeConfidence);
                    SendTelegramMessage(msg, TelegramLogLevel.AlertesOnly);
                }
                */
            }
            else
            {
                // On affine la confiance même si le régime reste le même
                _regimeConfidence = (0.9 * _regimeConfidence) + (0.1 * confidence);
            }

            // Ajout au cluster d'historique
            var newCluster = new MarketRegimeCluster()
            {
                Regime = newRegime,
                Confidence = _regimeConfidence,
                Signature = currentSig
            };
            _regimeHistory.Add(newCluster);
            if (_regimeHistory.Count > MAX_REGIME_HISTORY) _regimeHistory.RemoveAt(0);

            // Mise à jour UI
            if (dashboardWindow != null)
            {
                _uiUpdatePending = true;
            }
        }

        private string GetRegimeAdvice(MarketRegime regime)
        {
            switch (regime)
            {
                case MarketRegime.TrendUp: return "Faveur aux achats. Chercher des retracements λ.";
                case MarketRegime.TrendDown: return "Faveur aux ventes. Chercher des retracements λ.";
                case MarketRegime.MeanReverting: return "Marché en range. Vendre les excès hauts, acheter les excès bas.";
                case MarketRegime.VolatileOpen: return "Forte volatilité. Réduire la taille de position, élargir les stops.";
                case MarketRegime.Choppy: return "Pas de direction. Rester à l'écart jusqu'à éclaircie.";
                default: return "Analyse en cours...";
            }
        }
        #endregion

        #region Analyse Dynamique des Évolutions
        private string GetEvolution(double[] values)
        {
            if (values.Length < 3) return "STABLE";
            if (values[0] < values[1] && values[1] < values[2]) return "CROISSANT";
            if (values[0] > values[1] && values[1] > values[2]) return "DECROISSANT";
            return "STABLE";
        }

        private string GetRelationDeltaLambda(string evolDelta, string evolLambda)
        {
            if (evolDelta == "CROISSANT" && evolLambda == "DECROISSANT") return "CONVERGENT";
            if (evolDelta == "DECROISSANT" && evolLambda == "CROISSANT") return "DIVERGENT";
            if (evolDelta == "CROISSANT" && evolLambda == "CROISSANT") return "CONFLIT";
            if (evolDelta == "DECROISSANT" && evolLambda == "DECROISSANT") return "ACCOMPAGNEMENT";
            return "NEUTRE";
        }

        private string GetMomentum(string evolForce)
        {
            if (evolForce == "CROISSANT") return "ACCELERATION";
            if (evolForce == "DECROISSANT") return "ESSOUFFLEMENT";
            return "STABLE";
        }

        private void AnalyserEvolutionsDynamiques()
        {
            var seqs = historiqueSequences.ToArray();
            if (seqs.Length < 3) return;
            
            var t1 = seqs[seqs.Length - 3];
            var t2 = seqs[seqs.Length - 2];
            var t3 = seqs[seqs.Length - 1];
            
            // [FIX-09] Réutilisation des buffers pré-alloués (évite GC à chaque tick)
            _deltaBuffer[0]  = t1.Delta;  _deltaBuffer[1]  = t2.Delta;  _deltaBuffer[2]  = t3.Delta;
            _lambdaBuffer[0] = t1.Lambda; _lambdaBuffer[1] = t2.Lambda; _lambdaBuffer[2] = t3.Lambda;
            _forceBuffer[0]  = t1.Force;  _forceBuffer[1]  = t2.Force;  _forceBuffer[2]  = t3.Force;
            
            evolutionDelta  = GetEvolution(_deltaBuffer);
            evolutionLambda = GetEvolution(_lambdaBuffer);
            evolutionForce  = GetEvolution(_forceBuffer);
            relationDeltaLambda = GetRelationDeltaLambda(evolutionDelta, evolutionLambda);
            momentumForce = GetMomentum(evolutionForce);
            
            UpdateEvolutionHistory();
            
            if (DebugMode && new Random().Next(50) == 0)
            {
                Print(string.Format("ÉVOLUTIONS: Δ={0}, λ={1}, F={2}", evolutionDelta, evolutionLambda, evolutionForce));
                Print(string.Format("RELATION: {0} | MOMENTUM: {1}", relationDeltaLambda, momentumForce));
            }
        }

        private string GenererLectureDynamiqueTexte(double conviction)
        {
            bool hauteConviction = conviction >= SeuilHauteConviction;
            
            if (hauteConviction)
            {
                if (relationDeltaLambda == "CONVERGENT" && momentumForce == "ACCELERATION")
                    return "🔥 SIGNAL FORT - Convergence HAUSSIÈRE avec accélération";
                if (relationDeltaLambda == "DIVERGENT" && momentumForce == "ACCELERATION")
                    return "⚠️ SIGNAL FORT - Divergence avec accélération";
                if (typeForceActuel.Contains("+") && forceCourante > 200)
                    return "🚀 SIGNAL TRÈS FORT - Initiative HAUSSIÈRE massive";
                if (typeForceActuel.Contains("-") && forceCourante < -200)
                    return "💀 SIGNAL TRÈS FORT - Initiative BAISSIÈRE massive";
            }
            
            if (relationDeltaLambda == "CONVERGENT" && momentumForce == "ACCELERATION")
                return "Accélération de l'initiative avec affaiblissement de la résistance";
            if (relationDeltaLambda == "CONVERGENT" && momentumForce == "ESSOUFFLEMENT")
                return "Initiative qui progresse mais Force qui s'essouffle";
            if (relationDeltaLambda == "DIVERGENT" && momentumForce == "ESSOUFFLEMENT")
                return "Épuisement de l'initiative, absorption qui prend le dessus";
            if (relationDeltaLambda == "DIVERGENT" && momentumForce == "ACCELERATION")
                return "Initiative qui faiblit mais absorption qui augmente";
            if (relationDeltaLambda == "CONFLIT" && momentumForce == "ACCELERATION")
                return "Conflit intense entre initiative et résistance";
            if (evolutionDelta == "STABLE" && evolutionLambda == "STABLE" && evolutionForce == "STABLE")
                return "Équilibre stable. Attendre un déséquilibre";
            
            return string.Format("Δ {0}, λ {1}, F {2}. {3}", evolutionDelta, evolutionLambda, evolutionForce, relationDeltaLambda);
        }
        #endregion

        #region V3.1 JIGSAW - Classification Order Flow AVEC CUMULS (13 Scénarios)
        private void ClassifierScenarioOrderFlow()
        {
            // [FIX-05] Réinitialisation obligatoire — évite de conserver l'ancien scénario
            // si aucun des 13 blocs ne matche (ex. données insuffisantes)
            currentScenario    = OrderFlowScenario.DivergenceWarning;
            scenarioDescription = "⚠️ ANALYSE EN COURS — Données insuffisantes pour classifier le scénario.";
            scenarioAdvice      = "🔍 ATTENDRE — Laisser se former un scénario clair avant d'agir.";

            double delta = deltaCourant;
            double lambda = lambdaCourant;
            double force = forceCourante;
            
            double absDelta = Math.Abs(delta);
            double absLambda = Math.Abs(lambda);
            double ratioDeltaLambda = absLambda > 0.01 ? absDelta / absLambda : (absDelta > 0 ? 999 : 1);
            
            bool scenarioTrouve = false;
            
            // ========== 1. 🚀 CLEAN TREND BULL ==========
            if (!scenarioTrouve && delta > 0 && lambda < 0 && 
                Math.Abs(delta) > 100 && Math.Abs(lambda) > 100 && 
                Math.Abs(force) < Math.Abs(delta) * 0.3)
            {
                currentScenario = OrderFlowScenario.CleanTrendBull;
                scenarioDescription = "🚀 TREND HAUSSIER PROPRE - Équilibre parfait entre TAKERS et MAKERS. Le prix monte sans friction.";
                
                if (cumulDelta > 0 && cumulLambda < 0 && cumulForce > 0)
                    scenarioDescription += "\n📊 CUMULS : ΣΔ > 0, Σλ < 0, ΣF > 0 → Confirmation long terme. La tendance haussière est durable.";
                else if (cumulDelta < 0 && cumulLambda > 0 && cumulForce < 0)
                    scenarioDescription += "\n⚠️ CUMULS : OPPOSÉS (ΣΔ < 0, Σλ > 0) → Le scénario haussier est un piège, les cumuls montrent une tendance baissière.";
                else
                    scenarioDescription += "\n⚠️ CUMULS : Non alignés → Vérifier la tendance de fond.";
                    
                scenarioAdvice = "✅ CONTINUATION LONG TERME - Tenir la position. Les cumuls confirment la tendance.";
                scenarioTrouve = true;
            }
            
            // ========== 2. 🔻 CLEAN TREND BEAR ==========
            else if (!scenarioTrouve && delta < 0 && lambda > 0 && 
                     Math.Abs(delta) > 100 && Math.Abs(lambda) > 100 && 
                     Math.Abs(force) < Math.Abs(delta) * 0.3)
            {
                currentScenario = OrderFlowScenario.CleanTrendBear;
                scenarioDescription = "🔻 TREND BAISSIER PROPRE - Équilibre parfait entre offre et absorption. Le prix baisse sans friction.";
                
                if (cumulDelta < 0 && cumulLambda > 0 && cumulForce < 0)
                    scenarioDescription += "\n📊 CUMULS : ΣΔ < 0, Σλ > 0, ΣF < 0 → Confirmation long terme. La tendance baissière est durable.";
                else if (cumulDelta > 0 && cumulLambda < 0 && cumulForce > 0)
                    scenarioDescription += "\n⚠️ CUMULS : OPPOSÉS (ΣΔ > 0, Σλ < 0) → Le scénario baissier est un piège, les cumuls montrent une tendance haussière.";
                else
                    scenarioDescription += "\n⚠️ CUMULS : Non alignés → Vérifier la tendance de fond.";
                    
                scenarioAdvice = "✅ CONTINUATION LONG TERME - Tenir la position. Les cumuls confirment la tendance.";
                scenarioTrouve = true;
            }
            
            // ========== 3. ⚖️ UNSTABLE EQUILIBRIUM ==========
            else if (!scenarioTrouve && ((delta > 0 && lambda < 0 && Math.Abs(absDelta - absLambda) < absDelta * 0.2) ||
                     (delta < 0 && lambda > 0 && Math.Abs(absDelta - absLambda) < absDelta * 0.2)))
            {
                currentScenario = OrderFlowScenario.UnstableEquilibrium;
                scenarioDescription = "⚖️ ÉQUILIBRE INSTABLE - Combat total entre agressifs et passifs. Zone de consolidation avant expansion.";
                
                if (Math.Abs(cumulDelta) < 500 && Math.Abs(cumulLambda) < 500 && Math.Abs(cumulForce) < 300)
                    scenarioDescription += "\n📊 CUMULS : ΣΔ ≈ 0, Σλ ≈ 0, ΣF ≈ 0 → Aucun camp ne domine sur la durée. Le breakout déterminera la tendance.";
                else if (cumulDelta > 0 && cumulLambda < 0)
                    scenarioDescription += "\n📊 CUMULS : HAUSSIERS (ΣΔ > 0, Σλ < 0) → Le breakout se fera très probablement à la hausse.";
                else if (cumulDelta < 0 && cumulLambda > 0)
                    scenarioDescription += "\n📊 CUMULS : BAISSIERS (ΣΔ < 0, Σλ > 0) → Le breakout se fera très probablement à la baisse.";
                else
                    scenarioDescription += "\n📊 CUMULS : Un camp domine → Le breakout ira dans le sens des cumuls.";
                    
                scenarioAdvice = "⏸️ ATTENDRE - Ne pas entrer. Attendre une cassure confirmée par les cumuls.";
                scenarioTrouve = true;
            }
            
            // ========== 4. ❌ ABSORPTION TRAP ==========
            else if (!scenarioTrouve && ((delta > 0 && lambda > 0 && absLambda > absDelta) ||
                     (delta < 0 && lambda < 0 && absLambda > absDelta)))
            {
                currentScenario = OrderFlowScenario.AbsorptionTrap;
                if (delta > 0 && lambda > 0)
                {
                    scenarioDescription = "❌ PIÈGE À ACHETEURS - Absorption vendeuse dominante. Les acheteurs se font piéger.";
                    if (cumulDelta < 0 && cumulLambda > 0 && cumulForce < 0)
                        scenarioDescription += "\n📊 CUMULS : ΣΔ < 0, Σλ > 0, ΣF < 0 → CONFIRMATION. Distribution en cours, les vendeurs dominent sur la durée.";
                    else
                        scenarioDescription += "\n⚠️ CUMULS : Vérifier l'alignement avec la tendance de fond.";
                    scenarioAdvice = "🔻 PRÉPARATION VENTE - Attendre épuisement pour short. Les cumuls indiquent la direction.";
                }
                else
                {
                    scenarioDescription = "❌ PIÈGE À VENDEURS - Absorption acheteuse dominante. Les vendeurs se font piéger.";
                    if (cumulDelta > 0 && cumulLambda < 0 && cumulForce > 0)
                        scenarioDescription += "\n📊 CUMULS : ΣΔ > 0, Σλ < 0, ΣF > 0 → CONFIRMATION. Accumulation en cours, les acheteurs dominent sur la durée.";
                    else
                        scenarioDescription += "\n⚠️ CUMULS : Vérifier l'alignement avec la tendance de fond.";
                    scenarioAdvice = "🔺 PRÉPARATION ACHAT - Attendre épuisement pour long. Les cumuls indiquent la direction.";
                }
                scenarioTrouve = true;
            }
            
            // ========== 5. 💀 FAKE BREAKOUT ==========
            else if (!scenarioTrouve && ((delta > 0 && lambda > 0 && absDelta > absLambda) ||
                     (delta < 0 && lambda < 0 && absDelta > absLambda)))
            {
                currentScenario = OrderFlowScenario.FakeBreakout;
                if (delta > 0 && lambda > 0)
                {
                    scenarioDescription = "💀 FAKE BREAKOUT HAUSSIER - Beaucoup d'acheteurs mais absorption dans le même sens. Piège de liquidité.";
                    if (cumulDelta < 0 && cumulLambda > 0 && cumulForce < 0)
                        scenarioDescription += "\n📊 CUMULS : ΣΔ < 0, Σλ > 0, ΣF < 0 → Le vrai mouvement est BAISSIER. Les cumuls sont opposés au breakout.";
                    else
                        scenarioDescription += "\n⚠️ CUMULS : Vérifier l'alignement.";
                    scenarioAdvice = "🔻 VENTE IMMÉDIATE - Distribution en cours. Entrer dans le sens des cumuls.";
                }
                else
                {
                    scenarioDescription = "💀 FAKE BREAKOUT BAISSIER - Beaucoup de vendeurs mais absorption dans le même sens. Piège de liquidité.";
                    if (cumulDelta > 0 && cumulLambda < 0 && cumulForce > 0)
                        scenarioDescription += "\n📊 CUMULS : ΣΔ > 0, Σλ < 0, ΣF > 0 → Le vrai mouvement est HAUSSIER. Les cumuls sont opposés au breakout.";
                    else
                        scenarioDescription += "\n⚠️ CUMULS : Vérifier l'alignement.";
                    scenarioAdvice = "🔺 ACHAT IMMÉDIAT - Accumulation en cours. Entrer dans le sens des cumuls.";
                }
                scenarioTrouve = true;
            }
            
            // ========== 6. 💤 WEAK MARKET ==========
            else if (!scenarioTrouve && absDelta < 50 && absLambda < 50 && Math.Abs(force) < 30)
            {
                currentScenario = OrderFlowScenario.WeakMarket;
                scenarioDescription = "💤 MARCHÉ MOU - Peu d'engagement, volume agressif faible. Période de faible volatilité.";
                
                if (Math.Abs(cumulDelta) < 200 && Math.Abs(cumulLambda) < 200 && Math.Abs(cumulForce) < 150)
                    scenarioDescription += "\n📊 CUMULS : ΣΔ, Σλ, ΣF sont faibles → Le marché dort. Aucune tendance durable.";
                else if (cumulDelta > 0)
                    scenarioDescription += "\n📊 CUMULS : Malgré le marché mou, les cumuls montrent une tendance HAUSSIÈRE de fond.";
                else if (cumulDelta < 0)
                    scenarioDescription += "\n📊 CUMULS : Malgré le marché mou, les cumuls montrent une tendance BAISSIÈRE de fond.";
                    
                scenarioAdvice = "⏸️ SORTIR ou ATTENDRE - Pas de tendance active. Attendre un réveil des cumuls et du volume.";
                scenarioTrouve = true;
            }
            
            // ========== 7. 🧱 PURE ABSORPTION ==========
            else if (!scenarioTrouve && ((delta > 0 && lambda > 0 && absLambda > absDelta * 3) ||
                     (delta < 0 && lambda < 0 && absLambda > absDelta * 3)))
            {
                currentScenario = OrderFlowScenario.PureAbsorption;
                scenarioDescription = "🧱 MUR MASSIF - Le carnet bloque complètement l'initiative. Un gros acteur empêche le mouvement.";
                
                if (Math.Abs(cumulLambda) > Math.Abs(cumulDelta) * 2)
                    scenarioDescription += "\n📊 CUMULS : Σλ est très grand par rapport à ΣΔ → Blocage institutionnel confirmé sur la durée. Quand le mur cédera, le mouvement sera violent.";
                else
                    scenarioDescription += "\n📊 CUMULS : Vérifier l'importance du mur sur la durée.";
                    
                scenarioAdvice = "🔍 SURVEILLER - Préparer une entrée dans la direction de ΣΔ. Le mur va céder.";
                scenarioTrouve = true;
            }
            
            // ========== 8. 🎯 STOP HUNT ==========
            else if (!scenarioTrouve && ((delta > 100 && lambda < -200) || (delta < -100 && lambda > 200)))
            {
                currentScenario = OrderFlowScenario.StopHunt;
                if (delta > 100 && lambda < -200)
                    scenarioDescription = "🎯 STOP HUNT BAISSIER - Chasse aux stops vendeurs, puis retournement haussier.";
                else
                    scenarioDescription = "🎯 STOP HUNT HAUSSIER - Chasse aux stops acheteurs, puis retournement baissier.";
                    
                if ((cumulDelta > 0 && cumulLambda < 0) || (cumulDelta < 0 && cumulLambda > 0))
                    scenarioDescription += "\n📊 CUMULS : ΣΔ et Σλ montrent la VRAIE direction. Ignorer le pic violent et suivre les cumuls.";
                else
                    scenarioDescription += "\n📊 CUMULS : Vérifier la tendance de fond après le stop hunt.";
                    
                scenarioAdvice = "🔄 PRÉPARER RETOURNEMENT - Entrer dans le sens des cumuls après le stop hunt.";
                scenarioTrouve = true;
            }
            
            // ========== 9. 📈 MOMENTUM CONTINUATION ==========
            else if (!scenarioTrouve && ((delta > 0 && lambda > 0 && delta > 50 && lambda > 50) ||
                     (delta < 0 && lambda < 0 && delta < -50 && lambda < -50)))
            {
                if (historiqueSequences.Count >= 3)
                {
                    var seqs = historiqueSequences.ToArray();
                    var t1 = seqs[seqs.Length - 3];
                    var t3 = seqs[seqs.Length - 1];
                    
                    bool momentumBuilding = Math.Abs(t3.Delta) > Math.Abs(t1.Delta) * 1.2 &&
                                            Math.Abs(t3.Lambda) > Math.Abs(t1.Lambda) * 1.2;
                    
                    if (momentumBuilding)
                    {
                        currentScenario = OrderFlowScenario.MomentumContinuation;
                        if (delta > 0)
                        {
                            scenarioDescription = "📈 MOMENTUM HAUSSIER - Initiative et absorption augmentent ensemble. La tendance accélère.";
                            scenarioAdvice = "🚀 RENFORCER LONG - Ajouter des positions. La tendance va se poursuivre.";
                        }
                        else
                        {
                            scenarioDescription = "📈 MOMENTUM BAISSIER - Initiative et absorption augmentent ensemble. La tendance accélère.";
                            scenarioAdvice = "🚀 RENFORCER SHORT - Ajouter des positions. La tendance va se poursuivre.";
                        }
                        
                        if (Math.Abs(cumulDelta) > Math.Abs(prevCumulDelta) * 1.1 &&
                            Math.Abs(cumulLambda) > Math.Abs(prevCumulLambda) * 1.1)
                            scenarioDescription += "\n📊 CUMULS : ΣΔ et Σλ augmentent → Accélération de la tendance principale confirmée. Les institutionnels ajoutent des positions.";
                        else
                            scenarioDescription += "\n📊 CUMULS : Vérifier l'accélération des cumuls.";
                            
                        scenarioTrouve = true;
                    }
                }
            }
            
            // ========== 10. 🔄 ABSORPTION EXHAUSTION ==========
            if (!scenarioTrouve && historiqueSequences.Count >= 5)
            {
                var seqs = historiqueSequences.ToArray();
                var t1 = seqs[seqs.Length - 5];
                var t5 = seqs[seqs.Length - 1];
                
                bool lambdaFading = Math.Abs(t5.Lambda) < Math.Abs(t1.Lambda) * 0.5;
                bool lambdaWasDominant = Math.Abs(t1.Lambda) > Math.Abs(t1.Delta) * 1.5;
                
                if (lambdaFading && lambdaWasDominant)
                {
                    currentScenario = OrderFlowScenario.AbsorptionExhaustion;
                    scenarioDescription = "🔄 ABSORPTION QUI S'ÉPUISE - Le mur d'ordres fond. L'initiative va reprendre.";
                    scenarioDescription += "\n📊 CUMULS : Σλ ralentit, ΣΔ continue → Le mur institutionnel s'épuise. La tendance va reprendre.";
                    scenarioAdvice = t5.Delta > 0 ? 
                        "🔺 PRÉPARER LONG - L'absorption vendeuse s'épuise. Entrer dans la direction de ΣΔ." :
                        "🔻 PRÉPARER SHORT - L'absorption acheteuse s'épuise. Entrer dans la direction de ΣΔ.";
                    scenarioTrouve = true;
                }
            }
            
            // ========== 11. 🔁 ABSORPTION FLIP ==========
            if (!scenarioTrouve && historiqueSequences.Count >= 3)
            {
                var seqs = historiqueSequences.ToArray();
                var t1 = seqs[seqs.Length - 3];
                var t3 = seqs[seqs.Length - 1];
                
                bool lambdaFlipped = (t1.Lambda > 50 && t3.Lambda < -50) || (t1.Lambda < -50 && t3.Lambda > 50);
                
                if (lambdaFlipped)
                {
                    currentScenario = OrderFlowScenario.AbsorptionFlip;
                    if (t3.Lambda > 0)
                    {
                        scenarioDescription = "🔁 FLIP HAUSSIER - L'absorption passe de vendeuse à acheteuse. Les acheteurs prennent le contrôle.";
                        scenarioAdvice = "🔺 ENTRÉE LONG - Les acheteurs dominent maintenant.";
                    }
                    else
                    {
                        scenarioDescription = "🔁 FLIP BAISSIER - L'absorption passe d'acheteuse à vendeuse. Les vendeurs prennent le contrôle.";
                        scenarioAdvice = "🔻 ENTRÉE SHORT - Les vendeurs dominent maintenant.";
                    }
                    scenarioDescription += "\n📊 CUMULS : Σλ a changé de signe → Changement de camp institutionnel confirmé. Les cumuls valident le flip.";
                    scenarioTrouve = true;
                }
            }
            
            // ========== 12. ⏱️ TIME PRESSURE ==========
            if (!scenarioTrouve && tickFrequency > 10 && volumeCourant > averageVolume * 2 && Math.Abs(forceCourante) > 100)
            {
                currentScenario = OrderFlowScenario.TimePressure;
                scenarioDescription = $"⏱️ PRESSION TEMPORELLE - Volume x{(double)volumeCourant / Math.Max(1, averageVolume):F1}, ticks en explosion ({tickFrequency:F0}/s). Décision imminente.";
                scenarioDescription += "\n📊 CUMULS : ΣΔ et Σλ sont actifs → La pression va faire exploser les cumuls. Le breakout sera violent.";
                scenarioAdvice = forceCourante > 0 ?
                    "⚡ PRÉPARER BREAKOUT HAUSSIER - Entrer dès la cassure." :
                    "⚡ PRÉPARER BREAKOUT BAISSIER - Entrer dès la cassure.";
                scenarioTrouve = true;
            }
            
            // ========== 13. 🧊 ICEBERG ORDER ==========
            if (!scenarioTrouve && absLambda > absDelta * 5 && volumeCourant > averageVolume * 1.5)
            {
                currentScenario = OrderFlowScenario.IcebergOrder;
                scenarioDescription = "🧊 ICEBERG DÉTECTÉ - Énorme absorption passive. Un gros acteur accumule ou distribue sans montrer son jeu.";
                if (Math.Abs(cumulLambda) > Math.Abs(cumulDelta) * 3)
                    scenarioDescription += "\n📊 CUMULS : Σλ est très grand par rapport à ΣΔ sur la durée → Confirmation. Un institutionnel cache son ordre.";
                else
                    scenarioDescription += "\n📊 CUMULS : Vérifier l'importance de l'absorption sur la durée.";
                scenarioAdvice = lambdaCourant > 0 ?
                    "🔺 ACCUMULATION - Un acheteur institutionnel absorbe. Suivre le mouvement." :
                    "🔻 DISTRIBUTION - Un vendeur institutionnel absorbe. Suivre le mouvement.";
                scenarioTrouve = true;
            }
            
            // ========== DÉFAUT : DIVERGENCE WARNING ==========
            if (!scenarioTrouve)
            {
                currentScenario = OrderFlowScenario.DivergenceWarning;
                scenarioDescription = "⚠️ DIVERGENCE - Signes de faiblesse de la tendance.";
                if (cumulDelta > 0 && cumulLambda < 0 && cumulForce > 0)
                    scenarioDescription += "\n📊 CUMULS : HAUSSIERS → La divergence est probablement temporaire, la tendance haussière reste valide.";
                else if (cumulDelta < 0 && cumulLambda > 0 && cumulForce < 0)
                    scenarioDescription += "\n📊 CUMULS : BAISSIERS → La divergence est probablement temporaire, la tendance baissière reste valide.";
                else if (Math.Abs(cumulDelta) < 500 && Math.Abs(cumulLambda) < 500)
                    scenarioDescription += "\n📊 CUMULS : Neutres → Aucune tendance claire, attendre confirmation.";
                else
                    scenarioDescription += "\n📊 CUMULS : Vérifier la tendance de fond.";
                scenarioAdvice = "🔍 SURVEILLER - Préparation à sortir ou inverser. Vérifier les cumuls pour confirmer.";
            }
            
            // ── Enrichissement GEX avancé ──────────────────────────────
            bool gexReinforced = EnrichirScenarioAvecGex(ref scenarioDescription, ref scenarioAdvice, currentScenario);
            if (!gexReinforced && GexZeroGammaFilter && convictionLecture < SeuilConviction * 1.2)
                currentScenario = OrderFlowScenario.DivergenceWarning;
            // ──────────────────────────────────────────────────────────

            // [V3.3] Unified Synthesis Call instead of immediate noisy alerts
            SynthesizeMarketCondition();

            // ========== MISE À JOUR DASHBOARD ==========
            if (dashboardWindow != null)
            {
                _uiUpdatePending = true;
            }
            
            // ========== [V3.3] SILENCED GRANULAR ALERTS ==========
            /*
            bool scenarioCritique = currentScenario == OrderFlowScenario.FakeBreakout || 
                                    currentScenario == OrderFlowScenario.AbsorptionTrap ||
                                    currentScenario == OrderFlowScenario.StopHunt ||
                                    currentScenario == OrderFlowScenario.AbsorptionFlip ||
                                    currentScenario == OrderFlowScenario.TimePressure ||
                                    currentScenario == OrderFlowScenario.IcebergOrder;
            
            if (scenarioCritique && (DateTime.Now - lastScenarioAlert).TotalSeconds > SCENARIO_ALERT_COOLDOWN)
            {
                if (ActiverAlertesSonores)
                {
                    string alertMsg = $"{GetScenarioIcon(currentScenario)} {GetScenarioName(currentScenario)} ! {scenarioAdvice}";
                    Alert("Pulse_JigsawAlert", Priority.High, alertMsg, "", 12, CouleurRetournement, Brushes.Black);
                }
                lastScenarioAlert = DateTime.Now;

                if (dashboardWindow != null)
                {
                    string shortMsg = scenarioDescription.Split('\n')[0];
                    dashboardWindow.AddLog(DateTime.Now.ToString("HH:mm:ss"),
                        Instrument.FullName, forceLecture.ToString("F0") + "%",
                        $"{shortMsg} - {scenarioAdvice}", CouleurRetournement);
                }

                // Telegram — Scénario critique
                SendTelegramMessage(string.Format(
                    "{0} <b>ALERTE SCÉNARIO CRITIQUE</b>\n📌 {1}  💰 {2:F2}\n🎯 <b>{3}</b>\n📝 {4}\n💡 {5}",
                    GetScenarioIcon(currentScenario), Instrument.FullName, Close[0],
                    GetScenarioName(currentScenario),
                    scenarioDescription.Split('\n')[0],
                    scenarioAdvice),
                    TelegramLogLevel.ScenariosOnly);
            }
            */
            // ========================================================
            
            // ========== CSV LOG ==========
            if (ActiverLoggerCSV && (DateTime.Now - dernierLogCSV).TotalSeconds >= 60)
            {
                try
                {
string line = string.Format("{0:yyyy-MM-dd};{0:HH:mm:ss};{1};{2:F0};{3:F0};{4:F0};{5:F0};{6:F3};{7:F2};{8:F1};{9:F0};{10};{11};{12};{13};{14};{15};{16};{17:F2};{18:F0};{19:F0};{20:F0}",
    DateTime.Now, typeForceActuel, forceLecture, delta, lambda, force, _regimeConfidence, 
    CalculerVolatilite(), tickFrequency, _lastFragilityDrop, currentScenario, scenarioAdvice,
    evolutionDelta, evolutionLambda, evolutionForce, relationDeltaLambda, momentumForce, Close[0],
    cumulDelta, cumulLambda, cumulForce);
                    File.AppendAllText(csvLogPath, line + "\n");
                }
                catch (Exception ex) { if (DebugMode) Print("Erreur CSV: " + ex.Message); }
                dernierLogCSV = DateTime.Now;
            }
            
            // ========== STOCKER LES CUMULS PRÉCÉDENTS ==========
            prevCumulDelta = cumulDelta;
            prevCumulLambda = cumulLambda;
            prevCumulForce = cumulForce;
        }

        private void SynthesizeMarketCondition()
        {
            // ── 1. ÉVALUATION DE LA STABILITÉ ──────────────────────
            bool scenarioStable = (currentScenario == lastSynthesizedScenario);
            bool regimeStable   = (_currentRegime == lastSynthesizedRegime);

            if (scenarioStable && regimeStable)
                 synthesisStabiliyCounter++;
            else
                 synthesisStabiliyCounter = 0;

            lastSynthesizedScenario = currentScenario;
            lastSynthesizedRegime   = _currentRegime;

            // ── 2. CONSTRUCTION DU RÉSUMÉ (3 POINTS) ───────────────
            
            // POINT A : CE QUE LE MARCHÉ A FAIT (CONTEXTE)
            string context = "";
            bool cumulAlign = (cumulDelta > 0 && cumulLambda < 0) || (cumulDelta < 0 && cumulLambda > 0);
            context = string.Format("Tendance de fond {0} ({1}). ", 
                (cumulDelta > 0 ? "HAUSSIÈRE" : "BAISSIÈRE"),
                (_currentRegime != MarketRegime.Unknown ? _currentRegime.ToString() : "Analyse en cours"));
            if (!cumulAlign) context += "Divergence détectée sur les records ATAF. ";
            else context += "Contexte institutionnel en phase avec les flux. ";
            synthesisContext = context;

            // POINT B : CE QUE LE MARCHÉ FAIT MAINTENANT (SITUATION)
            string situation = "";
            situation = string.Format("Scénario {0} détecté. ", GetScenarioName(currentScenario));
            situation += string.Format("Déséquilibre : {0} ({1}). ", 
                typeForceActuel, 
                (Math.Abs(forceCourante) > 200 ? "PRESSION FORTE" : "PRESSION MODÉRÉE"));
            if (ActiverGex && _gexLoaded) situation += string.Format("Régime GEX : {0}.", (_previousGexRegime ? "LONG GAMMA (Stabilisé)" : "SHORT GAMMA (Volatile)"));
            synthesisSituation = situation;

            // POINT C : CE QUE LE MARCHÉ EST SUSCEPTIBLE DE FAIRE (ANTICIPATION)
            string anticipation = "";
            bool isBullish = (cumulDelta > 0 && currentScenario == OrderFlowScenario.CleanTrendBull) || (currentScenario == OrderFlowScenario.AbsorptionFlip && deltaCourant > 0);
            bool isBearish = (cumulDelta < 0 && currentScenario == OrderFlowScenario.CleanTrendBear) || (currentScenario == OrderFlowScenario.AbsorptionFlip && deltaCourant < 0);
            bool isFragile = _lastFragilityDrop > SeuilChuteConviction || currentScenario == OrderFlowScenario.FakeBreakout || currentScenario == OrderFlowScenario.StopHunt;

            if (isFragile) anticipation = "🔥 HAUTE PROBABILITÉ DE RETOURNEMENT. Risque de cascade de stops. Surveiller le flux opposé.";
            else if (isBullish) anticipation = "🚀 CONTINUATION HAUSSIÈRE PROBABLE. Les cumuls et le flux instantané sont alignés. Expansion à prévoir.";
            else if (isBearish) anticipation = "💀 CONTINUATION BAISSIÈRE PROBABLE. Forte main-mise vendeuse confirmée. Poursuite de la chute.";
            else anticipation = "⏸️ INDÉCISION TECHNIQUE. Le marché cherche sa direction. Attendre une rupture de l'équilibre instable.";
            synthesisAnticipation = anticipation;

            // ── 3. DÉCLENCHEMENT DE L'ALERTE SYNTHÉTISÉE ───────────
            bool criticalChange = (currentScenario == OrderFlowScenario.FakeBreakout || currentScenario == OrderFlowScenario.StopHunt || currentScenario == OrderFlowScenario.AbsorptionFlip || currentScenario == OrderFlowScenario.IcebergOrder);
            bool cooldownOk = (DateTime.Now - lastSynthesisAlertTime).TotalSeconds > SYNTHESIS_COOLDOWN_S;

            if ((synthesisStabiliyCounter >= STABILITY_THRESHOLD || criticalChange) && cooldownOk)
            {
                TriggerUnifiedAlert();
                lastSynthesisAlertTime = DateTime.Now;
                synthesisStabiliyCounter = 0;
            }

            // Mise à jour de la lecture finale sur le dashboard (Focalisation Trajectoire / Anticipation)
            lectureFinale = string.Format(
                "🚀 [TRAJECTOIRE DU MARCHÉ - PULSE_OF] 🚀\n\n" +
                "Basé sur la synthèse du flux passé et présent, le scénario privilégié est :\n\n" +
                "🔮 {0}", 
                synthesisAnticipation);
        }

        private void TriggerUnifiedAlert()
        {
            string alertHeader = string.Format("🎯 TRAJECTOIRE PULSE_OF : {0}", GetScenarioName(currentScenario));
            string alertBody   = string.Format("ANTICIPATION: {0}", synthesisAnticipation);

            if (ActiverAlertesSonores)
            {
                Alert("Pulse_UnifiedSynthesis", Priority.High, alertHeader, "", 20, Brushes.Cyan, Brushes.Black);
            }

            if (dashboardWindow != null)
            {
                dashboardWindow.AddLog(DateTime.Now.ToString("HH:mm:ss"), "SYNTHÈSE", "CONFIDENTIEL", alertHeader, Brushes.Cyan);
            }

            // Telegram Unified Alert - Focalisation Trajectoire
            string tgMsg = string.Format(
                "🏛️ <b>TRAJECTOIRE DU MARCHÉ - {0}</b>\n\n" +
                "Basé sur l'analyse dynamique du flux (Passé/Présent) :\n\n" +
                "🔮 <b>ANTICIPATION :</b>\n<b>{1}</b>\n\n" +
                "<i>(Analyse complète traitée en arrière-plan)</i>",
                Instrument.FullName, synthesisAnticipation);

            SendTelegramMessage(tgMsg, TelegramLogLevel.SignauxOnly);
        }

        private string GetScenarioIcon(OrderFlowScenario scenario)
        {
            switch (scenario)
            {
                case OrderFlowScenario.CleanTrendBull: return "🚀";
                case OrderFlowScenario.CleanTrendBear: return "🔻";
                case OrderFlowScenario.UnstableEquilibrium: return "⚖️";
                case OrderFlowScenario.AbsorptionTrap: return "❌";
                case OrderFlowScenario.FakeBreakout: return "💀";
                case OrderFlowScenario.WeakMarket: return "💤";
                case OrderFlowScenario.PureAbsorption: return "🧱";
                case OrderFlowScenario.StopHunt: return "🎯";
                case OrderFlowScenario.MomentumContinuation: return "📈";
                case OrderFlowScenario.AbsorptionExhaustion: return "🔄";
                case OrderFlowScenario.AbsorptionFlip: return "🔁";
                case OrderFlowScenario.TimePressure: return "⏱️";
                case OrderFlowScenario.IcebergOrder: return "🧊";
                default: return "⚠️";
            }
        }

        private string GetScenarioName(OrderFlowScenario scenario)
        {
            switch (scenario)
            {
                case OrderFlowScenario.CleanTrendBull: return "TREND HAUSSIER PROPRE";
                case OrderFlowScenario.CleanTrendBear: return "TREND BAISSIER PROPRE";
                case OrderFlowScenario.UnstableEquilibrium: return "ÉQUILIBRE INSTABLE";
                case OrderFlowScenario.AbsorptionTrap: return "PIÈGE / ABSORPTION";
                case OrderFlowScenario.FakeBreakout: return "FAKE BREAKOUT";
                case OrderFlowScenario.WeakMarket: return "MARCHÉ MOU";
                case OrderFlowScenario.PureAbsorption: return "MUR MASSIF";
                case OrderFlowScenario.StopHunt: return "CHASSE AUX STOPS";
                case OrderFlowScenario.MomentumContinuation: return "ACCÉLÉRATION MOMENTUM";
                case OrderFlowScenario.AbsorptionExhaustion: return "ÉPUISEMENT ABSORPTION";
                case OrderFlowScenario.AbsorptionFlip: return "FLIP ABSORPTION";
                case OrderFlowScenario.TimePressure: return "PRESSION TEMPORELLE";
                case OrderFlowScenario.IcebergOrder: return "ICEBERG";
                default: return "DIVERGENCE";
            }
        }
        #endregion

        #region V2.3 - Fragilité et DeadZone
        private bool IsInDeadZone()
        {
            if (DeadZoneSecondes > 0 && (DateTime.Now - dernierSignalTemps).TotalSeconds < DeadZoneSecondes)
                return true;
            if (DeadZoneBarres > 0 && CurrentBar - dernierSignalNumBarre < DeadZoneBarres && dernierSignalNumBarre > 0)
                return true;
            return false;
        }

        private void UpdateDeadZone()
        {
            dernierSignalTemps = DateTime.Now;
            dernierSignalNumBarre = CurrentBar;
        }

        private void CheckFragility(double currentConviction)
        {
            if (!ActiverDetectionFragilite) return;
            
            double drop = _previousConviction - currentConviction;
            _lastFragilityDrop = drop;
            
            if (drop > SeuilChuteConviction && currentConviction < 70 && !_hasAlertedFragility)
            {
                string alertMsg = string.Format("⚠️ FRAGILITÉ : Conviction chute de {0:F0}% ({1:F0}% → {2:F0}%)", drop, _previousConviction, currentConviction);
                /*
                if (ActiverAlertesSonores)
                    Alert("Pulse_Fragility", Priority.High, alertMsg, "", 10, CouleurFragilite, Brushes.DarkRed);
                */
                if (DebugMode) Print(string.Format("[V3.2] {0}", alertMsg));
                // [V3.3] Silence noisy telegram
                /*
                SendTelegramMessage(string.Format(
                    "⚠️ <b>ALERTE FRAGILITÉ</b>\n📌 {0}\nConviction chute de <b>{1:F0}%</b> ({2:F0}% → {3:F0}%)\nSurveiller un retournement.",
                    Instrument.FullName, drop, _previousConviction, currentConviction),
                    TelegramLogLevel.AlertesOnly);
                */
                _hasAlertedFragility = true;
            }
            else if (drop < 10)
            {
                _hasAlertedFragility = false;
            }
            
            if (drop > SeuilRetournementViolent && !_hasAlertedViolentReversal)
            {
                /*
                string violentMsg = string.Format("💀💀💀 RETOURNEMENT VIOLENT ! Chute de {0:F0}% ({1:F0}% → {2:F0}%) - Prendre position OPPOSÉE immédiatement !", drop, _previousConviction, currentConviction);
                if (ActiverAlertesSonores)
                    Alert("Pulse_ViolentReversal", Priority.High, violentMsg, "", 15, CouleurRetournement, Brushes.Black);
                if (DebugMode) Print(string.Format("[V3.2] {0}", violentMsg));
                // Telegram — Retournement violent
                SendTelegramMessage(string.Format(
                    "💀💀💀 <b>RETOURNEMENT VIOLENT !</b>\n📌 {0}\nChute de <b>{1:F0}%</b> ({2:F0}% → {3:F0}%)\n🚨 Prendre position <b>OPPOSÉE</b> immédiatement !",
                    Instrument.FullName, drop, _previousConviction, currentConviction),
                    TelegramLogLevel.AlertesOnly);
                */
                _hasAlertedViolentReversal = true;
            }
            else if (drop < 20)
            {
                _hasAlertedViolentReversal = false;
            }
            
            _previousConviction = currentConviction;
        }

        private void UpdateEvolutionHistory()
        {
            historiqueEvolutionDelta.Enqueue(evolutionDelta);
            historiqueEvolutionLambda.Enqueue(evolutionLambda);
            historiqueEvolutionForce.Enqueue(evolutionForce);
            
            while (historiqueEvolutionDelta.Count > HISTORIQUE_EVOLUTIONS) historiqueEvolutionDelta.Dequeue();
            while (historiqueEvolutionLambda.Count > HISTORIQUE_EVOLUTIONS) historiqueEvolutionLambda.Dequeue();
            while (historiqueEvolutionForce.Count > HISTORIQUE_EVOLUTIONS) historiqueEvolutionForce.Dequeue();
        }

        private string GetLongTrend(Queue<string> history)
        {
            if (history.Count < HISTORIQUE_EVOLUTIONS) return "INSUFFISANT";
            if (history.All(h => h == "CROISSANT")) return "CROISSANT (tendance)";
            if (history.All(h => h == "DECROISSANT")) return "DECROISSANT (tendance)";
            return "VARIABLE";
        }
        #endregion

        // ═══════════════════════════════════════════════════════════════
        //  GEX — Fetch & Parse CBOE
        // ═══════════════════════════════════════════════════════════════

        private async System.Threading.Tasks.Task SafeGexFetchAsync()
        {
            try   { await FetchGexDataAsync(); }
            catch (Exception ex) { Print("[GEX] Erreur fetch initial : " + ex.Message); }
        }

        private async System.Threading.Tasks.Task FetchGexDataAsync()
        {
            if (!ActiverGex) return;
            if (_gexFetching) return;
            // [FIX-07] Intervalle minimum basé sur GexIntervalSecondes, pas hardcodé à 30
            int minInterval = Math.Min(30, GexIntervalSecondes);
            if ((DateTime.Now - _gexLastUpdate).TotalSeconds < minInterval && _gexLoaded) return;

            _gexFetching = true;
            try
            {
                _gexLastUpdate = DateTime.Now;
                System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;

                // [FIX-URL] Indices CBOE = préfixe underscore, ETFs = symbole direct
                string gexSym    = (CboeSymbol ?? "SPY").Trim().ToUpperInvariant();
                bool   gexIsIdx  = gexSym == "SPX" || gexSym == "NDX" || gexSym == "VIX" || gexSym == "RUT";
                string gexUrlSym = gexIsIdx ? "_" + gexSym : gexSym;
                string url = string.Format(
                    "https://cdn.cboe.com/api/global/delayed_quotes/options/{0}.json",
                    gexUrlSym);

                var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/122.0.0.0 Safari/537.36");
                request.Headers.TryAddWithoutValidation("Accept", "application/json, */*");

                var response = await _gexHttpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    Print(string.Format("[GEX] HTTP {0} — {1}", (int)response.StatusCode, url));
                    return;
                }

                string json = await response.Content.ReadAsStringAsync();
                if (string.IsNullOrEmpty(json) || json.Length < 500) return;

                ParseGexData(json);
            }
            catch (TaskCanceledException)
            {
                Print("[GEX] Timeout CBOE (15s).");
            }
            catch (Exception ex)
            {
                Print("[GEX] Erreur fetch : " + ex.Message);
            }
            finally
            {
                _gexFetching = false;
            }
        }

        private void ParseGexData(string json)
        {
            try
            {
                double totalCallOI = 0, totalPutOI = 0;
                int    parsed      = 0;
                bool   parsedWithJson = false;

                // Accumulateurs par strike pour niveaux avancés
                var strikeMap = new Dictionary<double, (double CallOI, double PutOI,
                                                        double CallVol, double PutVol,
                                                        double CallGamma, double PutGamma)>();

                // [FIX-12] Parsing Newtonsoft.Json
                try
                {
                    var root    = Newtonsoft.Json.Linq.JObject.Parse(json);
                    var options = root.SelectTokens("$..options[*]");
                    if (options != null)
                    {
                        double spotPrice = Close.Count > 0 ? Close[0] : 0;
                        foreach (var opt in options)
                        {
                            string optSym = opt["option"]?.ToString() ?? "";
                            if (optSym.Length < 15) continue;
                            char cpChar = optSym[optSym.Length - 9];
                            if (cpChar != 'C' && cpChar != 'P') continue;
                            bool isCall = (cpChar == 'C');

                            // Strike depuis symbole OCC (8 derniers chars = strike × 1000)
                            string strikePart = optSym.Substring(optSym.Length - 8);
                            double strike = 0;
                            if (double.TryParse(strikePart, System.Globalization.NumberStyles.Any,
                                System.Globalization.CultureInfo.InvariantCulture, out double strikeRaw))
                                strike = strikeRaw / 1000.0;

                            double oi = 0, vol = 0, iv = 0, gamma = 0;
                            if (opt["open_interest"] != null)
                                double.TryParse(opt["open_interest"].ToString(), System.Globalization.NumberStyles.Any,
                                    System.Globalization.CultureInfo.InvariantCulture, out oi);
                            if (opt["volume"] != null)
                                double.TryParse(opt["volume"].ToString(), System.Globalization.NumberStyles.Any,
                                    System.Globalization.CultureInfo.InvariantCulture, out vol);
                            if (opt["iv"] != null)
                                double.TryParse(opt["iv"].ToString(), System.Globalization.NumberStyles.Any,
                                    System.Globalization.CultureInfo.InvariantCulture, out iv);
                            if (opt["gamma"] != null)
                                double.TryParse(opt["gamma"].ToString(), System.Globalization.NumberStyles.Any,
                                    System.Globalization.CultureInfo.InvariantCulture, out gamma);

                            // Gamma via Black-Scholes si absent
                            if (gamma <= 0 && iv > 0 && strike > 0 && spotPrice > 0)
                                gamma = CalcGammaBS(spotPrice, strike, iv,
                                                    GexRiskFreeRate / 100.0, GexDte / 365.0);

                            if (oi > 0)
                            {
                                if (isCall) totalCallOI += oi; else totalPutOI += oi;
                                parsed++;
                            }

                            if (strike > 0)
                            {
                                if (!strikeMap.ContainsKey(strike))
                                    strikeMap[strike] = (0, 0, 0, 0, 0, 0);
                                var s = strikeMap[strike];
                                strikeMap[strike] = isCall
                                    ? (s.CallOI + oi, s.PutOI, s.CallVol + vol, s.PutVol, Math.Max(s.CallGamma, gamma), s.PutGamma)
                                    : (s.CallOI, s.PutOI + oi, s.CallVol, s.PutVol + vol, s.CallGamma, Math.Max(s.PutGamma, gamma));
                            }
                        }
                        if (parsed > 0) parsedWithJson = true;
                    }
                }
                catch { /* fallback Regex */ }

                // Fallback Regex
                if (!parsedWithJson)
                {
                    parsed = 0; totalCallOI = 0; totalPutOI = 0;
                    var symbolMatches = _gexTypeRegex.Matches(json);
                    if (symbolMatches.Count >= 5)
                    {
                        foreach (System.Text.RegularExpressions.Match m in symbolMatches)
                        {
                            string type  = m.Groups[3].Value == "C" ? "CALL" : "PUT";
                            int    start = Math.Max(0, m.Index - 150);
                            int    len   = Math.Min(json.Length - start, 600);
                            var    mOI   = _gexOiRegex.Match(json.Substring(start, len));
                            if (!mOI.Success) continue;
                            if (!double.TryParse(mOI.Groups[1].Value,
                                    System.Globalization.NumberStyles.Any,
                                    System.Globalization.CultureInfo.InvariantCulture, out double oi)) continue;
                            if (oi < 0) continue;
                            if (type == "CALL") totalCallOI += oi; else totalPutOI += oi;
                            parsed++;
                        }
                    }
                    else
                    {
                        var typeMatches = _gexTypeAltRegex.Matches(json);
                        foreach (System.Text.RegularExpressions.Match m in typeMatches)
                        {
                            string typeRaw = m.Groups[1].Value.ToUpperInvariant();
                            string type    = (typeRaw == "C" || typeRaw == "CALL") ? "CALL" : "PUT";
                            int    start   = Math.Max(0, m.Index - 50);
                            int    len     = Math.Min(json.Length - start, 400);
                            var    mOI     = _gexOiRegex.Match(json.Substring(start, len));
                            if (!mOI.Success) continue;
                            if (!double.TryParse(mOI.Groups[1].Value,
                                    System.Globalization.NumberStyles.Any,
                                    System.Globalization.CultureInfo.InvariantCulture, out double oi)) continue;
                            if (oi < 0) continue;
                            if (type == "CALL") totalCallOI += oi; else totalPutOI += oi;
                            parsed++;
                        }
                    }
                }

                if (parsed == 0) return;

                // [FIX-03] Guard division par zéro totalOI
                double totalOI = totalCallOI + totalPutOI;
                if (totalOI <= 0) { Print("[GEX] OI total nul — données ignorées."); return; }

                _gexCallPct = Math.Round((totalCallOI / totalOI) * 100, 1);
                _gexPutPct  = Math.Round((totalPutOI  / totalOI) * 100, 1);

                // Calcul niveaux avancés si données par strike disponibles
                if (strikeMap.Count >= 5)
                    CalcAdvancedGexLevels(strikeMap, Close.Count > 0 ? Close[0] : 0);

                // [FIX-02] Détection Flip GEX
                bool currentRegimeIsLong = (_gexCallPct >= _gexPutPct);
                bool isFlip = false;
                if (!_gexRegimeInitialised)
                {
                    _previousGexRegime    = currentRegimeIsLong;
                    _gexRegimeInitialised = true;
                }
                else if (_previousGexRegime != currentRegimeIsLong)
                {
                    if ((DateTime.Now - _lastFlipAlert).TotalSeconds > FLIP_ALERT_COOLDOWN_S)
                    {
                        isFlip = true;
                        _lastFlipAlert = DateTime.Now;
                        string flipMsg = currentRegimeIsLong
                            ? "⚡ FLIP GEX → LONG GAMMA (Calls > Puts)"
                            : "⚡ FLIP GEX → SHORT GAMMA (Puts > Calls)";
                        Print(string.Format("[GEX] {0} — {1}", CboeSymbol, flipMsg));
                        if (ActiverAlertesSonores)
                            Alert("GEX_FLIP", Priority.High, flipMsg,
                                  NinjaTrader.Core.Globals.InstallDir + @"\sounds\Alert1.wav",
                                  10, Brushes.Yellow, Brushes.Black);
                        if (dashboardWindow != null)
                            dashboardWindow.AddLog(DateTime.Now.ToString("HH:mm:ss"),
                                CboeSymbol ?? "GEX", "FLIP", flipMsg,
                                currentRegimeIsLong
                                    ? new SolidColorBrush(Color.FromRgb(0, 210, 120))
                                    : new SolidColorBrush(Color.FromRgb(220, 60, 60)));
                        // Telegram — Flip GEX
                        SendTelegramMessage(string.Format(
                            "⚡ <b>FLIP GEX DÉTECTÉ</b>\n📌 {0}  Symbole : {1}\n🔄 Nouveau régime : <b>{2}</b>\n⚠️ Changement de régime gamma — Adapter la stratégie.",
                            Instrument.FullName,
                            CboeSymbol ?? "GEX",
                            currentRegimeIsLong ? "LONG GAMMA 🟢 (amortisseur)" : "SHORT GAMMA 🔴 (amplificateur)"),
                            TelegramLogLevel.AlertesOnly);
                    }
                    _previousGexRegime = currentRegimeIsLong;
                }

                _gexLoaded = true;

                Print(string.Format("[GEX] {0} — Calls {1:F1}% / Puts {2:F1}% — CW:{3:F0} PW:{4:F0} ZG:{5:F0} VTR:{6:F2} ({7} options){8}",
                    CboeSymbol, _gexCallPct, _gexPutPct,
                    _gexCallWall, _gexPutWall, _gexZeroGamma, _gexVtRatio,
                    parsed, isFlip ? " ⚡ FLIP!" : ""));

                if (dashboardWindow != null)
                {
                    _isGexFlipPending = isFlip;
                    _uiUpdatePending = true;
                }

                if (GexShowLevelsOnChart && ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() => DrawGexLevels());
                }
                else if (ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() => {
                        RemoveDrawObject("GEX_CW"); RemoveDrawObject("GEX_CW_TXT");
                        RemoveDrawObject("GEX_PW"); RemoveDrawObject("GEX_PW_TXT");
                        RemoveDrawObject("GEX_ZG"); RemoveDrawObject("GEX_ZG_TXT");
                        RemoveDrawObject("GEX_LG"); RemoveDrawObject("GEX_LG_TXT");
                        RemoveDrawObject("GEX_CB"); RemoveDrawObject("GEX_CB_TXT");
                        RemoveDrawObject("GEX_VTC"); RemoveDrawObject("GEX_VTC_TXT");
                        RemoveDrawObject("GEX_VTP"); RemoveDrawObject("GEX_VTP_TXT");
                    });
                }
            }
            catch (Exception ex) { Print(string.Format("[GEX] Erreur parsing : {0}", ex.Message)); }
        }

        private void DrawGexLevels()
        {
            if (ChartControl == null) return;

            // Suppression des anciens niveaux et étiquettes
            RemoveDrawObject("GEX_CW"); RemoveDrawObject("GEX_CW_TXT");
            RemoveDrawObject("GEX_PW"); RemoveDrawObject("GEX_PW_TXT");
            RemoveDrawObject("GEX_ZG"); RemoveDrawObject("GEX_ZG_TXT");
            RemoveDrawObject("GEX_LG"); RemoveDrawObject("GEX_LG_TXT");
            RemoveDrawObject("GEX_CB"); RemoveDrawObject("GEX_CB_TXT");
            RemoveDrawObject("GEX_VTC"); RemoveDrawObject("GEX_VTC_TXT");
            RemoveDrawObject("GEX_VTP"); RemoveDrawObject("GEX_VTP_TXT");

            if (!GexShowLevelsOnChart) return;

            SimpleFont font = new SimpleFont("Arial", 11) { Bold = true };

            if (_gexCallWall > 0)
            {
                Draw.HorizontalLine(this, "GEX_CW", _gexCallWall, new SolidColorBrush(Color.FromRgb(0, 180, 0)), DashStyleHelper.Dash, 2);
                Draw.Text(this, "GEX_CW_TXT", false, "CW: Call Wall (Résistance)", 2, _gexCallWall, 15, new SolidColorBrush(Color.FromRgb(0, 180, 0)), font, TextAlignment.Right, Brushes.Transparent, Brushes.Transparent, 0);
            }

            if (_gexPutWall > 0)
            {
                Draw.HorizontalLine(this, "GEX_PW", _gexPutWall, new SolidColorBrush(Color.FromRgb(220, 60, 60)), DashStyleHelper.Dash, 2);
                Draw.Text(this, "GEX_PW_TXT", false, "PW: Put Wall (Support)", 2, _gexPutWall, 15, new SolidColorBrush(Color.FromRgb(220, 60, 60)), font, TextAlignment.Right, Brushes.Transparent, Brushes.Transparent, 0);
            }

            if (_gexZeroGamma > 0)
            {
                Draw.HorizontalLine(this, "GEX_ZG", _gexZeroGamma, new SolidColorBrush(Color.FromRgb(255, 200, 0)), DashStyleHelper.Solid, 2);
                Draw.Text(this, "GEX_ZG_TXT", false, "ZG: Zero Gamma (Pivot L/S)", 2, _gexZeroGamma, 15, new SolidColorBrush(Color.FromRgb(255, 200, 0)), font, TextAlignment.Right, Brushes.Transparent, Brushes.Transparent, 0);
            }

            if (_gexLargeGamma > 0)
            {
                Draw.HorizontalLine(this, "GEX_LG", _gexLargeGamma, new SolidColorBrush(Color.FromRgb(180, 0, 220)), DashStyleHelper.Dot, 1);
                Draw.Text(this, "GEX_LG_TXT", false, "LG: Large Gamma (Friction)", 2, _gexLargeGamma, 15, new SolidColorBrush(Color.FromRgb(180, 0, 220)), font, TextAlignment.Right, Brushes.Transparent, Brushes.Transparent, 0);
            }

            if (_gexCallBridge > 0)
            {
                Draw.HorizontalLine(this, "GEX_CB", _gexCallBridge, new SolidColorBrush(Color.FromRgb(0, 140, 220)), DashStyleHelper.DashDot, 1);
                Draw.Text(this, "GEX_CB_TXT", false, "CB: Call Bridge (Mur Inst.)", 2, _gexCallBridge, 15, new SolidColorBrush(Color.FromRgb(0, 140, 220)), font, TextAlignment.Right, Brushes.Transparent, Brushes.Transparent, 0);
            }

            if (_gexVtCall > 0)
            {
                Draw.HorizontalLine(this, "GEX_VTC", _gexVtCall, new SolidColorBrush(Color.FromRgb(0, 220, 100)), DashStyleHelper.Dot, 1);
                Draw.Text(this, "GEX_VTC_TXT", false, "VT-C: Volume Call", 2, _gexVtCall, 15, new SolidColorBrush(Color.FromRgb(0, 220, 100)), font, TextAlignment.Right, Brushes.Transparent, Brushes.Transparent, 0);
            }

            if (_gexVtPut > 0)
            {
                Draw.HorizontalLine(this, "GEX_VTP", _gexVtPut, new SolidColorBrush(Color.FromRgb(220, 100, 100)), DashStyleHelper.Dot, 1);
                Draw.Text(this, "GEX_VTP_TXT", false, "VT-P: Volume Put", 2, _gexVtPut, 15, new SolidColorBrush(Color.FromRgb(220, 100, 100)), font, TextAlignment.Right, Brushes.Transparent, Brushes.Transparent, 0);
            }

            ForceRefresh();
        }
                // ═══════════════════════════════════════════════════════════════

        private void CalcAdvancedGexLevels(
            Dictionary<double, (double CallOI, double PutOI,
                                double CallVol, double PutVol,
                                double CallGamma, double PutGamma)> strikeMap,
            double spotPrice)
        {
            if (strikeMap.Count == 0 || spotPrice <= 0) return;
            var strikes = strikeMap.Keys.OrderBy(k => k).ToList();

            var gexByStrike = new Dictionary<double, double>(strikeMap.Count);
            double cwGex = double.MinValue, cwStrike = 0;
            double pwGex = double.MaxValue, pwStrike = 0;
            double lgAbsGex = 0, lgStrike = 0;
            double cbTotalOI = 0, cbStrike = 0;
            double vtcVol = 0, vtcStrike = 0;
            double vtpVol = 0, vtpStrike = 0;
            double zeroGamma = 0;
            bool   zeroFound = false;

            foreach (double k in strikes)
            {
                var s = strikeMap[k];
                double netGex = s.CallGamma * s.CallOI * spotPrice
                              - s.PutGamma  * s.PutOI  * spotPrice;
                gexByStrike[k] = netGex;

                if (k >= spotPrice && netGex > cwGex) { cwGex = netGex; cwStrike = k; }
                if (k <= spotPrice && netGex < pwGex) { pwGex = netGex; pwStrike = k; }
                double absGex = Math.Abs(netGex);
                if (absGex > lgAbsGex) { lgAbsGex = absGex; lgStrike = k; }
                double totalStrikeOI = s.CallOI + s.PutOI;
                if (totalStrikeOI > cbTotalOI) { cbTotalOI = totalStrikeOI; cbStrike = k; }
                if (s.CallVol > vtcVol) { vtcVol = s.CallVol; vtcStrike = k; }
                if (s.PutVol  > vtpVol) { vtpVol = s.PutVol;  vtpStrike = k; }
            }

            double prevCumul = 0;
            foreach (double k in strikes)
            {
                double prev = prevCumul;
                prevCumul += gexByStrike[k];
                if (!zeroFound && prev <= 0 && prevCumul > 0)
                {
                    int idx = strikes.IndexOf(k);
                    double kPrev = idx > 0 ? strikes[idx - 1] : k;
                    double denom = Math.Abs(prev) + Math.Abs(prevCumul);
                    zeroGamma = denom > 0
                        ? kPrev + (k - kPrev) * Math.Abs(prev) / denom
                        : k;
                    zeroFound = true;
                }
            }
            if (!zeroFound) zeroGamma = spotPrice;

            double vtRatio = vtpVol > 0 ? vtcVol / vtpVol : (vtcVol > 0 ? 99.0 : 1.0);

            lock (dataLock)
            {
                _gexCallWall    = cwStrike;
                _gexPutWall     = pwStrike;
                _gexZeroGamma   = Math.Round(zeroGamma, 2);
                _gexLargeGamma  = lgStrike;
                _gexCallBridge  = cbStrike;
                _gexVtCall      = vtcStrike;
                _gexVtPut       = vtpStrike;
                _gexVtRatio     = Math.Round(vtRatio, 2);
                _gexLevelsReady = true;
            }
        }

        private double CalcGammaBS(double S, double K, double iv, double r, double T)
        {
            try
            {
                if (S <= 0 || K <= 0 || iv <= 0.001 || T <= 0) return 0;
                double d1 = (Math.Log(S / K) + (r + 0.5 * iv * iv) * T) / (iv * Math.Sqrt(T));
                double nd1 = Math.Exp(-0.5 * d1 * d1) / Math.Sqrt(2 * Math.PI);
                double gamma = nd1 / (S * iv * Math.Sqrt(T));
                return double.IsNaN(gamma) || double.IsInfinity(gamma) ? 0 : gamma;
            }
            catch { return 0; }
        }

        private bool EnrichirScenarioAvecGex(ref string description, ref string advice,
                                              OrderFlowScenario scenario)
        {
            if (!ActiverGex || !_gexLevelsReady) return true;
            double spot = Close.Count > 0 ? Close[0] : 0;
            if (spot <= 0) return true;

            bool aboveZG         = spot > _gexZeroGamma;
            bool nearCW          = _gexCallWall > 0 && Math.Abs(spot - _gexCallWall) / spot < 0.002;
            bool nearPW          = _gexPutWall  > 0 && Math.Abs(spot - _gexPutWall)  / spot < 0.002;
            bool vtCallDominates = _gexVtRatio > 1.5;
            bool vtPutDominates  = _gexVtRatio < 0.67;

            description += string.Format(
                "\n⚡ GEX : ZG={0:F0} | CW={1:F0} | PW={2:F0} | VTR={3:F2} ({4})",
                _gexZeroGamma, _gexCallWall, _gexPutWall, _gexVtRatio,
                vtCallDominates ? "CALLS dominent" : vtPutDominates ? "PUTS dominent" : "Équilibré");

            if (GexZeroGammaFilter)
            {
                switch (scenario)
                {
                    case OrderFlowScenario.CleanTrendBull:
                    case OrderFlowScenario.MomentumContinuation:
                        if (!aboveZG) { advice += " ⚠️ Prix SOUS Zero Gamma → Short Gamma amplifie. Stops serrés."; return false; }
                        break;
                    case OrderFlowScenario.CleanTrendBear:
                        if (aboveZG)  { advice += " ⚠️ Prix AU-DESSUS Zero Gamma → Long Gamma freine la baisse."; return false; }
                        break;
                    case OrderFlowScenario.FakeBreakout:
                        if (nearCW && !vtCallDominates) { advice += " 🎯 Cassure CW sans volume Call → Rejet probable !"; return true; }
                        if (nearPW && !vtPutDominates)  { advice += " 🎯 Cassure PW sans volume Put → Rebond probable !";  return true; }
                        break;
                    case OrderFlowScenario.AbsorptionTrap:
                        if (nearPW && vtPutDominates) { advice += " 🔺 Put Wall + Vol Puts dominant → Accumulation confirmée !"; return true; }
                        break;
                    case OrderFlowScenario.PureAbsorption:
                        if (nearCW && _gexCallBridge > 0 && Math.Abs(spot - _gexCallBridge) / spot < 0.003)
                        { advice += " 🧱 CW = Call Bridge → Mur institutionnel double. Retournement hautement probable."; return true; }
                        break;
                }
            }
            return true;
        }

        // ═══════════════════════════════════════════════════════════════

        private void ResetCumulsATAF()
        {
            lock (dataLock)
            {
                cumulDelta = 0;
                cumulLambda = 0;
                cumulForce = 0;
                prevCumulDelta = 0;
                prevCumulLambda = 0;
                prevCumulForce = 0;
                lastCumulReset = DateTime.Now;
                
                if (DebugMode) Print(string.Format("[V3.2] Cumuls ATAF réinitialisés à {0:HH:mm:ss}", lastCumulReset));
            }
        }
        // ========== VOTRE MÉTHODE ICI ==========
        private string EvaluerSanteTendance()
        {
            double balance = forceCourante;
            double absBalance = Math.Abs(balance);
            
            if (absBalance < 100)
                return "✅ TENDANCE SAINE - Équilibre parfait entre TAKERS et MAKERS";
            else if (absBalance < 300)
                return "⚠️ TENDANCE STABLE - Léger déséquilibre, mais acceptable";
            else if (absBalance < 600)
                return "🔴 TENDANCE FRAGILE - Déséquilibre important, risque de retournement";
            else
                return "💀 TENDANCE CRITIQUE - Déséquilibre extrême, retournement imminent";
        }
      
        private void GenererLectureDynamique()
        {
            if (historiqueSequences.Count < 3) return;
            
            var seqs = historiqueSequences.ToArray();
            var t3 = seqs[seqs.Length - 1];
            
            double volatilite = CalculerVolatilite();
            double confianceML = _regimeConfidence;
            
            string dominance = typeForceActuel.Contains("+") ? "HAUSSIER" : typeForceActuel.Contains("-") ? "BAISSIER" : "NEUTRE";
            
            double conviction = (Math.Abs(forceCourante) / 100.0) * 0.4 + tauxEfficacite * 0.3 + confianceML * 0.3;
            conviction = Math.Min(0.95, Math.Max(0.05, conviction));
            
            convictionLecture = conviction;
            forceLecture = (int)(conviction * 100);
            
            string lectureBase = GenererLectureDynamiqueTexte(conviction);
            
            string contexte = "";
            if (Math.Abs(acceleration) > 0.3)
                contexte += acceleration > 0 ? " Accélération des transactions." : " Décélération des transactions.";
            
            lectureFinale = lectureBase + contexte;
            
            bool inDeadZone = IsInDeadZone();
            
            CheckFragility(forceLecture);
            
            if (!inDeadZone && forceLecture >= SeuilMinimumLog && dominance != "NEUTRE" && (CurrentBar != dernierLogBar || dominance != dernierLogDominance))
            {
                dernierLogBar = CurrentBar;
                dernierLogDominance = dominance;
                
                if (dashboardWindow != null)
                {
                    string logMessage = string.Format("{0} | {1}", dominance, currentScenario);
                    if (_lastFragilityDrop > SeuilRetournementViolent)
                        logMessage = string.Format("💀 RETOURNEMENT VIOLENT ! {0} (Chute: {1:F0}%)", logMessage, _lastFragilityDrop);
                    
                    Brush textColor = new SolidColorBrush(Color.FromRgb(203, 213, 225));
                    textColor.Freeze();
                    if (forceLecture >= SeuilConvictionLogColor)
                    {
                        if (dominance == "HAUSSIER") textColor = CouleurLogHaussier;
                        else if (dominance == "BAISSIER") textColor = CouleurLogBaissier;
                    }
                    
                    dashboardWindow.AddLog(DateTime.Now.ToString("HH:mm:ss"), Instrument.FullName, forceLecture.ToString("F0") + "%", logMessage, textColor);
                }
            }

            if (!inDeadZone && forceLecture >= SeuilConviction)
            {
                bool doSendTelegram = CurrentBar != dernierBarreSignal;
                if (doSendTelegram)
                {
                    totalLectures++;
                    dernierBarreSignal = CurrentBar;
                    dernierSignalTime = DateTime.Now;
                    dernierSignalBar = CurrentBar;
                    UpdateDeadZone();

                    if (ActiverAlertesSonores) DeclencherAlerte(dominance, forceLecture, _lastFragilityDrop);
                    if (DebugMode) Print(string.Format("LECTURE #{0}: {1} | Conviction: {2}%", totalLectures, lectureFinale, forceLecture));

                    // Telegram — Signal
                    string dirEmoji = dominance == "HAUSSIER" ? "🟢🔺" : dominance == "BAISSIER" ? "🔴🔻" : "⚪";
                    string gexCtx   = _gexLevelsReady
                        ? string.Format("\n⚡ GEX : ZG={0:F0} | CW={1:F0} | PW={2:F0} | VTR={3:F2}",
                            _gexZeroGamma, _gexCallWall, _gexPutWall, _gexVtRatio)
                        : "";
                    SendTelegramMessage(string.Format(
                        "{0} <b>SIGNAL {1}</b>\n📌 {2}  💰 {3:F2}\n🎯 Conviction : <b>{4}%</b>\n📊 {5}{6}\n💡 {7}",
                        dirEmoji, dominance, Instrument.FullName, Close[0],
                        forceLecture, GetScenarioName(currentScenario), gexCtx, scenarioAdvice),
                        TelegramLogLevel.SignauxOnly);
                }
            }
        }

        private void DeclencherAlerte(string direction, int force, double fragilityDrop)
        {
            string messageAlerte = string.Format("LECTURE {0} - Conviction: {1}%", direction, force);
            if (fragilityDrop > SeuilRetournementViolent)
                messageAlerte = string.Format("💀 RETOURNEMENT VIOLENT ! {0} (Chute: {1:F0}%) | {2}", messageAlerte, fragilityDrop, currentScenario);
            else if (fragilityDrop > SeuilChuteConviction)
                messageAlerte = string.Format("⚠️ FRAGILITÉ - {0} (Chute: {1:F0}%) | {2}", messageAlerte, fragilityDrop, currentScenario);
                
            if (ActiverAlertesSonores) Alert("Pulse_OF_Alert", Priority.High, messageAlerte, "", 10, Brushes.White, Brushes.DarkBlue);
        }

        private void AfficherLectures()
        {
            try
            {
                _lastDominance = typeForceActuel.Contains("+") ? "HAUSSIER" : (typeForceActuel.Contains("-") ? "BAISSIER" : "NEUTRE");
                _lastDomColor = typeForceActuel.Contains("+") ? CouleurHaussier : (typeForceActuel.Contains("-") ? CouleurBaissier : CouleurNeutre);
                
                _lastFragilityText = "";
                _lastViolentText = "";
                
                if (_lastFragilityDrop > SeuilRetournementViolent)
                {
                    _lastViolentText = string.Format("💀💀💀 RETOURNEMENT VIOLENT ! Chute de {0:F0}% - Prendre position OPPOSÉE !!!", _lastFragilityDrop);
                }
                else if (_hasAlertedFragility)
                {
                    _lastFragilityText = string.Format("⚠️ FRAGILITÉ - Chute > {0}% (dernière: {1:F0}%)", SeuilChuteConviction, _lastFragilityDrop);
                }

                double maxAbs = Math.Max(Math.Abs(deltaCourant), Math.Max(Math.Abs(lambdaCourant), Math.Abs(forceCourante)));
                if (maxAbs < 0.01) maxAbs = 1;

                _lastDeltaPct = (Math.Abs(deltaCourant) / maxAbs) * 100;
                _lastLambdaPct = (Math.Abs(lambdaCourant) / maxAbs) * 100;
                _lastForcePct = (Math.Abs(forceCourante) / maxAbs) * 100;

                _lastPressionPct = Math.Min(100, (tickFrequency * 10.0) + (_lastForcePct * 0.3));
                _uiUpdatePending = true;

                if (AfficherStats)
                {
                    string longTrendDelta = GetLongTrend(historiqueEvolutionDelta);
                    string longTrendLambda = GetLongTrend(historiqueEvolutionLambda);
                    string longTrendForce = GetLongTrend(historiqueEvolutionForce);
                    string trendText = string.Format("📈 TENDANCES LONGUES:\nΔ: {0}\nλ: {1}\nF: {2}", longTrendDelta, longTrendLambda, longTrendForce);
                    Draw.TextFixed(this, "LongTrends", trendText, TextPosition.BottomLeft, Brushes.Gold, new SimpleFont("Consolas", 9), Brushes.Transparent, Brushes.Black, 15);
                }
            }
            catch (Exception ex) { if (DebugMode) Print("Erreur AfficherLectures: " + ex.Message); }
        }

        private void VerifierSauvegardeAuto()
        {
            if (!ActiverSauvegardeAuto || !initialise) return;
            if ((DateTime.Now - derniereSauvegarde).TotalMinutes >= IntervalleSauvegarde)
            {
                derniereSauvegarde = DateTime.Now;
                if (DebugMode) Print("Sauvegarde auto effectuée");
            }
        }

        #region Méthodes publiques

        // ── Snapshot thread-safe pour ATAF_Trigger (conforme ATAF PowerMeter) ──
        public struct PulseSnapshot
        {
            public double Difference;
            public double Delta;
            public double Lambda;
            public string State;
            public bool   AbsorptionDetected;
        }

        public PulseSnapshot GetSnapshot()
        {
            lock (dataLock)
            {
                return new PulseSnapshot
                {
                    Difference         = forceCourante,
                    Delta              = deltaCourant,
                    Lambda             = lambdaCourant,
                    State              = typeForceActuel,
                    AbsorptionDetected = currentScenario == OrderFlowScenario.AbsorptionTrap
                };
            }
        }

        // ── Snapshot GEX thread-safe pour ATAF_Trigger (conforme ATAF GEX) ──
        public struct PulseGEXSnapshot
        {
            public ContexteGEX Contexte;
            public bool        AboveZeroGamma;
            public bool        BelowZeroGamma;
            public bool        NearCW;
            public bool        NearPW;
            public bool        Disponible;
        }

        public PulseGEXSnapshot GetGEXSnapshot(int toleranceMurTicks)
        {
            lock (dataLock)
            {
                if (!_gexLoaded || !_gexLevelsReady)
                    return new PulseGEXSnapshot { Disponible = false };

                double prix = Close[0];
                double tickSz = TickSize;
                return new PulseGEXSnapshot
                {
                    Contexte       = (_gexZeroGamma <= 0) ? ContexteGEX.Inconnu
                        : (prix > _gexZeroGamma * 1.01) ? ContexteGEX.GEXPositif
                        : (prix < _gexZeroGamma * 0.99) ? ContexteGEX.GEXNegatif
                        : ContexteGEX.ZoneTransition,
                    AboveZeroGamma = _gexZeroGamma > 0 && prix > _gexZeroGamma,
                    BelowZeroGamma = _gexZeroGamma > 0 && prix < _gexZeroGamma,
                    NearCW         = _gexCallWall > 0 && Math.Abs(prix - _gexCallWall) <= toleranceMurTicks * tickSz,
                    NearPW         = _gexPutWall > 0 && Math.Abs(prix - _gexPutWall) <= toleranceMurTicks * tickSz,
                    Disponible     = true
                };
            }
        }

        public void ForceLectureUpdate() { lock (dataLock) { GenererLectureDynamique(); AfficherLectures(); } }
        
        public void ResetLearning()
        {
            lock (dataLock)
            {
                regimeClassifier = new RegimeClassifierV3(this);
                tauxEfficacite = 0.5;
                
                historiqueConviction.Clear();
                historiqueEvolutionDelta.Clear();
                historiqueEvolutionLambda.Clear();
                historiqueEvolutionForce.Clear();
                recentForces.Clear();
                _previousConviction = 50;
                _hasAlertedFragility = false;
                _hasAlertedViolentReversal = false;
                _lastFragilityDrop = 0;
                
                dernierSignalTemps = DateTime.MinValue;
                dernierSignalNumBarre = -1;
                
                ResetCumulsATAF();
                
                if (DebugMode) Print("Apprentissage et cumuls réinitialisés");
            }
        }
        
        public string GetLectureTexte() { return lectureFinale; }
        public string GetLongTrends() { return string.Format("Δ:{0} λ:{1} F:{2}", GetLongTrend(historiqueEvolutionDelta), GetLongTrend(historiqueEvolutionLambda), GetLongTrend(historiqueEvolutionForce)); }
        public double GetLastFragilityDrop() { return _lastFragilityDrop; }
        public OrderFlowScenario GetCurrentScenario() { return currentScenario; }
        public double GetCumulDelta() { return cumulDelta; }
        public double GetCumulLambda() { return cumulLambda; }
        public double GetCumulForce() { return cumulForce; }
        #endregion

        #region Propriétés
        [Browsable(false)] public double LectureConviction { get { return convictionLecture; } }
        [Browsable(false)] public string LectureDominance { get { return typeForceActuel; } }
        [Browsable(false)] public int LectureStrength { get { return forceLecture; } }
        [Browsable(false)] public bool HasActiveReading { get { return forceLecture >= SeuilConviction; } }
        [Browsable(false)] public string CurrentForceType { get { return typeForceActuel; } }
        [Browsable(false)] public double MLConfidence { get { return _regimeConfidence; } }
        [Browsable(false)] public double TauxEfficacite { get { return tauxEfficacite; } }
        [Browsable(false)] public string EvolutionDelta { get { return evolutionDelta; } }
        [Browsable(false)] public string EvolutionLambda { get { return evolutionLambda; } }
        [Browsable(false)] public string EvolutionForce { get { return evolutionForce; } }
        [Browsable(false)] public string RelationDeltaLambda { get { return relationDeltaLambda; } }
        [Browsable(false)] public string MomentumForce { get { return momentumForce; } }
        [Browsable(false)] public bool IsFragile { get { return _hasAlertedFragility; } }
        [Browsable(false)] public bool IsViolentReversal { get { return _lastFragilityDrop > SeuilRetournementViolent; } }
        [Browsable(false)] public string CurrentScenarioName { get { return currentScenario.ToString(); } }
        [Browsable(false)] public double CumulDelta { get { return cumulDelta; } }
        [Browsable(false)] public double CumulLambda { get { return cumulLambda; } }
        [Browsable(false)] public double CumulForce { get { return cumulForce; } }
        [Browsable(false)] public DateTime LastCumulReset { get { return lastCumulReset; } }
        #endregion

        #region Commandes
        public void ExecuteCommand(string command)
        {
            switch (command.ToUpper())
            {
                case "SAVE": if (DebugMode) Print("Sauvegarde manuelle non requise en ML V3"); break;
                case "RESET": ResetLearning(); break;
                case "RESET_CUMULS": ResetCumulsATAF(); break;
                case "UPDATE": ForceLectureUpdate(); break;
                case "STATS": if (DebugMode) Print(string.Format("Statistiques: {0} lectures, efficacité {1:P0}", totalLectures, tauxEfficacite)); break;
                case "TRENDS": if (DebugMode) Print(GetLongTrends()); break;
                case "CUMULS": if (DebugMode) Print(string.Format("Cumuls - Δ:{0:N0} λ:{1:N0} F:{2:N0} (Reset:{3:HH:mm:ss})", cumulDelta, cumulLambda, cumulForce, lastCumulReset)); break;
                case "SCENARIO": if (DebugMode) Print(string.Format("Scénario actuel: {0} - {1}", currentScenario, scenarioDescription)); break;
                default: if (DebugMode) Print("Commande non reconnue"); break;
            }
        }
        #endregion
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private ATAFFlow.Pulse_OF_V3_1_JigsawComplet[] cachePulse_OF_V3_1_JigsawComplet;
		public ATAFFlow.Pulse_OF_V3_1_JigsawComplet Pulse_OF_V3_1_JigsawComplet(bool activerLecture, int seuilConviction, int profondeurAnalyse, bool activerSauvegardeAuto, int intervalleSauvegarde, bool afficherHistorique, bool activerAlertesSonores, bool afficherAnalyseFlux, int depthLevels, bool debugMode, int deadZoneSecondes, int seuilVolumeSequence, int seuilForceMoyenne, int deadZoneBarres, bool activerRegimeML, bool activerTapeReading, double seuilVolumeAnormal, bool afficherPhilosophie, bool afficherContexte, bool afficherLecture, bool afficherStats, bool activerLoggerCSV, bool activerDetectionFragilite, int seuilChuteConviction, int seuilRetournementViolent, int seuilHauteConviction, int seuilMinimumLog, int seuilConvictionLogColor, bool activerGex, string cboeSymbol, int gexIntervalSecondes, bool dashboardAlwaysOnTop, bool gexShowLevelsOnChart, bool gexZeroGammaFilter, double gexRiskFreeRate, int gexDte, bool showScenario, bool showGauges, bool showCumuls, bool showRegime, bool showFragility, bool showLecture, bool showGex, bool showLogs, bool activerTelegram, string telegramToken, string telegramChatId, TelegramLogLevel telegramNiveauLog)
		{
			return Pulse_OF_V3_1_JigsawComplet(Input, activerLecture, seuilConviction, profondeurAnalyse, activerSauvegardeAuto, intervalleSauvegarde, afficherHistorique, activerAlertesSonores, afficherAnalyseFlux, depthLevels, debugMode, deadZoneSecondes, seuilVolumeSequence, seuilForceMoyenne, deadZoneBarres, activerRegimeML, activerTapeReading, seuilVolumeAnormal, afficherPhilosophie, afficherContexte, afficherLecture, afficherStats, activerLoggerCSV, activerDetectionFragilite, seuilChuteConviction, seuilRetournementViolent, seuilHauteConviction, seuilMinimumLog, seuilConvictionLogColor, activerGex, cboeSymbol, gexIntervalSecondes, dashboardAlwaysOnTop, gexShowLevelsOnChart, gexZeroGammaFilter, gexRiskFreeRate, gexDte, showScenario, showGauges, showCumuls, showRegime, showFragility, showLecture, showGex, showLogs, activerTelegram, telegramToken, telegramChatId, telegramNiveauLog);
		}

		public ATAFFlow.Pulse_OF_V3_1_JigsawComplet Pulse_OF_V3_1_JigsawComplet(ISeries<double> input, bool activerLecture, int seuilConviction, int profondeurAnalyse, bool activerSauvegardeAuto, int intervalleSauvegarde, bool afficherHistorique, bool activerAlertesSonores, bool afficherAnalyseFlux, int depthLevels, bool debugMode, int deadZoneSecondes, int seuilVolumeSequence, int seuilForceMoyenne, int deadZoneBarres, bool activerRegimeML, bool activerTapeReading, double seuilVolumeAnormal, bool afficherPhilosophie, bool afficherContexte, bool afficherLecture, bool afficherStats, bool activerLoggerCSV, bool activerDetectionFragilite, int seuilChuteConviction, int seuilRetournementViolent, int seuilHauteConviction, int seuilMinimumLog, int seuilConvictionLogColor, bool activerGex, string cboeSymbol, int gexIntervalSecondes, bool dashboardAlwaysOnTop, bool gexShowLevelsOnChart, bool gexZeroGammaFilter, double gexRiskFreeRate, int gexDte, bool showScenario, bool showGauges, bool showCumuls, bool showRegime, bool showFragility, bool showLecture, bool showGex, bool showLogs, bool activerTelegram, string telegramToken, string telegramChatId, TelegramLogLevel telegramNiveauLog)
		{
			if (cachePulse_OF_V3_1_JigsawComplet != null)
				for (int idx = 0; idx < cachePulse_OF_V3_1_JigsawComplet.Length; idx++)
					if (cachePulse_OF_V3_1_JigsawComplet[idx] != null && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverLecture == activerLecture && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilConviction == seuilConviction && cachePulse_OF_V3_1_JigsawComplet[idx].ProfondeurAnalyse == profondeurAnalyse && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverSauvegardeAuto == activerSauvegardeAuto && cachePulse_OF_V3_1_JigsawComplet[idx].IntervalleSauvegarde == intervalleSauvegarde && cachePulse_OF_V3_1_JigsawComplet[idx].AfficherHistorique == afficherHistorique && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverAlertesSonores == activerAlertesSonores && cachePulse_OF_V3_1_JigsawComplet[idx].AfficherAnalyseFlux == afficherAnalyseFlux && cachePulse_OF_V3_1_JigsawComplet[idx].DepthLevels == depthLevels && cachePulse_OF_V3_1_JigsawComplet[idx].DebugMode == debugMode && cachePulse_OF_V3_1_JigsawComplet[idx].DeadZoneSecondes == deadZoneSecondes && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilVolumeSequence == seuilVolumeSequence && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilForceMoyenne == seuilForceMoyenne && cachePulse_OF_V3_1_JigsawComplet[idx].DeadZoneBarres == deadZoneBarres && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverRegimeML == activerRegimeML && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverTapeReading == activerTapeReading && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilVolumeAnormal == seuilVolumeAnormal && cachePulse_OF_V3_1_JigsawComplet[idx].AfficherPhilosophie == afficherPhilosophie && cachePulse_OF_V3_1_JigsawComplet[idx].AfficherContexte == afficherContexte && cachePulse_OF_V3_1_JigsawComplet[idx].AfficherLecture == afficherLecture && cachePulse_OF_V3_1_JigsawComplet[idx].AfficherStats == afficherStats && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverLoggerCSV == activerLoggerCSV && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverDetectionFragilite == activerDetectionFragilite && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilChuteConviction == seuilChuteConviction && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilRetournementViolent == seuilRetournementViolent && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilHauteConviction == seuilHauteConviction && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilMinimumLog == seuilMinimumLog && cachePulse_OF_V3_1_JigsawComplet[idx].SeuilConvictionLogColor == seuilConvictionLogColor && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverGex == activerGex && cachePulse_OF_V3_1_JigsawComplet[idx].CboeSymbol == cboeSymbol && cachePulse_OF_V3_1_JigsawComplet[idx].GexIntervalSecondes == gexIntervalSecondes && cachePulse_OF_V3_1_JigsawComplet[idx].DashboardAlwaysOnTop == dashboardAlwaysOnTop && cachePulse_OF_V3_1_JigsawComplet[idx].GexShowLevelsOnChart == gexShowLevelsOnChart && cachePulse_OF_V3_1_JigsawComplet[idx].GexZeroGammaFilter == gexZeroGammaFilter && cachePulse_OF_V3_1_JigsawComplet[idx].GexRiskFreeRate == gexRiskFreeRate && cachePulse_OF_V3_1_JigsawComplet[idx].GexDte == gexDte && cachePulse_OF_V3_1_JigsawComplet[idx].ShowScenario == showScenario && cachePulse_OF_V3_1_JigsawComplet[idx].ShowGauges == showGauges && cachePulse_OF_V3_1_JigsawComplet[idx].ShowCumuls == showCumuls && cachePulse_OF_V3_1_JigsawComplet[idx].ShowRegime == showRegime && cachePulse_OF_V3_1_JigsawComplet[idx].ShowFragility == showFragility && cachePulse_OF_V3_1_JigsawComplet[idx].ShowLecture == showLecture && cachePulse_OF_V3_1_JigsawComplet[idx].ShowGex == showGex && cachePulse_OF_V3_1_JigsawComplet[idx].ShowLogs == showLogs && cachePulse_OF_V3_1_JigsawComplet[idx].ActiverTelegram == activerTelegram && cachePulse_OF_V3_1_JigsawComplet[idx].TelegramToken == telegramToken && cachePulse_OF_V3_1_JigsawComplet[idx].TelegramChatId == telegramChatId && cachePulse_OF_V3_1_JigsawComplet[idx].TelegramNiveauLog == telegramNiveauLog && cachePulse_OF_V3_1_JigsawComplet[idx].EqualsInput(input))
						return cachePulse_OF_V3_1_JigsawComplet[idx];
			return CacheIndicator<ATAFFlow.Pulse_OF_V3_1_JigsawComplet>(new ATAFFlow.Pulse_OF_V3_1_JigsawComplet(){ ActiverLecture = activerLecture, SeuilConviction = seuilConviction, ProfondeurAnalyse = profondeurAnalyse, ActiverSauvegardeAuto = activerSauvegardeAuto, IntervalleSauvegarde = intervalleSauvegarde, AfficherHistorique = afficherHistorique, ActiverAlertesSonores = activerAlertesSonores, AfficherAnalyseFlux = afficherAnalyseFlux, DepthLevels = depthLevels, DebugMode = debugMode, DeadZoneSecondes = deadZoneSecondes, SeuilVolumeSequence = seuilVolumeSequence, SeuilForceMoyenne = seuilForceMoyenne, DeadZoneBarres = deadZoneBarres, ActiverRegimeML = activerRegimeML, ActiverTapeReading = activerTapeReading, SeuilVolumeAnormal = seuilVolumeAnormal, AfficherPhilosophie = afficherPhilosophie, AfficherContexte = afficherContexte, AfficherLecture = afficherLecture, AfficherStats = afficherStats, ActiverLoggerCSV = activerLoggerCSV, ActiverDetectionFragilite = activerDetectionFragilite, SeuilChuteConviction = seuilChuteConviction, SeuilRetournementViolent = seuilRetournementViolent, SeuilHauteConviction = seuilHauteConviction, SeuilMinimumLog = seuilMinimumLog, SeuilConvictionLogColor = seuilConvictionLogColor, ActiverGex = activerGex, CboeSymbol = cboeSymbol, GexIntervalSecondes = gexIntervalSecondes, DashboardAlwaysOnTop = dashboardAlwaysOnTop, GexShowLevelsOnChart = gexShowLevelsOnChart, GexZeroGammaFilter = gexZeroGammaFilter, GexRiskFreeRate = gexRiskFreeRate, GexDte = gexDte, ShowScenario = showScenario, ShowGauges = showGauges, ShowCumuls = showCumuls, ShowRegime = showRegime, ShowFragility = showFragility, ShowLecture = showLecture, ShowGex = showGex, ShowLogs = showLogs, ActiverTelegram = activerTelegram, TelegramToken = telegramToken, TelegramChatId = telegramChatId, TelegramNiveauLog = telegramNiveauLog }, input, ref cachePulse_OF_V3_1_JigsawComplet);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.ATAFFlow.Pulse_OF_V3_1_JigsawComplet Pulse_OF_V3_1_JigsawComplet(bool activerLecture, int seuilConviction, int profondeurAnalyse, bool activerSauvegardeAuto, int intervalleSauvegarde, bool afficherHistorique, bool activerAlertesSonores, bool afficherAnalyseFlux, int depthLevels, bool debugMode, int deadZoneSecondes, int seuilVolumeSequence, int seuilForceMoyenne, int deadZoneBarres, bool activerRegimeML, bool activerTapeReading, double seuilVolumeAnormal, bool afficherPhilosophie, bool afficherContexte, bool afficherLecture, bool afficherStats, bool activerLoggerCSV, bool activerDetectionFragilite, int seuilChuteConviction, int seuilRetournementViolent, int seuilHauteConviction, int seuilMinimumLog, int seuilConvictionLogColor, bool activerGex, string cboeSymbol, int gexIntervalSecondes, bool dashboardAlwaysOnTop, bool gexShowLevelsOnChart, bool gexZeroGammaFilter, double gexRiskFreeRate, int gexDte, bool showScenario, bool showGauges, bool showCumuls, bool showRegime, bool showFragility, bool showLecture, bool showGex, bool showLogs, bool activerTelegram, string telegramToken, string telegramChatId, TelegramLogLevel telegramNiveauLog)
		{
			return indicator.Pulse_OF_V3_1_JigsawComplet(Input, activerLecture, seuilConviction, profondeurAnalyse, activerSauvegardeAuto, intervalleSauvegarde, afficherHistorique, activerAlertesSonores, afficherAnalyseFlux, depthLevels, debugMode, deadZoneSecondes, seuilVolumeSequence, seuilForceMoyenne, deadZoneBarres, activerRegimeML, activerTapeReading, seuilVolumeAnormal, afficherPhilosophie, afficherContexte, afficherLecture, afficherStats, activerLoggerCSV, activerDetectionFragilite, seuilChuteConviction, seuilRetournementViolent, seuilHauteConviction, seuilMinimumLog, seuilConvictionLogColor, activerGex, cboeSymbol, gexIntervalSecondes, dashboardAlwaysOnTop, gexShowLevelsOnChart, gexZeroGammaFilter, gexRiskFreeRate, gexDte, showScenario, showGauges, showCumuls, showRegime, showFragility, showLecture, showGex, showLogs, activerTelegram, telegramToken, telegramChatId, telegramNiveauLog);
		}

		public Indicators.ATAFFlow.Pulse_OF_V3_1_JigsawComplet Pulse_OF_V3_1_JigsawComplet(ISeries<double> input , bool activerLecture, int seuilConviction, int profondeurAnalyse, bool activerSauvegardeAuto, int intervalleSauvegarde, bool afficherHistorique, bool activerAlertesSonores, bool afficherAnalyseFlux, int depthLevels, bool debugMode, int deadZoneSecondes, int seuilVolumeSequence, int seuilForceMoyenne, int deadZoneBarres, bool activerRegimeML, bool activerTapeReading, double seuilVolumeAnormal, bool afficherPhilosophie, bool afficherContexte, bool afficherLecture, bool afficherStats, bool activerLoggerCSV, bool activerDetectionFragilite, int seuilChuteConviction, int seuilRetournementViolent, int seuilHauteConviction, int seuilMinimumLog, int seuilConvictionLogColor, bool activerGex, string cboeSymbol, int gexIntervalSecondes, bool dashboardAlwaysOnTop, bool gexShowLevelsOnChart, bool gexZeroGammaFilter, double gexRiskFreeRate, int gexDte, bool showScenario, bool showGauges, bool showCumuls, bool showRegime, bool showFragility, bool showLecture, bool showGex, bool showLogs, bool activerTelegram, string telegramToken, string telegramChatId, TelegramLogLevel telegramNiveauLog)
		{
			return indicator.Pulse_OF_V3_1_JigsawComplet(input, activerLecture, seuilConviction, profondeurAnalyse, activerSauvegardeAuto, intervalleSauvegarde, afficherHistorique, activerAlertesSonores, afficherAnalyseFlux, depthLevels, debugMode, deadZoneSecondes, seuilVolumeSequence, seuilForceMoyenne, deadZoneBarres, activerRegimeML, activerTapeReading, seuilVolumeAnormal, afficherPhilosophie, afficherContexte, afficherLecture, afficherStats, activerLoggerCSV, activerDetectionFragilite, seuilChuteConviction, seuilRetournementViolent, seuilHauteConviction, seuilMinimumLog, seuilConvictionLogColor, activerGex, cboeSymbol, gexIntervalSecondes, dashboardAlwaysOnTop, gexShowLevelsOnChart, gexZeroGammaFilter, gexRiskFreeRate, gexDte, showScenario, showGauges, showCumuls, showRegime, showFragility, showLecture, showGex, showLogs, activerTelegram, telegramToken, telegramChatId, telegramNiveauLog);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.ATAFFlow.Pulse_OF_V3_1_JigsawComplet Pulse_OF_V3_1_JigsawComplet(bool activerLecture, int seuilConviction, int profondeurAnalyse, bool activerSauvegardeAuto, int intervalleSauvegarde, bool afficherHistorique, bool activerAlertesSonores, bool afficherAnalyseFlux, int depthLevels, bool debugMode, int deadZoneSecondes, int seuilVolumeSequence, int seuilForceMoyenne, int deadZoneBarres, bool activerRegimeML, bool activerTapeReading, double seuilVolumeAnormal, bool afficherPhilosophie, bool afficherContexte, bool afficherLecture, bool afficherStats, bool activerLoggerCSV, bool activerDetectionFragilite, int seuilChuteConviction, int seuilRetournementViolent, int seuilHauteConviction, int seuilMinimumLog, int seuilConvictionLogColor, bool activerGex, string cboeSymbol, int gexIntervalSecondes, bool dashboardAlwaysOnTop, bool gexShowLevelsOnChart, bool gexZeroGammaFilter, double gexRiskFreeRate, int gexDte, bool showScenario, bool showGauges, bool showCumuls, bool showRegime, bool showFragility, bool showLecture, bool showGex, bool showLogs, bool activerTelegram, string telegramToken, string telegramChatId, TelegramLogLevel telegramNiveauLog)
		{
			return indicator.Pulse_OF_V3_1_JigsawComplet(Input, activerLecture, seuilConviction, profondeurAnalyse, activerSauvegardeAuto, intervalleSauvegarde, afficherHistorique, activerAlertesSonores, afficherAnalyseFlux, depthLevels, debugMode, deadZoneSecondes, seuilVolumeSequence, seuilForceMoyenne, deadZoneBarres, activerRegimeML, activerTapeReading, seuilVolumeAnormal, afficherPhilosophie, afficherContexte, afficherLecture, afficherStats, activerLoggerCSV, activerDetectionFragilite, seuilChuteConviction, seuilRetournementViolent, seuilHauteConviction, seuilMinimumLog, seuilConvictionLogColor, activerGex, cboeSymbol, gexIntervalSecondes, dashboardAlwaysOnTop, gexShowLevelsOnChart, gexZeroGammaFilter, gexRiskFreeRate, gexDte, showScenario, showGauges, showCumuls, showRegime, showFragility, showLecture, showGex, showLogs, activerTelegram, telegramToken, telegramChatId, telegramNiveauLog);
		}

		public Indicators.ATAFFlow.Pulse_OF_V3_1_JigsawComplet Pulse_OF_V3_1_JigsawComplet(ISeries<double> input , bool activerLecture, int seuilConviction, int profondeurAnalyse, bool activerSauvegardeAuto, int intervalleSauvegarde, bool afficherHistorique, bool activerAlertesSonores, bool afficherAnalyseFlux, int depthLevels, bool debugMode, int deadZoneSecondes, int seuilVolumeSequence, int seuilForceMoyenne, int deadZoneBarres, bool activerRegimeML, bool activerTapeReading, double seuilVolumeAnormal, bool afficherPhilosophie, bool afficherContexte, bool afficherLecture, bool afficherStats, bool activerLoggerCSV, bool activerDetectionFragilite, int seuilChuteConviction, int seuilRetournementViolent, int seuilHauteConviction, int seuilMinimumLog, int seuilConvictionLogColor, bool activerGex, string cboeSymbol, int gexIntervalSecondes, bool dashboardAlwaysOnTop, bool gexShowLevelsOnChart, bool gexZeroGammaFilter, double gexRiskFreeRate, int gexDte, bool showScenario, bool showGauges, bool showCumuls, bool showRegime, bool showFragility, bool showLecture, bool showGex, bool showLogs, bool activerTelegram, string telegramToken, string telegramChatId, TelegramLogLevel telegramNiveauLog)
		{
			return indicator.Pulse_OF_V3_1_JigsawComplet(input, activerLecture, seuilConviction, profondeurAnalyse, activerSauvegardeAuto, intervalleSauvegarde, afficherHistorique, activerAlertesSonores, afficherAnalyseFlux, depthLevels, debugMode, deadZoneSecondes, seuilVolumeSequence, seuilForceMoyenne, deadZoneBarres, activerRegimeML, activerTapeReading, seuilVolumeAnormal, afficherPhilosophie, afficherContexte, afficherLecture, afficherStats, activerLoggerCSV, activerDetectionFragilite, seuilChuteConviction, seuilRetournementViolent, seuilHauteConviction, seuilMinimumLog, seuilConvictionLogColor, activerGex, cboeSymbol, gexIntervalSecondes, dashboardAlwaysOnTop, gexShowLevelsOnChart, gexZeroGammaFilter, gexRiskFreeRate, gexDte, showScenario, showGauges, showCumuls, showRegime, showFragility, showLecture, showGex, showLogs, activerTelegram, telegramToken, telegramChatId, telegramNiveauLog);
		}
	}
}

#endregion
