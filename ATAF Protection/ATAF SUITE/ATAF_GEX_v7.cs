#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Management;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
using SharpDX;
using SharpDX.DirectWrite;
using D2DBrush = SharpDX.Direct2D1.Brush;
using D2DSolidColorBrush = SharpDX.Direct2D1.SolidColorBrush;
using D2DFactory = SharpDX.Direct2D1.Factory;
using D2DRenderTarget = SharpDX.Direct2D1.RenderTarget;
using DWriteFactory = SharpDX.DirectWrite.Factory;
using FontWeight = SharpDX.DirectWrite.FontWeight;
using TextAlignment = SharpDX.DirectWrite.TextAlignment;
using ParagraphAlignment = SharpDX.DirectWrite.ParagraphAlignment;
using Color4 = SharpDX.Color4;
using ATAF.Protection;
#endregion

// ═══════════════════════════════════════════════════════════════════════════════
//  ATAF_GEX — Gamma Exposure sur NinjaTrader 8
//  Version 1.0 — 2026
//
//  Source : API CBOE flux gratuit (décalé 15min)
//  Calcul : cahier des charges SpotGamma / CBOE Algorithms
//
//  Niveaux calculés :
//    CW   → Call Wall        : résistance ultime (max Call GEX)
//    PW   → Put Wall         : support ultime (min Put GEX)
//    ZG   → Zero Gamma       : pivot Market Makers (interpolation cumul = 0)
//    CB   → Combo Level      : congestion OI brute (max Call OI + Put OI)
//    LG   → Local Gamma      : top 4 pics locaux de |Net GEX|
//    VT-C → Volume Trigger C : strike max volume Call intraday (après 9h30 EST)
//    VT-P → Volume Trigger P : strike max volume Put intraday  (après 9h30 EST)
//
//  API publique exposée pour ATAF_Trigger :
//    ContexteGEX, NiveauCW, NiveauPW, NiveauZG, NiveauCB
//    IsAboveZeroGamma(), IsBelowZeroGamma(), NearLevel()
// ═══════════════════════════════════════════════════════════════════════════════

namespace NinjaTrader.NinjaScript.Indicators
{
    // ── Contexte GEX exposé au Trigger ───────────────────────────────────────
    public enum ContexteGEX
    {
        Inconnu,         // Données non encore chargées
        GEXPositif,      // Prix > ZG → régime réversion, MM couvrent en achetant les baisses
        GEXNegatif,      // Prix < ZG → régime accélération, MM vendent les hausses
        ZoneTransition   // Prix dans un corridor autour du ZG
    }

    // ── Structure d'un niveau GEX ────────────────────────────────────────────
    public struct NiveauGEX
    {
        public double Prix;
        public double Valeur;   // GEX net en K (divisé par 1000 pour affichage)
        public string Label;
        public bool   Valide;
    }

    // ── Données brutes d'un strike (parsées depuis CBOE JSON) ────────────────
    public class StrikeData
    {
        public double Strike;
        public double CallGamma;    // gamma unitaire call
        public double PutGamma;     // gamma unitaire put
        public double CallIV;       // volatilité implicite call (fraction, ex 0.20)
        public double PutIV;        // volatilité implicite put
        public DateTime Expiration; // date d'expiration extraite du code option
        public long   CallOI;
        public long   PutOI;
        public long   CallVolume;
        public long   PutVolume;
        public double CallGEX;      // call_gamma * call_OI * 100 * spot² * 0.01
        public double PutGEX;       // put_gamma  * put_OI  * 100 * spot² * 0.01 (négatif)
        public double NetGEX;       // CallGEX + PutGEX
    }

    internal static class GEXLicenseManager
    {
        private const string PRODUCT_ID = "ATAF_GEX_V31";
        private const string LICENSE_FILE = "ATAF_GEX_License.lic";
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

    public class ATAF_GEX : Indicator
    {
        private bool isAuthorized = false;
        private string _cachedMachineId = null;

        private bool CheckLicense()
        {
            string msg;
            bool result = GEXLicenseManager.IsLicenseValid(out _cachedMachineId, out msg);
            return result;
        }

        // ══════════════════════════════════════════════════════════════════════
        #region Variables privées

        // ── Client HTTP (singleton par indicateur) ────────────────────────────
        private static readonly HttpClient _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        // ── État du chargement ────────────────────────────────────────────────
        private CancellationTokenSource _cts;
        private Timer                   _refreshTimer;
        private readonly object         _gexLock   = new object();
        private bool                    _chargement = false;
        private DateTime                _dernierChargement = DateTime.MinValue;
        private string                  _statusMessage     = "Initialisation...";

        // ── Données calculées (protégées par _gexLock) ───────────────────────
        private List<StrikeData> _strikes    = new List<StrikeData>();
        private double           _spotPrice  = 0;

        // ── Niveaux GEX calculés ─────────────────────────────────────────────
        // Déclarés internal pour accès direct depuis ATAF_Trigger
        internal NiveauGEX NiveauCW   = new NiveauGEX { Label = "CW"  };
        internal NiveauGEX NiveauPW   = new NiveauGEX { Label = "PW"  };
        internal NiveauGEX NiveauZG   = new NiveauGEX { Label = "ZG"  };
        internal NiveauGEX NiveauCB   = new NiveauGEX { Label = "CB"  };
        internal NiveauGEX NiveauVTC  = new NiveauGEX { Label = "VT-C"};
        internal NiveauGEX NiveauVTP  = new NiveauGEX { Label = "VT-P"};
        internal NiveauGEX[] NiveauxLG = new NiveauGEX[4];

        // ── Contexte GEX courant ──────────────────────────────────────────────
        internal ContexteGEX ContexteGEX = ContexteGEX.Inconnu;

        // ── Nouveaux niveaux (Axe 3 — métriques de marché) ────────────────────
        internal NiveauGEX NiveauHVL = new NiveauGEX { Label = "HVL" }; // High Volume Level (volume jour, distinct du CB en OI)
        internal double    NetGammaNotionalTotal = 0;   // Somme algébrique du GEX sur TOUTE la chaîne (pas seulement zone active)
        internal double    GammaTiltRatio        = 1.0; // Ratio GEX Call total / GEX Put total (toute la chaîne)
        internal NiveauGEX NiveauZG0DTE = new NiveauGEX { Label = "ZG-0DTE" }; // Zero Gamma calculé sur l'échéance la plus proche uniquement
        internal bool      RegimeShortGamma = false;    // true si NetGammaNotionalTotal < 0 → MM amplifient les mouvements

        // ── Flag : niveaux à redessiner au prochain OnBarUpdate ───────────────
        private volatile bool _niveauxADessiner = false;

        // ── Fenêtre Interval Map ──────────────────────────────────────────────
        private IntervalMapWindow _intervalMap;
        private static readonly string IntervalMapPosFile = System.IO.Path.Combine(
            NinjaTrader.Core.Globals.UserDataDir, "templates", "ATAF_IntervalMap_WindowPos.cfg");

        // ── Tolérance zone de transition autour du ZG (en ticks) ─────────────
        private const int ZG_TOLERANCE_TICKS = 20;

        // ── Tracking mouvement de prix pour recalcul dynamique ────────────────
        // Le recalcul sur mouvement réutilise les données brutes déjà en mémoire
        // sans refaire l'appel réseau CBOE — instantané et gratuit
        private double _spotDernierCalcul   = 0;    // spot utilisé pour le dernier calcul de niveaux
        private double _spotCourant         = 0;    // dernier prix connu du graphique
        private int    _seuilMouvementTicks = 20;   // recalcul si écart > N ticks (exposé en propriété)

        // ── Données brutes CBOE conservées en mémoire entre les appels réseau ─
        // Permet le recalcul des niveaux sur mouvement de prix sans appel réseau
        private List<StrikeData> _donneesBreutes = new List<StrikeData>();
        private double           _spotBrut       = 0; // spot reçu lors du dernier appel CBOE

        // ── Données pour le rendu visuel Interval Map ─────────────────────────
        private List<StrikeData> _sortedStrikesForRender = new List<StrikeData>();
        private double _totalCallGEX, _totalPutGEX, _callPct, _putPct;

        // ── Ressources SharpDX mises en cache ─────────────────────────────────
        private D2DFactory _d2dFactory;
        private SharpDX.DirectWrite.Factory _dwFactory;
        private SharpDX.DirectWrite.TextFormat _lblTextFormat;

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region OnStateChange

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "ATAF GEX — Niveaux Gamma Exposure depuis CBOE (flux gratuit décalé 15min). " +
                              "Calcule CW, PW, ZG, CB, LG, VT-C, VT-P selon la logique SpotGamma.";
                Name        = "ATAF_GEX";
                Calculate   = Calculate.OnEachTick;  // nécessaire pour OnMarketData (recalcul dynamique sur mouvement prix)
                IsOverlay   = true;
                IsSuspendedWhileInactive = true;
                DrawOnPricePanel = true;

                // ── Symbole CBOE (ex: "SPX", "NDX", "SPY") ──────────────────
                SymboleCBOE             = "SPX";
                RefreshMinutes          = 15;   // rafraîchissement toutes les N minutes
                ExpirationJoursFallback = 30;

                // ── Affichage des niveaux ────────────────────────────────────
                AfficherCW       = true;
                AfficherPW       = true;
                AfficherZG       = true;
                AfficherCB       = true;
                AfficherLG       = true;
                AfficherVT       = true;
                AfficherLabels   = true;
                AfficherIntervalMap = true;  // Fenêtre Interval Map activée par défaut
                AfficherHVL      = true;
                AfficherZG0DTE   = true;
                EpaisseurLigne   = 2;

                // ── Couleurs (palette claire, lecture immédiate) ──────────────
                CouleurCW        = Brushes.LimeGreen;     // vert — résistance
                CouleurPW        = Brushes.Red;           // rouge — support
                CouleurZG        = Brushes.Yellow;
                CouleurCB        = Brushes.MediumPurple;
                CouleurLG        = Brushes.DimGray;
                CouleurVTC       = Brushes.LimeGreen;
                CouleurVTP       = Brushes.Tomato;
                CouleurHVL       = Brushes.Cyan;
                CouleurZG0DTE    = Brushes.Gold;

                // ── Rendu Interval Map ────────────────────────────────────────
                CouleurProfileBar    = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(100, 39, 174, 96));
                CouleurProfileBarNeg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(100, 231, 76, 60));
                ProfilBarWidthPixels = 60;
                ActiverProfileBar    = true;
                ActiverRatioBanner   = true;
                ActiverLabelsDroite  = true;

                // ── Filtre zone active (+/- 20% autour du spot) ───────────────
                FiltreZoneActive        = 20;  // % — conforme au cahier des charges

