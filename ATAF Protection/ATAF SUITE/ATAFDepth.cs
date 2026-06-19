#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Xml.Serialization;
using System.Management;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
using NinjaTrader.Core;
using NinjaTrader.NinjaScript.DrawingTools;
using ATAF.Protection;
#endregion

namespace NinjaTrader.NinjaScript.Indicators.ATAFFlow
{
    internal static class DepthLicenseManager
    {
        private const string PRODUCT_ID = "ATAF_DEPTH_V31";
        private const string LICENSE_FILE = "ATAF_DEPTH_License.lic";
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

    public class ATAF_Depth : Indicator
    {
        private SortedDictionary<double, long> bidDepth = new SortedDictionary<double, long>();
        private SortedDictionary<double, long> askDepth = new SortedDictionary<double, long>();
        private long maxDepthVolume = 1;
        private readonly object dataLock = new object();
        private bool isAuthorized = false;
        private int depthCallCount = 0;
        private bool needsRedraw = false;
        private DateTime lastRedrawTime = DateTime.MinValue;

        private bool CheckLicense()
        {
            string msg;
            string mid;
            return DepthLicenseManager.IsLicenseValid(out mid, out msg);
        }

        private string GetMachineId()
        {
            return DepthLicenseManager.GetMachineId();
        }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description                                 = @"ATAF Market Depth Visualization (DOM) on Chart.";
                Name                                        = "ATAF_Depth";
                Calculate                                   = Calculate.OnEachTick;
                IsOverlay                                   = true;
                DisplayInDataBox                            = false;
                isAuthorized                                = false;
                
                DOMWidth                                    = 100;
                DOMOpacity                                  = 50;
                DOMBidColor                                 = System.Windows.Media.Brushes.DodgerBlue;
                DOMAskColor                                 = System.Windows.Media.Brushes.OrangeRed;
                DOMTextColor                                = System.Windows.Media.Brushes.White;
                ShowVolumeNumbers                           = true;
            }
            else if (State == State.Configure)
            {
                isAuthorized = CheckLicense();
                AddDataSeries(Instrument.FullName, BarsPeriodType.Tick, 1);
            }
            else if (State == State.Terminated)
            {
                // Clean up resources if needed
            }
        }

        protected override void OnMarketDepth(MarketDepthEventArgs e)
        {
            if (!isAuthorized) return;
            
            depthCallCount++;
            
            lock (dataLock)
            {
                if (e.MarketDataType == MarketDataType.Bid)
                {
                    if (e.Operation == Operation.Remove)
                    {
                        bidDepth.Remove(e.Price);
                    }
                    else
                    {
                        bidDepth[e.Price] = e.Volume;
                    }
                }
                else if (e.MarketDataType == MarketDataType.Ask)
                {
                    if (e.Operation == Operation.Remove)
                    {
                        askDepth.Remove(e.Price);
                    }
                    else
                    {
                        askDepth[e.Price] = e.Volume;
                    }
                }

                // Pruning: Keep only around 100 levels on each side to avoid memory/perf issues
                if (bidDepth.Count > 200)
                {
                    var keys = bidDepth.Keys.ToList();
                    for (int i = 0; i < keys.Count - 200; i++)
                    {
                        bidDepth.Remove(keys[i]);
                    }
                }
                if (askDepth.Count > 200)
                {
                    var keys = askDepth.Keys.ToList();
                    for (int i = 200; i < keys.Count; i++)
                    {
                        askDepth.Remove(keys[i]);
                    }
                }

                // Update max volume for scaling
                long currentMax = 1;
                foreach (var v in bidDepth.Values)
                {
                    if (v > currentMax) currentMax = v;
                }
                foreach (var v in askDepth.Values)
                {
                    if (v > currentMax) currentMax = v;
                }
                maxDepthVolume = currentMax;
            }

            needsRedraw = true;
        }

        protected override void OnBarUpdate()
        {
            if (!isAuthorized) return;
        }

        protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
        {
            if (!isAuthorized)
            {
                Draw.TextFixed(this, "tag_licence", "LICENCE REQUISE\nID Machine: " + DepthLicenseManager.GetMachineId(), 
                    TextPosition.BottomRight, Brushes.Red, new Gui.Tools.SimpleFont("Arial", 12), Brushes.Transparent, Brushes.Transparent, 0);
                return;
            }

            // Throttling redraw: we allow NT to redraw at its own rate, but we also signal it needs it
            if (needsRedraw)
            {
                double msSinceLast = (DateTime.Now - lastRedrawTime).TotalMilliseconds;
                if (msSinceLast > 100) // Limit redraws to 10fps for DOM
                {
                    needsRedraw = false;
                    lastRedrawTime = DateTime.Now;
                }
                else
                {
                    // Schedule a redraw soon if we haven't rendered recently
                    if (ChartControl != null)
                    {
                        ChartControl.Dispatcher.InvokeAsync(ChartControl.InvalidateVisual, System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
            }

            // Check if we have data to display
            bool hasData;
            lock (dataLock) 
            { 
                hasData = bidDepth.Count > 0 || askDepth.Count > 0; 
            }
            
            if (!hasData)
            {
                return;
            }

            // Access to RenderTarget
            SharpDX.Direct2D1.RenderTarget renderTarget = RenderTarget;
            
            if (renderTarget == null) return;

            // Debug display for data counts (Top Left)
            Draw.TextFixed(this, "debug_depth", string.Format("Depth Events: {0} | Bids: {1} | Asks: {2}", 
                depthCallCount, bidDepth.Count, askDepth.Count), 
                TextPosition.TopLeft, Brushes.Gray, new Gui.Tools.SimpleFont("Arial", 8), 
                Brushes.Transparent, Brushes.Transparent, 0);

            lock (dataLock)
            {
                float domWidth = (float)DOMWidth;
                float canvasWidth = (float)chartControl.ActualWidth;
                float canvasHeight = (float)chartControl.ActualHeight;

                // Calculate max volume visible and prepare data
                long visibleMax = 1;
                List<KeyValuePair<int, long>> visibleBids = new List<KeyValuePair<int, long>>();
                List<KeyValuePair<int, long>> visibleAsks = new List<KeyValuePair<int, long>>();

                foreach (var kvp in bidDepth) 
                {
                    int y = chartScale.GetYByValue(kvp.Key);
                    if (y >= -10 && y <= canvasHeight + 10) 
                    {
                        if (kvp.Value > visibleMax) visibleMax = kvp.Value;
                        visibleBids.Add(new KeyValuePair<int, long>(y, kvp.Value));
                    }
                }
                foreach (var kvp in askDepth) 
                {
                    int y = chartScale.GetYByValue(kvp.Key);
                    if (y >= -10 && y <= canvasHeight + 10) 
                    {
                        if (kvp.Value > visibleMax) visibleMax = kvp.Value;
                        visibleAsks.Add(new KeyValuePair<int, long>(y, kvp.Value));
                    }
                }
                
                // Manual creation of SharpDX brushes
                SharpDX.Direct2D1.Brush bidBrush = ColorToD2DBrush(renderTarget, DOMBidColor, DOMOpacity / 100f);
                SharpDX.Direct2D1.Brush askBrush = ColorToD2DBrush(renderTarget, DOMAskColor, DOMOpacity / 100f);
                SharpDX.Direct2D1.Brush textBrush = ColorToD2DBrush(renderTarget, DOMTextColor, 1.0f);

                // Calculate tick height more robustly using current price if available
                double refPrice = (Close != null && Close.Count > 0) ? Close[0] : 0;
                if (refPrice == 0) refPrice = chartScale.MinValue + (chartScale.MaxValue - chartScale.MinValue) / 2;
                
                double yRef1 = chartScale.GetYByValue(refPrice);
                double yRef2 = chartScale.GetYByValue(refPrice + TickSize);
                float tickHeight = (float)Math.Abs(yRef1 - yRef2);
                
                if (tickHeight < 1) tickHeight = 2;

                // Draw BIDS
                foreach (var kvp in visibleBids)
                {
                    int y = kvp.Key;
                    float barWidth = (float)((double)kvp.Value / visibleMax * domWidth);
                    float rectTop = y - (tickHeight / 2);
                    float rectBottom = y + (tickHeight / 2);
                    
                    renderTarget.FillRectangle(new SharpDX.RectangleF(canvasWidth - barWidth, rectTop, barWidth, rectBottom - rectTop), bidBrush);
                    
                    if (ShowVolumeNumbers && tickHeight > 10)
                    {
                        using (var textLayout = new SharpDX.DirectWrite.TextLayout(NinjaTrader.Core.Globals.DirectWriteFactory, 
                            kvp.Value.ToString(), chartControl.Properties.LabelFont.ToDirectWriteTextFormat(), barWidth, rectBottom - rectTop))
                        {
                            renderTarget.DrawTextLayout(new SharpDX.Vector2(canvasWidth - barWidth + 2, rectTop), textLayout, textBrush);
                        }
                    }
                }

                // Draw ASKS
                foreach (var kvp in visibleAsks)
                {
                    int y = kvp.Key;
                    float barWidth = (float)((double)kvp.Value / visibleMax * domWidth);
                    float rectTop = y - (tickHeight / 2);
                    float rectBottom = y + (tickHeight / 2);
                    
                    renderTarget.FillRectangle(new SharpDX.RectangleF(canvasWidth - barWidth, rectTop, barWidth, rectBottom - rectTop), askBrush);
                    
                    if (ShowVolumeNumbers && tickHeight > 10)
                    {
                        using (var textLayout = new SharpDX.DirectWrite.TextLayout(NinjaTrader.Core.Globals.DirectWriteFactory, 
                            kvp.Value.ToString(), chartControl.Properties.LabelFont.ToDirectWriteTextFormat(), barWidth, rectBottom - rectTop))
                        {
                            renderTarget.DrawTextLayout(new SharpDX.Vector2(canvasWidth - barWidth + 2, rectTop), textLayout, textBrush);
                        }
                    }
                }

                // Dispose brushes
                if (bidBrush != null) bidBrush.Dispose();
                if (askBrush != null) askBrush.Dispose();
                if (textBrush != null) textBrush.Dispose();
            }
        }

        private SharpDX.Direct2D1.Brush ColorToD2DBrush(SharpDX.Direct2D1.RenderTarget rt, System.Windows.Media.Brush mediaBrush, float opacity)
        {
            var scb = mediaBrush as System.Windows.Media.SolidColorBrush;
            if (scb != null)
            {
                var color = scb.Color;
                var dxColor = new SharpDX.Color4(color.R / 255f, color.G / 255f, color.B / 255f, opacity);
                return new SharpDX.Direct2D1.SolidColorBrush(rt, dxColor);
            }
            return new SharpDX.Direct2D1.SolidColorBrush(rt, SharpDX.Color.White);
        }

        #region Properties
        [NinjaScriptProperty]
        [Range(50, 1000)]
        [Display(Name="DOM Width", GroupName="Appearance", Order=1)]
        public int DOMWidth { get; set; }

        [NinjaScriptProperty]
        [Range(0, 100)]
        [Display(Name="DOM Opacity (%)", GroupName="Appearance", Order=2)]
        public int DOMOpacity { get; set; }

        [NinjaScriptProperty]
        [Display(Name="Show Numbers", GroupName="Appearance", Order=3)]
        public bool ShowVolumeNumbers { get; set; }

        [XmlIgnore]
        [Display(Name="DOM Bid Color", GroupName="Colors", Order=4)]
        public System.Windows.Media.Brush DOMBidColor { get; set; }
        [Browsable(false)] 
        public string DOMBidColorSerialize 
        { 
            get { return Serialize.BrushToString(DOMBidColor); } 
            set { DOMBidColor = Serialize.StringToBrush(value); } 
        }

        [XmlIgnore]
        [Display(Name="DOM Ask Color", GroupName="Colors", Order=5)]
        public System.Windows.Media.Brush DOMAskColor { get; set; }
        [Browsable(false)] 
        public string DOMAskColorSerialize 
        { 
            get { return Serialize.BrushToString(DOMAskColor); } 
            set { DOMAskColor = Serialize.StringToBrush(value); } 
        }

        [XmlIgnore]
        [Display(Name="DOM Text Color", GroupName="Colors", Order=6)]
        public System.Windows.Media.Brush DOMTextColor { get; set; }
        [Browsable(false)] 
        public string DOMTextColorSerialize 
        { 
            get { return Serialize.BrushToString(DOMTextColor); } 
            set { DOMTextColor = Serialize.StringToBrush(value); } 
        }
        #endregion
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private ATAFFlow.ATAF_Depth[] cacheATAF_Depth;
		public ATAFFlow.ATAF_Depth ATAF_Depth(int dOMWidth, int dOMOpacity, bool showVolumeNumbers)
		{
			return ATAF_Depth(Input, dOMWidth, dOMOpacity, showVolumeNumbers);
		}

		public ATAFFlow.ATAF_Depth ATAF_Depth(ISeries<double> input, int dOMWidth, int dOMOpacity, bool showVolumeNumbers)
		{
			if (cacheATAF_Depth != null)
				for (int idx = 0; idx < cacheATAF_Depth.Length; idx++)
					if (cacheATAF_Depth[idx] != null && cacheATAF_Depth[idx].DOMWidth == dOMWidth && cacheATAF_Depth[idx].DOMOpacity == dOMOpacity && cacheATAF_Depth[idx].ShowVolumeNumbers == showVolumeNumbers && cacheATAF_Depth[idx].EqualsInput(input))
						return cacheATAF_Depth[idx];
			return CacheIndicator<ATAFFlow.ATAF_Depth>(new ATAFFlow.ATAF_Depth(){ DOMWidth = dOMWidth, DOMOpacity = dOMOpacity, ShowVolumeNumbers = showVolumeNumbers }, input, ref cacheATAF_Depth);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.ATAFFlow.ATAF_Depth ATAF_Depth(int dOMWidth, int dOMOpacity, bool showVolumeNumbers)
		{
			return indicator.ATAF_Depth(Input, dOMWidth, dOMOpacity, showVolumeNumbers);
		}

		public Indicators.ATAFFlow.ATAF_Depth ATAF_Depth(ISeries<double> input , int dOMWidth, int dOMOpacity, bool showVolumeNumbers)
		{
			return indicator.ATAF_Depth(input, dOMWidth, dOMOpacity, showVolumeNumbers);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.ATAFFlow.ATAF_Depth ATAF_Depth(int dOMWidth, int dOMOpacity, bool showVolumeNumbers)
		{
			return indicator.ATAF_Depth(Input, dOMWidth, dOMOpacity, showVolumeNumbers);
		}

		public Indicators.ATAFFlow.ATAF_Depth ATAF_Depth(ISeries<double> input , int dOMWidth, int dOMOpacity, bool showVolumeNumbers)
		{
			return indicator.ATAF_Depth(input, dOMWidth, dOMOpacity, showVolumeNumbers);
		}
	}
}

#endregion
