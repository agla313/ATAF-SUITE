#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml.Serialization;
using System.Reflection;
using System.IO;
using System.Security.Cryptography;
using System.Management;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.Core;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
using ATAF.Protection;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    internal static class PowerMeterLicenseManager
    {
        private const string PRODUCT_ID   = "ATAF_PM_V31";
        private const string LICENSE_FILE = "ATAF_PM_License.lic";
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
            if (!File.Exists(licPath))
            {
                message = "Fichier de licence manquant.\nPlacez " + LICENSE_FILE + " dans Documents/NinjaTrader 8/templates/";
                return false;
            }

            try
            {
                string raw = File.ReadAllText(licPath, Encoding.UTF8).Trim();
                string[] parts = raw.Split('|');
                if (parts.Length < 4)
                    throw new FormatException("Format de licence invalide (attendu: 4 champs séparés par '|')");

                int idx = 0;
                string licenseId = "";
                if (parts[idx].StartsWith(LICENSE_ID_PREFIX)) { licenseId = parts[idx]; idx++; }

                string product        = parts[idx++];
                string fileMachineId  = parts[idx++];
                string expiry         = parts[idx++];
                string signatureB64   = parts[idx];

                if (!product.Equals(PRODUCT_ID, StringComparison.Ordinal))
                    throw new InvalidOperationException("Produit incorrect");
                if (!fileMachineId.Equals(machineId, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("ID Machine ne correspond pas");

                string signedData = string.IsNullOrEmpty(licenseId)
                    ? string.Format("{0}|{1}|{2}", product, fileMachineId, expiry)
                    : string.Format("{0}|{1}|{2}|{3}", licenseId, product, fileMachineId, expiry);

                if (!VerifyRsaSignature(signedData, signatureB64))
                    throw new InvalidOperationException("Signature invalide");

                if (!expiry.Equals("LIFETIME", StringComparison.OrdinalIgnoreCase))
                {
                    if (!DateTime.TryParseExact(expiry, "yyyyMMdd", null,
                            System.Globalization.DateTimeStyles.None, out DateTime expDate))
                        throw new FormatException("Date d'expiration invalide (attendu: yyyyMMdd)");
                    if (DateTime.Today > expDate)
                        throw new InvalidOperationException(
                            string.Format("Licence expirée le {0:yyyy-MM-dd}", expDate));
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
                using (var mc  = new ManagementClass("Win32_ComputerSystemProduct"))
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
                byte[] dataBytes  = Encoding.UTF8.GetBytes(data);
                byte[] signature  = Convert.FromBase64String(signatureBase64);
                return rsa.VerifyData(dataBytes, CryptoConfig.MapNameToOID("SHA256"), signature);
            }
        }
    }

    public enum FilterMode
    {
        [Display(Name = "Brut",    Description = "Toutes les transactions sont comptées intégralement, sans pondération ni filtrage")]
        Brut,

        [Display(Name = "Blocs",   Description = "Seules les transactions dont le volume >= BlockThreshold sont comptées (ordres institutionnels)")]
        Blocs,

        [Display(Name = "Lissé",   Description = "Petits trades atténués (coefficient faible), gros trades amplifiés (WeightMultiplier) — lecture plus fluide")]
        Lisse,

        [Display(Name = "Iceberg", Description = "Regroupement temporel des trades au même prix/sens pour détecter les ordres cachés et les icebergs")]
        Iceberg
    }

    // ─────────────────────────────────────────────────────────────────────────
    public class ATAF_PowerMeter : Indicator
    {
        #region Variables privées
        // Données de marché (protégées par dataLock)
        private double cumulativeDelta   = 0;
        private double bidPassiveTotal   = 0;
        private double askPassiveTotal   = 0;
        private double bestBid           = 0;
        private double bestAsk           = 0;

        // Métriques ATAF calculées (protégées par dataLock)
        // T (Takers)  = Delta cumulatif signé : agressivité nette des consommateurs de liquidité
        // M (Makers)  = Pression passive nette : (BidPassif − AskPassif) − currentDelta
        // Diff        = T − M : qui GAGNE réellement la bataille (cœur de la philosophie ATAF)
        // Déclarés internal pour permettre au ATAF_Trigger de les lire directement
        internal double currentDelta      = 0;   // T
        internal double currentLambda     = 0;   // M
        internal double currentDifference = 0;   // T - M (Différence ATAF)
        internal string currentState      = "NEUTRE";
        internal string currentScenario   = "";
        internal double currentPower      = 0;

        // Détection d'absorption (Cas 5 / Cas 6)
        internal bool   absorptionDetected       = false;
        private int    absorptionConsecutiveTicks = 0;
        private const  int AbsorptionTicksRequired = 3; // 3 ticks consécutifs pour alerte

        // Normalisation dynamique des barres — max glissant exponentiel
        // Initialisé à double.Epsilon pour éviter division par zéro au démarrage
        private double maxAbsDelta  = double.Epsilon;
        private double maxAbsLambda = double.Epsilon;
        private const  double DecayFactor = 0.995; // Décroissance lente du max glissant

        // Historique Différence (T-M) pour Sparkline — affiche QUI GAGNE
        private readonly List<double> diffHistory = new List<double>();
        private const int MaxHistory = 60;

        // UI
        private PowerMeterWindow meterWindow;
        private DispatcherTimer  uiTimer;
        // internal : accessible par ATAF_Trigger pour lecture thread-safe des métriques
        internal readonly object dataLock = new object();

        // Persistance position de la fenêtre
        private static readonly string WindowPosFile = System.IO.Path.Combine(
            NinjaTrader.Core.Globals.UserDataDir, "templates", "ATAF_PM_WindowPos.cfg");

        // Licence
        private bool isAuthorized = false;

        // Reconstitution
        private double   reconPrice     = 0;
        private int      reconSide      = 0;
        private DateTime reconStartTime = DateTime.MinValue;
        private long     reconVolume    = 0;
        private bool     reconUpgraded  = false;
        #endregion

        // ── Affichage ──────────────────────────────────────────────────────
        public override string DisplayName => "ATAF Power Meter";

        // ── Licence ────────────────────────────────────────────────────────
        private bool CheckLicense()
        {
            string msg, mid;
            return PowerMeterLicenseManager.IsLicenseValid(out mid, out msg);
        }

        private string GetMachineId() => PowerMeterLicenseManager.GetMachineId();

        // ── Cycle de vie NinjaTrader ───────────────────────────────────────
        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description    = "ATAF Power Meter - Domination Metrics Visualization.";
                Name           = "ATAF_PowerMeter";
                Calculate      = Calculate.OnEachTick;
                IsOverlay      = true;
                isAuthorized   = false;

                Orientation      = Orientation.Vertical;
                HorizontalLayout = false;
                MeterSize        = 100;
                RefreshRateSec   = 0.1;
                AlwaysOnTop      = true;

                AddPlot(Brushes.Violet,    "Lambda Plot");
                AddPlot(Brushes.DodgerBlue,"Delta Plot");

                ColorNeutral    = Brushes.Gray;
                ColorFAPlus     = Brushes.LimeGreen;
                ColorFAMinus    = Brushes.Red;
                ColorFPPlus     = Brushes.Violet;
                ColorFPMinus    = Brushes.Orange;
                ColorDeltaPlus  = Brushes.LimeGreen;
                ColorDeltaMinus = Brushes.Red;
                ColorLambdaPlus = Brushes.Violet;
                ColorLambdaMinus= Brushes.Orange;
                Opacity         = 100;
                DepthLevels     = 10;
                FilterMode      = FilterMode.Brut;
                BlockThreshold  = 30;
                WeightMultiplier = 3.0;

                // Nouveaux paramètres
                SmallTradeThreshold      = 10;     // Volume seuil petit trade (Lissé)
                ReconstitutionWindowMs   = 25;     // Fenêtre d'agrégation (ms) - mode Iceberg
                ReconstitutionSmallCoeff = 0.3;    // Coefficient avant seuil - mode Iceberg
                MinTradeVolume           = 1;      // Volume minimum pour mode Brut (1 = tout inclure)
                EnableAbsorptionAlert    = false;  // Alerte absorption désactivée par défaut
            }
            else if (State == State.Configure)
            {
                isAuthorized = CheckLicense();
                Print("ATAF POWERMETER: Licence " + (isAuthorized ? "VALIDÉE" : "ABSENTE/INVALIDE"));

                if (!isAuthorized)
                {
                    Print(new string('-', 59));
                    Print("ATAF POWERMETER: LICENCE NON TROUVÉE OU INVALIDE");
                    Print("ID Machine : " + GetMachineId());
                    Print("Placez ATAF_PM_License.lic dans Documents/NinjaTrader 8/templates/");
                    Print(new string('-', 59));
                }
            }
            else if (State == State.Historical)
            {
                if (ChartControl == null) return;

                if (!isAuthorized)
                {
                    DrawLicenseMessage();
                    return;
                }

                ChartControl.Dispatcher.InvokeAsync(() =>
                {
                    // ── Si une fenêtre existait déjà (refresh / réapplication des paramètres)
                    // sauvegarder sa position/taille AVANT de la fermer, pour que la nouvelle
                    // fenêtre puisse les restaurer immédiatement.
                    if (meterWindow != null && meterWindow.IsLoaded)
                    {
                        SaveWindowPosition(meterWindow);
                        // Détacher le handler Closed pour éviter une double sauvegarde
                        meterWindow.Closed -= OnMeterWindowClosed;
                        meterWindow.Close();
                        meterWindow = null;
                    }

                    meterWindow = new PowerMeterWindow(this);
                    if (AlwaysOnTop) meterWindow.Topmost = true;

                    // Restaurer la position ET la taille sauvegardées
                    RestoreWindowPosition(meterWindow);

                    // Gestionnaire Closed : sauvegarde finale + nettoyage
                    meterWindow.Closed += OnMeterWindowClosed;

                    meterWindow.Show();

                    uiTimer = new DispatcherTimer(DispatcherPriority.Background)
                    {
                        // Minimum 0.05 sec pour éviter une surcharge UI
                        Interval = TimeSpan.FromSeconds(Math.Max(0.05, RefreshRateSec))
                    };
                    uiTimer.Tick += (s, e) => UpdateUI();
                    uiTimer.Start();
                });
            }
            else if (State == State.Terminated)
            {
                if (uiTimer != null) uiTimer.Stop();
                PowerMeterWindow win = meterWindow;
                meterWindow = null;
                if (win != null)
                    win.Dispatcher.InvokeAsync(() =>
                    {
                        if (win.IsLoaded)
                        {
                            SaveWindowPosition(win);
                            win.Closed -= OnMeterWindowClosed;
                            win.Close();
                        }
                    });
            }
        }

        // ── Mise à jour par barre ──────────────────────────────────────────
        protected override void OnBarUpdate()
        {
            if (!isAuthorized) return;

            Values[0][0] = currentLambda;
            Values[1][0] = currentDelta;
        }

        // ── Profondeur de marché ───────────────────────────────────────────
        protected override void OnMarketDepth(MarketDepthEventArgs e)
        {
            if (!isAuthorized)
            {
                DrawLicenseMessage();
                return;
            }

            double totalBids = 0, totalAsks = 0;

            if (Instrument.MarketDepth != null)
            {
                lock (Instrument.SyncMarketDepth)
                {
                    int bidCount = Math.Min(DepthLevels, Instrument.MarketDepth.Bids.Count);
                    int askCount = Math.Min(DepthLevels, Instrument.MarketDepth.Asks.Count);

                    for (int i = 0; i < bidCount; i++) totalBids += Instrument.MarketDepth.Bids[i].Volume;
                    for (int i = 0; i < askCount; i++) totalAsks += Instrument.MarketDepth.Asks[i].Volume;
                }
            }

            lock (dataLock)
            {
                bidPassiveTotal = totalBids;
                askPassiveTotal = totalAsks;
            }
        }

        // ── Données de marché (trades) ─────────────────────────────────────
        protected override void OnMarketData(MarketDataEventArgs e)
        {
            if (!isAuthorized) return;

            lock (dataLock)
            {
                if (e.MarketDataType == MarketDataType.Bid)
                {
                    bestBid = e.Price;
                }
                else if (e.MarketDataType == MarketDataType.Ask)
                {
                    bestAsk = e.Price;
                }
                else if (e.MarketDataType == MarketDataType.Last)
                {
                    int side = 0;
                    if      (e.Price >= bestAsk && bestAsk != 0) side = 1;
                    else if (e.Price <= bestBid && bestBid != 0) side = -1;

                    if (side != 0)
                    {
                        double deltaVolume = 0;

                        switch (FilterMode)
                        {
                            case FilterMode.Brut:
                                // MinTradeVolume : ignorer les micro-trades en dessous du seuil
                                if (e.Volume >= MinTradeVolume)
                                    deltaVolume = e.Volume * side;
                                break;

                            case FilterMode.Blocs:
                                if (e.Volume >= BlockThreshold)
                                    deltaVolume = e.Volume * side;
                                break;

                            case FilterMode.Lisse:
                                // SmallTradeThreshold est maintenant paramétrable (était hardcodé à 10)
                                if (e.Volume < SmallTradeThreshold)
                                    deltaVolume = e.Volume * 0.15 * side;
                                else
                                    deltaVolume = e.Volume * WeightMultiplier * side;
                                break;

                            case FilterMode.Iceberg:
                                // ReconstitutionWindowMs est maintenant paramétrable (était 25ms fixe)
                                bool sameCluster = (reconPrice == e.Price
                                                 && reconSide  == side
                                                 && (e.Time - reconStartTime).TotalMilliseconds < ReconstitutionWindowMs);

                                if (sameCluster)
                                {
                                    reconVolume += e.Volume;

                                    if (reconUpgraded)
                                    {
                                        // Déjà au-dessus du seuil → coefficient plein
                                        deltaVolume = e.Volume * side;
                                    }
                                    else if (reconVolume >= BlockThreshold)
                                    {
                                        // Franchissement du seuil : coefficient progressif
                                        // coeff = ReconSmallCoeff + (1 - ReconSmallCoeff) * min(1, vol / BlockThreshold)
                                        double coeff = ReconstitutionSmallCoeff
                                            + (1.0 - ReconstitutionSmallCoeff)
                                            * Math.Min(1.0, (double)reconVolume / (double)BlockThreshold);
                                        reconUpgraded = true;
                                        deltaVolume   = e.Volume * coeff * side;
                                    }
                                    else
                                    {
                                        // Encore sous le seuil → coefficient partiel paramétrable
                                        deltaVolume = e.Volume * ReconstitutionSmallCoeff * side;
                                    }
                                }
                                else
                                {
                                    // Nouveau cluster
                                    reconPrice     = e.Price;
                                    reconSide      = side;
                                    reconStartTime = e.Time;
                                    reconVolume    = e.Volume;
                                    reconUpgraded  = (e.Volume >= BlockThreshold);

                                    double initCoeff = reconUpgraded
                                        ? 1.0
                                        : ReconstitutionSmallCoeff;
                                    deltaVolume = e.Volume * initCoeff * side;
                                }
                                break;
                        }

                        cumulativeDelta += deltaVolume;
                        CalculateATAFMetrics();

                        // Alerte absorption si activée et 3 ticks consécutifs détectés
                        if (EnableAbsorptionAlert && absorptionDetected)
                        {
                            absorptionConsecutiveTicks++;
                            if (absorptionConsecutiveTicks >= AbsorptionTicksRequired)
                            {
                                absorptionConsecutiveTicks = 0;
                                TriggerAbsorptionAlert();
                            }
                        }
                        else
                        {
                            absorptionConsecutiveTicks = 0;
                        }
                    }
                }
            }
        }

        // ── Calculs ATAF (appelé sous dataLock) ────────────────────────────
        private void CalculateATAFMetrics()
        {
            // ── Métriques fondamentales ATAF ───────────────────────────────
            // T = Takers : delta cumulatif signé (agressivité nette)
            currentDelta = cumulativeDelta;

            // M = Makers : (BidPassif − AskPassif) − currentDelta
            // Formule conforme à la spécification originale de l'indicateur
            currentLambda = (bidPassiveTotal - askPassiveTotal) - currentDelta;

            // Différence T − M : QUI GAGNE RÉELLEMENT LA BATAILLE
            currentDifference = currentDelta - currentLambda;

            // ── Historique Différence pour Sparkline ───────────────────────
            diffHistory.Add(currentDifference);
            if (diffHistory.Count > MaxHistory) diffHistory.RemoveAt(0);

            // ── Normalisation dynamique des barres — max glissant exponentiel
            // Initialisé à double.Epsilon (pas à 1.0) pour éviter toute division par zéro
            // même au premier tick, tout en permettant un scaling immédiat dès la première valeur.
            maxAbsDelta  = Math.Max(maxAbsDelta  * DecayFactor, Math.Abs(currentDelta));
            maxAbsLambda = Math.Max(maxAbsLambda * DecayFactor, Math.Abs(currentLambda));
            // Garde-fou supplémentaire : jamais inférieur à double.Epsilon
            if (maxAbsDelta  < double.Epsilon) maxAbsDelta  = double.Epsilon;
            if (maxAbsLambda < double.Epsilon) maxAbsLambda = double.Epsilon;

            // ── Détection d'absorption (Cas 5 & 6 de la philosophie ATAF) ─
            absorptionDetected = IsAbsorptionDetected();

            // ── Classification des 6 cas ATAF ─────────────────────────────
            double absT    = Math.Abs(currentDelta);
            double absM    = Math.Abs(currentLambda);
            double totalAF = absT + absM;
            double ratioT  = totalAF > double.Epsilon ? absT / totalAF : 0.5;

            bool tBullish = currentDelta  > 0;
            bool mBullish = currentLambda > 0;

            if (totalAF < double.Epsilon)
            {
                currentState    = "NEUTRE";
                currentScenario = "Marché neutre";
                currentPower    = 0;
            }
            else if (ratioT >= 0.66)
            {
                currentState = "TA";
                if (absM < totalAF * 0.33)
                {
                    currentScenario = tBullish
                        ? "SPIKE UP — Excès acheteur"
                        : "SPIKE DOWN — Excès vendeur";
                }
                else
                {
                    currentScenario = tBullish
                        ? "TENDANCE HAUSSIÈRE — Équilibre sain"
                        : "TENDANCE BAISSIÈRE — Équilibre sain";
                }
                // Guard : absT garanti > 0 car ratioT >= 0.66 et totalAF > epsilon
                currentPower = (absT - absM) / absT * 100.0;
                currentPower = Math.Max(0, Math.Min(100, currentPower));
            }
            else if (ratioT <= 0.33)
            {
                currentState = "MA";
                if (absorptionDetected)
                {
                    currentScenario = (tBullish && !mBullish)
                        ? "ABSORPTION VENDEUSE — Piège acheteur"
                        : "ABSORPTION ACHETEUSE — Piège vendeur";
                }
                else
                {
                    currentScenario = mBullish
                        ? "MAKERS ACHETEURS — Soutien passif"
                        : "MAKERS VENDEURS — Résistance passive";
                }
                // Guard : absM garanti > 0 car ratioT <= 0.33 et totalAF > epsilon
                currentPower = (absM - absT) / absM * 100.0;
                currentPower = Math.Max(0, Math.Min(100, currentPower));
            }
            else
            {
                currentState    = "NEUTRE";
                currentScenario = tBullish
                    ? "ÉQUILIBRE HAUSSIER — Continuation probable"
                    : (currentDelta < 0 ? "ÉQUILIBRE BAISSIER — Continuation probable" : "ÉQUILIBRE — Transition");
                currentPower = 0;
            }
        }

        // ── Détection explicite d'absorption (Cas 5 / Cas 6 ATAF) ─────────
        // Retourne true si les Makers absorbent les Takers de façon significative :
        //   Cas 5 : T > 0 et M < −|T| × 0.7  → absorption vendeuse (piège acheteur)
        //   Cas 6 : T < 0 et M >  |T| × 0.7  → absorption acheteuse (piège vendeur)
        // Appelé sous dataLock depuis CalculateATAFMetrics.
        private bool IsAbsorptionDetected()
        {
            double absT = Math.Abs(currentDelta);
            if (absT < double.Epsilon) return false; // pas de Takers actifs

            if (currentDelta > 0 && currentLambda < -(absT * 0.7))
                return true; // Cas 5 — absorption vendeuse

            if (currentDelta < 0 && currentLambda > (absT * 0.7))
                return true; // Cas 6 — absorption acheteuse

            return false;
        }

        // ── Déclenchement alerte absorption ───────────────────────────────
        // Appelé hors dataLock (NinjaTrader audio/alerts ne sont pas thread-safe sous lock)
        private void TriggerAbsorptionAlert()
        {
            try
            {
                // Notification NinjaTrader standard
                Alert("ATAFAbsorption",
                    NinjaTrader.NinjaScript.Priority.High,
                    "ATAF : Absorption détectée (" + currentScenario + ")",
                    NinjaTrader.Core.Globals.InstallDir + @"\sounds\Alert1.wav",
                    10, Brushes.Orange, Brushes.Black);
            }
            catch { /* Silencieux — ne pas planter OnMarketData pour une alerte */ }
        }

        // ── Snapshot thread-safe pour ATAF_Trigger ────────────────────────────
        // Évite tout lock externe sur dataLock depuis un autre fichier.
        // ATAF_Trigger appelle GetSnapshot() à chaque tick — copie atomique.
        public struct PMSnapshot
        {
            public double Difference;
            public double Delta;
            public double Lambda;
            public string State;
            public bool   AbsorptionDetected;
        }

        public PMSnapshot GetSnapshot()
        {
            lock (dataLock)
            {
                return new PMSnapshot
                {
                    Difference        = currentDifference,
                    Delta             = currentDelta,
                    Lambda            = currentLambda,
                    State             = currentState,
                    AbsorptionDetected= absorptionDetected
                };
            }
        }

        // ── Remise à zéro publique ─────────────────────────────────────────
        public void ResetMetrics()
        {
            lock (dataLock)
            {
                cumulativeDelta          = 0;
                maxAbsDelta              = double.Epsilon;
                maxAbsLambda             = double.Epsilon;
                absorptionConsecutiveTicks = 0;
                absorptionDetected       = false;
                diffHistory.Clear();
                reconPrice               = 0;
                reconSide                = 0;
                reconStartTime           = DateTime.MinValue;
                reconVolume              = 0;
                reconUpgraded            = false;
                CalculateATAFMetrics();
            }
        }

        // ── Handler Closed nommé (permet le détachement propre) ───────────
        // Utilisé au lieu d'un lambda pour pouvoir faire -= sans memory leak
        private void OnMeterWindowClosed(object sender, EventArgs e)
        {
            PowerMeterWindow win = sender as PowerMeterWindow;
            if (win != null) SaveWindowPosition(win);
            meterWindow = null;
        }

        // ── Persistance position ET taille de la fenêtre ─────────────────
        // Sauvegarde : Left, Top, Width, Height en InvariantCulture (virgule comme séparateur de champs)
        private void SaveWindowPosition(Window win)
        {
            try
            {
                string content = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3}",
                    win.Left, win.Top, win.Width, win.Height);
                File.WriteAllText(WindowPosFile, content);
            }
            catch { /* Silencieux — non bloquant */ }
        }

        private void RestoreWindowPosition(Window win)
        {
            try
            {
                if (!File.Exists(WindowPosFile)) return;
                string[] parts = File.ReadAllText(WindowPosFile)
                    .Split(new[] { ',' }, StringSplitOptions.None);
                if (parts.Length < 2) return;

                double left   = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
                double top    = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                double width  = parts.Length >= 3
                    ? double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)
                    : win.Width;
                double height = parts.Length >= 4
                    ? double.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture)
                    : win.Height;

                // Vérifier que la position est visible à l'écran
                double screenW = System.Windows.SystemParameters.VirtualScreenWidth;
                double screenH = System.Windows.SystemParameters.VirtualScreenHeight;

                if (left >= 0 && top >= 0 && left < screenW - 50 && top < screenH - 50)
                {
                    win.Left   = left;
                    win.Top    = top;
                }
                // Restaurer la taille dans des limites raisonnables
                if (width  >= 100 && width  <= 2000) win.Width  = width;
                if (height >= 100 && height <= 2000) win.Height = height;
            }
            catch { /* Silencieux — la fenêtre s'ouvrira avec ses dimensions par défaut */ }
        }

        // ── Mise à jour UI (appelé par le timer) ───────────────────────────
        private void UpdateUI()
        {
            if (meterWindow == null) return;

            double snapDelta, snapLambda, snapDiff, snapPower;
            string snapState;
            bool   snapAbsorption;

            lock (dataLock)
            {
                snapDelta      = currentDelta;
                snapLambda     = currentLambda;
                snapDiff       = currentDifference;
                snapPower      = currentPower;
                snapState      = currentState;
                snapAbsorption = absorptionDetected;
            }

            try
            {
                string filterModeName = PowerMeterWindow.GetFilterModeName(FilterMode);
                meterWindow.UpdateData(snapState, snapPower, snapDelta, snapLambda, snapDiff, snapAbsorption, filterModeName);
            }
            catch (Exception ex)
            {
                // Silencieux : ne pas faire planter le timer sur une erreur UI transitoire
                Print("ATAF PM UpdateUI error: " + ex.Message);
            }
        }

        // ── Utilitaire message de licence ──────────────────────────────────
        private void DrawLicenseMessage()
        {
            Draw.TextFixed(this, "SecurityMsg",
                "LICENCE REQUISE\nID Machine: " + GetMachineId(),
                TextPosition.Center,
                Brushes.Red,
                new Gui.Tools.SimpleFont("Arial", 16),
                Brushes.Transparent, Brushes.Black, 100);
        }

        // ── Rendu personnalisé (réservé pour usage futur) ──────────────────
        protected override void OnRender(ChartControl chartControl, ChartScale chartScale) { }

        // ═════════════════════════════════════════════════════════════════════
        #region Propriétés
        [NinjaScriptProperty]
        [Display(Name = "Orientation", GroupName = "1. Layout", Order = 1)]
        public Orientation Orientation { get; set; }

        [Display(Name = "Horizontal Layout", GroupName = "1. Layout", Order = 2)]
        public bool HorizontalLayout { get; set; }

        [NinjaScriptProperty]
        [Range(50, 500)]
        [Display(Name = "Default Size", GroupName = "1. Layout", Order = 3)]
        public int MeterSize { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Always On Top", GroupName = "1. Layout", Order = 4)]
        public bool AlwaysOnTop { get; set; }

        [Range(0, 100)]
        [Display(Name = "Opacity (%)", GroupName = "1. Layout", Order = 5)]
        public int Opacity { get; set; }

        // ── Couleurs ──────────────────────────────────────────────────────
        [XmlIgnore]
        [Display(Name = "TA+ Color", GroupName = "2. Colors", Order = 1)]
        public Brush ColorFAPlus { get; set; }
        [Browsable(false)] public string ColorFAPlusSerialize
        { get { return Serialize.BrushToString(ColorFAPlus); }  set { ColorFAPlus  = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "TA- Color", GroupName = "2. Colors", Order = 2)]
        public Brush ColorFAMinus { get; set; }
        [Browsable(false)] public string ColorFAMinusSerialize
        { get { return Serialize.BrushToString(ColorFAMinus); } set { ColorFAMinus = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "MA+ Color", GroupName = "2. Colors", Order = 3)]
        public Brush ColorFPPlus { get; set; }
        [Browsable(false)] public string ColorFPPlusSerialize
        { get { return Serialize.BrushToString(ColorFPPlus); }  set { ColorFPPlus  = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "MA- Color", GroupName = "2. Colors", Order = 4)]
        public Brush ColorFPMinus { get; set; }
        [Browsable(false)] public string ColorFPMinusSerialize
        { get { return Serialize.BrushToString(ColorFPMinus); } set { ColorFPMinus = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "Neutral Color", GroupName = "2. Colors", Order = 5)]
        public Brush ColorNeutral { get; set; }
        [Browsable(false)] public string ColorNeutralSerialize
        { get { return Serialize.BrushToString(ColorNeutral); } set { ColorNeutral = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "Takers+ Color", GroupName = "2. Colors", Order = 6)]
        public Brush ColorDeltaPlus { get; set; }
        [Browsable(false)] public string ColorDeltaPlusSerialize
        { get { return Serialize.BrushToString(ColorDeltaPlus); }  set { ColorDeltaPlus  = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "Takers- Color", GroupName = "2. Colors", Order = 7)]
        public Brush ColorDeltaMinus { get; set; }
        [Browsable(false)] public string ColorDeltaMinusSerialize
        { get { return Serialize.BrushToString(ColorDeltaMinus); } set { ColorDeltaMinus = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "Makers+ Color", GroupName = "2. Colors", Order = 8)]
        public Brush ColorLambdaPlus { get; set; }
        [Browsable(false)] public string ColorLambdaPlusSerialize
        { get { return Serialize.BrushToString(ColorLambdaPlus); }  set { ColorLambdaPlus  = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "Makers- Color", GroupName = "2. Colors", Order = 9)]
        public Brush ColorLambdaMinus { get; set; }
        [Browsable(false)] public string ColorLambdaMinusSerialize
        { get { return Serialize.BrushToString(ColorLambdaMinus); } set { ColorLambdaMinus = Serialize.StringToBrush(value); } }

        [Range(0.05, 3600)]
        [Display(Name = "Refresh Rate (sec)", GroupName = "3. Data", Order = 1)]
        public double RefreshRateSec { get; set; }

        [Range(1, 50)]
        [Display(Name = "Depth Levels to Sum", GroupName = "3. Data", Order = 2)]
        public int DepthLevels { get; set; }

        [Display(Name = "Filter Mode", GroupName = "3. Data", Order = 3)]
        public FilterMode FilterMode { get; set; }

        [Range(1, 1000)]
        [Display(Name = "Block Threshold", GroupName = "3. Data", Order = 4)]
        public int BlockThreshold { get; set; }

        [Range(1.0, 10.0)]
        [Display(Name = "Weight Multiplier", GroupName = "3. Data", Order = 5)]
        public double WeightMultiplier { get; set; }

        // ── Nouveaux paramètres ────────────────────────────────────────────

        [Range(1, 10000)]
        [Display(Name = "Small Trade Threshold (Lissé)",
                 GroupName = "3. Data", Order = 6,
                 Description = "Volume en dessous duquel un trade est considéré 'petit' en mode Lissé. Remplace la valeur fixe de 10.")]
        public int SmallTradeThreshold { get; set; }

        [Range(5, 5000)]
        [Display(Name = "Reconstitution Window (ms)",
                 GroupName = "3. Data", Order = 7,
                 Description = "Fenêtre de temps (ms) pour agréger les trades dans le mode Iceberg. Remplace la valeur fixe de 25ms.")]
        public int ReconstitutionWindowMs { get; set; }

        [Range(0.01, 0.99)]
        [Display(Name = "Reconstitution Small Coeff",
                 GroupName = "3. Data", Order = 8,
                 Description = "Coefficient appliqué aux petits trades avant franchissement du seuil en mode Iceberg. Défaut : 0.3")]
        public double ReconstitutionSmallCoeff { get; set; }

        [Range(1, 10000)]
        [Display(Name = "Min Trade Volume (Standard)",
                 GroupName = "3. Data", Order = 9,
                 Description = "Volume minimum pour qu'un trade soit pris en compte en mode Brut. Mettre à 1 pour tout inclure.")]
        public int MinTradeVolume { get; set; }

        [Display(Name = "Enable Absorption Alert",
                 GroupName = "3. Data", Order = 10,
                 Description = "Déclenche une alerte sonore/visuelle si une absorption est détectée sur 3 ticks consécutifs (Cas 5 ou 6 ATAF).")]
        public bool EnableAbsorptionAlert { get; set; }
        #endregion

        // ═════════════════════════════════════════════════════════════════════
        #region Fenêtre UI
        public class PowerMeterWindow : Window
        {
            private readonly ATAF_PowerMeter indicator;
            private ProgressBar deltaBar;
            private ProgressBar lambdaBar;
            private ProgressBar forceBar;
            private TextBlock   stateText;
            private TextBlock   deltaText;
            private TextBlock   lambdaText;
            private TextBlock   diffText;       // Affichage de la Différence T-M
            private System.Windows.Shapes.Path arrowUp;
            private System.Windows.Shapes.Path arrowDown;
            private Polyline    diffTrend;      // Sparkline sur la Différence T-M (qui gagne)
            private string      lastFilterModeName = ""; // Suivi du mode actif pour mise à jour titre

            public PowerMeterWindow(ATAF_PowerMeter parent)
            {
                this.indicator   = parent;
                this.Title       = "ATAF PM  " + GetFilterModeName(parent.FilterMode);
                this.Background  = Brushes.Black;
                this.Width       = parent.HorizontalLayout ? 260 : 160;
                this.Height      = parent.HorizontalLayout ? 360 : parent.MeterSize + 270;
                this.WindowStyle = WindowStyle.None;
                this.AllowsTransparency = true;
                this.ResizeMode  = ResizeMode.CanResizeWithGrip;
                this.Opacity     = parent.Opacity / 100.0;
                this.Topmost     = parent.AlwaysOnTop;

                Grid mainGrid = new Grid();
                mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) }); // Header
                mainGrid.RowDefinitions.Add(new RowDefinition());                               // Contenu

                // ── En-tête ────────────────────────────────────────────────
                Grid headerGrid = new Grid
                {
                    Background = new SolidColorBrush(Color.FromRgb(25, 25, 30))
                };
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition());
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });

                headerGrid.Children.Add(new TextBlock
                {
                    Text                = "ATAF PM  " + GetFilterModeName(parent.FilterMode),
                    Foreground          = Brushes.LightGray,
                    FontSize            = 10,
                    FontWeight          = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment   = VerticalAlignment.Center,
                    Margin              = new Thickness(10, 0, 0, 0)
                });

                Button resetBtn = new Button
                {
                    Content         = "R",
                    Foreground      = Brushes.White,
                    Background      = Brushes.DarkRed,
                    BorderThickness = new Thickness(0),
                    FontSize        = 10,
                    FontWeight      = FontWeights.Bold,
                    Width           = 20,
                    Height          = 20,
                    Margin          = new Thickness(0, 0, 5, 0),
                    Cursor          = System.Windows.Input.Cursors.Hand,
                    ToolTip         = "Réinitialiser les données cumulées"
                };
                resetBtn.Click += (s, e) => indicator.ResetMetrics();
                Grid.SetColumn(resetBtn, 1);
                headerGrid.Children.Add(resetBtn);

                headerGrid.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                        this.DragMove();
                };
                Grid.SetRow(headerGrid, 0);
                mainGrid.Children.Add(headerGrid);

                // ── Contenu principal ──────────────────────────────────────
                Grid contentPanel = new Grid { Margin = new Thickness(10) };
                contentPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(50) }); // Flèches
                contentPanel.RowDefinitions.Add(new RowDefinition());                               // Barres T / M / Force
                contentPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(45) }); // Sparkline Différence
                contentPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });    // Stats

                // ── Flèches directionnelles ────────────────────────────────
                Grid arrowGrid = new Grid();
                arrowUp   = CreateArrow("M 0,10 L 12,10 L 6,0 Z",  VerticalAlignment.Top);
                arrowDown = CreateArrow("M 0,0 L 12,0 L 6,10 Z",   VerticalAlignment.Bottom);
                arrowGrid.Children.Add(arrowUp);
                arrowGrid.Children.Add(arrowDown);
                Grid.SetRow(arrowGrid, 0);
                contentPanel.Children.Add(arrowGrid);

                // ── Barres T (Takers) / M (Makers) / Force ────────────────
                bool isHoriz = parent.HorizontalLayout;
                Grid barsGrid = new Grid { Margin = new Thickness(0, 5, 0, 10) };

                if (isHoriz)
                    for (int i = 0; i < 3; i++) barsGrid.RowDefinitions.Add(new RowDefinition());
                else
                    for (int i = 0; i < 3; i++) barsGrid.ColumnDefinitions.Add(new ColumnDefinition());

                deltaBar  = CreateBar(indicator.ColorDeltaPlus,  isHoriz);
                lambdaBar = CreateBar(indicator.ColorLambdaPlus, isHoriz);
                forceBar  = CreateBar(indicator.ColorNeutral,    isHoriz);
                AddBarWithLabel(barsGrid, deltaBar,  "T",     0, isHoriz);  // Takers
                AddBarWithLabel(barsGrid, lambdaBar, "M",     1, isHoriz);  // Makers
                AddBarWithLabel(barsGrid, forceBar,  "∆T-M",  2, isHoriz);  // Différence ATAF
                Grid.SetRow(barsGrid, 1);
                contentPanel.Children.Add(barsGrid);

                // ── Sparkline : Différence T-M (Qui gagne la bataille ?) ──
                // Conforme au document : "Comment la liquidité passive réagit-elle
                // face à l'agressivité du marché ?"
                Grid trendGrid = new Grid
                {
                    Background   = new SolidColorBrush(Color.FromRgb(12, 12, 18)),
                    Margin       = new Thickness(0, 5, 0, 5),
                    ClipToBounds = true
                };

                // Ligne de référence zéro
                System.Windows.Shapes.Line zeroLine = new System.Windows.Shapes.Line
                {
                    Stroke          = new SolidColorBrush(Color.FromRgb(50, 50, 55)),
                    StrokeThickness = 0.8,
                    X1 = 0, Y1 = 22, X2 = 1000, Y2 = 22   // Y centré à 22px (mi-hauteur 45px)
                };
                trendGrid.Children.Add(zeroLine);

                diffTrend = new Polyline
                {
                    Stroke             = Brushes.White,
                    StrokeThickness    = 1.2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap   = PenLineCap.Round
                };
                trendGrid.Children.Add(diffTrend);
                trendGrid.Children.Add(new TextBlock
                {
                    Text       = "T−M",
                    Foreground = new SolidColorBrush(Color.FromRgb(60, 60, 70)),
                    FontSize   = 7,
                    Margin     = new Thickness(2, 1, 0, 0)
                });
                Grid.SetRow(trendGrid, 2);
                contentPanel.Children.Add(trendGrid);

                // ── Panneau statistiques ───────────────────────────────────
                StackPanel statsStack = new StackPanel { Margin = new Thickness(0, 5, 0, 5) };

                // État principal : "TA 75%" / "MA 60%" / "NEUTRE"
                stateText = new TextBlock
                {
                    Text                = "NEUTRE 0%",
                    Foreground          = Brushes.White,
                    FontSize            = 12,
                    FontWeight          = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                // Valeurs brutes T et M
                deltaText = new TextBlock
                {
                    Text                = "T: 0",
                    Foreground          = Brushes.SkyBlue,
                    FontSize            = 9,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                lambdaText = new TextBlock
                {
                    Text                = "M: 0",
                    Foreground          = Brushes.Orange,
                    FontSize            = 9,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                // Différence T-M (cœur de la lecture ATAF)
                diffText = new TextBlock
                {
                    Text                = "T−M: 0",
                    Foreground          = Brushes.White,
                    FontSize            = 9,
                    FontWeight          = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                statsStack.Children.Add(stateText);
                statsStack.Children.Add(deltaText);
                statsStack.Children.Add(lambdaText);
                statsStack.Children.Add(diffText);
                Grid.SetRow(statsStack, 3);
                contentPanel.Children.Add(statsStack);

                Grid.SetRow(contentPanel, 1);
                mainGrid.Children.Add(contentPanel);

                this.Content = mainGrid;
            }

            // ── Helpers de construction ────────────────────────────────────
            private static System.Windows.Shapes.Path CreateArrow(string geometry, VerticalAlignment va)
            {
                return new System.Windows.Shapes.Path
                {
                    Data                = Geometry.Parse(geometry),
                    Fill                = Brushes.DimGray,
                    Width               = 18,
                    Height              = 18,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment   = va
                };
            }

            private static ProgressBar CreateBar(Brush color, bool isHorizontal)
            {
                return isHorizontal
                    ? new ProgressBar
                    {
                        Orientation         = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        Height              = 18,
                        Foreground          = color,
                        Background          = new SolidColorBrush(Color.FromRgb(15, 15, 15)),
                        BorderThickness     = new Thickness(1),
                        BorderBrush         = Brushes.DimGray,
                        Minimum             = 0,
                        Maximum             = 100
                    }
                    : new ProgressBar
                    {
                        Orientation       = Orientation.Vertical,
                        VerticalAlignment = VerticalAlignment.Stretch,
                        Width             = 18,
                        Foreground        = color,
                        Background        = new SolidColorBrush(Color.FromRgb(15, 15, 15)),
                        BorderThickness   = new Thickness(1),
                        BorderBrush       = Brushes.DimGray,
                        Minimum           = 0,
                        Maximum           = 100
                    };
            }

            private static void AddBarWithLabel(Grid grid, ProgressBar bar,
                string label, int index, bool isHorizontal)
            {
                Grid cell = new Grid();
                TextBlock lbl;

                if (isHorizontal)
                {
                    cell.ColumnDefinitions.Add(new ColumnDefinition());
                    cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetColumn(bar, 0);
                    cell.Children.Add(bar);
                    lbl = new TextBlock
                    {
                        Text                = label,
                        Foreground          = Brushes.Gray,
                        FontSize            = 9,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment   = VerticalAlignment.Center,
                        Margin              = new Thickness(5, 0, 2, 0)
                    };
                    Grid.SetColumn(lbl, 1);
                    cell.Children.Add(lbl);
                    Grid.SetRow(cell, index);
                }
                else
                {
                    cell.RowDefinitions.Add(new RowDefinition());
                    cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetRow(bar, 0);
                    cell.Children.Add(bar);
                    lbl = new TextBlock
                    {
                        Text                = label,
                        Foreground          = Brushes.Gray,
                        FontSize            = 9,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin              = new Thickness(0, 2, 0, 0)
                    };
                    Grid.SetRow(lbl, 1);
                    cell.Children.Add(lbl);
                    Grid.SetColumn(cell, index);
                }
                grid.Children.Add(cell);
            }

            // ── Mise à jour des données UI ─────────────────────────────────
            // Appelée par le timer depuis le thread UI via InvokeAsync
            public void UpdateData(string state, double power,
                                   double delta, double lambda, double diff,
                                   bool absorptionAlert = false,
                                   string filterModeName = "")
            {
                this.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                    // ── Titre dynamique : mise à jour uniquement si le mode change ──
                    if (!string.IsNullOrEmpty(filterModeName) && filterModeName != lastFilterModeName)
                    {
                        lastFilterModeName = filterModeName;
                        this.Title = "ATAF PM  " + filterModeName;
                    }

                    // ── Indicateur d'absorption (bordure orange clignotante) ─
                    // Visible uniquement si EnableAbsorptionAlert est activé et absorption détectée
                    if (absorptionAlert && indicator.EnableAbsorptionAlert)
                    {
                        this.BorderBrush     = Brushes.Orange;
                        this.BorderThickness = new Thickness(2);
                    }
                    else
                    {
                        this.BorderBrush     = Brushes.Transparent;
                        this.BorderThickness = new Thickness(0);
                    }

                    // ── Sparkline Différence T-M ───────────────────────────
                    // Représente visuellement "qui gagne la bataille" dans le temps
                    if (diffTrend != null)
                    {
                        List<double> historyCopy;
                        lock (indicator.dataLock)
                            historyCopy = new List<double>(indicator.diffHistory);

                        if (historyCopy.Count > 1)
                        {
                            const double w = 120;
                            const double h = 45;
                            double maxVal = historyCopy.Max(v => Math.Abs(v));
                            if (maxVal < 0.01) maxVal = 1;

                            var pts = new PointCollection(historyCopy.Count);
                            for (int i = 0; i < historyCopy.Count; i++)
                            {
                                double x = (double)i / (MaxHistory - 1) * w;
                                // Centre à h/2, les valeurs positives montent, négatives descendent
                                double y = h / 2.0 - historyCopy[i] / maxVal * (h / 2.0 - 3);
                                pts.Add(new Point(x, y));
                            }
                            diffTrend.Points = pts;
                        }

                        // Couleur de la courbe selon qui domine (T ou M, haussier ou baissier)
                        if (diff > 0)
                            diffTrend.Stroke = delta >= 0 ? indicator.ColorFAPlus : indicator.ColorFAMinus;
                        else if (diff < 0)
                            diffTrend.Stroke = lambda >= 0 ? indicator.ColorFPPlus : indicator.ColorFPMinus;
                        else
                            diffTrend.Stroke = indicator.ColorNeutral;
                    }

                    // ── Barre de force (Différence normalisée) ─────────────
                    forceBar.Value = power;
                    stateText.Text = string.Format("{0} {1:F0}%", state, power);

                    // ── Barres T et M (normalisées dynamiquement) ──────────
                    // Utilise le max glissant calculé dans CalculateATAFMetrics()
                    // pour s'adapter automatiquement à l'échelle de l'instrument
                    double normDelta  = indicator.maxAbsDelta  > 0 ? Math.Abs(delta)  / indicator.maxAbsDelta  * 100.0 : 0;
                    double normLambda = indicator.maxAbsLambda > 0 ? Math.Abs(lambda) / indicator.maxAbsLambda * 100.0 : 0;
                    deltaBar.Value  = Math.Min(100, normDelta);
                    lambdaBar.Value = Math.Min(100, normLambda);

                    // Couleurs des barres selon le signe
                    Brush dColor = delta  >= 0 ? indicator.ColorDeltaPlus  : indicator.ColorDeltaMinus;
                    Brush lColor = lambda >= 0 ? indicator.ColorLambdaPlus : indicator.ColorLambdaMinus;

                    deltaBar.Foreground  = dColor;
                    lambdaBar.Foreground = lColor;

                    // Textes numériques bruts
                    deltaText.Text       = string.Format("T: {0}",    (int)delta);
                    lambdaText.Text      = string.Format("M: {0:F0}", lambda);
                    deltaText.Foreground = dColor;
                    lambdaText.Foreground= lColor;

                    // Différence T-M : valeur brute et couleur directionnelle
                    if (diffText != null)
                    {
                        diffText.Text = string.Format("T−M: {0:F0}", diff);
                        Brush diffColor;
                        if (Math.Abs(diff) < 0.01) diffColor = indicator.ColorNeutral;
                        else if (diff > 0)         diffColor = delta  >= 0 ? indicator.ColorFAPlus  : indicator.ColorFAMinus;
                        else                       diffColor = lambda >= 0 ? indicator.ColorFPPlus  : indicator.ColorFPMinus;
                        diffText.Foreground = diffColor;
                    }

                    // ── Couleurs directionnelles globales ──────────────────
                    // Conforme aux 6 cas ATAF :
                    // TA+ / TA- : Takers gagnent (haussier ou baissier)
                    // MA+ / MA- : Makers gagnent (absorption acheteuse ou vendeuse)
                    // NEUTRE    : équilibre
                    if (state == "TA")
                    {
                        Brush c = delta >= 0 ? indicator.ColorFAPlus : indicator.ColorFAMinus;
                        ApplyStateColor(c, delta >= 0);
                        forceBar.Foreground = c;
                    }
                    else if (state == "MA")
                    {
                        Brush c = lambda >= 0 ? indicator.ColorFPPlus : indicator.ColorFPMinus;
                        ApplyStateColor(c, lambda >= 0);
                        forceBar.Foreground = c;
                    }
                    else
                    {
                        forceBar.Foreground     = indicator.ColorNeutral;
                        arrowUp.Fill            = Brushes.DimGray;
                        arrowDown.Fill          = Brushes.DimGray;
                        stateText.Foreground    = Brushes.Gray;
                    }
                    } // fin try
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("ATAF PM UI error: " + ex.Message);
                    }
                });
            }

            // ── Helper : nom lisible du mode de filtrage ───────────────────
            // Délègue à la méthode statique de l'indicateur (source unique)
            internal static string GetFilterModeName(FilterMode mode)
            {
                switch (mode)
                {
                    case FilterMode.Brut:    return "Brut";
                    case FilterMode.Blocs:   return "Blocs";
                    case FilterMode.Lisse:   return "Lissé";
                    case FilterMode.Iceberg: return "Iceberg";
                    default:                 return mode.ToString();
                }
            }

            // Applique une couleur directionnelle aux éléments de l'état actif
            private void ApplyStateColor(Brush c, bool isPositive)
            {
                forceBar.Foreground  = c;
                arrowUp.Fill         = isPositive ? c : Brushes.DimGray;
                arrowDown.Fill       = isPositive ? Brushes.DimGray : c;
                stateText.Foreground = c;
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
		private ATAF_PowerMeter[] cacheATAF_PowerMeter;
		public ATAF_PowerMeter ATAF_PowerMeter(Orientation orientation, int meterSize, bool alwaysOnTop)
		{
			return ATAF_PowerMeter(Input, orientation, meterSize, alwaysOnTop);
		}

		public ATAF_PowerMeter ATAF_PowerMeter(ISeries<double> input, Orientation orientation, int meterSize, bool alwaysOnTop)
		{
			if (cacheATAF_PowerMeter != null)
				for (int idx = 0; idx < cacheATAF_PowerMeter.Length; idx++)
					if (cacheATAF_PowerMeter[idx] != null && cacheATAF_PowerMeter[idx].Orientation == orientation && cacheATAF_PowerMeter[idx].MeterSize == meterSize && cacheATAF_PowerMeter[idx].AlwaysOnTop == alwaysOnTop && cacheATAF_PowerMeter[idx].EqualsInput(input))
						return cacheATAF_PowerMeter[idx];
			return CacheIndicator<ATAF_PowerMeter>(new ATAF_PowerMeter(){ Orientation = orientation, MeterSize = meterSize, AlwaysOnTop = alwaysOnTop }, input, ref cacheATAF_PowerMeter);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.ATAF_PowerMeter ATAF_PowerMeter(Orientation orientation, int meterSize, bool alwaysOnTop)
		{
			return indicator.ATAF_PowerMeter(Input, orientation, meterSize, alwaysOnTop);
		}

		public Indicators.ATAF_PowerMeter ATAF_PowerMeter(ISeries<double> input , Orientation orientation, int meterSize, bool alwaysOnTop)
		{
			return indicator.ATAF_PowerMeter(input, orientation, meterSize, alwaysOnTop);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.ATAF_PowerMeter ATAF_PowerMeter(Orientation orientation, int meterSize, bool alwaysOnTop)
		{
			return indicator.ATAF_PowerMeter(Input, orientation, meterSize, alwaysOnTop);
		}

		public Indicators.ATAF_PowerMeter ATAF_PowerMeter(ISeries<double> input , Orientation orientation, int meterSize, bool alwaysOnTop)
		{
			return indicator.ATAF_PowerMeter(input, orientation, meterSize, alwaysOnTop);
		}
	}
}

#endregion