                // ── Recalcul dynamique sur mouvement de prix ──────────────────
                // Si le prix s'écarte de ce nombre de ticks du spot utilisé pour
                // le dernier calcul, les niveaux sont recalculés immédiatement
                // sur les données déjà en mémoire, sans appel réseau.
                SeuilMouvementRecalcul  = 20;  // ticks (défaut : 20 ticks = 5 points sur ES)
                isAuthorized            = false;
            }
            else if (State == State.Configure)
            {
                isAuthorized = CheckLicense();
                Print("ATAF GEX: Licence " + (isAuthorized ? "VALIDÉE" : "ABSENTE/INVALIDE"));
                if (!isAuthorized)
                {
                    Print("-----------------------------------------------------------");
                    Print("ATAF GEX: LICENCE NON TROUVÉE OU INVALIDE");
                    Print("ID Machine à nous envoyer : " + _cachedMachineId);
                    Print("Placez ATAF_GEX_License.lic dans Documents/NinjaTrader 8/templates/");
                    Print("-----------------------------------------------------------");
                }
            }
            else if (State == State.DataLoaded)
            {
                if (!isAuthorized) return;
                _cts = new CancellationTokenSource();
                Task.Run(() => ChargerGEX(_cts.Token));
                _refreshTimer = new Timer(
                    _ => Task.Run(() => ChargerGEX(_cts.Token)),
                    null,
                    TimeSpan.FromMinutes(RefreshMinutes),
                    TimeSpan.FromMinutes(RefreshMinutes));

                // Ouvrir la fenêtre Interval Map si activée
                if (AfficherIntervalMap && ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() =>
                    {
                        if (_intervalMap != null && _intervalMap.IsLoaded)
                        {
                            SauvegarderBornesIntervalMap(_intervalMap);
                            _intervalMap.Closed -= OnIntervalMapClosed;
                            _intervalMap.Close();
                            _intervalMap = null;
                        }
                        _intervalMap = new IntervalMapWindow(this);
                        RestaurerBornesIntervalMap(_intervalMap);
                        _intervalMap.Closed += OnIntervalMapClosed;
                        _intervalMap.Show();
                    });
                }
            }
            else if (State == State.Terminated)
            {
                if (_cts != null) _cts.Cancel();
                if (_cts != null) _cts.Dispose();
                if (_refreshTimer != null) _refreshTimer.Dispose();

                IntervalMapWindow mapWin = _intervalMap;
                _intervalMap = null;
                if (mapWin != null)
                    mapWin.Dispatcher.InvokeAsync(() =>
                    {
                        if (mapWin.IsLoaded)
                        {
                            SauvegarderBornesIntervalMap(mapWin);
                            mapWin.Closed -= OnIntervalMapClosed;
                            mapWin.Close();
                        }
                    });

                EffacerNiveauxGraphique();

                // Nettoyer les ressources SharpDX
                _lblTextFormat?.Dispose();
                _lblTextFormat = null;
                _dwFactory?.Dispose();
                _dwFactory = null;
                _d2dFactory?.Dispose();
                _d2dFactory = null;
            }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region ChargerGEX — Appel CBOE + calcul

        private async Task ChargerGEX(CancellationToken ct)
        {
            lock (_gexLock)
            {
                if (_chargement) return; // éviter les appels parallèles
                _chargement = true;
            }
            _statusMessage = "Chargement CBOE...";
            AfficherStatus();

            try
            {
                // ── URL CBOE flux gratuit décalé 15min ───────────────────────
                // Les indices (SPX, NDX, VIX...) nécessitent un préfixe underscore
                string sym = SymboleCBOE.ToUpper();
                if (sym == "SPX" || sym == "NDX" || sym == "VIX" || sym == "RUT" || sym == "DJX")
                    sym = "_" + sym;
                string url = "https://cdn.cboe.com/api/global/delayed_quotes/options/" + sym + ".json";

                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                req.Headers.TryAddWithoutValidation("Referer", "https://www.cboe.com/");
                req.Headers.TryAddWithoutValidation("Origin", "https://www.cboe.com");
                var response = await _http.SendAsync(req, ct);
                response.EnsureSuccessStatusCode();
                string json = await response.Content.ReadAsStringAsync();
                if (ct.IsCancellationRequested) return;

                List<StrikeData> strikes = ParseCBOEJson(json);
                if (strikes == null || strikes.Count == 0)
                {
                    _statusMessage = "Aucune donnée CBOE reçue";
                    AfficherStatus();
                    return;
                }

                double spot = ExtraireSpot(json);
                if (spot <= 0)
                {
                    spot = _spotCourant > 0 ? _spotCourant : 0;
                }
                if (spot <= 0)
                {
                    _statusMessage = "Prix spot introuvable";
                    AfficherStatus();
                    return;
                }

                // ── Filtre zone active +/- FiltreZoneActive% ─────────────────
                double limiteBasse = spot * (1.0 - FiltreZoneActive / 100.0);
                double limiteHaute = spot * (1.0 + FiltreZoneActive / 100.0);
                var actifs = strikes
                    .Where(s => s.Strike >= limiteBasse && s.Strike <= limiteHaute)
                    .ToList();

                // ── Calcul GEX pour chaque strike de la chaîne complète ──────
                // 'actifs' est une sous-liste de 'strikes' (mêmes références d'objets),
                // donc un seul calcul sur 'strikes' suffit à mettre à jour CallGEX/PutGEX/NetGEX
                // pour les deux listes simultanément — évite un calcul redondant.
                CalculerGEXStrikes(strikes, spot);

                // ── Calcul des niveaux (zone active) + métriques macro (chaîne complète) ─
                var niveaux = CalculerNiveaux(actifs, spot, strikes);

                // ── Mettre à jour l'état sous lock ────────────────────────────
                lock (_gexLock)
                {
                    // Conserver les données brutes complètes (tous strikes, pas filtrés)
                    // pour permettre le recalcul dynamique sur mouvement de prix
                    _donneesBreutes       = strikes; // données complètes pré-filtre
                    _spotBrut             = spot;
                    _spotDernierCalcul    = spot;

                    _strikes          = actifs;
                    _spotPrice        = spot;
                    NiveauCW          = niveaux.CW;
                    NiveauPW          = niveaux.PW;
                    NiveauZG          = niveaux.ZG;
                    NiveauCB          = niveaux.CB;
                    NiveauxLG         = niveaux.LG;
                    NiveauVTC         = niveaux.VTC;
                    NiveauVTP         = niveaux.VTP;
                    // ── Nouveaux niveaux (Axe 3) ────────────────────────────────
                    NiveauHVL              = niveaux.HVL;
                    NiveauZG0DTE           = niveaux.ZG0DTE;
                    NetGammaNotionalTotal  = niveaux.NetGammaTotal;
                    GammaTiltRatio         = niveaux.GammaTilt;
                    RegimeShortGamma       = niveaux.NetGammaTotal < 0;
                    _dernierChargement = DateTime.Now;
                }

                // Recalculer le contexte avec le prix courant
                ActualiserContexte();

                // Mettre à jour les données de rendu visuel
                MettreAJourDonneesRendu(strikes, actifs, spot);

                _statusMessage = string.Format(
                    "GEX @ {0:HH:mm}  CW={1:F0}  PW={2:F0}  ZG={3:F2}  |  Régime: {4}  Tilt: {5:F2}",
                    DateTime.Now, NiveauCW.Prix, NiveauPW.Prix, NiveauZG.Prix,
                    RegimeShortGamma ? "SHORT GAMMA" : "LONG GAMMA",
                    GammaTiltRatio);
                AfficherStatus();

                // Force le dessin immédiat — même si OnBarUpdate ne se déclenche pas
                // (marché fermé, pas de nouveau tick). Utilise le dispatcher UI.
                _niveauxADessiner = true;
                if (ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() =>
                    {
                        if (_niveauxADessiner)
                        {
                            _niveauxADessiner = false;
                            DessinerNiveaux();
                        }
                    });
                }

                // Mettre à jour la fenêtre Interval Map avec les nouvelles données
                MettreAJourIntervalMap();

                Print(string.Format("[ATAF GEX] Chargé — Spot={0:F2}  CW={1:F0}  PW={2:F0}  ZG={3:F2}  CB={4:F0}  Strikes actifs={5}", spot, NiveauCW.Prix, NiveauPW.Prix, NiveauZG.Prix, NiveauCB.Prix, actifs.Count));
            }
            catch (TaskCanceledException) { /* Terminaison normale */ }
            catch (Exception ex)
            {
                _statusMessage = "Erreur CBOE: " + ex.Message.Substring(0, Math.Min(60, ex.Message.Length));
                AfficherStatus();
                Print("[ATAF GEX] Erreur: " + ex.Message);
                // Force l'affichage du message d'erreur sur le graphique
                _niveauxADessiner = true;
                if (ChartControl != null)
                    ChartControl.Dispatcher.InvokeAsync(() => { _niveauxADessiner = false; });
            }
            finally
            {
                lock (_gexLock) { _chargement = false; }
            }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region RecalculerSurMouvement — recalcul dynamique sans appel réseau

        // Recalcule tous les niveaux sur les données CBOE déjà en mémoire
        // en utilisant le nouveau prix spot courant.
        // Appelé depuis OnBarUpdate quand le prix s'écarte de SeuilMouvementRecalcul ticks.
        // Coût : quelques millisecondes (pas d'appel réseau).
        private void RecalculerSurMouvement(double nouveauSpot)
        {
            List<StrikeData> donneesBreutes;
            lock (_gexLock)
            {
                if (_donneesBreutes == null || _donneesBreutes.Count == 0) return;
                donneesBreutes = new List<StrikeData>(_donneesBreutes);
            }

            // Recalculer avec le nouveau spot comme centre du filtre zone active
            double limiteBasse = nouveauSpot * (1.0 - FiltreZoneActive / 100.0);
            double limiteHaute = nouveauSpot * (1.0 + FiltreZoneActive / 100.0);
            var actifs = donneesBreutes
                .Where(s => s.Strike >= limiteBasse && s.Strike <= limiteHaute)
                .ToList();

            if (actifs.Count == 0) return;

            // Recalculer le GEX avec le nouveau spot — sur la chaîne complète
            // (actifs partage les mêmes objets, donc un seul appel suffit)
            CalculerGEXStrikes(donneesBreutes, nouveauSpot);

            // Recalculer tous les niveaux + métriques macro (chaîne complète)
            var niveaux = CalculerNiveaux(actifs, nouveauSpot, donneesBreutes);

            lock (_gexLock)
            {
                _strikes           = actifs;
                _spotPrice         = nouveauSpot;
                _spotDernierCalcul = nouveauSpot;
                NiveauCW           = niveaux.CW;
                NiveauPW           = niveaux.PW;
                NiveauZG           = niveaux.ZG;
                NiveauCB           = niveaux.CB;
                NiveauxLG          = niveaux.LG;
                // ── Nouveaux niveaux (Axe 3) — recalculés à chaque mouvement ────
                NiveauHVL              = niveaux.HVL;
                NiveauZG0DTE           = niveaux.ZG0DTE;
                NetGammaNotionalTotal  = niveaux.NetGammaTotal;
                GammaTiltRatio         = niveaux.GammaTilt;
                RegimeShortGamma       = niveaux.NetGammaTotal < 0;
                // VT-C / VT-P : basés sur le volume intraday, pas recalculés sur mouvement de prix
                // Ils restent issus du dernier appel CBOE
            }

            ActualiserContexte();

            MettreAJourDonneesRendu(null, actifs, nouveauSpot);

            _niveauxADessiner = true;
            MettreAJourIntervalMap();

            Print(string.Format("[ATAF GEX] Recalcul dynamique — NouveauSpot={0:F2}  CW={1:F0}  PW={2:F0}  ZG={3:F2}", nouveauSpot, niveaux.CW.Prix, niveaux.PW.Prix, niveaux.ZG.Prix));
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region ParseCBOEJson — Extraction des données d'options

        // Parse le JSON CBOE pour extraire les données de chaque strike.
        // Format CBOE : {"data":{"options":[{"option":"SPX231215C04500000","gamma":0.0012,...}]}}
        private List<StrikeData> ParseCBOEJson(string json)
        {
            var result = new Dictionary<double, StrikeData>();
            try
            {
                // Extraction via regex — évite la dépendance à Newtonsoft.Json
                // Pattern : chaque objet option dans le tableau "options"
                var optionBlocks = Regex.Matches(json,
                    @"\{[^{}]*""option""\s*:\s*""([^""]+)""[^{}]*\}",
                    RegexOptions.Singleline);

                foreach (Match block in optionBlocks)
                {
                    string blockText = block.Value;
                    string optionCode = block.Groups[1].Value;

                    // Déduire le type (C=Call, P=Put) et le strike depuis le code option
                    // Format CBOE : SPX231215C04500000 → racine + YYMMDD + C/P + strike*1000
                    bool isCall = optionCode.Contains("C");
                    // Chercher le strike dans le code (8 derniers chiffres / 1000)
                    var strikeMatch = Regex.Match(optionCode, @"[CP](\d{8})$");
                    if (!strikeMatch.Success) continue;
                    double strike = double.Parse(strikeMatch.Groups[1].Value) / 1000.0;

                    // ── Axe 2 : extraction de la date d'expiration réelle ──────
                    // Format : 6 chiffres YYMMDD juste avant le C/P final
                    DateTime expiration = DateTime.MinValue;
                    var expMatch = Regex.Match(optionCode, @"(\d{6})[CP]\d{8}$");
                    if (expMatch.Success)
                    {
                        string yymmdd = expMatch.Groups[1].Value;
                        int yy = int.Parse(yymmdd.Substring(0, 2));
                        int mm = int.Parse(yymmdd.Substring(2, 2));
                        int dd = int.Parse(yymmdd.Substring(4, 2));
                        try { expiration = new DateTime(2000 + yy, mm, dd); }
                        catch { expiration = DateTime.MinValue; }
                    }

                    double gamma  = ExtraireDouble(blockText, "gamma");
                    double iv     = ExtraireDouble(blockText, "iv");           // volatilité implicite native CBOE
                    long   oi     = ExtraireLong(blockText, "open_interest");
                    long   vol    = ExtraireLong(blockText, "volume");

                    if (!result.ContainsKey(strike))
                        result[strike] = new StrikeData { Strike = strike, Expiration = expiration };

                    StrikeData sd = result[strike];
                    // Conserver l'expiration la plus proche si plusieurs échéances partagent le strike
                    // (priorité au 0DTE / frontmois pour la cohérence d'affichage)
                    if (sd.Expiration == DateTime.MinValue ||
                        (expiration != DateTime.MinValue && expiration < sd.Expiration))
                        sd.Expiration = expiration;

                    if (isCall)
                    {
                        sd.CallGamma  = gamma;
                        sd.CallIV     = iv;
                        sd.CallOI     = oi;
                        sd.CallVolume = vol;
                    }
                    else
                    {
                        sd.PutGamma  = gamma;
                        sd.PutIV     = iv;
                        sd.PutOI     = oi;
                        sd.PutVolume = vol;
                    }
                    result[strike] = sd;
                }
            }
            catch (Exception ex)
            {
                Print("[ATAF GEX] Erreur parsing JSON: " + ex.Message);
            }
            return result.Values.OrderBy(s => s.Strike).ToList();
        }

        private double ExtraireDouble(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*([+-]?[\\d.]+(?:e[+-]?\\d+)?)");
            if (!m.Success) return 0;
            double val;
            double.TryParse(m.Groups[1].Value,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out val);
            return val;
        }

        private long ExtraireLong(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*(\\d+)");
            if (!m.Success) return 0;
            long val;
            long.TryParse(m.Groups[1].Value, out val);
            return val;
        }

        private double ExtraireSpot(string json)
        {
            // Chercher "current_price" ou "last" au niveau racine du JSON
            var m = Regex.Match(json, @"""(?:current_price|last|underlying_price|spot)""\s*:\s*([+-]?[\d.]+)");
            if (!m.Success) return 0;
            double val;
            double.TryParse(m.Groups[1].Value,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out val);
            return val;
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region CalculerGEXStrikes — Formule cahier des charges

        private void CalculerGEXStrikes(List<StrikeData> strikes, double spot)
        {
            DateTime aujourdHui = DateTime.Now.Date;

            foreach (var s in strikes)
            {
                // ── Axe 2 : temps réel jusqu'à expiration ──────────────────────
                // Si l'expiration a été extraite du code option, l'utiliser.
                // Sinon, fallback sur ExpirationJoursFallback (comportement d'origine).
                double diffDays;
                if (s.Expiration != DateTime.MinValue)
                {
                    diffDays = (s.Expiration - aujourdHui).TotalDays;
                    // 0DTE : au moins 0.25 jour pour éviter division par zéro / gamma infini
                    diffDays = Math.Max(diffDays, 0.25);
                }
                else
                {
                    diffDays = ExpirationJoursFallback;
                }

                // ── Priorité 1 : gamma CBOE natif
                // ── Priorité 2 : fallback Black-Scholes avec IV réelle + expiration réelle
                double callGamma = s.CallGamma > 0
                    ? s.CallGamma
                    : GammaBlackScholes(spot, s.Strike, diffDays, s.CallIV);
                double putGamma  = s.PutGamma  > 0
                    ? s.PutGamma
                    : GammaBlackScholes(spot, s.Strike, diffDays, s.PutIV);

                // Formule GEX : Gamma * OI * 100 * Spot² * 0.01
                // Call GEX positif (soutien), Put GEX négatif (pesanteur)
                s.CallGEX = callGamma * s.CallOI * 100.0 * spot * spot * 0.01;
                s.PutGEX  = -(putGamma * s.PutOI * 100.0 * spot * spot * 0.01);
                s.NetGEX  = s.CallGEX + s.PutGEX;
            }
        }

        // Fallback Black-Scholes si gamma CBOE absent.
        // Axe 1 — Utilise l'IV native CBOE de l'option si disponible (champ "iv" du JSON),
        // sinon retombe sur 20% forfaitaire (comportement d'origine, dernier recours).
        // Axe 2 — Le temps t est calculé depuis l'expiration réelle du code option,
        // passé en paramètre par CalculerGEXStrikes (diffDaysReel), au lieu du forfait fixe.
        private double GammaBlackScholes(double spot, double strike, double diffDaysReel, double ivNative)
        {
            if (spot <= 0 || strike <= 0) return 0;

            // IV réelle si disponible et plausible (entre 1% et 500%), sinon forfait 20%
            double vol = (ivNative > 0.01 && ivNative < 5.0) ? ivNative : 0.20;

            double diffDays = Math.Max(diffDaysReel, 0.25);
            double t = diffDays / 365.0;
            if (t <= 0) return 0;
            try
            {
                double d1 = (Math.Log(spot / strike) + 0.5 * vol * vol * t)
                          / (vol * Math.Sqrt(t));
                double nd1 = Math.Exp(-0.5 * d1 * d1) / Math.Sqrt(2.0 * Math.PI);
                return nd1 / (spot * vol * Math.Sqrt(t));
            }
            catch { return 0; }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region CalculerNiveaux — CW / PW / ZG / CB / LG / VT

        private struct NiveauxResult
        {
            public NiveauGEX CW;
            public NiveauGEX PW;
            public NiveauGEX ZG;
            public NiveauGEX CB;
            public NiveauGEX[] LG;
            public NiveauGEX VTC;
            public NiveauGEX VTP;
            // ── Nouveaux niveaux (Axe 3) ───────────────────────────────────────
            public NiveauGEX HVL;          // High Volume Level (volume jour, distinct du CB)
            public NiveauGEX ZG0DTE;       // Zero Gamma calculé sur l'échéance la plus proche uniquement
            public double    NetGammaTotal; // Somme algébrique du GEX — TOUTE la chaîne, pas juste zone active
            public double    GammaTilt;     // Ratio GEX Call / GEX Put — toute la chaîne
        }

        private NiveauxResult CalculerNiveaux(List<StrikeData> strikes, double spot, List<StrikeData> chaineComplete = null)
        {
            // Pour les métriques macro (Net Gamma Total, Gamma Tilt), utiliser la chaîne
            // complète si fournie — sinon retomber sur la liste filtrée (comportement historique)
            var pourMetriquesMacro = chaineComplete ?? strikes;
            // ── CW : Call Wall — max Call GEX ────────────────────────────────
            var cw = new NiveauGEX { Label = "CW", Valide = false };
            var cwData = strikes.OrderByDescending(s => s.CallGEX).FirstOrDefault();
            if (cwData != null)
                cw = new NiveauGEX { Label = "CW", Prix = cwData.Strike, Valeur = cwData.CallGEX / 1000.0, Valide = true };

            // ── PW : Put Wall — min Put GEX (le plus négatif) ────────────────
            var pw = new NiveauGEX { Label = "PW", Valide = false };
            var pwData = strikes.OrderBy(s => s.PutGEX).FirstOrDefault();
            if (pwData != null)
                pw = new NiveauGEX { Label = "PW", Prix = pwData.Strike, Valeur = pwData.PutGEX / 1000.0, Valide = true };

            // ── ZG : Zero Gamma — interpolation linéaire du croisement à zéro ─
            var zg = CalculerZeroGamma(strikes, spot);

            // ── CB : Combo Level — max (Call OI + Put OI) ────────────────────
            var cb = new NiveauGEX { Label = "CB", Valide = false };
            var cbData = strikes.OrderByDescending(s => s.CallOI + s.PutOI).FirstOrDefault();
            if (cbData != null)
                cb = new NiveauGEX { Label = "CB", Prix = cbData.Strike, Valeur = (cbData.CallOI + cbData.PutOI) / 1000.0, Valide = true };

            // ── LG : Local Gamma — top 4 pics locaux de |Net GEX| ────────────
            var lg = CalculerLocalGamma(strikes, cw.Prix, pw.Prix);

            // ── VT-C / VT-P : Volume Triggers — actifs après 9h30 EST ────────
            bool sessionOuverte = DateTime.UtcNow.AddHours(-5).TimeOfDay >= TimeSpan.FromHours(9.5);
            var vtc = new NiveauGEX { Label = "VT-C", Valide = false };
            var vtp = new NiveauGEX { Label = "VT-P", Valide = false };
            if (sessionOuverte)
            {
                var vtcData = strikes.OrderByDescending(s => s.CallVolume).FirstOrDefault();
                if (vtcData != null)
                    vtc = new NiveauGEX { Label = "VT-C", Prix = vtcData.Strike, Valeur = vtcData.CallVolume / 1000.0, Valide = true };
                var vtpData = strikes.OrderByDescending(s => s.PutVolume).FirstOrDefault();
                if (vtpData != null)
                    vtp = new NiveauGEX { Label = "VT-P", Prix = vtpData.Strike, Valeur = vtpData.PutVolume / 1000.0, Valide = true };
            }

            // ── HVL : High Volume Level — max (Call Vol + Put Vol) intraday ───
            // Distinct du CB qui se base sur l'Open Interest cumulé historique.
            // Le HVL réagit en temps réel pendant la session.
            var hvl = new NiveauGEX { Label = "HVL", Valide = false };
            var hvlData = strikes.OrderByDescending(s => s.CallVolume + s.PutVolume).FirstOrDefault();
            if (hvlData != null && (hvlData.CallVolume + hvlData.PutVolume) > 0)
                hvl = new NiveauGEX { Label = "HVL", Prix = hvlData.Strike,
                    Valeur = (hvlData.CallVolume + hvlData.PutVolume) / 1000.0, Valide = true };

            // ── ZG-0DTE : Zero Gamma calculé sur l'échéance la plus proche seule ─
            // Le ZG toutes échéances peut être très différent du ZG 0DTE,
            // qui est souvent plus pertinent pour le trading intraday.
            DateTime echeanceProche = strikes
                .Where(s => s.Expiration != DateTime.MinValue)
                .OrderBy(s => s.Expiration)
                .Select(s => s.Expiration)
                .FirstOrDefault();
            NiveauGEX zg0dte = new NiveauGEX { Label = "ZG-0DTE", Valide = false };
            if (echeanceProche != DateTime.MinValue)
            {
                var strikes0dte = strikes.Where(s => s.Expiration == echeanceProche).ToList();
                if (strikes0dte.Count >= 2)
                {
                    zg0dte = CalculerZeroGamma(strikes0dte, spot);
                    zg0dte.Label = "ZG-0DTE";
                }
            }

            // ── Net Gamma Notional total + Gamma Tilt — TOUTE la chaîne ──────
            // Contrairement aux niveaux ci-dessus, ces deux métriques de contexte
            // utilisent l'ensemble des strikes reçus (pas seulement la zone active
            // filtrée ±20%), pour donner une vision macro du régime de marché.
            // Nécessite que CalculerGEXStrikes ait déjà été appelé sur pourMetriquesMacro
            // pour que CallGEX/PutGEX/NetGEX soient renseignés sur la chaîne complète.
            double totalCallGEXFull = pourMetriquesMacro.Sum(s => Math.Max(0, s.CallGEX));
            double totalPutGEXFull  = pourMetriquesMacro.Sum(s => Math.Abs(Math.Min(0, s.PutGEX)));
            double netGammaTotal    = pourMetriquesMacro.Sum(s => s.NetGEX);
            double gammaTilt        = totalPutGEXFull > double.Epsilon
                ? totalCallGEXFull / totalPutGEXFull
                : (totalCallGEXFull > 0 ? double.PositiveInfinity : 1.0);

            return new NiveauxResult
            {
                CW = cw, PW = pw, ZG = zg, CB = cb, LG = lg, VTC = vtc, VTP = vtp,
                HVL = hvl, ZG0DTE = zg0dte,
                NetGammaTotal = netGammaTotal, GammaTilt = gammaTilt
            };
        }

        // ── ZG : interpolation linéaire sur le cumul GEX ────────────────────
        private NiveauGEX CalculerZeroGamma(List<StrikeData> strikes, double spot)
        {
            var zg = new NiveauGEX { Label = "ZG", Valide = false };
            if (strikes.Count < 2) return zg;

            // Calcul du GEX cumulatif du bas vers le haut
            double cumul = 0;
            var cumulStrikes = new List<double>();
            var cumulValues  = new List<double>();
            foreach (var s in strikes.OrderBy(x => x.Strike))
            {
                cumul += s.NetGEX;
                cumulStrikes.Add(s.Strike);
                cumulValues.Add(cumul);
            }

            // Chercher le croisement de polarité le plus proche du spot
            List<NiveauGEX> candidats = new List<NiveauGEX>();
            for (int i = 1; i < cumulStrikes.Count; i++)
            {
                double prevCumul = cumulValues[i - 1];
                double currCumul = cumulValues[i];
                double prevStrike = cumulStrikes[i - 1];
                double currStrike = cumulStrikes[i];

                if ((prevCumul < 0 && currCumul >= 0) || (prevCumul >= 0 && currCumul < 0))
                {
                    // Interpolation linéaire : trouver le zéro exact
                    double ratio = Math.Abs(prevCumul) / (Math.Abs(prevCumul) + Math.Abs(currCumul));
                    double zgPrix = prevStrike + ratio * (currStrike - prevStrike);
                    candidats.Add(new NiveauGEX
                    {
                        Label  = "ZG",
                        Prix   = zgPrix,
                        Valeur = 0,
                        Valide = true
                    });
                }
            }

            // Si plusieurs ZG, prendre le plus proche du spot (cahier des charges)
            if (candidats.Count > 0)
                zg = candidats.OrderBy(c => Math.Abs(c.Prix - spot)).First();

            return zg;
        }

        // ── LG : top 4 pics locaux ────────────────────────────────────────────
        private NiveauGEX[] CalculerLocalGamma(List<StrikeData> strikes, double prixCW, double prixPW)
        {
            var result = new List<NiveauGEX>();
            var tries  = strikes.OrderBy(s => s.Strike).ToList();

            for (int i = 1; i < tries.Count - 1; i++)
            {
                double absVal  = Math.Abs(tries[i].NetGEX);
                double absPrev = Math.Abs(tries[i - 1].NetGEX);
                double absNext = Math.Abs(tries[i + 1].NetGEX);

                // Pic local : plus grand que ses deux voisins
                // Exclure CW et PW (déjà représentés)
                if (absVal > absPrev && absVal > absNext
                    && tries[i].Strike != prixCW
                    && tries[i].Strike != prixPW)
                {
                    result.Add(new NiveauGEX
                    {
                        Label  = "LG",
                        Prix   = tries[i].Strike,
                        Valeur = tries[i].NetGEX / 1000.0,
                        Valide = true
                    });
                }
            }

            // Top 4 par |Net GEX| décroissant
            return result
                .OrderByDescending(l => Math.Abs(l.Valeur))
                .Take(4)
                .ToArray();
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region API publique pour ATAF_Trigger

        // ── Snapshot thread-safe pour ATAF_Trigger ────────────────────────────
        // Évite tout lock externe sur _gexLock depuis un autre fichier.
        public struct GEXSnapshot
        {
            public ContexteGEX Contexte;
            public bool        AboveZeroGamma;
            public bool        BelowZeroGamma;
            public bool        NearCW;
            public bool        NearPW;
            public bool        Disponible;
            // ── Nouvelles métriques macro (Axe 3) ──────────────────────────────
            public bool        RegimeShortGamma; // true = MM amplifient les mouvements
            public double      GammaTilt;        // ratio GEX Call / GEX Put (toute la chaîne)
        }

        public GEXSnapshot GetGEXSnapshot(int toleranceMurTicks)
        {
            lock (_gexLock)
            {
                if (_dernierChargement == DateTime.MinValue)
                    return new GEXSnapshot { Disponible = false };

                double prix = Close.Count > 0 ? Close[0] : _spotPrice;
                return new GEXSnapshot
                {
                    Contexte         = ContexteGEX,
                    AboveZeroGamma   = NiveauZG.Valide && prix > NiveauZG.Prix,
                    BelowZeroGamma   = NiveauZG.Valide && prix < NiveauZG.Prix,
                    NearCW           = NiveauCW.Valide && Math.Abs(prix - NiveauCW.Prix) <= toleranceMurTicks * TickSize,
                    NearPW           = NiveauPW.Valide && Math.Abs(prix - NiveauPW.Prix) <= toleranceMurTicks * TickSize,
                    Disponible       = true,
                    RegimeShortGamma = RegimeShortGamma,
                    GammaTilt        = GammaTiltRatio
                };
            }
        }
        internal void ActualiserContexte()
        {
            lock (_gexLock)
            {
                if (!NiveauZG.Valide)
                {
                    ContexteGEX = ContexteGEX.Inconnu;
                    return;
                }
                double prix      = _spotCourant > 0 ? _spotCourant : _spotPrice;
                double tolerance = ZG_TOLERANCE_TICKS * TickSize;

                if (Math.Abs(prix - NiveauZG.Prix) <= tolerance)
                    ContexteGEX = ContexteGEX.ZoneTransition;
                else if (prix > NiveauZG.Prix)
                    ContexteGEX = ContexteGEX.GEXPositif;
                else
                    ContexteGEX = ContexteGEX.GEXNegatif;
            }
        }

        // Prix au-dessus du Zero Gamma → régime réversion
        internal bool IsAboveZeroGamma()
        {
            lock (_gexLock)
            {
                if (!NiveauZG.Valide || Close.Count == 0) return false;
                return Close[0] > NiveauZG.Prix;
            }
        }

        // Prix en-dessous du Zero Gamma → régime accélération
        internal bool IsBelowZeroGamma()
        {
            lock (_gexLock)
            {
                if (!NiveauZG.Valide || Close.Count == 0) return false;
                return Close[0] < NiveauZG.Prix;
            }
        }

        // Prix proche d'un niveau GEX (en ticks)
        internal bool NearLevel(NiveauGEX niveau, int toleranceTicks)
        {
            if (!niveau.Valide || Close.Count == 0) return false;
            return Math.Abs(Close[0] - niveau.Prix) <= toleranceTicks * TickSize;
        }

        // Données calculées disponibles ?
        internal bool DonneesDisponibles()
        {
            lock (_gexLock) { return _dernierChargement > DateTime.MinValue; }
        }

        // Forcer un rechargement manuel (bouton ou commande)
        public void ForceRefresh()
        {
            Task.Run(() => ChargerGEX(_cts != null ? _cts.Token : CancellationToken.None));
        }

        // ── Mise à jour des données de rendu visuel ──────────────────────────
        // Appelé depuis ChargerGEX / RecalculerSurMouvement (n'importe quel thread)
        // Met à jour les listes de strikes triées + stats Call/Put pour OnRender
        private void MettreAJourDonneesRendu(List<StrikeData> toutesBreutes, List<StrikeData> actifs, double spot)
        {
            lock (_gexLock)
            {
                // Strikes triés pour le rendu (tous les strikes bruts, pas seulement actifs)
                // pour que le profile Gamma couvre toute la zone
                _sortedStrikesForRender = (toutesBreutes ?? _donneesBreutes)
                    .OrderByDescending(s => s.Strike).ToList();

                double totalCG = 0, totalPG = 0;
                foreach (var s in (actifs ?? _strikes))
                {
                    if (s.CallGEX > 0) totalCG += s.CallGEX;
                    if (s.PutGEX < 0)  totalPG += Math.Abs(s.PutGEX);
                }
                _totalCallGEX = totalCG;
                _totalPutGEX  = totalPG;
                double total  = totalCG + totalPG;
                _callPct      = total > 0 ? totalCG / total * 100.0 : 50;
                _putPct       = 100.0 - _callPct;
            }
        }

        // ── Mise à jour de la fenêtre Interval Map ────────────────────────────
        // Appelé depuis le thread background (ChargerGEX / RecalculerSurMouvement)
        // → dispatch sur le thread UI de la fenêtre
        private void MettreAJourIntervalMap()
        {
            IntervalMapWindow map = _intervalMap;
            if (map == null) return;

            List<StrikeData> strikes;
            double spot;
            NiveauGEX cw, pw, zg, cb, vtc, vtp;
            NiveauGEX[] lg;

            lock (_gexLock)
            {
                strikes = new List<StrikeData>(_strikes);
                spot    = _spotPrice;
                cw = NiveauCW; pw = NiveauPW; zg = NiveauZG;
                cb = NiveauCB; vtc = NiveauVTC; vtp = NiveauVTP;
                lg = NiveauxLG != null ? NiveauxLG.ToArray() : new NiveauGEX[0];
            }

            map.Dispatcher.InvokeAsync(() =>
            {
                if (!map.IsLoaded) return;
                map.Rafraichir(strikes, spot, cw, pw, zg, cb, lg, vtc, vtp, SymboleCBOE);
            });
        }

        // ── Handler Closed nommé (persistence + nettoyage) ───────────────────
        private void OnIntervalMapClosed(object sender, EventArgs e)
        {
            IntervalMapWindow win = sender as IntervalMapWindow;
            if (win != null) SauvegarderBornesIntervalMap(win);
            _intervalMap = null;
        }

        // ── Persistence position et taille de l'Interval Map ─────────────────
        private void SauvegarderBornesIntervalMap(System.Windows.Window win)
        {
            try
            {
                string content = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3}", win.Left, win.Top, win.Width, win.Height);
                System.IO.File.WriteAllText(IntervalMapPosFile, content);
            }
            catch { }
        }

        private void RestaurerBornesIntervalMap(System.Windows.Window win)
        {
            try
            {
                if (!System.IO.File.Exists(IntervalMapPosFile)) return;
                string[] p = System.IO.File.ReadAllText(IntervalMapPosFile)
                    .Split(new[] { ',' }, StringSplitOptions.None);
                if (p.Length < 2) return;
                double l = double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture);
                double t = double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
                double w = p.Length >= 3 ? double.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) : win.Width;
                double h = p.Length >= 4 ? double.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture) : win.Height;
                double sw = System.Windows.SystemParameters.VirtualScreenWidth;
                double sh = System.Windows.SystemParameters.VirtualScreenHeight;
                if (l >= 0 && t >= 0 && l < sw - 50 && t < sh - 50) { win.Left = l; win.Top = t; }
                if (w >= 200 && w <= 2000) win.Width  = w;
                if (h >= 300 && h <= 2000) win.Height = h;
            }
            catch { }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region OnBarUpdate — Actualiser le contexte à chaque barre

        protected override void OnBarUpdate()
        {
            try
            {
                if (CurrentBar < 1) return;

                _spotCourant = Close[0];

                if (_spotDernierCalcul > 0 && DonneesDisponibles())
                {
                    double ecartTicks = Math.Abs(_spotCourant - _spotDernierCalcul) / TickSize;
                    if (ecartTicks >= SeuilMouvementRecalcul)
                        RecalculerSurMouvement(_spotCourant);
                }

                ActualiserContexte();

                if (_niveauxADessiner || (BarsInProgress == 0 && DonneesDisponibles()))
                {
                    _niveauxADessiner = false;
                    DessinerNiveaux();
                }
            }
            catch (Exception ex)
            {
                Print("[ATAF GEX] OnBarUpdate exception: " + ex.ToString());
            }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region OnMarketData — Tracking prix tick par tick

        // Permet de détecter le mouvement de prix ENTRE les barres closes
        // et déclencher le recalcul dynamique sans attendre la prochaine barre.
        // Calculate.OnBarClose ne suffit pas pour un recalcul réactif en scalp.
        protected override void OnMarketData(MarketDataEventArgs e)
        {
            if (e.MarketDataType != MarketDataType.Last) return;
            if (State != State.Realtime) return;

            _spotCourant = e.Price;

            if (_spotDernierCalcul > 0 && DonneesDisponibles())
            {
                double ecartTicks = Math.Abs(_spotCourant - _spotDernierCalcul) / TickSize;
                if (ecartTicks >= SeuilMouvementRecalcul)
                    RecalculerSurMouvement(_spotCourant);
            }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region OnRender — Rendu SharpDX (profile Gamma + labels droite)

        protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
        {
            if (chartControl == null || chartScale == null) return;
            if (ChartControl == null) return;

            // ── Initialiser les ressources SharpDX si besoin ──────────────────
            if (_d2dFactory == null)
                _d2dFactory = new D2DFactory();
            if (_dwFactory == null)
                _dwFactory = new DWriteFactory();

            // Accès au RenderTarget via reflection (car internal dans certaines versions NT8)
            D2DRenderTarget rt = GetRenderTarget(chartControl);
            if (rt == null) return;

            double chartW = ChartControl.Width;
            double chartH = ChartControl.Height;
            if (chartW <= 0 || chartH <= 0) return;

            // ── Verrouiller et copier les données sous lock ──────────────────
            List<StrikeData> strikes;
            double spot;
            double totalCG, totalPG, cPct;
            double maxGEX;

            NiveauGEX cw, pw, zg;
            NiveauGEX[] lg;

            lock (_gexLock)
            {
                strikes = _sortedStrikesForRender.Count > 0
                    ? new List<StrikeData>(_sortedStrikesForRender)
                    : (_strikes.Count > 0 ? new List<StrikeData>(_strikes) : null);
                spot = _spotPrice;
                totalCG = _totalCallGEX; totalPG = _totalPutGEX; cPct = _callPct;
                maxGEX = strikes != null && strikes.Count > 0
                    ? strikes.Max(s => Math.Max(Math.Abs(s.NetGEX), 1.0))
                    : 1;
                cw = NiveauCW; pw = NiveauPW; zg = NiveauZG;
                lg = NiveauxLG != null ? NiveauxLG.ToArray() : new NiveauGEX[0];
            }

            if (strikes == null || strikes.Count == 0) return;

            // ── Construire les ressources SharpDX ─────────────────────────────
            D2DSolidColorBrush barBgBrush   = null;
            D2DSolidColorBrush lineBrush    = null;

            var allBrushes = new List<D2DSolidColorBrush>();
            try
            {
                barBgBrush = AllocBrush(rt, new SharpDX.Color4(0.05f, 0.05f, 0.05f, 0.3f), allBrushes);
                lineBrush = AllocBrush(rt, new SharpDX.Color4(0.3f, 0.3f, 0.3f, 0.2f), allBrushes);

                // ══════════════════════════════════════════════════════════════
                // 1. PROFILE HORIZONTAL DE GAMMA (BARRES À L'EXTREME GAUCHE)
                // ══════════════════════════════════════════════════════════════
                if (ActiverProfileBar)
                {
                    float barL = 3f; // bord gauche du panneau

                    double panelTop = chartScale.GetYByValue(chartScale.MaxValue);
                    double panelBot = chartScale.GetYByValue(chartScale.MinValue);
                    double panelH = Math.Abs(panelBot - panelTop);
                    if (panelH < 50) panelH = chartH;

                    const int NB_BANDS = 180;
                    var bandPos = new double[NB_BANDS]; // NetGEX > 0
                    var bandNeg = new double[NB_BANDS]; // NetGEX < 0
                    double bandH = panelH / NB_BANDS;

                    foreach (var s in strikes)
                    {
                        if (Math.Abs(s.NetGEX) < 1) continue;
                        double y = chartScale.GetYByValue(s.Strike);
                        if (double.IsNaN(y) || double.IsInfinity(y)) continue;
                        int idx = (int)((y - panelTop) / bandH);
                        if (idx < 0 || idx >= NB_BANDS) continue;
                        if (s.NetGEX > 0) bandPos[idx] += s.NetGEX;
                        else bandNeg[idx] += Math.Abs(s.NetGEX);
                    }

                    // Allouer les brushes
                    var greenWpf = (System.Windows.Media.SolidColorBrush)CouleurProfileBar;
                    var redWpf   = (System.Windows.Media.SolidColorBrush)CouleurProfileBarNeg;
                    var gBrush = AllocBrush(rt, new SharpDX.Color4(
                        greenWpf.Color.R / 255f, greenWpf.Color.G / 255f, greenWpf.Color.B / 255f, greenWpf.Color.A / 255f), allBrushes);
                    var rBrush = AllocBrush(rt, new SharpDX.Color4(
                        redWpf.Color.R / 255f, redWpf.Color.G / 255f, redWpf.Color.B / 255f, redWpf.Color.A / 255f), allBrushes);

                    // Normalisation 95e percentile pour chaque signe
                    var posVals = bandPos.Where(v => v > 0).OrderBy(v => v).ToArray();
                    var negVals = bandNeg.Where(v => v > 0).OrderBy(v => v).ToArray();
                    double posNorm = 1, negNorm = 1;
                    if (posVals.Length > 0) posNorm = posVals[Math.Min((int)(posVals.Length * 0.95), posVals.Length - 1)];
                    if (negVals.Length > 0) negNorm = negVals[Math.Min((int)(negVals.Length * 0.95), negVals.Length - 1)];
                    double maxW = ProfilBarWidthPixels;

                    for (int i = 0; i < NB_BANDS; i++)
                    {
                        float yf = (float)(panelTop + i * bandH);
                        float bh = (float)(bandH - 0.5f);
                        if (bandPos[i] > 0)
                            rt.FillRectangle(new SharpDX.RectangleF(barL, yf, (float)Math.Min((bandPos[i] / posNorm) * maxW, maxW), bh), gBrush);
                        if (bandNeg[i] > 0)
                        {
                            float nw = (float)Math.Min((bandNeg[i] / negNorm) * maxW, maxW);
                            rt.FillRectangle(new SharpDX.RectangleF(barL - nw, yf, nw, bh), rBrush);
                        }
                    }
                } // fin if ActiverProfileBar

                // ══════════════════════════════════════════════════════════════
                // 2. LABELS DROITE (RIGHT-ALIGNED EXTENSIONS)
                // ══════════════════════════════════════════════════════════════
                if (ActiverLabelsDroite)
                {
                    var levels = new List<(double Prix, string Label, SharpDX.Color4 Couleur)>();

                    if (lg != null && lg.Length > 0 && lg[0].Valide)
                        levels.Add((lg[0].Prix, "LG1", new SharpDX.Color4(0f, 0.75f, 0.75f, 1f)));
                    if (cw.Valide)
                        levels.Add((cw.Prix, "CW", new SharpDX.Color4(0f, 0.75f, 0.25f, 1f)));
                    if (lg != null && lg.Length > 1 && lg[1].Valide)
                        levels.Add((lg[1].Prix, "LG2", new SharpDX.Color4(0f, 0.75f, 0.75f, 1f)));
                    if (pw.Valide)
                        levels.Add((pw.Prix, "PW", new SharpDX.Color4(0.85f, 0.1f, 0.1f, 1f)));
                    if (NiveauVTC.Valide)
                        levels.Add((NiveauVTC.Prix, "VT-C", new SharpDX.Color4(1f, 0.5f, 0f, 1f)));
                    else if (lg != null && lg.Length > 3 && lg[3].Valide)
                        levels.Add((lg[3].Prix, "LG4", new SharpDX.Color4(1f, 0.5f, 0f, 1f)));

                    levels = levels.OrderByDescending(l => l.Prix).ToList();

                    foreach (var lvl in levels)
                    {
                        double y = chartScale.GetYByValue(lvl.Prix);
                        if (y < 0 || y > chartH) continue;

                        var col = lvl.Couleur;
                        var lvlBrush = AllocBrush(rt, col, allBrushes);

                        rt.DrawLine(new SharpDX.Vector2((float)(chartW - 200), (float)y),
                            new SharpDX.Vector2((float)chartW, (float)y), lvlBrush, 1f);

                        string lbl = lvl.Label + " " + lvl.Prix.ToString("F0");
                        float tw = 120f, th = 16f;
                        float tx = (float)(chartW - tw - 4), ty = (float)(y - th / 2);

                        rt.FillRectangle(new SharpDX.RectangleF(tx, ty, tw, th), lvlBrush);

                        var txtBrush = AllocBrush(rt, SharpDX.Color4.Black, allBrushes);
                        if (_lblTextFormat == null)
                            _lblTextFormat = new TextFormat(_dwFactory, "Consolas", 9f);
                        rt.DrawText(lbl, _lblTextFormat,
                            new SharpDX.RectangleF(tx + 4, ty + 1, tw - 4, th - 2), txtBrush);
                    }
                }

                // ══════════════════════════════════════════════════════════════
                // 3. RATIO CALL/PUT BANNER (TOP-RIGHT)
                // ══════════════════════════════════════════════════════════════
                if (ActiverRatioBanner && totalCG + totalPG > 0)
                {
                    float bw = 220f, bh = 60f;
                    float bx = (float)(chartW - bw - 8), by = 8f;

                    // Fond semi-transparent
                    var bgBrush = AllocBrush(rt,
                        new SharpDX.Color4(0.08f, 0.08f, 0.08f, 0.85f), allBrushes);
                    rt.FillRectangle(new SharpDX.RectangleF(bx, by, bw, bh), bgBrush);

                    if (_lblTextFormat == null)
                        _lblTextFormat = new TextFormat(_dwFactory, "Consolas", 9f);

                    // Barre de jauge Call/Put
                    float gh = 18f, gy = by + 6f;
                    float callW = Math.Max(1f, (float)((bw - 8) * cPct / 100.0));
                    float putW  = Math.Max(1f, (float)((bw - 8) * (100 - cPct) / 100.0));

                    var callBrush = AllocBrush(rt,
                        new SharpDX.Color4(0.15f, 0.68f, 0.38f, 1f), allBrushes);
                    var putBrush  = AllocBrush(rt,
                        new SharpDX.Color4(0.75f, 0.22f, 0.17f, 1f), allBrushes);
                    var whiteBrush = AllocBrush(rt, SharpDX.Color4.White, allBrushes);

                    rt.FillRectangle(new SharpDX.RectangleF(bx + 4, gy, callW, gh), callBrush);
                    rt.FillRectangle(new SharpDX.RectangleF(bx + 4 + callW, gy, putW, gh), putBrush);

                    string callTxt = string.Format("CALL {0:F0}%", cPct);
                    string putTxt  = string.Format("{0:F0}% PUT", 100 - cPct);
                    rt.DrawText(callTxt, _lblTextFormat,
                        new SharpDX.RectangleF(bx + 6, gy, bw / 2, gh), whiteBrush);
                    rt.DrawText(putTxt, _lblTextFormat,
                        new SharpDX.RectangleF(bx + bw / 2, gy, bw / 2 - 6, gh), whiteBrush);

                    double callM = totalCG / 1000000.0;
                    double putM  = totalPG / 1000000.0;
                    rt.DrawText(string.Format("vla {0:F1}M   vla {1:F1}M", callM, putM),
                        _lblTextFormat, new SharpDX.RectangleF(bx + 4, gy + gh + 4, bw - 8, 22f), whiteBrush);
                }
            }
            finally
            {
                foreach (var b in allBrushes) b?.Dispose();
            }
        }

        private static D2DSolidColorBrush AllocBrush(
            D2DRenderTarget rt, Color4 color, List<D2DSolidColorBrush> list)
        {
            var b = new D2DSolidColorBrush(rt, color);
            list.Add(b);
            return b;
        }

        private static D2DRenderTarget GetRenderTarget(ChartControl cc)
        {
            try
            {
                var pi = cc.GetType().GetProperty("RenderTarget",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic);
                return pi?.GetValue(cc) as D2DRenderTarget;
            }
            catch { return null; }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region DessinerNiveaux — Affichage graphique

        // Appelé depuis OnBarUpdate (thread UI NinjaTrader) — pas besoin de Dispatcher
        private void DessinerNiveaux()
        {
            if (!DonneesDisponibles()) { Print("[ATAF GEX] DessinerNiveaux: DonneesDisponibles = FALSE"); return; }

            NiveauGEX cw, pw, zg, cb, vtc, vtp, hvl, zg0dte;
            NiveauGEX[] lg;
            lock (_gexLock)
            {
                cw  = NiveauCW;  pw  = NiveauPW;  zg  = NiveauZG;
                cb  = NiveauCB;  vtc = NiveauVTC;  vtp = NiveauVTP;
                hvl = NiveauHVL; zg0dte = NiveauZG0DTE;
                lg  = NiveauxLG != null ? NiveauxLG.ToArray() : new NiveauGEX[0];
            }
            if (AfficherCW && cw.Valide)
                DessinerLigne("GEX_CW", cw.Prix, CouleurCW,
                    string.Format("CW {0:F0} ({1:F1}K)", cw.Prix, cw.Valeur));

            if (AfficherPW && pw.Valide)
                DessinerLigne("GEX_PW", pw.Prix, CouleurPW,
                    string.Format("PW {0:F0} ({1:F1}K)", pw.Prix, pw.Valeur));

            if (AfficherZG && zg.Valide)
                DessinerLigne("GEX_ZG", zg.Prix, CouleurZG,
                    string.Format("ZG {0:F2}", zg.Prix),
                        DashStyleHelper.Dash);

            if (AfficherZG0DTE && zg0dte.Valide)
                DessinerLigne("GEX_ZG0DTE", zg0dte.Prix, CouleurZG0DTE,
                    string.Format("ZG-0DTE {0:F2}", zg0dte.Prix),
                        DashStyleHelper.DashDotDot);

            if (AfficherHVL && hvl.Valide)
                DessinerLigne("GEX_HVL", hvl.Prix, CouleurHVL,
                    string.Format("HVL {0:F0} (vol {1:F1}K)", hvl.Prix, hvl.Valeur),
                        DashStyleHelper.Dash);

            if (AfficherCB && cb.Valide)
                DessinerLigne("GEX_CB", cb.Prix, CouleurCB,
                    string.Format("CB {0:F0}", cb.Prix),
                        DashStyleHelper.Dot);

            if (AfficherVT)
            {
                if (vtc.Valide)
                    DessinerLigne("GEX_VTC", vtc.Prix, CouleurVTC,
                        string.Format("VT-C {0:F0}", vtc.Prix),
                        DashStyleHelper.DashDot);
                if (vtp.Valide)
                    DessinerLigne("GEX_VTP", vtp.Prix, CouleurVTP,
                        string.Format("VT-P {0:F0}", vtp.Prix),
                        DashStyleHelper.DashDot);
            }

            if (AfficherLG)
            {
                for (int i = 0; i < lg.Length; i++)
                {
                    if (!lg[i].Valide) continue;
                    string tagLG = "GEX_LG" + i;
                    DessinerLigne(tagLG, lg[i].Prix, CouleurLG,
                        string.Format("LG {0:F0}", lg[i].Prix),
                        DashStyleHelper.Dot);
                }
            }
        }

        private void DessinerLigne(string tag, double prix, Brush couleur,
            string label,
            DashStyleHelper dashStyle = DashStyleHelper.Solid)
        {
            try
            {
                // Draw.HorizontalLine(indicator, tag, price, brush) — signature correcte NT8
                var line = Draw.HorizontalLine(this, tag, prix, couleur);
                if (line != null)
                {
                    line.Stroke.DashStyleHelper = dashStyle;
                    line.Stroke.Width           = EpaisseurLigne;
                }
                if (AfficherLabels)
                    Draw.Text(this, tag + "_lbl", label, -2, prix, couleur);
            }
            catch { /* Silencieux — le graphique peut ne pas être prêt */ }
        }

        private void EffacerNiveauxGraphique()
        {
            if (ChartControl == null) return;
            try
            {
                ChartControl.Dispatcher.InvokeAsync(() =>
                {
                    foreach (string tag in new[] {
                        "GEX_CW","GEX_PW","GEX_ZG","GEX_CB",
                        "GEX_VTC","GEX_VTP","GEX_HVL","GEX_ZG0DTE",
                        "GEX_LG0","GEX_LG1","GEX_LG2","GEX_LG3",
                        "GEX_CW_lbl","GEX_PW_lbl","GEX_ZG_lbl","GEX_CB_lbl",
                        "GEX_VTC_lbl","GEX_VTP_lbl","GEX_HVL_lbl","GEX_ZG0DTE_lbl",
                        "GEX_LG0_lbl","GEX_LG1_lbl","GEX_LG2_lbl","GEX_LG3_lbl",
                        "GEX_status" })
                    {
                        try { RemoveDrawObject(tag); } catch { }
                    }
                });
            }
            catch { }
        }

        private void AfficherStatus()
        {
            if (ChartControl == null) return;
            try
            {
                ChartControl.Dispatcher.InvokeAsync(() =>
                    Draw.TextFixed(this, "GEX_status", _statusMessage,
                        TextPosition.TopLeft, Brushes.DimGray,
                        new SimpleFont("Consolas", 9),
                        Brushes.Transparent, Brushes.Transparent, 0));
            }
            catch { }
        }

        #endregion

        // ══════════════════════════════════════════════════════════════════════
        #region Propriétés

        [NinjaScriptProperty]
        [Display(Name = "Symbole CBOE",
                 GroupName = "1. Source", Order = 1,
                 Description = "Symbole de l'option sur le CBOE. Ex: SPX, NDX, SPY, QQQ, IWM.")]
        public string SymboleCBOE { get; set; }

        [NinjaScriptProperty]
        [Range(5, 1440)]
        [Display(Name = "Refresh (minutes)",
                 GroupName = "1. Source", Order = 2,
                 Description = "Fréquence de rechargement des données CBOE. Minimum 5 min (flux décalé 15min).")]
        public int RefreshMinutes { get; set; }

        [Range(1, 30)]
        [Display(Name = "Jours expiration fallback",
                 GroupName = "1. Source", Order = 3,
                 Description = "Jours utilisés dans le fallback Black-Scholes quand le gamma CBOE est absent. Défaut : 30.")]
        public int ExpirationJoursFallback { get; set; }

        [Range(5, 50)]
        [Display(Name = "Filtre zone active (%)",
                 GroupName = "1. Source", Order = 4,
                 Description = "+/- % autour du spot pour filtrer les strikes trop OTM. Défaut : 20% (conforme cahier des charges).")]
        public int FiltreZoneActive { get; set; }

        [Range(5, 500)]
        [Display(Name = "Seuil recalcul dynamique (ticks)",
                 GroupName = "1. Source", Order = 5,
                 Description = "Si le prix s'écarte de N ticks du spot utilisé pour le dernier calcul, les niveaux sont recalculés immédiatement sur les données en mémoire (sans appel réseau). Défaut : 20 ticks = 5 points sur ES.")]
        public int SeuilMouvementRecalcul { get; set; }

        // ── Affichage ─────────────────────────────────────────────────────────
        [Display(Name = "Afficher CW (Call Wall)",    GroupName = "2. Affichage", Order = 1)] public bool AfficherCW  { get; set; }
        [Display(Name = "Afficher PW (Put Wall)",     GroupName = "2. Affichage", Order = 2)] public bool AfficherPW  { get; set; }
        [Display(Name = "Afficher ZG (Zero Gamma)",   GroupName = "2. Affichage", Order = 3)] public bool AfficherZG  { get; set; }
        [Display(Name = "Afficher CB (Combo Level)",  GroupName = "2. Affichage", Order = 4)] public bool AfficherCB  { get; set; }
        [Display(Name = "Afficher LG (Local Gamma)",  GroupName = "2. Affichage", Order = 5)] public bool AfficherLG  { get; set; }
        [Display(Name = "Afficher VT-C / VT-P",       GroupName = "2. Affichage", Order = 6)] public bool AfficherVT  { get; set; }
        [Display(Name = "Afficher Labels",             GroupName = "2. Affichage", Order = 7)] public bool AfficherLabels { get; set; }

        [Display(Name = "Afficher Interval Map (fenêtre)",
                 GroupName = "2. Affichage", Order = 8,
                 Description = "Ouvre la fenêtre Interval Map GEX — histogramme horizontal des barres Call/Put par strike avec niveaux clés.")]
        public bool AfficherIntervalMap { get; set; }

        [Display(Name = "Afficher HVL (High Volume Level)",
                 GroupName = "2. Affichage", Order = 9,
                 Description = "Niveau de volume intraday le plus élevé (Call+Put), distinct du CB qui se base sur l'OI cumulé.")]
        public bool AfficherHVL { get; set; }

        [Display(Name = "Afficher ZG-0DTE",
                 GroupName = "2. Affichage", Order = 10,
                 Description = "Zero Gamma calculé sur l'échéance la plus proche uniquement (souvent différent du ZG toutes échéances).")]
        public bool AfficherZG0DTE { get; set; }

        [Range(1, 5)]
        [Display(Name = "Épaisseur des lignes",        GroupName = "2. Affichage", Order = 8)]
        public int EpaisseurLigne { get; set; }

        // ── Couleurs ──────────────────────────────────────────────────────────
        [XmlIgnore][Display(Name = "Couleur CW",   GroupName = "3. Couleurs", Order = 1)] public Brush CouleurCW  { get; set; }
        [Browsable(false)] public string CouleurCWSerialize  { get { return Serialize.BrushToString(CouleurCW); }  set { CouleurCW  = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur PW",   GroupName = "3. Couleurs", Order = 2)] public Brush CouleurPW  { get; set; }
        [Browsable(false)] public string CouleurPWSerialize  { get { return Serialize.BrushToString(CouleurPW); }  set { CouleurPW  = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur ZG",   GroupName = "3. Couleurs", Order = 3)] public Brush CouleurZG  { get; set; }
        [Browsable(false)] public string CouleurZGSerialize  { get { return Serialize.BrushToString(CouleurZG); }  set { CouleurZG  = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur CB",   GroupName = "3. Couleurs", Order = 4)] public Brush CouleurCB  { get; set; }
        [Browsable(false)] public string CouleurCBSerialize  { get { return Serialize.BrushToString(CouleurCB); }  set { CouleurCB  = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur LG",   GroupName = "3. Couleurs", Order = 5)] public Brush CouleurLG  { get; set; }
        [Browsable(false)] public string CouleurLGSerialize  { get { return Serialize.BrushToString(CouleurLG); }  set { CouleurLG  = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur VT-C", GroupName = "3. Couleurs", Order = 6)] public Brush CouleurVTC { get; set; }
        [Browsable(false)] public string CouleurVTCSerialize { get { return Serialize.BrushToString(CouleurVTC); } set { CouleurVTC = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur VT-P", GroupName = "3. Couleurs", Order = 7)] public Brush CouleurVTP { get; set; }
        [Browsable(false)] public string CouleurVTPSerialize { get { return Serialize.BrushToString(CouleurVTP); } set { CouleurVTP = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur HVL",    GroupName = "3. Couleurs", Order = 8)] public Brush CouleurHVL    { get; set; }
        [Browsable(false)] public string CouleurHVLSerialize    { get { return Serialize.BrushToString(CouleurHVL); }    set { CouleurHVL    = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name = "Couleur ZG-0DTE", GroupName = "3. Couleurs", Order = 9)] public Brush CouleurZG0DTE { get; set; }
        [Browsable(false)] public string CouleurZG0DTESerialize { get { return Serialize.BrushToString(CouleurZG0DTE); } set { CouleurZG0DTE = Serialize.StringToBrush(value); } }

        // ── Couleurs du rendu Interval Map ─────────────────────────────────
        [XmlIgnore]
        [Display(Name = "Couleur profile Gamma", GroupName = "4. Rendu Interval Map", Order = 1,
                 Description = "Couleur des barres horizontales du profile Gamma (gauche).")]
        public Brush CouleurProfileBar { get; set; }
        [Browsable(false)]
        public string CouleurProfileBarSerialize
        { get { return Serialize.BrushToString(CouleurProfileBar); } set { CouleurProfileBar = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name = "Couleur profile Gamma neg", GroupName = "4. Rendu Interval Map", Order = 2,
                 Description = "Couleur des barres Gamma négatives (rouge).")]
        public Brush CouleurProfileBarNeg { get; set; }
        [Browsable(false)]
        public string CouleurProfileBarNegSerialize
        { get { return Serialize.BrushToString(CouleurProfileBarNeg); } set { CouleurProfileBarNeg = Serialize.StringToBrush(value); } }

        [Range(10, 200)]
        [Display(Name = "Largeur profile (px)", GroupName = "4. Rendu Interval Map", Order = 3,
                 Description = "Largeur en pixels des barres horizontales du profile Gamma.")]
        public int ProfilBarWidthPixels { get; set; }

        [Display(Name = "Activer profile Gamma", GroupName = "4. Rendu Interval Map", Order = 3)]
        public bool ActiverProfileBar { get; set; }

        [Display(Name = "Activer bandeau ratio", GroupName = "4. Rendu Interval Map", Order = 4)]
        public bool ActiverRatioBanner { get; set; }

        [Display(Name = "Activer labels droite", GroupName = "4. Rendu Interval Map", Order = 5)]
        public bool ActiverLabelsDroite { get; set; }

        #endregion
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  INTERVAL MAP WINDOW — Fenêtre WPF flottante
    //  Histogramme horizontal des barres GEX Call (vert) / Put (rouge) par strike
    //  avec niveaux clés étiquetés à droite, ratio Call/Put en haut, prix spot
    //  (intégrée dans le même bloc de namespace que ATAF_GEX — pas de réouverture)
    // ═══════════════════════════════════════════════════════════════════════════
    public class IntervalMapWindow : System.Windows.Window
    {
        // ── Couleurs ──────────────────────────────────────────────────────────
        private static readonly System.Windows.Media.Color BgColor       = System.Windows.Media.Color.FromRgb(13,  13,  13);
        private static readonly System.Windows.Media.Color CallColor     = System.Windows.Media.Color.FromRgb(39, 174,  96);
        private static readonly System.Windows.Media.Color PutColor      = System.Windows.Media.Color.FromRgb(192,  57,  43);
        private static readonly System.Windows.Media.Color SpotColor     = System.Windows.Media.Colors.White;
        private static readonly System.Windows.Media.Color CWColor       = System.Windows.Media.Color.FromRgb(39, 174,  96);
        private static readonly System.Windows.Media.Color PWColor       = System.Windows.Media.Color.FromRgb(192,  57,  43);
        private static readonly System.Windows.Media.Color LGColor       = System.Windows.Media.Color.FromRgb( 0, 188, 212);
        private static readonly System.Windows.Media.Color ZGColor       = System.Windows.Media.Color.FromRgb(241, 196,  15);
        private static readonly System.Windows.Media.Color CBColor       = System.Windows.Media.Color.FromRgb(155,  89, 182);
        private static readonly System.Windows.Media.Color TextColor     = System.Windows.Media.Color.FromRgb(200, 200, 200);
        private static readonly System.Windows.Media.Color GridColor     = System.Windows.Media.Color.FromRgb( 35,  35,  40);

        // ── Constantes de mise en page ────────────────────────────────────────
        private const double ROW_HEIGHT    = 14.0;  // hauteur d'une ligne de strike
        private const double BAR_AREA_W   = 160.0; // largeur zone barres (gauche)
        private const double LABEL_W      = 90.0;  // largeur zone labels (droite)
        private const double HEADER_H     = 52.0;  // hauteur en-tête
        private const double RATIO_BAR_H  = 10.0;  // hauteur barre ratio Call/Put

        // ── Contrôles UI ──────────────────────────────────────────────────────
        private System.Windows.Controls.Canvas        _canvas;
        private System.Windows.Controls.ScrollViewer  _scroll;
        private System.Windows.Controls.TextBlock     _headerTitle;
        private System.Windows.Controls.TextBlock     _headerStats;
        private System.Windows.Controls.Grid          _ratioBar;
        private System.Windows.Controls.ColumnDefinition _ratioCallCol;
        private System.Windows.Controls.ColumnDefinition _ratioPutCol;
        private System.Windows.Controls.TextBlock     _ratioCallTxt;
        private System.Windows.Controls.TextBlock     _ratioPutTxt;

        private readonly ATAF_GEX _ind;

        public IntervalMapWindow(ATAF_GEX parent)
        {
            _ind = parent;

            // ── Propriétés de la fenêtre ──────────────────────────────────────
            Title              = "Interval Map (GEX) - " + parent.SymboleCBOE;
            Background         = new System.Windows.Media.SolidColorBrush(BgColor);
            Width              = 310;
            Height             = 600;
            WindowStyle        = System.Windows.WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode         = System.Windows.ResizeMode.CanResizeWithGrip;
            Topmost            = true;
            ShowInTaskbar      = false;

            // ── Layout principal ──────────────────────────────────────────────
            var root = new System.Windows.Controls.Grid();
            root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition
                { Height = new System.Windows.GridLength(28) });             // barre de titre drag
            root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition
                { Height = new System.Windows.GridLength(HEADER_H) });       // en-tête stats
            root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition
                { Height = new System.Windows.GridLength(1, System.Windows.GridUnitType.Star) }); // corps

            // ── Barre de titre ────────────────────────────────────────────────
            var titleBar = new System.Windows.Controls.Grid
            {
                Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(20, 20, 25))
            };
            _headerTitle = new System.Windows.Controls.TextBlock
            {
                Text              = "Interval Map (GEX) - " + parent.SymboleCBOE,
                Foreground        = new System.Windows.Media.SolidColorBrush(TextColor),
                FontSize          = 10,
                FontWeight        = System.Windows.FontWeights.Bold,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Margin            = new System.Windows.Thickness(10, 0, 0, 0)
            };
            titleBar.Children.Add(_headerTitle);
            titleBar.MouseLeftButtonDown += (s, e) => { if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) DragMove(); };
            System.Windows.Controls.Grid.SetRow(titleBar, 0);
            root.Children.Add(titleBar);

            // ── En-tête stats + ratio Call/Put ────────────────────────────────
            var headerPanel = new System.Windows.Controls.StackPanel
            {
                Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(16, 18, 22)),
                Margin = new System.Windows.Thickness(0)
            };

            // Ratio Call/Put textuel
            var ratioRow = new System.Windows.Controls.Grid { Height = 20 };
            ratioRow.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition());
            ratioRow.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition());
            _ratioCallTxt = new System.Windows.Controls.TextBlock
            {
                Text       = "CALL  --%",
                Foreground = new System.Windows.Media.SolidColorBrush(CallColor),
                FontSize   = 10, FontWeight = System.Windows.FontWeights.Bold,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment   = System.Windows.VerticalAlignment.Center,
                Margin = new System.Windows.Thickness(8, 0, 0, 0)
            };
            _ratioPutTxt = new System.Windows.Controls.TextBlock
            {
                Text       = "--%  PUT",
                Foreground = new System.Windows.Media.SolidColorBrush(PutColor),
                FontSize   = 10, FontWeight = System.Windows.FontWeights.Bold,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment   = System.Windows.VerticalAlignment.Center,
                Margin = new System.Windows.Thickness(0, 0, 8, 0)
            };
            System.Windows.Controls.Grid.SetColumn(_ratioPutTxt, 1);
            ratioRow.Children.Add(_ratioCallTxt);
            ratioRow.Children.Add(_ratioPutTxt);

            // Barre de progression Call/Put
            _ratioBar = new System.Windows.Controls.Grid { Height = RATIO_BAR_H, Margin = new System.Windows.Thickness(6, 2, 6, 0) };
            _ratioCallCol = new System.Windows.Controls.ColumnDefinition { Width = new System.Windows.GridLength(50, System.Windows.GridUnitType.Star) };
            _ratioPutCol  = new System.Windows.Controls.ColumnDefinition { Width = new System.Windows.GridLength(50, System.Windows.GridUnitType.Star) };
            _ratioBar.ColumnDefinitions.Add(_ratioCallCol);
            _ratioBar.ColumnDefinitions.Add(_ratioPutCol);
            var callRect = new System.Windows.Controls.Border
            { Background = new System.Windows.Media.SolidColorBrush(CallColor), CornerRadius = new System.Windows.CornerRadius(2, 0, 0, 2) };
            var putRect = new System.Windows.Controls.Border
            {
                Background = new System.Windows.Media.SolidColorBrush(PutColor),
                CornerRadius = new System.Windows.CornerRadius(0, 2, 2, 0)
            };
            System.Windows.Controls.Grid.SetColumn(putRect, 1);
            _ratioBar.Children.Add(callRect);
            _ratioBar.Children.Add(putRect);

            // Stats Calls / Puts / Spot
            _headerStats = new System.Windows.Controls.TextBlock
            {
                Text       = "● Calls  ● Puts  ● Spot",
                Foreground = new System.Windows.Media.SolidColorBrush(TextColor),
                FontSize   = 8.5,
                Margin     = new System.Windows.Thickness(8, 2, 0, 0)
            };

            headerPanel.Children.Add(ratioRow);
            headerPanel.Children.Add(_ratioBar);
            headerPanel.Children.Add(_headerStats);
            System.Windows.Controls.Grid.SetRow(headerPanel, 1);
            root.Children.Add(headerPanel);

            // ── Corps : ScrollViewer + Canvas ────────────────────────────────
            _scroll = new System.Windows.Controls.ScrollViewer
            {
                VerticalScrollBarVisibility   = System.Windows.Controls.ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
                Background = new System.Windows.Media.SolidColorBrush(BgColor)
            };
            _canvas = new System.Windows.Controls.Canvas
            {
                Background = new System.Windows.Media.SolidColorBrush(BgColor),
                Width      = 300
            };
            _scroll.Content = _canvas;
            System.Windows.Controls.Grid.SetRow(_scroll, 2);
            root.Children.Add(_scroll);

            Content = root;
        }

        // ── Rafraichir — appelé depuis MettreAJourIntervalMap (thread UI) ─────
        public void Rafraichir(
            List<StrikeData> strikes, double spot,
            NiveauGEX cw, NiveauGEX pw, NiveauGEX zg, NiveauGEX cb,
            NiveauGEX[] lg, NiveauGEX vtc, NiveauGEX vtp,
            string symbole)
        {
            if (strikes == null || strikes.Count == 0) return;

            _canvas.Children.Clear();

            // ── Calculs globaux ───────────────────────────────────────────────
            double totalCallGEX = strikes.Sum(s => Math.Max(0, s.CallGEX));
            double totalPutGEX  = strikes.Sum(s => Math.Abs(Math.Min(0, s.PutGEX)));
            double totalGEX     = totalCallGEX + totalPutGEX;
            double callPct      = totalGEX > 0 ? totalCallGEX / totalGEX * 100.0 : 50;
            double putPct       = 100.0 - callPct;

            double maxAbsGEX = strikes.Max(s => Math.Max(Math.Abs(s.CallGEX), Math.Abs(s.PutGEX)));
            if (maxAbsGEX < double.Epsilon) maxAbsGEX = 1;

            // ── Mettre à jour l'en-tête ───────────────────────────────────────
            _headerTitle.Text     = "Interval Map (GEX) - " + symbole;
            _ratioCallTxt.Text    = string.Format("CALL  {0:F0}%", callPct);
            _ratioPutTxt.Text     = string.Format("{0:F0}%  PUT", putPct);
            _ratioCallCol.Width   = new System.Windows.GridLength(callPct, System.Windows.GridUnitType.Star);
            _ratioPutCol.Width    = new System.Windows.GridLength(putPct,  System.Windows.GridUnitType.Star);

            double callM = totalCallGEX / 1000000.0;
            double putM  = totalPutGEX  / 1000000.0;
            _headerStats.Inlines.Clear();
            _headerStats.Text = "";
            var callRun = new System.Windows.Documents.Run(string.Format("● Calls (+${0:F2}M)  ", callM))
                { Foreground = new System.Windows.Media.SolidColorBrush(CallColor) };
            var putRun  = new System.Windows.Documents.Run(string.Format("● Puts (-${0:F2}M)  ", putM))
                { Foreground = new System.Windows.Media.SolidColorBrush(PutColor) };
            var spotRun = new System.Windows.Documents.Run("● " + symbole + " ($" + spot.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + ")")
                { Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.White) };
            _headerStats.Inlines.Add(callRun);
            _headerStats.Inlines.Add(putRun);
            _headerStats.Inlines.Add(spotRun);

            // ── Tri des strikes (du plus haut au plus bas) ────────────────────
            var sorted = strikes.OrderByDescending(s => s.Strike).ToList();
            double totalH = sorted.Count * ROW_HEIGHT;
            _canvas.Height = Math.Max(totalH, 100);
            double canvasW = _canvas.ActualWidth > 0 ? _canvas.ActualWidth : 300;
            double barAreaW = canvasW - LABEL_W;

            // ── Construire les niveaux clés pour lookup O(1) ──────────────────
            var keyLevelLabels = new Dictionary<double, string>();
            var keyLevelColors = new Dictionary<double, System.Windows.Media.Color>();
            Action<NiveauGEX, string, System.Windows.Media.Color> addLevel = (n, lbl, col) => {
                if (n.Valide && !keyLevelLabels.ContainsKey(n.Prix))
                {
                    keyLevelLabels[n.Prix] = lbl;
                    keyLevelColors[n.Prix] = col;
                }
            };
            addLevel(cw,  "CW",   CWColor);
            addLevel(pw,  "PW",   PWColor);
            addLevel(zg,  "ZG",   ZGColor);
            addLevel(cb,  "CB",   CBColor);
            addLevel(vtc, "VT-C", CallColor);
            addLevel(vtp, "VT-P", PutColor);
            if (lg != null)
                foreach (var l in lg)
                    if (l.Valide && !keyLevelLabels.ContainsKey(l.Prix))
                    {
                        keyLevelLabels[l.Prix] = "LG";
                        keyLevelColors[l.Prix] = LGColor;
                    }

            // ── Dessiner chaque ligne de strike ───────────────────────────────
            for (int i = 0; i < sorted.Count; i++)
            {
                var s  = sorted[i];
                double y = i * ROW_HEIGHT;

                // Fond alterné léger
                if (i % 2 == 0)
                {
                    var bg = new System.Windows.Shapes.Rectangle
                    {
                        Width  = canvasW,
                        Height = ROW_HEIGHT,
                        Fill   = new System.Windows.Media.SolidColorBrush(GridColor)
                    };
                    System.Windows.Controls.Canvas.SetLeft(bg, 0);
                    System.Windows.Controls.Canvas.SetTop(bg, y);
                    _canvas.Children.Add(bg);
                }

                // ── Barre Call (verte, vers la droite depuis le centre) ───────
                if (s.CallGEX > 0)
                {
                    double w = s.CallGEX / maxAbsGEX * (barAreaW / 2.0);
                    double x = barAreaW / 2.0;
                    var rect = new System.Windows.Shapes.Rectangle
                    {
                        Width  = Math.Max(1, w),
                        Height = ROW_HEIGHT - 2,
                        Fill   = new System.Windows.Media.SolidColorBrush(CallColor),
                        Opacity = 0.85
                    };
                    System.Windows.Controls.Canvas.SetLeft(rect, x);
                    System.Windows.Controls.Canvas.SetTop(rect, y + 1);
                    _canvas.Children.Add(rect);
                }

                // ── Barre Put (rouge, vers la gauche depuis le centre) ────────
                if (s.PutGEX < 0)
                {
                    double w = Math.Abs(s.PutGEX) / maxAbsGEX * (barAreaW / 2.0);
                    double x = barAreaW / 2.0 - Math.Max(1, w);
                    var rect = new System.Windows.Shapes.Rectangle
                    {
                        Width  = Math.Max(1, w),
                        Height = ROW_HEIGHT - 2,
                        Fill   = new System.Windows.Media.SolidColorBrush(PutColor),
                        Opacity = 0.85
                    };
                    System.Windows.Controls.Canvas.SetLeft(rect, Math.Max(0, x));
                    System.Windows.Controls.Canvas.SetTop(rect, y + 1);
                    _canvas.Children.Add(rect);
                }

                // ── Ligne centrale (axe zéro) ─────────────────────────────────
                var axeLine = new System.Windows.Shapes.Line
                {
                    X1 = barAreaW / 2.0, Y1 = y,
                    X2 = barAreaW / 2.0, Y2 = y + ROW_HEIGHT,
                    Stroke = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromArgb(60, 255, 255, 255)),
                    StrokeThickness = 0.5
                };
                _canvas.Children.Add(axeLine);

                // ── Label prix à droite + badge niveau clé ────────────────────
                bool isKeyLevel = keyLevelLabels.ContainsKey(s.Strike) && keyLevelColors.ContainsKey(s.Strike);
                var  priceTxt   = new System.Windows.Controls.TextBlock
                {
                    Text       = s.Strike.ToString("F0"),
                    FontSize   = isKeyLevel ? 9.5 : 8.5,
                    FontWeight = isKeyLevel ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal,
                    Foreground = new System.Windows.Media.SolidColorBrush(isKeyLevel ? System.Windows.Media.Colors.White : TextColor),
                    VerticalAlignment = System.Windows.VerticalAlignment.Center
                };
                System.Windows.Controls.Canvas.SetLeft(priceTxt, barAreaW + 4);
                System.Windows.Controls.Canvas.SetTop(priceTxt, y + 1);
                _canvas.Children.Add(priceTxt);

                if (isKeyLevel)
                {
                    string lbl = keyLevelLabels[s.Strike];
                    System.Windows.Media.Color bgCol = keyLevelColors[s.Strike];
                    var badge = new System.Windows.Controls.Border
                    {
                        Background    = new System.Windows.Media.SolidColorBrush(bgCol),
                        CornerRadius  = new System.Windows.CornerRadius(2),
                        Padding       = new System.Windows.Thickness(3, 0, 3, 0),
                        Height        = ROW_HEIGHT - 2
                    };
                    var badgeTxt = new System.Windows.Controls.TextBlock
                    {
                        Text       = lbl,
                        FontSize   = 7.5,
                        FontWeight = System.Windows.FontWeights.Bold,
                        Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Black),
                        VerticalAlignment = System.Windows.VerticalAlignment.Center
                    };
                    badge.Child = badgeTxt;
                    System.Windows.Controls.Canvas.SetLeft(badge, barAreaW + 52);
                    System.Windows.Controls.Canvas.SetTop(badge, y + 1);
                    _canvas.Children.Add(badge);

                    // Ligne horizontale de niveau clé traversant les barres
                    var keyLine = new System.Windows.Shapes.Line
                    {
                        X1 = 0, Y1 = y,
                        X2 = barAreaW, Y2 = y,
                        Stroke            = new System.Windows.Media.SolidColorBrush(bgCol),
                        StrokeThickness   = 1.5,
                        StrokeDashArray   = lbl == "ZG" ? new System.Windows.Media.DoubleCollection { 4, 3 } : null
                    };
                    _canvas.Children.Add(keyLine);
                }
            }

            // ── Ligne verticale du prix spot ──────────────────────────────────
            // Chercher la position Y du spot dans la liste
            double spotY = -1;
            for (int i = 0; i < sorted.Count - 1; i++)
            {
                if (sorted[i].Strike >= spot && sorted[i + 1].Strike <= spot)
                {
                    double frac = (sorted[i].Strike - spot) / (sorted[i].Strike - sorted[i + 1].Strike);
                    spotY = (i + frac) * ROW_HEIGHT;
                    break;
                }
            }
            if (spotY >= 0)
            {
                var spotLine = new System.Windows.Shapes.Line
                {
                    X1 = 0, Y1 = spotY,
                    X2 = barAreaW, Y2 = spotY,
                    Stroke            = new System.Windows.Media.SolidColorBrush(SpotColor),
                    StrokeThickness   = 1.5,
                    StrokeDashArray   = new System.Windows.Media.DoubleCollection { 6, 3 }
                };
                _canvas.Children.Add(spotLine);

                // Scroll automatique pour centrer sur le spot
                _scroll.ScrollToVerticalOffset(Math.Max(0, spotY - _scroll.ActualHeight / 2.0));
            }
        }
    }
}


