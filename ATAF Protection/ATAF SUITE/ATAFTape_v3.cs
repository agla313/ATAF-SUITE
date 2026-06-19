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
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.Core;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Data;
using System.Windows.Input;
using System.Xml.Serialization;
using System.Reflection;
using System.IO;
using System.Security.Cryptography;
using System.Management;
using ATAF.Protection;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    internal static class TapeLicenseManager
    {
        private const string PRODUCT_ID = "ATAF_TAPE_V31";
        private const string LICENSE_FILE = "ATAF_TAPE_License.lic";
        private const string LICENSE_ID_PREFIX = "LICID";

        public static string GetLicenseFileName() { return LICENSE_FILE; }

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
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(2048))
            {
                rsa.FromXmlString(GetPublicKeyXml());
                byte[] dataBytes = Encoding.UTF8.GetBytes(data);
                byte[] signature = Convert.FromBase64String(signatureBase64);
                return rsa.VerifyData(dataBytes, CryptoConfig.MapNameToOID("SHA256"), signature);
            }
        }
    }

    public class ATAF_Tape : Indicator
    {
        #region Structures
        public class TradeItem : INotifyPropertyChanged
        {
            private string time;
            private double price;
            private long size;
            private double sizeBarWidth;
            private string side;
            private string hbl;

            public string Time { get { return time; } set { time = value; OnPropertyChanged("Time"); } }
            public double Price { get { return price; } set { price = value; OnPropertyChanged("Price"); } }
            public long Size { get { return size; } set { size = value; OnPropertyChanged("Size"); } }
            public double SizeBarWidth { get { return sizeBarWidth; } set { sizeBarWidth = value; OnPropertyChanged("SizeBarWidth"); } }
            public string Side { get { return side; } set { side = value; OnPropertyChanged("Side"); } }
            public string HBL { get { return hbl; } set { hbl = value; OnPropertyChanged("HBL"); } }
            public string Iceberg { get; set; }

            public event PropertyChangedEventHandler PropertyChanged;
            protected void OnPropertyChanged(string name) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name)); }
        }
        #endregion

        #region Variables
        private ATAFTapeWindow tapeWindow;
        private DispatcherTimer uiTimer;

        // Persistance position et taille de la fenêtre Tape
        private static readonly string TapeWindowPosFile = System.IO.Path.Combine(
            NinjaTrader.Core.Globals.UserDataDir, "templates", "ATAF_Tape_WindowPos.cfg");

        private System.Collections.ObjectModel.ObservableCollection<TradeItem> lastTrades = new System.Collections.ObjectModel.ObservableCollection<TradeItem>();
        private List<TradeItem> pendingTrades = new List<TradeItem>();
        private readonly object dataLock = new object();
        private double bestBid = 0;
        private double bestAsk = 0;
        private double lastTradePrice = 0;
        private DateTime lastTradeTime = DateTime.MinValue;
        private int consecutiveTicksSameTime = 0;
        private long volumeInCurrentMove = 0;
        private long accumulatedVolumeAtPrice = 0;
        private bool isPaused = false;
        private bool _licenseMessageDrawn = false;
        
        // Data Depth
        private SortedDictionary<double, long> bidDepth = new SortedDictionary<double, long>(Comparer<double>.Create((a, b) => b.CompareTo(a)));
        private SortedDictionary<double, long> askDepth = new SortedDictionary<double, long>();
        private bool useDepthData = true;
        private double imbalanceRatio = 0;
        private long totalBidVolume = 0;
        private long totalAskVolume = 0;
        private const long BigPendingThreshold = 500;
        // Vrai best bid/ask issus de OnMarketData (Bid/Ask type), plus fiables que le DOM
        private double trueBestBid = 0;
        private double trueBestAsk = 0;

        // Speed of Tape
        private Queue<long> recentVolumes = new Queue<long>();
        private Queue<DateTime> recentTimes = new Queue<DateTime>();
        private long _runningVolumeSum = 0; // Accumulateur O(1) pour la vitesse
        private string currentSpeedStr = "0 V/s";
        private TextBlock widgetSpeedDisplay;
        
        // Draw object cleanup
        private int _lastDrawCleanupBar = -1;
        private const int DRAW_CLEANUP_INTERVAL = 200;

        // Variables pour l'interface UI (Widget sur graphique)
        private System.Windows.Controls.StackPanel myWidgetPanel;
        private System.Windows.Controls.Grid chartGrid;
        private Window chartWindow_W;
        private bool isToolBarAdded = false;
        #endregion

        public override string DisplayName { get { return "ATAF Tape (Enhanced Order Flow)"; } }

        private bool isAuthorized = false;
        private string _cachedMachineId = null;

        private bool CheckLicense()
        {
            string msg;
            bool result = TapeLicenseManager.IsLicenseValid(out _cachedMachineId, out msg);
            return result;
        }

        private string GetMachineId()
        {
            if (_cachedMachineId == null)
                _cachedMachineId = TapeLicenseManager.GetMachineId();
            return _cachedMachineId;
        }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description                                 = @"ATAF Reconstructed Tape - Enhanced Order Flow (MC/BT/ST/SW).";
                Name                                        = "ATAF_Tape";
                Calculate                                   = Calculate.OnEachTick;
                IsOverlay                                   = true;
                isAuthorized                                = false; // Force reset
                
                TauxRafraichissementMs                      = 100;
                DashboardAlwaysOnTop                        = true;
                MaxTradesVisible                            = 500;
                MinTradeSize                                = 1;
                BigTradeThreshold                           = 50;
                BigTradeExtraSize                           = 5;

                DepthLevels                                 = 5;
                ShowImbalance                               = true;
                ImbalanceThreshold                          = 2.5;

                ShowUIWidget                                = true;
                UIWidgetTextColor                           = Brushes.Gold;
                UIWidgetBgOpacity                           = 80;
                UIWidgetLeftMargin                          = 10;
                UIWidgetTopMargin                           = 40;
                WidgetBTFilter                              = 0;
                WidgetMCFilter                              = 0;
                WidgetSWFilter                              = 0;
                WidgetSTFilter                              = 0;

                ShowBigTradesOnChart                        = true;
                BigTradeChartDotSize                        = 4;
                BigTradeOpacity                             = 100;
                ShowBigTradeMarker                          = true;
                ShowBigTradeText                            = false;

                IcebergThreshold                            = 100;
                ShowIcebergOnChart                          = true;
                ShowIcebergRectangle                        = true;
                ShowIcebergText                             = true;
                IcebergOpacity                              = 30;
                IcebergDurationSeconds                      = 86400;
                IcebergAskColor                             = Brushes.Lime;
                IcebergBidColor                             = Brushes.Red;

                TapeFontFamily                              = "Consolas";
                TapeFontSize                                = 12;

                ShowTime                                    = false;
                ShowPrice                                   = true;
                ShowSize                                    = true;
                ShowSide                                    = true;
                ShowIcebergColumn                           = true;
                ShowBigTradeColumn                          = true;
                ShowHBLColumn                               = true;

                ColorAskFore                                = Brushes.Lime;
                ColorAskBack                                = Brushes.Transparent;
                ColorBidFore                                = Brushes.Red;
                ColorBidBack                                = Brushes.Transparent;

                ColorAboveFore                              = Brushes.White;
                ColorAboveBack                              = new SolidColorBrush(Color.FromRgb(0, 80, 0));
                
                ColorBelowFore                              = Brushes.White;
                ColorBelowBack                              = new SolidColorBrush(Color.FromRgb(150, 0, 0));

                UseAudioAlerts                              = false;
                BigTradeSoundFile                           = "Alert2.wav";
                IcebergSoundFile                            = "Alert4.wav";
                SweepSoundFile                              = "Alert3.wav";
                StopSoundFile                               = "Alert1.wav";

                SweepThresholdTicks                         = 2;
                StopVolumeThreshold                         = 150;
                ShowStopsOnChart                            = true;
                ShowStopMarker                              = true;
                ShowStopText                                = true;
                ShowStopSize                                = true;
                StopColor                                   = Brushes.Yellow;
                SweepColor                                  = Brushes.Cyan;
                StopOpacity                                 = 80;
                SweepOpacity                                = 60;
            }
            else if (State == State.Configure)
            {
                isAuthorized = CheckLicense();
                Print("ATAF TAPE: Licence " + (isAuthorized ? "VALIDÉE" : "ABSENTE/INVALIDE"));
                
                if (!isAuthorized)
                {
                    Print("-----------------------------------------------------------");
                    Print("ATAF TAPE: LICENCE NON TROUVÉE OU INVALIDE");
                    Print("ID Machine à nous envoyer : " + GetMachineId());
                    Print("Placez le fichier " + TapeLicenseManager.GetLicenseFileName() + " dans Documents/NinjaTrader 8/templates/");
                    Print("-----------------------------------------------------------");
                }
            }
            else if (State == State.Historical)
            {
                if (ChartControl == null) return;
                
                if (!isAuthorized) 
                {
                    Draw.TextFixed(this, "SecurityMsg", "LICENCE REQUISE\nID Machine: " + GetMachineId(), 
                        TextPosition.Center, Brushes.Red, new Gui.Tools.SimpleFont("Arial", 16), Brushes.Transparent, Brushes.Black, 100);
                    return;
                }

                ChartControl.Dispatcher.InvokeAsync(() => {
                    // ── Si une fenêtre existait déjà (refresh / réapplication paramètres)
                    // sauvegarder position + taille AVANT de la fermer, pour restauration immédiate
                    if (tapeWindow != null && tapeWindow.IsLoaded)
                    {
                        SaveTapeWindowBounds(tapeWindow);
                        tapeWindow.Closed -= OnTapeWindowClosed;
                        tapeWindow.Close();
                        tapeWindow = null;
                    }

                    if (ShowUIWidget) AddCustomWidget();
                    
                    tapeWindow = new ATAFTapeWindow(this);
                    // Restaurer position ET taille sauvegardées
                    RestoreTapeWindowBounds(tapeWindow);
                    tapeWindow.Closed += OnTapeWindowClosed;
                    if (DashboardAlwaysOnTop) tapeWindow.Topmost = true;
                    tapeWindow.Show();
                    
                    uiTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(TauxRafraichissementMs) };
                    uiTimer.Tick += (s, e) => ProcessPendingTrades();
                    uiTimer.Start();
                });
            }
            else if (State == State.Terminated)
            {
                if (uiTimer != null) { uiTimer.Stop(); uiTimer = null; }
                if (tapeWindow != null)
                {
                    ATAFTapeWindow winToClose = tapeWindow;
                    tapeWindow = null;
                    winToClose.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (winToClose.IsLoaded)
                        {
                            SaveTapeWindowBounds(winToClose);
                            winToClose.Closed -= OnTapeWindowClosed;
                            winToClose.Close();
                        }
                    }));
                }
                if (ChartControl != null) ChartControl.Dispatcher.InvokeAsync(DisposeCleanUp);
            }
        }

        protected override void OnBarUpdate()
        {
            if (!isAuthorized) return;
        }

        protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
        {
            // Custom direct rendering
        }

        private void ProcessPendingTrades()
        {
            if (isPaused) return;

            lock (dataLock)
            {
                if (pendingTrades.Count == 0) return;

                foreach (TradeItem trade in pendingTrades)
                {
                    // Skip if filtered out (for new incoming)
                    if (trade.Size < MinTradeSize) continue;

                    // Reconstruction logic for UI
                    if (lastTrades.Count > 0)
                    {
                        TradeItem last = lastTrades[0];
                        if (last.Time == trade.Time && Math.Abs(last.Price - trade.Price) < 0.000001 && last.Side == trade.Side)
                        {
                            last.Size += trade.Size;
                            continue;
                        }
                    }

                    lastTrades.Insert(0, trade);
                    if (lastTrades.Count > MaxTradesVisible) lastTrades.RemoveAt(lastTrades.Count - 1);
                }
                pendingTrades.Clear();

                // Calcul Vitesse O(1) via accumulateur courant
                DateTime now = DateTime.Now;
                while (recentTimes.Count > 0 && (now - recentTimes.Peek()).TotalSeconds > 1.0)
                {
                    recentTimes.Dequeue();
                    _runningVolumeSum -= recentVolumes.Dequeue();
                }
                currentSpeedStr = _runningVolumeSum + " V/s";
                if (ShowImbalance) currentSpeedStr += string.Format(" | IMB: {0:F1}", imbalanceRatio);

                ATAFTapeWindow localTape = tapeWindow; if (localTape != null) localTape.UpdateSpeed(currentSpeedStr);
                if (widgetSpeedDisplay != null) widgetSpeedDisplay.Text = currentSpeedStr;
                
                CleanupOldDrawObjects();
            }
        }

        private void AddCustomWidget()
        {
            if (isToolBarAdded || !ShowUIWidget) return;
            
            chartGrid = ChartControl.Parent as System.Windows.Controls.Grid;
            if (chartGrid == null) return;
            
            byte opacityByte = (byte)(UIWidgetBgOpacity * 255 / 100);

            myWidgetPanel = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(UIWidgetLeftMargin, UIWidgetTopMargin, 0, 0),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(opacityByte, 20, 20, 20))
            };

            // ROW 1: HEADER & SPEED
            System.Windows.Controls.StackPanel row1 = new System.Windows.Controls.StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5) };
            TextBlock lblTitle = new TextBlock { Text = "ATAF TAPE", Foreground = Brushes.White, FontWeight = FontWeights.Bold, Margin = new Thickness(5, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 10 };
            row1.Children.Add(lblTitle);

            widgetSpeedDisplay = new TextBlock { 
                Text = "0 V/s", Foreground = Brushes.Lime, FontSize = 10, FontWeight = FontWeights.Bold, 
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) 
            };
            row1.Children.Add(widgetSpeedDisplay);
            myWidgetPanel.Children.Add(row1);

            // ROW 2: FILTER ROW (BT, MC, SW, ST)
            System.Windows.Controls.StackPanel filterRow = new System.Windows.Controls.StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(5, 0, 5, 5) };

            Func<string, int, Action<int>, System.Windows.Controls.StackPanel> createFilterBox = new Func<string, int, Action<int>, System.Windows.Controls.StackPanel>((label, currentValue, onChanged) =>
            {
                System.Windows.Controls.StackPanel panel = new System.Windows.Controls.StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
                TextBlock lbl = new TextBlock { Text = label, Foreground = UIWidgetTextColor, FontWeight = FontWeights.Bold, FontSize = 9, HorizontalAlignment = HorizontalAlignment.Center };
                panel.Children.Add(lbl);
                TextBlock valDisplay = new TextBlock { Text = currentValue.ToString(), Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.Bold, Width = 40, TextAlignment = TextAlignment.Center, Background = Brushes.DimGray, Cursor = System.Windows.Input.Cursors.Hand };
                int capturedInit = currentValue;
                valDisplay.MouseDown += (s, e) =>
                {
                    if (e.ClickCount >= 2)
                    {
                        int curVal;
                        int.TryParse(valDisplay.Text, out curVal);
                        System.Windows.Window win = new System.Windows.Window { Title = "ATAF - " + label, Width = 200, Height = 110, WindowStyle = System.Windows.WindowStyle.ToolWindow, ResizeMode = System.Windows.ResizeMode.NoResize, Topmost = true, ShowInTaskbar = false, WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen };
                        System.Windows.Controls.StackPanel dlgPanel = new System.Windows.Controls.StackPanel { Margin = new Thickness(10) };
                        TextBlock dlgLbl = new TextBlock { Text = label + " min volume:", Foreground = Brushes.White, FontSize = 11, Margin = new Thickness(0, 0, 0, 5) };
                        TextBox input = new TextBox { Text = curVal.ToString(), Width = 100, Height = 22, FontSize = 12, TextAlignment = TextAlignment.Center };
                        input.Focus();
                        input.SelectAll();
                        int capturedVal = curVal;
                        input.KeyDown += (ks, ke) =>
                        {
                            if (ke.Key == Key.Enter)
                            {
                                int newVal;
                                if (int.TryParse(input.Text, out newVal))
                                {
                                    onChanged(newVal);
                                    valDisplay.Text = newVal.ToString();
                                }
                                win.Close();
                            }
                            else if (ke.Key == Key.Escape)
                            {
                                win.Close();
                            }
                        };
                        dlgPanel.Children.Add(dlgLbl);
                        dlgPanel.Children.Add(input);
                        win.Content = dlgPanel;
                        win.ShowDialog();
                    }
                };
                panel.Children.Add(valDisplay);
                return panel;
            });

            filterRow.Children.Add(createFilterBox("BT", WidgetBTFilter, (v) => { WidgetBTFilter = v; }));
            filterRow.Children.Add(createFilterBox("MC", WidgetMCFilter, (v) => { WidgetMCFilter = v; }));
            filterRow.Children.Add(createFilterBox("SW", WidgetSWFilter, (v) => { WidgetSWFilter = v; }));
            filterRow.Children.Add(createFilterBox("ST", WidgetSTFilter, (v) => { WidgetSTFilter = v; }));
            
            myWidgetPanel.Children.Add(filterRow);

            // ROW 3: PAUSE BUTTON
            System.Windows.Controls.StackPanel row3 = new System.Windows.Controls.StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(5, 0, 5, 5) };
            
            Button btnPause = new Button { 
                Content = isPaused ? "RESUME" : "PAUSE", 
                Width = 55, Height = 18, Background = Brushes.DimGray, Foreground = Brushes.White, FontSize = 8.5,
                BorderThickness = new Thickness(0)
            };
            btnPause.Click += (s, e) => {
                isPaused = !isPaused;
                btnPause.Content = isPaused ? "RESUME" : "PAUSE";
                btnPause.Background = isPaused ? Brushes.ForestGreen : Brushes.DimGray;
            };
            row3.Children.Add(btnPause);
            myWidgetPanel.Children.Add(row3);

            chartGrid.Children.Add(myWidgetPanel);
            System.Windows.Controls.Grid.SetRowSpan(myWidgetPanel, Math.Max(1, chartGrid.RowDefinitions.Count));
            System.Windows.Controls.Grid.SetColumnSpan(myWidgetPanel, Math.Max(1, chartGrid.ColumnDefinitions.Count));

            isToolBarAdded = true;
        }

        private void DisposeCleanUp()
        {
            if (chartGrid != null && myWidgetPanel != null)
            {
                chartGrid.Children.Remove(myWidgetPanel);
                myWidgetPanel = null;
            }
            isToolBarAdded = false;
        }

        // ── Handler Closed nommé (permet détachement propre, évite memory leak) ──
        private void OnTapeWindowClosed(object sender, EventArgs e)
        {
            ATAFTapeWindow win = sender as ATAFTapeWindow;
            if (win != null) SaveTapeWindowBounds(win);
            tapeWindow = null;
        }

        // ── Persistence position ET taille — ATAF Tape ────────────────────
        // Format fichier : Left,Top,Width,Height (InvariantCulture)
        private void SaveTapeWindowBounds(Window win)
        {
            try
            {
                string content = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3}",
                    win.Left, win.Top, win.Width, win.Height);
                System.IO.File.WriteAllText(TapeWindowPosFile, content);
            }
            catch { /* Silencieux — non bloquant */ }
        }

        private void RestoreTapeWindowBounds(Window win)
        {
            try
            {
                if (!System.IO.File.Exists(TapeWindowPosFile)) return;
                string[] parts = System.IO.File.ReadAllText(TapeWindowPosFile)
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

                double screenW = System.Windows.SystemParameters.VirtualScreenWidth;
                double screenH = System.Windows.SystemParameters.VirtualScreenHeight;

                // Vérifier que la position est visible à l'écran
                if (left >= 0 && top >= 0 && left < screenW - 50 && top < screenH - 50)
                {
                    win.Left = left;
                    win.Top  = top;
                }
                // Restaurer la taille dans des limites raisonnables
                if (width  >= 100 && width  <= 2000) win.Width  = width;
                if (height >= 100 && height <= 2000) win.Height = height;
            }
            catch { /* Silencieux — la fenêtre s'ouvrira avec ses dimensions par défaut */ }
        }

        private void CleanupOldDrawObjects()
        {
            if (ChartControl == null) return;
            if (CurrentBar - _lastDrawCleanupBar < DRAW_CLEANUP_INTERVAL) return;
            _lastDrawCleanupBar = CurrentBar;

            List<string> toRemove = new List<string>();
            foreach (DrawingTool drawObj in DrawObjects)
            {
                string tag = drawObj.Tag;
                if (tag.StartsWith("BT_Dots_") || tag.StartsWith("BT_Texts_") ||
                    tag.StartsWith("STOP_") || tag.StartsWith("SWEEP_") ||
                    tag.StartsWith("MC_"))
                {
                    System.Collections.IList anchors = drawObj.Anchors as System.Collections.IList;
                    int barsAgo = (anchors != null && anchors.Count > 0) ? Math.Abs(((NinjaTrader.NinjaScript.DrawingTools.ChartAnchor)anchors[0]).BarsAgo) : 0;
                    if (barsAgo > DRAW_CLEANUP_INTERVAL)
                        toRemove.Add(tag);
                }
            }
            foreach (string tag in toRemove)
                RemoveDrawObject(tag);
        }

        protected override void OnMarketDepth(MarketDepthEventArgs e)
        {
            if (!isAuthorized)
            {
                Draw.TextFixed(this, "SecurityMsg", "LICENCE REQUISE\nID Machine: " + GetMachineId(), 
                    TextPosition.Center, Brushes.Red, new Gui.Tools.SimpleFont("Arial", 16), Brushes.Transparent, Brushes.Black, 100);
                return;
            }
            if (State != State.Realtime) return;

            lock (dataLock)
            {
                if (e.MarketDataType == MarketDataType.Bid)
                {
                    // Mettre à jour le carnet Bid
                    if (e.Operation == Operation.Remove)
                        bidDepth.Remove(e.Price);
                    else
                        bidDepth[e.Price] = e.Volume;

                    // Le vrai Best Bid = premier prix du SortedDictionary (ordre décroissant)
                    if (bidDepth.Count > 0)
                        bestBid = bidDepth.Keys.First();
                }
                else if (e.MarketDataType == MarketDataType.Ask)
                {
                    // Mettre à jour le carnet Ask
                    if (e.Operation == Operation.Remove)
                        askDepth.Remove(e.Price);
                    else
                        askDepth[e.Price] = e.Volume;

                    // Le vrai Best Ask = premier prix du SortedDictionary (ordre croissant)
                    if (askDepth.Count > 0)
                        bestAsk = askDepth.Keys.First();
                }

                // Calcul volume total pour imbalance (N niveaux)
                totalBidVolume = 0;
                totalAskVolume = 0;
                int bidLevel = 0;
                foreach (KeyValuePair<double, long> kvp in bidDepth)
                {
                    if (bidLevel >= DepthLevels) break;
                    totalBidVolume += kvp.Value;
                    bidLevel++;
                }
                int askLevel = 0;
                foreach (KeyValuePair<double, long> kvp in askDepth)
                {
                    if (askLevel >= DepthLevels) break;
                    totalAskVolume += kvp.Value;
                    askLevel++;
                }
                if (totalAskVolume > 0)
                    imbalanceRatio = (double)totalBidVolume / (double)totalAskVolume;
            }
        }

        protected override void OnMarketData(MarketDataEventArgs e)
        {
            if (!isAuthorized) return;

            // Mise à jour best bid/ask depuis les ticks Bid/Ask (source la plus fiable)
            if (e.MarketDataType == MarketDataType.Bid)
            {
                lock (dataLock) { bestBid = e.Price; }
                return;
            }
            if (e.MarketDataType == MarketDataType.Ask)
            {
                lock (dataLock) { bestAsk = e.Price; }
                return;
            }

            if (e.MarketDataType != MarketDataType.Last) return;

            // ── Lecture atomique du spread ──────────────────────────────────
            double snapBid, snapAsk;
            lock (dataLock)
            {
                snapBid = bestBid;
                snapAsk = bestAsk;
            }

            // ── Classification du côté (philosophie ATAF : Takers vs Makers) ──
            // Above  : trade au-dessus du best ask (sweep agressif)
            // At Ask : trade au ask → Taker acheteur (force d'attaque haussière)
            // At Bid : trade au bid → Taker vendeur (force d'attaque baissière)
            // Below  : trade en-dessous du best bid (sweep agressif vendeur)
            string side;
            if (snapAsk != 0 && e.Price > snapAsk)
                side = "Above";
            else if (snapAsk != 0 && e.Price >= snapAsk)
                side = "At Ask";
            else if (snapBid != 0 && e.Price <= snapBid)
                side = "At Bid";
            else if (snapBid != 0 && e.Price < snapBid)
                side = "Below";
            else
                side = snapAsk == 0 && snapBid == 0 ? "At Bid" : (e.Price > (snapBid + snapAsk) / 2.0 ? "At Ask" : "At Bid");

            // ── Détection absorption passive (Makers résistants) ────────────
            // Un Maker absorbe si la liquidité passive restante est largement supérieure au volume exécuté
            bool sitting = false;
            lock (dataLock)
            {
                if (side == "At Ask" && askDepth.ContainsKey(e.Price) && askDepth[e.Price] > e.Volume * 2)
                    sitting = true;
                if (side == "At Bid" && bidDepth.ContainsKey(e.Price) && bidDepth[e.Price] > e.Volume * 2)
                    sitting = true;
            }

            // ── Détection HBL : LIFT / HIT / SWEEP / STOP ──────────────────
            string hbl = "";

            if (lastTradePrice != 0 && Math.Abs(e.Price - lastTradePrice) > 0.0000001)
            {
                // Changement de prix
                if (e.Time == lastTradeTime)
                {
                    // Même timestamp → mouvement multiple de prix = Sweep potentiel
                    consecutiveTicksSameTime++;
                    if (consecutiveTicksSameTime >= SweepThresholdTicks)
                    {
                        if (volumeInCurrentMove + e.Volume >= StopVolumeThreshold)
                            hbl = "ST";  // Stop Hunt : sweep avec gros volume
                        else
                            hbl = "SW";  // Sweep : mouvement rapide multi-niveaux
                    }
                }
                else
                {
                    // Nouveau timestamp → reset du contexte de mouvement
                    consecutiveTicksSameTime = 0;
                    volumeInCurrentMove = 0;
                    hbl = e.Price > lastTradePrice ? "LIFT" : "HIT";
                }
                // Reset de l'accumulateur iceberg au changement de prix
                accumulatedVolumeAtPrice = 0;
            }
            else if (lastTradePrice == 0)
            {
                // Premier tick
                accumulatedVolumeAtPrice = 0;
                volumeInCurrentMove = 0;
            }

            lastTradePrice = e.Price;
            lastTradeTime  = e.Time;
            accumulatedVolumeAtPrice += e.Volume;
            volumeInCurrentMove      += e.Volume;

            double price  = e.Price;
            long   volume = e.Volume;

            // ── Alertes audio ───────────────────────────────────────────────
            if (UseAudioAlerts)
            {
                if      (hbl == "ST")              PlayAlert(StopSoundFile);
                else if (hbl == "SW")              PlayAlert(SweepSoundFile);
                else if (volume >= BigTradeThreshold) PlayAlert(BigTradeSoundFile);
            }

            // ── Dessin Stops / Sweeps sur graphique ─────────────────────────
            if (ShowStopsOnChart && ((hbl == "ST" && volumeInCurrentMove >= WidgetSTFilter) || (hbl == "SW" && volumeInCurrentMove >= WidgetSWFilter)))
            {
                Brush baseBrush = (hbl == "ST") ? StopColor : SweepColor;
                int opacityValue = (hbl == "ST") ? StopOpacity : SweepOpacity;
                Brush drawingBrush = baseBrush;
                if (baseBrush is SolidColorBrush)
                {
                    Color c = ((SolidColorBrush)baseBrush).Color;
                    drawingBrush = new SolidColorBrush(Color.FromArgb((byte)(255 * opacityValue / 100), c.R, c.G, c.B));
                }
                string tagPrefix = (hbl == "ST") ? "STOP_" : "SWEEP_";
                string tag = tagPrefix + e.Time.Ticks + "_" + CurrentBar;
                if (ShowStopMarker)
                    Draw.Dot(this, tag + "_dot", true, 0, e.Price, drawingBrush);
                if (ShowStopText)
                {
                    string txt = hbl;
                    if (ShowStopSize) txt += " (" + volumeInCurrentMove + ")";
                    Draw.Text(this, tag + "_txt", txt, 0, e.Price + (TickSize * 2), drawingBrush);
                }
            }

            // ── Dessin Big Trades sur graphique ─────────────────────────────
            if (ShowBigTradesOnChart && volume >= BigTradeThreshold && volume >= WidgetBTFilter)
            {
                SolidColorBrush scb = (side == "At Ask" || side == "Above")
                    ? ColorAskFore as SolidColorBrush
                    : ColorBidFore as SolidColorBrush;
                Brush drawingBrush = scb;
                if (scb != null)
                {
                    Color color   = scb.Color;
                    byte  alpha   = (byte)(255.0 * BigTradeOpacity / 100.0);
                    drawingBrush  = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
                }
                if (ShowBigTradeMarker)
                {
                    string dotTag = "BT_Dots_" + e.Time.Ticks + "_" + CurrentBar;
                    Draw.Dot(this, dotTag, true, 0, e.Price, drawingBrush);
                }
                if (ShowBigTradeText)
                {
                    string textTag = "BT_Texts_" + e.Time.Ticks + "_" + CurrentBar;
                    Draw.Text(this, textTag, volume.ToString(), 0, e.Price, Brushes.White);
                }
            }

            // ── Détection Iceberg / Market Cluster (absorption passive répétée) ──
            // Conforme à la philosophie ATAF : si le Maker absorbe un volume cumulé élevé
            // au même prix → signe d'une résistance passive forte (Makers dominants)
            string icebergVal = "";
            if (accumulatedVolumeAtPrice >= IcebergThreshold && accumulatedVolumeAtPrice >= WidgetMCFilter)
            {
                icebergVal = accumulatedVolumeAtPrice.ToString();
                if (UseAudioAlerts) PlayAlert(IcebergSoundFile);

                if (ShowIcebergOnChart)
                {
                    string iceTag   = "MC_" + e.Price.ToString().Replace(".", "_") + "_" + CurrentBar;
                    Brush  iceBrush = (side == "At Ask" || side == "Above") ? IcebergAskColor : IcebergBidColor;
                    SolidColorBrush scbIce = iceBrush as SolidColorBrush;
                    if (scbIce != null)
                    {
                        byte alpha = (byte)(255.0 * IcebergOpacity / 100.0);
                        iceBrush   = new SolidColorBrush(Color.FromArgb(alpha, scbIce.Color.R, scbIce.Color.G, scbIce.Color.B));
                    }
                    if (ShowIcebergRectangle)
                    {
                        // Utiliser un offset temporel limité au lieu de DateTime.MaxValue (évite les crashes)
                        DateTime iceEnd = e.Time.AddSeconds(IcebergDurationSeconds);
                        Draw.Rectangle(this, iceTag, true, e.Time, e.Price + TickSize / 2.0, iceEnd, e.Price - TickSize / 2.0, iceBrush, iceBrush, IcebergOpacity);
                    }
                    if (ShowIcebergText)
                        Draw.Text(this, iceTag + "_txt", accumulatedVolumeAtPrice.ToString(), 0, e.Price, Brushes.White);
                }
            }

            // ── Ajout dans la file d'attente UI ────────────────────────────
            lock (dataLock)
            {
                recentVolumes.Enqueue(volume);
                recentTimes.Enqueue(DateTime.Now);
                _runningVolumeSum += volume;

                double barW = Math.Min(50, (double)volume / (double)BigTradeThreshold * 50.0);

                pendingTrades.Add(new TradeItem {
                    Time         = e.Time.ToString("HH:mm:ss"),
                    Price        = price,
                    Size         = volume,
                    SizeBarWidth = barW,
                    Side         = side,
                    HBL          = hbl,
                    Iceberg      = icebergVal
                });
            }
        }

        private void PlayAlert(string file)
        {
            if (string.IsNullOrEmpty(file)) return;
            if (ChartControl != null)
                ChartControl.Dispatcher.InvokeAsync(() =>
                    PlaySound(NinjaTrader.Core.Globals.InstallDir + @"\sounds\" + file));
            else
                PlaySound(NinjaTrader.Core.Globals.InstallDir + @"\sounds\" + file);
        }

        #region Properties
        [NinjaScriptProperty]
        [Range(25, 500)]
        [Display(Name="Refresh Rate (ms)", GroupName="1. General", Order=1)]
        public int TauxRafraichissementMs { get; set; }

        [NinjaScriptProperty]
        [Display(Name="Always On Top", GroupName="1. General", Order=2)]
        public bool DashboardAlwaysOnTop { get; set; }

        [NinjaScriptProperty]
        [Range(10, 1000)]
        [Display(Name="Max Visible Trades", GroupName="1. General", Order=3)]
        public int MaxTradesVisible { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10000)]
        [Display(Name="Min Trade Size (Filter)", GroupName="1. General", Order=4)]
        public int MinTradeSize { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10000)]
        [Display(Name="Big Trade Threshold", GroupName="1. General", Order=5)]
        public int BigTradeThreshold { get; set; }

        [NinjaScriptProperty]
        [Range(1, 10)]
        [Display(Name="Depth Levels", GroupName="1. General", Order=6)]
        public int DepthLevels { get; set; }

        [NinjaScriptProperty]
        [Display(Name="Show Imbalance", GroupName="1. General", Order=7)]
        public bool ShowImbalance { get; set; }

        [NinjaScriptProperty]
        [Range(1.0, 10.0)]
        [Display(Name="Imbalance Ratio Threshold", GroupName="1. General", Order=8)]
        public double ImbalanceThreshold { get; set; }

        [Display(Name="Show Big Trades on Chart", GroupName="1. General", Order=9)]
        public bool ShowBigTradesOnChart { get; set; }

        [Range(1, 20)]
        [Display(Name="Big Trade Dot Size", GroupName="1. General", Order=7)]
        public int BigTradeChartDotSize { get; set; }

        [Range(0, 100)]
        [Display(Name="Big Trade Opacity (%)", GroupName="1. General", Order=8)]
        public int BigTradeOpacity { get; set; }

        [Display(Name="Show Dot on Chart", GroupName="1. General", Order=9)]
        public bool ShowBigTradeMarker { get; set; }

        [Display(Name="Show Size on Chart", GroupName="1. General", Order=10)]
        public bool ShowBigTradeText { get; set; }

        [Range(10, 5000)]
        [Display(Name="Iceberg Threshold", GroupName="1. General", Order=11)]
        public int IcebergThreshold { get; set; }

        [Display(Name="Show Iceberg on Chart", GroupName="1. General", Order=12)]
        public bool ShowIcebergOnChart { get; set; }

        [Display(Name="Show Iceberg Rectangle", GroupName="1. General", Order=13)]
        public bool ShowIcebergRectangle { get; set; }

        [Display(Name="Show Iceberg Text", GroupName="1. General", Order=14)]
        public bool ShowIcebergText { get; set; }

        [Range(0, 100)]
        [Display(Name="Iceberg Opacity (%)", GroupName="1. General", Order=15)]
        public int IcebergOpacity { get; set; }

        [Range(60, 86400)]
        [Display(Name="Iceberg Rectangle Duration (seconds)", GroupName="1. General", Order=16,
                 Description="Durée d'affichage du rectangle Iceberg en secondes. Défaut : 86400 (24h) pour traverser toutes les barres suivantes.")]
        public int IcebergDurationSeconds { get; set; }

        [XmlIgnore]
        [Display(Name="Iceberg Ask Color", GroupName="1. General", Order=16)]
        public Brush IcebergAskColor { get; set; }
        [Browsable(false)] public string IcebergAskColorSerialize { get { return Serialize.BrushToString(IcebergAskColor); } set { IcebergAskColor = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="Iceberg Bid Color", GroupName="1. General", Order=17)]
        public Brush IcebergBidColor { get; set; }
        [Browsable(false)] public string IcebergBidColorSerialize { get { return Serialize.BrushToString(IcebergBidColor); } set { IcebergBidColor = Serialize.StringToBrush(value); } }

        [Display(Name="Use Audio Alerts", GroupName="1. General", Order=18)]
        public bool UseAudioAlerts { get; set; }

        [PropertyEditor("NinjaTrader.Gui.Tools.SoundEditorKey")]
        [Display(Name="Big Trade Sound", GroupName="1. General", Order=19)]
        public string BigTradeSoundFile { get; set; }

        [PropertyEditor("NinjaTrader.Gui.Tools.SoundEditorKey")]
        [Display(Name="Iceberg Sound", GroupName="1. General", Order=20)]
        public string IcebergSoundFile { get; set; }

        [PropertyEditor("NinjaTrader.Gui.Tools.SoundEditorKey")]
        [Display(Name="Sweep Sound", GroupName="1. General", Order=21)]
        public string SweepSoundFile { get; set; }

        [PropertyEditor("NinjaTrader.Gui.Tools.SoundEditorKey")]
        [Display(Name="Stop Sound", GroupName="1. General", Order=22)]
        public string StopSoundFile { get; set; }

        [Display(Name="Sweep Threshold (Ticks)", GroupName="6. Sweep & Stop", Order=1)]
        public int SweepThresholdTicks { get; set; }

        [Range(10, 5000)]
        [Display(Name="Stop Volume Threshold", GroupName="6. Sweep & Stop", Order=2)]
        public int StopVolumeThreshold { get; set; }

        [Display(Name="Show On Chart", GroupName="6. Sweep & Stop", Order=3)]
        public bool ShowStopsOnChart { get; set; }

        [Display(Name="Show Marker", GroupName="6. Sweep & Stop", Order=4)]
        public bool ShowStopMarker { get; set; }

        [Display(Name="Show Text", GroupName="6. Sweep & Stop", Order=5)]
        public bool ShowStopText { get; set; }

        [Display(Name="Show Size in Text", GroupName="6. Sweep & Stop", Order=6)]
        public bool ShowStopSize { get; set; }

        [XmlIgnore]
        [Display(Name="Sweep Color", GroupName="6. Sweep & Stop", Order=7)]
        public Brush SweepColor { get; set; }
        [Browsable(false)] public string SweepColorSerialize { get { return Serialize.BrushToString(SweepColor); } set { SweepColor = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="Stop Color", GroupName="6. Sweep & Stop", Order=8)]
        public Brush StopColor { get; set; }
        [Browsable(false)] public string StopColorSerialize { get { return Serialize.BrushToString(StopColor); } set { StopColor = Serialize.StringToBrush(value); } }

        [Range(0, 100)]
        [Display(Name="Sweep Opacity (%)", GroupName="6. Sweep & Stop", Order=9)]
        public int SweepOpacity { get; set; }

        [Range(0, 100)]
        [Display(Name="Stop Opacity (%)", GroupName="6. Sweep & Stop", Order=10)]
        public int StopOpacity { get; set; }

        // --- SECTION FONT ---
        [NinjaScriptProperty]
        [Display(Name="Font Family", GroupName="2. Appearance", Order=1)]
        public string TapeFontFamily { get; set; }

        [NinjaScriptProperty]
        [Range(8, 24)]
        [Display(Name="Font Size", GroupName="2. Appearance", Order=2)]
        public int TapeFontSize { get; set; }

        [NinjaScriptProperty]
        [Range(0, 24)]
        [Display(Name="Big Trade Extra Size", GroupName="2. Appearance", Order=3)]
        public int BigTradeExtraSize { get; set; }

        // --- SECTION COULEURS AT ASK/BID ---
        [XmlIgnore]
        [Display(Name="At Ask Foreground", GroupName="3. Colors At Ask/Bid", Order=1)]
        public Brush ColorAskFore { get; set; }
        [Browsable(false)] public string ColorAskForeSerialize { get { return Serialize.BrushToString(ColorAskFore); } set { ColorAskFore = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="At Ask Background", GroupName="3. Colors At Ask/Bid", Order=2)]
        public Brush ColorAskBack { get; set; }
        [Browsable(false)] public string ColorAskBackSerialize { get { return Serialize.BrushToString(ColorAskBack); } set { ColorAskBack = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="At Bid Foreground", GroupName="3. Colors At Ask/Bid", Order=3)]
        public Brush ColorBidFore { get; set; }
        [Browsable(false)] public string ColorBidForeSerialize { get { return Serialize.BrushToString(ColorBidFore); } set { ColorBidFore = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="At Bid Background", GroupName="3. Colors At Ask/Bid", Order=4)]
        public Brush ColorBidBack { get; set; }
        [Browsable(false)] public string ColorBidBackSerialize { get { return Serialize.BrushToString(ColorBidBack); } set { ColorBidBack = Serialize.StringToBrush(value); } }

        // --- SECTION COULEURS ABOVE/BELOW ---
        [XmlIgnore]
        [Display(Name="Above Ask Foreground", GroupName="4. Colors Above/Below", Order=1)]
        public Brush ColorAboveFore { get; set; }
        [Browsable(false)] public string ColorAboveForeSerialize { get { return Serialize.BrushToString(ColorAboveFore); } set { ColorAboveFore = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="Above Ask Background", GroupName="4. Colors Above/Below", Order=2)]
        public Brush ColorAboveBack { get; set; }
        [Browsable(false)] public string ColorAboveBackSerialize { get { return Serialize.BrushToString(ColorAboveBack); } set { ColorAboveBack = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="Below Bid Foreground", GroupName="4. Colors Above/Below", Order=1)]
        public Brush ColorBelowFore { get; set; }
        [Browsable(false)] public string ColorBelowForeSerialize { get { return Serialize.BrushToString(ColorBelowFore); } set { ColorBelowFore = Serialize.StringToBrush(value); } }

        [XmlIgnore]
        [Display(Name="Below Bid Background", GroupName="4. Colors Above/Below", Order=2)]
        public Brush ColorBelowBack { get; set; }
        [Browsable(false)] public string ColorBelowBackSerialize { get { return Serialize.BrushToString(ColorBelowBack); } set { ColorBelowBack = Serialize.StringToBrush(value); } }

        // --- SECTION COLUMNS ---
        [NinjaScriptProperty]
        [Display(Name="1. Show Time", GroupName="5. Columns", Order=1)]
        public bool ShowTime { get; set; }

        [NinjaScriptProperty]
        [Display(Name="2. Show Price", GroupName="5. Columns", Order=2)]
        public bool ShowPrice { get; set; }

        [NinjaScriptProperty]
        [Display(Name="3. Show Size", GroupName="5. Columns", Order=3)]
        public bool ShowSize { get; set; }

        [NinjaScriptProperty]
        [Display(Name="4. Show Side", GroupName="5. Columns", Order=4)]
        public bool ShowSide { get; set; }

        [NinjaScriptProperty]
        [Display(Name="5. Show Iceberg Column", GroupName="5. Columns", Order=5)]
        public bool ShowIcebergColumn { get; set; }

        [NinjaScriptProperty]
        [Display(Name="6. Show Big Trade Column", GroupName="5. Columns", Order=6)]
        public bool ShowBigTradeColumn { get; set; }

        [NinjaScriptProperty]
        [Display(Name="7. Show HBL Column", GroupName="5. Columns", Order=7)]
        public bool ShowHBLColumn { get; set; }

        #region Widget Properties
        [NinjaScriptProperty]
        [Display(Name="Show Chart Widget", Order=1, GroupName="0. Chart Widget")]
        public bool ShowUIWidget { get; set; }

        [XmlIgnore]
        [Display(Name="Widget Text Color", Order=2, GroupName="0. Chart Widget")]
        public Brush UIWidgetTextColor { get; set; }
        [Browsable(false)] public string UIWidgetTextColorSerialize { get { return Serialize.BrushToString(UIWidgetTextColor); } set { UIWidgetTextColor = Serialize.StringToBrush(value); } }

        [NinjaScriptProperty]
        [Range(0, 100)]
        [Display(Name="Widget Bg Opacity", Order=3, GroupName="0. Chart Widget")]
        public int UIWidgetBgOpacity { get; set; }

        [NinjaScriptProperty]
        [Display(Name="Widget Left Margin", Order=4, GroupName="0. Chart Widget")]
        public int UIWidgetLeftMargin { get; set; }

        [NinjaScriptProperty]
        [Display(Name="Widget Top Margin", Order=5, GroupName="0. Chart Widget")]
        public int UIWidgetTopMargin { get; set; }

        [Display(Name="BT Filter Size", Order=6, GroupName="0. Chart Widget")]
        public int WidgetBTFilter { get; set; }

        [Display(Name="MC Filter Size", Order=7, GroupName="0. Chart Widget")]
        public int WidgetMCFilter { get; set; }

        [Display(Name="SW Filter Size", Order=8, GroupName="0. Chart Widget")]
        public int WidgetSWFilter { get; set; }

        [Display(Name="ST Filter Size", Order=9, GroupName="0. Chart Widget")]
        public int WidgetSTFilter { get; set; }
        #endregion
        #endregion

        #region UI Window
        public class ATAFTapeWindow : Window
        {
            private ATAF_Tape indicator;
            private ListView listTape;

            public ATAFTapeWindow(ATAF_Tape parent)
            {
                this.indicator = parent;
                this.Title = "ATAF Tape";
                this.Background = Brushes.Black;
                this.Width = 230;
                this.Height = 600;
                this.WindowStyle = WindowStyle.None;
                this.AllowsTransparency = false;
                this.ResizeMode = ResizeMode.CanResizeWithGrip;

                Grid mainGrid = new Grid();
                mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) }); // Barre de titre (Logo)
                mainGrid.RowDefinitions.Add(new RowDefinition());                              // Liste

                // --- BARRE DE TITRE NOIRE ---
                Grid titleBar = new Grid { Background = new SolidColorBrush(Color.FromRgb(10, 10, 12)) };
                titleBar.MouseLeftButtonDown += (s, e) => { if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) this.DragMove(); };

                StackPanel titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                
                // Dessin du Logo ATAF (A stylisé en dégradé bleu)
                Canvas logoCanvas = new Canvas { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0) };
                System.Windows.Shapes.Path logoPath = new System.Windows.Shapes.Path {
                    Fill = new LinearGradientBrush(Color.FromRgb(0, 120, 215), Color.FromRgb(0, 190, 255), 45.0),
                    Data = Geometry.Parse("M 9,2 L 16,16 L 13,16 L 9,9 L 5,16 L 2,16 Z") // Forme 'A' simplifiée
                };
                logoCanvas.Children.Add(logoPath);
                
                TextBlock titleText = new TextBlock { 
                    Text = "ATAF TAPE", 
                    Foreground = Brushes.White, 
                    FontSize = 11, 
                    FontWeight = FontWeights.Bold, 
                    VerticalAlignment = VerticalAlignment.Center,
                    FontFamily = new FontFamily("Segoe UI")
                };
                
                titleStack.Children.Add(logoCanvas);
                titleStack.Children.Add(titleText);
                titleBar.Children.Add(titleStack);

                // Boutons de contrôle
                StackPanel btnStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                
                Button btnSettings = new Button { 
                    Content = new System.Windows.Shapes.Path {
                        Data = Geometry.Parse("M12,15.5A3.5,3.5 0 0,1 8.5,12A3.5,3.5 0 0,1 12,8.5A3.5,3.5 0 0,1 15.5,12A3.5,3.5 0 0,1 12,15.5M19.43,12.97C19.47,12.65 19.5,12.33 19.5,12C19.5,11.67 19.47,11.35 19.43,11.03L21.54,9.37C21.73,9.22 21.78,8.95 21.66,8.73L19.66,5.27C19.54,5.05 19.27,4.97 19.05,5.05L16.56,6.05C16.04,5.66 15.5,5.32 14.87,5.07L14.5,2.42C14.46,2.18 14.25,2 14,2H10C9.75,2 9.54,2.18 9.5,2.42L9.13,5.07C8.5,5.32 7.96,5.66 7.44,6.05L4.95,5.05C4.73,4.97 4.46,5.05 4.34,5.27L2.34,8.73C2.21,8.95 2.27,9.22 2.46,9.37L4.57,11.03C4.53,11.35 4.5,11.67 4.5,12C4.5,12.33 4.53,12.65 4.57,12.97L2.46,14.63C2.27,14.78 2.21,15.05 2.34,15.27L4.34,18.73C4.46,18.95 4.73,19.03 4.95,18.95L7.44,17.95C7.96,18.34 8.5,18.68 9.13,18.93L9.5,21.58C9.54,21.82 9.75,22 10,22H14C14.25,22 14.46,21.82 14.5,21.58L14.87,18.93C15.5,18.68 16.04,18.34 16.56,17.95L19.05,18.95C19.27,19.03 19.54,18.95 19.66,18.73L21.66,15.27C21.78,15.05 21.73,14.78 21.54,14.63L19.43,12.97Z"),
                        Fill = Brushes.Gray,
                        Stretch = System.Windows.Media.Stretch.Uniform,
                        Width = 13,
                        Height = 13
                    },
                    Width = 28, 
                    Background = Brushes.Transparent, 
                    BorderThickness = new Thickness(0),
                    ToolTip = "Paramètres"
                };
                btnSettings.Click += (s, e) => {
                    if (indicator.ChartControl != null)
                    {
                        indicator.ChartControl.Dispatcher.InvokeAsync(() => {
                            try
                            {
                                // 1. Recherche de l'objet ParentChart via Reflection (souvent privé en 8.1)
                                System.Reflection.PropertyInfo parentChartProp = indicator.ChartControl.GetType().GetProperty("ParentChart", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                                object target = parentChartProp != null ? parentChartProp.GetValue(indicator.ChartControl) : Window.GetWindow(indicator.ChartControl);

                                if (target != null)
                                {
                                    // 2. Recherche de la méthode d'affichage des propriétés par nom et paramètre
                                    System.Reflection.MethodInfo method = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                                        .FirstOrDefault(m => (m.Name == "ShowIndicatorProperties" || m.Name == "ShowIndicatorPropertiesDialog") && m.GetParameters().Length == 1);

                                    if (method != null)
                                    {
                                        method.Invoke(target, new object[] { indicator });
                                    }
                                }
                            }
                            catch (Exception ex) { indicator.Print("ATAF Tape Settings Error: " + ex.Message); }
                        });
                    }
                };

                Button btnMin = new Button { Content = "0", FontFamily = new FontFamily("Marlett"), Width = 28, Background = Brushes.Transparent, Foreground = Brushes.Gray, BorderThickness = new Thickness(0) };
                btnMin.Click += (s, e) => this.WindowState = WindowState.Minimized;
                Button btnClose = new Button { Content = "r", FontFamily = new FontFamily("Marlett"), Width = 28, Background = Brushes.Transparent, Foreground = Brushes.Gray, BorderThickness = new Thickness(0) };
                btnClose.Click += (s, e) => this.Close();
                
                btnStack.Children.Add(btnSettings);
                btnStack.Children.Add(btnMin);
                btnStack.Children.Add(btnClose);
                titleBar.Children.Add(btnStack);

                Grid.SetRow(titleBar, 0);
                mainGrid.Children.Add(titleBar);

                // --- TAPE LIST ---
                listTape = new ListView { 
                    Background = Brushes.Black, 
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                };

                ScrollViewer.SetVerticalScrollBarVisibility(listTape, ScrollBarVisibility.Hidden);
                ScrollViewer.SetHorizontalScrollBarVisibility(listTape, ScrollBarVisibility.Disabled);
                VirtualizingStackPanel.SetIsVirtualizing(listTape, true);
                VirtualizingStackPanel.SetVirtualizationMode(listTape, VirtualizationMode.Recycling);
                
                RefreshColumns();

                listTape.ItemContainerStyle = new Style(typeof(ListViewItem));
                listTape.ItemContainerStyle.Setters.Add(new Setter(ListViewItem.PaddingProperty, new Thickness(0)));
                listTape.ItemContainerStyle.Setters.Add(new Setter(ListViewItem.MarginProperty, new Thickness(0)));
                listTape.ItemContainerStyle.Setters.Add(new Setter(ListViewItem.HeightProperty, 21.0));
                listTape.ItemContainerStyle.Setters.Add(new Setter(ListViewItem.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
                listTape.ItemContainerStyle.Setters.Add(new Setter(ListViewItem.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(30, 30, 35))));
                listTape.ItemContainerStyle.Setters.Add(new Setter(ListViewItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
                
                Binding bindingSideBg = new Binding(".");
                bindingSideBg.Converter = new TapeRowBgConverter { indicator = this.indicator };
                listTape.ItemContainerStyle.Setters.Add(new Setter(ListViewItem.BackgroundProperty, bindingSideBg));

                listTape.ItemsSource = indicator.lastTrades;

                Grid.SetRow(listTape, 1);
                mainGrid.Children.Add(listTape);
                this.Content = mainGrid;
            }

            public void UpdateSpeed(string speed)
            {
                this.Dispatcher.InvokeAsync(() => {
                    this.Title = "ATAF Tape - " + speed;
                });
            }

            private void RefreshColumns()
            {
                GridView gridView = new GridView();
                Style headerStyle = new Style(typeof(GridViewColumnHeader));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.BackgroundProperty, new SolidColorBrush(Color.FromRgb(25, 25, 30))));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.ForegroundProperty, Brushes.Silver));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.FontWeightProperty, FontWeights.Bold));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.FontFamilyProperty, new FontFamily("Segoe UI")));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.FontSizeProperty, 10.0));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.PaddingProperty, new Thickness(2, 6, 2, 6)));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(50, 50, 55))));
                headerStyle.Setters.Add(new Setter(GridViewColumnHeader.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));

                if (indicator.ShowTime) gridView.Columns.Add(CreateColumn("TIME", "Time", 65, headerStyle));
                if (indicator.ShowPrice) gridView.Columns.Add(CreateColumn("PRICE", "Price", 75, headerStyle, "{0:F2}"));
                if (indicator.ShowSize) gridView.Columns.Add(CreateColumn("SIZE", "Size", 55, headerStyle, "{0}", true));
                if (indicator.ShowSide) gridView.Columns.Add(CreateColumn("SIDE", "Side", 55, headerStyle));
                if (indicator.ShowHBLColumn) gridView.Columns.Add(CreateColumn("TYPE", "HBL", 50, headerStyle));
                if (indicator.ShowIcebergColumn) gridView.Columns.Add(CreateColumn("MC", "Iceberg", 60, headerStyle));
                if (indicator.ShowBigTradeColumn) gridView.Columns.Add(CreateColumn("BT", "Size", 75, headerStyle, "{0}", true, true));

                listTape.View = gridView;
            }

            private GridViewColumn CreateColumn(string headerText, string bindingsPath, double width, Style headerStyle, string format = "{0}", bool checkBigTrade = false, bool bigOnly = false)
            {
                GridViewColumn col = new GridViewColumn { Header = headerText, Width = width, HeaderContainerStyle = headerStyle };

                DataTemplate template = new DataTemplate();
                
                FrameworkElementFactory container = new FrameworkElementFactory(typeof(Grid));
                container.SetValue(Grid.MarginProperty, new Thickness(-6, 0, -6, 0));
                
                // Barre de volume (uniquement pour SIZE)
                if (bindingsPath == "Size")
                {
                    FrameworkElementFactory bar = new FrameworkElementFactory(typeof(Border));
                    bar.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
                    bar.SetValue(Border.HeightProperty, 16.0);
                    bar.SetValue(System.Windows.Shapes.Shape.OpacityProperty, 0.25);
                    
                    Binding widthBinding = new Binding("SizeBarWidth");
                    bar.SetBinding(Border.WidthProperty, widthBinding);
                    
                    Binding barColorBinding = new Binding("Side");
                    barColorBinding.Converter = new TapeColorConverter { indicator = this.indicator };
                    bar.SetBinding(Border.BackgroundProperty, barColorBinding);
                    
                    container.AppendChild(bar);
                }

                FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
                border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 1, 0));
                border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(40, 40, 45)));
                
                FrameworkElementFactory tb = new FrameworkElementFactory(typeof(TextBlock));
                
                Binding textBinding = new Binding(bindingsPath) { StringFormat = format };
                if (bigOnly) textBinding.Converter = new BigOnlySizeConverter { indicator = this.indicator };
                tb.SetBinding(TextBlock.TextProperty, textBinding);
                
                tb.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
                tb.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                tb.SetValue(TextBlock.FontFamilyProperty, new FontFamily(indicator.TapeFontFamily));
                tb.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
                
                if (checkBigTrade) {
                    Binding sizeBinding = new Binding("Size");
                    sizeBinding.Converter = new TapeFontSizeConverter { indicator = this.indicator };
                    tb.SetBinding(TextBlock.FontSizeProperty, sizeBinding);
                } else {
                    tb.SetValue(TextBlock.FontSizeProperty, (double)indicator.TapeFontSize);
                }
                
                Binding colorBinding = new Binding("Side");
                colorBinding.Converter = new TapeColorConverter { indicator = this.indicator };
                tb.SetBinding(TextBlock.ForegroundProperty, colorBinding);
                
                border.AppendChild(tb);
                container.AppendChild(border);
                template.VisualTree = container;
                
                col.CellTemplate = template;
                return col;
            }
        }

        public class BigOnlySizeConverter : IValueConverter {
            public ATAF_Tape indicator;
            public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) {
                if (value is long) {
                    long size = (long)value;
                    if (size >= indicator.BigTradeThreshold) return size.ToString();
                }
                return "";
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class TapeRowBgConverter : IValueConverter {
            public ATAF_Tape indicator;
            public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) {
                TradeItem trade = value as TradeItem;
                if (trade == null) return Brushes.Transparent;
                
                // Si gros trade, on met un fond coloré plus opaque
                if (trade.Size >= indicator.BigTradeThreshold)
                {
                    if (trade.Side == "At Ask" || trade.Side == "Above") return indicator.ColorAboveBack;
                    if (trade.Side == "At Bid" || trade.Side == "Below") return indicator.ColorBelowBack;
                }

                if (trade.Side == "At Ask") return indicator.ColorAskBack;
                if (trade.Side == "At Bid") return indicator.ColorBidBack;
                if (trade.Side == "Above") return indicator.ColorAboveBack;
                if (trade.Side == "Below") return indicator.ColorBelowBack;
                return Brushes.Transparent;
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class TapeFontSizeConverter : IValueConverter {
            public ATAF_Tape indicator;
            public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) {
                if (value is long) {
                    long size = (long)value;
                    if (size >= indicator.BigTradeThreshold) 
                        return (double)(indicator.TapeFontSize + indicator.BigTradeExtraSize);
                }
                return (double)indicator.TapeFontSize;
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class TapeColorConverter : IValueConverter {
            public ATAF_Tape indicator;
            public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) {
                string s = value as string;
                if (s == "At Ask") return indicator.ColorAskFore;
                if (s == "At Bid") return indicator.ColorBidFore;
                if (s == "Above") return indicator.ColorAboveFore;
                if (s == "Below") return indicator.ColorBelowFore;
                return Brushes.White;
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        #endregion
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private ATAF_Tape[] cacheATAF_Tape;
		public ATAF_Tape ATAF_Tape(int tauxRafraichissementMs, bool dashboardAlwaysOnTop, int maxTradesVisible, int minTradeSize, int bigTradeThreshold, int depthLevels, bool showImbalance, double imbalanceThreshold, string tapeFontFamily, int tapeFontSize, int bigTradeExtraSize, bool showTime, bool showPrice, bool showSize, bool showSide, bool showIcebergColumn, bool showBigTradeColumn, bool showHBLColumn, bool showUIWidget, int uIWidgetBgOpacity, int uIWidgetLeftMargin, int uIWidgetTopMargin)
		{
			return ATAF_Tape(Input, tauxRafraichissementMs, dashboardAlwaysOnTop, maxTradesVisible, minTradeSize, bigTradeThreshold, depthLevels, showImbalance, imbalanceThreshold, tapeFontFamily, tapeFontSize, bigTradeExtraSize, showTime, showPrice, showSize, showSide, showIcebergColumn, showBigTradeColumn, showHBLColumn, showUIWidget, uIWidgetBgOpacity, uIWidgetLeftMargin, uIWidgetTopMargin);
		}

		public ATAF_Tape ATAF_Tape(ISeries<double> input, int tauxRafraichissementMs, bool dashboardAlwaysOnTop, int maxTradesVisible, int minTradeSize, int bigTradeThreshold, int depthLevels, bool showImbalance, double imbalanceThreshold, string tapeFontFamily, int tapeFontSize, int bigTradeExtraSize, bool showTime, bool showPrice, bool showSize, bool showSide, bool showIcebergColumn, bool showBigTradeColumn, bool showHBLColumn, bool showUIWidget, int uIWidgetBgOpacity, int uIWidgetLeftMargin, int uIWidgetTopMargin)
		{
			if (cacheATAF_Tape != null)
				for (int idx = 0; idx < cacheATAF_Tape.Length; idx++)
					if (cacheATAF_Tape[idx] != null && cacheATAF_Tape[idx].TauxRafraichissementMs == tauxRafraichissementMs && cacheATAF_Tape[idx].DashboardAlwaysOnTop == dashboardAlwaysOnTop && cacheATAF_Tape[idx].MaxTradesVisible == maxTradesVisible && cacheATAF_Tape[idx].MinTradeSize == minTradeSize && cacheATAF_Tape[idx].BigTradeThreshold == bigTradeThreshold && cacheATAF_Tape[idx].DepthLevels == depthLevels && cacheATAF_Tape[idx].ShowImbalance == showImbalance && cacheATAF_Tape[idx].ImbalanceThreshold == imbalanceThreshold && cacheATAF_Tape[idx].TapeFontFamily == tapeFontFamily && cacheATAF_Tape[idx].TapeFontSize == tapeFontSize && cacheATAF_Tape[idx].BigTradeExtraSize == bigTradeExtraSize && cacheATAF_Tape[idx].ShowTime == showTime && cacheATAF_Tape[idx].ShowPrice == showPrice && cacheATAF_Tape[idx].ShowSize == showSize && cacheATAF_Tape[idx].ShowSide == showSide && cacheATAF_Tape[idx].ShowIcebergColumn == showIcebergColumn && cacheATAF_Tape[idx].ShowBigTradeColumn == showBigTradeColumn && cacheATAF_Tape[idx].ShowHBLColumn == showHBLColumn && cacheATAF_Tape[idx].ShowUIWidget == showUIWidget && cacheATAF_Tape[idx].UIWidgetBgOpacity == uIWidgetBgOpacity && cacheATAF_Tape[idx].UIWidgetLeftMargin == uIWidgetLeftMargin && cacheATAF_Tape[idx].UIWidgetTopMargin == uIWidgetTopMargin && cacheATAF_Tape[idx].EqualsInput(input))
						return cacheATAF_Tape[idx];
			return CacheIndicator<ATAF_Tape>(new ATAF_Tape(){ TauxRafraichissementMs = tauxRafraichissementMs, DashboardAlwaysOnTop = dashboardAlwaysOnTop, MaxTradesVisible = maxTradesVisible, MinTradeSize = minTradeSize, BigTradeThreshold = bigTradeThreshold, DepthLevels = depthLevels, ShowImbalance = showImbalance, ImbalanceThreshold = imbalanceThreshold, TapeFontFamily = tapeFontFamily, TapeFontSize = tapeFontSize, BigTradeExtraSize = bigTradeExtraSize, ShowTime = showTime, ShowPrice = showPrice, ShowSize = showSize, ShowSide = showSide, ShowIcebergColumn = showIcebergColumn, ShowBigTradeColumn = showBigTradeColumn, ShowHBLColumn = showHBLColumn, ShowUIWidget = showUIWidget, UIWidgetBgOpacity = uIWidgetBgOpacity, UIWidgetLeftMargin = uIWidgetLeftMargin, UIWidgetTopMargin = uIWidgetTopMargin }, input, ref cacheATAF_Tape);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.ATAF_Tape ATAF_Tape(int tauxRafraichissementMs, bool dashboardAlwaysOnTop, int maxTradesVisible, int minTradeSize, int bigTradeThreshold, int depthLevels, bool showImbalance, double imbalanceThreshold, string tapeFontFamily, int tapeFontSize, int bigTradeExtraSize, bool showTime, bool showPrice, bool showSize, bool showSide, bool showIcebergColumn, bool showBigTradeColumn, bool showHBLColumn, bool showUIWidget, int uIWidgetBgOpacity, int uIWidgetLeftMargin, int uIWidgetTopMargin)
		{
			return indicator.ATAF_Tape(Input, tauxRafraichissementMs, dashboardAlwaysOnTop, maxTradesVisible, minTradeSize, bigTradeThreshold, depthLevels, showImbalance, imbalanceThreshold, tapeFontFamily, tapeFontSize, bigTradeExtraSize, showTime, showPrice, showSize, showSide, showIcebergColumn, showBigTradeColumn, showHBLColumn, showUIWidget, uIWidgetBgOpacity, uIWidgetLeftMargin, uIWidgetTopMargin);
		}

		public Indicators.ATAF_Tape ATAF_Tape(ISeries<double> input , int tauxRafraichissementMs, bool dashboardAlwaysOnTop, int maxTradesVisible, int minTradeSize, int bigTradeThreshold, int depthLevels, bool showImbalance, double imbalanceThreshold, string tapeFontFamily, int tapeFontSize, int bigTradeExtraSize, bool showTime, bool showPrice, bool showSize, bool showSide, bool showIcebergColumn, bool showBigTradeColumn, bool showHBLColumn, bool showUIWidget, int uIWidgetBgOpacity, int uIWidgetLeftMargin, int uIWidgetTopMargin)
		{
			return indicator.ATAF_Tape(input, tauxRafraichissementMs, dashboardAlwaysOnTop, maxTradesVisible, minTradeSize, bigTradeThreshold, depthLevels, showImbalance, imbalanceThreshold, tapeFontFamily, tapeFontSize, bigTradeExtraSize, showTime, showPrice, showSize, showSide, showIcebergColumn, showBigTradeColumn, showHBLColumn, showUIWidget, uIWidgetBgOpacity, uIWidgetLeftMargin, uIWidgetTopMargin);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.ATAF_Tape ATAF_Tape(int tauxRafraichissementMs, bool dashboardAlwaysOnTop, int maxTradesVisible, int minTradeSize, int bigTradeThreshold, int depthLevels, bool showImbalance, double imbalanceThreshold, string tapeFontFamily, int tapeFontSize, int bigTradeExtraSize, bool showTime, bool showPrice, bool showSize, bool showSide, bool showIcebergColumn, bool showBigTradeColumn, bool showHBLColumn, bool showUIWidget, int uIWidgetBgOpacity, int uIWidgetLeftMargin, int uIWidgetTopMargin)
		{
			return indicator.ATAF_Tape(Input, tauxRafraichissementMs, dashboardAlwaysOnTop, maxTradesVisible, minTradeSize, bigTradeThreshold, depthLevels, showImbalance, imbalanceThreshold, tapeFontFamily, tapeFontSize, bigTradeExtraSize, showTime, showPrice, showSize, showSide, showIcebergColumn, showBigTradeColumn, showHBLColumn, showUIWidget, uIWidgetBgOpacity, uIWidgetLeftMargin, uIWidgetTopMargin);
		}

		public Indicators.ATAF_Tape ATAF_Tape(ISeries<double> input , int tauxRafraichissementMs, bool dashboardAlwaysOnTop, int maxTradesVisible, int minTradeSize, int bigTradeThreshold, int depthLevels, bool showImbalance, double imbalanceThreshold, string tapeFontFamily, int tapeFontSize, int bigTradeExtraSize, bool showTime, bool showPrice, bool showSize, bool showSide, bool showIcebergColumn, bool showBigTradeColumn, bool showHBLColumn, bool showUIWidget, int uIWidgetBgOpacity, int uIWidgetLeftMargin, int uIWidgetTopMargin)
		{
			return indicator.ATAF_Tape(input, tauxRafraichissementMs, dashboardAlwaysOnTop, maxTradesVisible, minTradeSize, bigTradeThreshold, depthLevels, showImbalance, imbalanceThreshold, tapeFontFamily, tapeFontSize, bigTradeExtraSize, showTime, showPrice, showSize, showSide, showIcebergColumn, showBigTradeColumn, showHBLColumn, showUIWidget, uIWidgetBgOpacity, uIWidgetLeftMargin, uIWidgetTopMargin);
		}
	}
}

#endregion
