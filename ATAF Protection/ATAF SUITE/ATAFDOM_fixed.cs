
#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.SuperDom;
using NinjaTrader.Gui.Tools;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.NinjaScript.DrawingTools;
using System.Windows.Controls;
using System.IO;
using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.Windows.Data;
using System.Security.Cryptography;
using System.Management;
using ATAF.Protection;
#endregion

// ═══════════════════════════════════════════════════════════════════════════
// ATAF DOM V1.1 — Optimized for NT8 / 8 GB RAM
// BUGS FIXED vs V1.0:
//  [BUG-1]  _domItems.Clear() + re-Add every tick → replaced by in-place sync
//           (INotifyPropertyChanged handles WPF refresh — HUGE perf gain)
//  [BUG-2]  BidTotalText / AskTotalText never cleared between frames → stale
//           totals showed on wrong rows when DOM scrolled
//  [BUG-3]  ExecText PnL format used implicit .ToString() → no +/- sign,
//           no decimal rounding (e.g. "123.456789" instead of "+123.46")
//  [BUG-4]  new SolidColorBrush() created on every 100 ms tick for position
//           color → massive GC pressure on 8 GB RAM; replaced by frozen statics
//  [BUG-5]  barStartAggBuy = new Dictionary<>(...) on every bar → heap
//           allocation; replaced by Clear() + manual copy into existing dict
//  [BUG-6]  new FontFamily("Consolas") called repeatedly inside
//           CreateDOMTemplate() → replaced by a single static field
//  [BUG-7]  Concurrent UpdateUIData() calls not guarded → if a slow update
//           caused Dispatcher queue build-up the next call overwrote
//           _cachedLevels while Phase 3 was still reading it
//  [BUG-8]  Close[0] accessed on UI thread inside dataLock → NT8 series are
//           only safe on the script thread; replaced by _lastKnownClose cache
//  [BUG-9]  PlaceSmartOrder / CancelAll / Flatten etc. call
//           Account.All.FirstOrDefault without locking Account.All →
//           potential InvalidOperationException on collection modified
//  [BUG-10] MoveTarget searched only Limit orders but targets placed by
//           PlaceSmartOrder could also be StopLimit; now includes StopLimit
//  [BUG-11] lambda variable name shadows outer scope in Update() loop (minor)
// ═══════════════════════════════════════════════════════════════════════════

namespace NinjaTrader.NinjaScript
{
    public enum CompressionValue
    {
        [Display(Name = "1")] One = 1,
        [Display(Name = "2")] Two = 2,
        [Display(Name = "4")] Four = 4
    }

    public enum TifMode
    {
        [Display(Name = "DAY")] Day,
        [Display(Name = "GTC")] Gtc
    }

    public enum OrderTypeMode
    {
        [Display(Name = "Auto")] Auto,
        [Display(Name = "Limit")] Limit,
        [Display(Name = "Stop Market")] StopMarket,
        [Display(Name = "Stop Limit")] StopLimit
    }
}

// ═══════════════════════════════════════════════════════════════════════════
// FIX [CS0246/CS0234]: Namespace changed from
//   NinjaTrader.NinjaScript.Indicators.ATAFFlow
// to
//   NinjaTrader.NinjaScript.Indicators
//
// Root cause: The generated code at the bottom of this file (region
// "NinjaScript generated code") declares partial classes inside
// NinjaTrader.NinjaScript.Indicators and references ATAF_DOM directly.
// When ATAF_DOM was in the sub-namespace .ATAFFlow, the compiler could not
// resolve it → 9 CS0246/CS0234 errors. Moving both DOMLicenseManager and
// ATAF_DOM into the parent namespace fixes all errors with no other changes.
// ═══════════════════════════════════════════════════════════════════════════
namespace NinjaTrader.NinjaScript.Indicators
{
    internal static class DOMLicenseManager
    {
        private const string PRODUCT_ID = "ATAF_DOM_V31";
        private const string LICENSE_FILE = "ATAF_DOM_License.lic";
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

    // ═══════════════════════════════════════════════════════════════════════════
    // ATAF DOM Theme System — 4 presets, extensible
    // ═══════════════════════════════════════════════════════════════════════════
    public static class DomTheme
    {
        public struct ThemeColors
        {
            public string Name;
            public Color DomBg, ToolbarBg, ColumnHeaderBg, ColumnHeaderBorder, TpBg, TpBorder;
            public Color BidColumnBg, BidColumnBorder, AskColumnBg, AskColumnBorder;
            public Color PriceBg, PriceText, PriceLastBg, PriceLastText, PriceLastRow;
            public Color LambdaText, DeltaText;
            public Color BidLimitText, AskLimitText, BidLimitTotal, AskLimitTotal;
            public Color BuyMktText, SellMktText;
            public Color ColumnBorder, RowBorder, SellMktColBorder, BuyMktColBorder;
            public Color WorkingBuy, WorkingSell, CancelCross;
            public Color TpBuy, TpSell, TpFlat, TpPosDisplay;
            public Color ExecWin, ExecLoss, ExecBuyBg, ExecSellBg;
            public Color SellMktBg, BuyMktBg;
            public Color ApqText;
        }

        private static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        public static void Apply(ATAF_DOM ind, string themeName)
        {
            ThemeColors t;
            switch (themeName)
            {
                case "Midnight":  t = Midnight; break;
                case "Amber":     t = Amber; break;
                case "Matrix":    t = Matrix; break;
                default:          t = Default; break;
            }
            ind.DomBgColor            = B(t.DomBg);
            ind.ToolbarBgColor        = B(t.ToolbarBg);
            ind.ColumnHeaderBg        = B(t.ColumnHeaderBg);
            ind.ColumnHeaderBorder    = B(t.ColumnHeaderBorder);
            ind.TpBgColor             = B(t.TpBg);
            ind.TpBorderColor         = B(t.TpBorder);
            ind.BidColumnBg           = B(t.BidColumnBg);
            ind.BidColumnBorder       = B(t.BidColumnBorder);
            ind.AskColumnBg           = B(t.AskColumnBg);
            ind.AskColumnBorder       = B(t.AskColumnBorder);
            ind.PriceBgColor          = B(t.PriceBg);
            ind.PriceTextColor        = B(t.PriceText);
            ind.PriceLastBgColor      = B(t.PriceLastBg);
            ind.PriceLastTextColor    = B(t.PriceLastText);
            ind.PriceLastRowColor     = B(t.PriceLastRow);
            ind.LambdaTextColor        = B(t.LambdaText);
            ind.DeltaTextColor         = B(t.DeltaText);
            ind.BidLimitTextColor      = B(t.BidLimitText);
            ind.AskLimitTextColor      = B(t.AskLimitText);
            ind.BidLimitTotalColor     = B(t.BidLimitTotal);
            ind.AskLimitTotalColor     = B(t.AskLimitTotal);
            ind.BuyMktTextColor        = B(t.BuyMktText);
            ind.SellMktTextColor       = B(t.SellMktText);
            ind.ColumnBorderColor      = B(t.ColumnBorder);
            ind.RowBorderColor         = B(t.RowBorder);
            ind.SellMktColumnBorder    = B(t.SellMktColBorder);
            ind.BuyMktColumnBorder     = B(t.BuyMktColBorder);
            ind.WorkingBuyColor        = B(t.WorkingBuy);
            ind.WorkingSellColor       = B(t.WorkingSell);
            ind.CancelCrossColor       = B(t.CancelCross);
            ind.TpBuyColor             = B(t.TpBuy);
            ind.TpSellColor            = B(t.TpSell);
            ind.TpFlatColor            = B(t.TpFlat);
            ind.TpPosDisplayBg         = B(t.TpPosDisplay);
            ind.ExecWinColor           = B(t.ExecWin);
            ind.ExecLossColor          = B(t.ExecLoss);
            ind.ExecOrderBuyBg         = B(t.ExecBuyBg);
            ind.ExecOrderSellBg        = B(t.ExecSellBg);
            ind.SellMktBgColor         = B(t.SellMktBg);
            ind.BuyMktBgColor          = B(t.BuyMktBg);
            ind.ApqTextColor           = B(t.ApqText);
        }

        public static readonly ThemeColors Default = new ThemeColors
        {
            Name = "Default",
            DomBg           = Color.FromRgb(11,26,36),
            ToolbarBg       = Color.FromRgb(17,22,24),
            ColumnHeaderBg  = Color.FromRgb(18,18,18),
            ColumnHeaderBorder = Color.FromRgb(30,30,30),
            TpBg            = Color.FromRgb(17,22,24),
            TpBorder        = Color.FromRgb(40,40,40),
            BidColumnBg     = Color.FromRgb(0,128,181),
            BidColumnBorder = Color.FromRgb(0,96,144),
            AskColumnBg     = Color.FromRgb(205,50,50),
            AskColumnBorder = Color.FromRgb(160,32,32),
            PriceBg         = Color.FromRgb(50,55,59),
            PriceText       = Color.FromRgb(255,255,255),
            PriceLastBg     = Color.FromRgb(255,229,0),
            PriceLastText   = Color.FromRgb(0,0,0),
            PriceLastRow    = Color.FromArgb(90,0,128,255),
            LambdaText      = Color.FromRgb(176,179,184),
            DeltaText       = Color.FromRgb(255,255,255),
            BidLimitText    = Color.FromRgb(0,0,0),
            AskLimitText    = Color.FromRgb(0,0,0),
            BidLimitTotal   = Color.FromRgb(255,255,0),
            AskLimitTotal   = Color.FromRgb(255,255,0),
            BuyMktText      = Color.FromRgb(46,204,113),
            SellMktText     = Color.FromRgb(231,76,60),
            ColumnBorder    = Color.FromRgb(46,49,53),
            RowBorder       = Color.FromRgb(60,60,60),
            SellMktColBorder= Color.FromRgb(30,30,30),
            BuyMktColBorder = Color.FromRgb(30,30,30),
            WorkingBuy      = Color.FromRgb(255,255,0),
            WorkingSell     = Color.FromRgb(255,255,0),
            CancelCross     = Color.FromRgb(0,0,0),
            TpBuy           = Color.FromRgb(0,128,181),
            TpSell          = Color.FromRgb(204,51,51),
            TpFlat          = Color.FromRgb(180,140,0),
            TpPosDisplay    = Color.FromRgb(0,80,150),
            ExecWin         = Color.FromRgb(50,205,50),
            ExecLoss        = Color.FromRgb(255,0,0),
            ExecBuyBg       = Color.FromRgb(0,128,181),
            ExecSellBg      = Color.FromRgb(204,51,51),
            SellMktBg       = Color.FromRgb(40,100,200),
            BuyMktBg        = Color.FromRgb(200,40,40),
            ApqText         = Color.FromRgb(0,217,255)
        };

        public static readonly ThemeColors Midnight = new ThemeColors
        {
            Name = "Midnight",
            DomBg           = Color.FromRgb(8,8,18),
            ToolbarBg       = Color.FromRgb(12,12,22),
            ColumnHeaderBg  = Color.FromRgb(14,14,24),
            ColumnHeaderBorder = Color.FromRgb(25,25,40),
            TpBg            = Color.FromRgb(12,12,22),
            TpBorder        = Color.FromRgb(35,35,55),
            BidColumnBg     = Color.FromRgb(25,50,120),
            BidColumnBorder = Color.FromRgb(20,40,100),
            AskColumnBg     = Color.FromRgb(120,30,50),
            AskColumnBorder = Color.FromRgb(100,25,40),
            PriceBg         = Color.FromRgb(22,22,38),
            PriceText       = Color.FromRgb(200,200,220),
            PriceLastBg     = Color.FromRgb(60,40,120),
            PriceLastText   = Color.FromRgb(220,200,255),
            PriceLastRow    = Color.FromArgb(60,40,30,100),
            LambdaText      = Color.FromRgb(150,150,180),
            DeltaText       = Color.FromRgb(200,200,220),
            BidLimitText    = Color.FromRgb(180,200,255),
            AskLimitText    = Color.FromRgb(255,180,180),
            BidLimitTotal   = Color.FromRgb(200,200,255),
            AskLimitTotal   = Color.FromRgb(255,200,200),
            BuyMktText      = Color.FromRgb(100,180,255),
            SellMktText     = Color.FromRgb(255,120,120),
            ColumnBorder    = Color.FromRgb(35,35,55),
            RowBorder       = Color.FromRgb(30,30,50),
            SellMktColBorder= Color.FromRgb(25,25,40),
            BuyMktColBorder = Color.FromRgb(25,25,40),
            WorkingBuy      = Color.FromRgb(150,150,255),
            WorkingSell     = Color.FromRgb(255,150,150),
            CancelCross     = Color.FromRgb(100,100,120),
            TpBuy           = Color.FromRgb(40,80,180),
            TpSell          = Color.FromRgb(180,40,60),
            TpFlat          = Color.FromRgb(140,120,180),
            TpPosDisplay    = Color.FromRgb(30,40,90),
            ExecWin         = Color.FromRgb(80,180,255),
            ExecLoss        = Color.FromRgb(255,100,100),
            ExecBuyBg       = Color.FromRgb(25,50,120),
            ExecSellBg      = Color.FromRgb(120,30,50),
            SellMktBg       = Color.FromRgb(30,50,100),
            BuyMktBg        = Color.FromRgb(100,30,50),
            ApqText         = Color.FromRgb(100,180,255)
        };

        public static readonly ThemeColors Amber = new ThemeColors
        {
            Name = "Amber",
            DomBg           = Color.FromRgb(20,16,10),
            ToolbarBg       = Color.FromRgb(26,22,14),
            ColumnHeaderBg  = Color.FromRgb(22,18,12),
            ColumnHeaderBorder = Color.FromRgb(40,34,22),
            TpBg            = Color.FromRgb(26,22,14),
            TpBorder        = Color.FromRgb(50,42,28),
            BidColumnBg     = Color.FromRgb(50,80,40),
            BidColumnBorder = Color.FromRgb(40,65,32),
            AskColumnBg     = Color.FromRgb(120,45,25),
            AskColumnBorder = Color.FromRgb(100,35,20),
            PriceBg         = Color.FromRgb(40,35,22),
            PriceText       = Color.FromRgb(220,200,160),
            PriceLastBg     = Color.FromRgb(200,140,20),
            PriceLastText   = Color.FromRgb(20,16,8),
            PriceLastRow    = Color.FromArgb(70,200,140,20),
            LambdaText      = Color.FromRgb(180,170,140),
            DeltaText       = Color.FromRgb(220,200,160),
            BidLimitText    = Color.FromRgb(180,200,140),
            AskLimitText    = Color.FromRgb(220,160,140),
            BidLimitTotal   = Color.FromRgb(220,220,160),
            AskLimitTotal   = Color.FromRgb(220,200,160),
            BuyMktText      = Color.FromRgb(160,220,80),
            SellMktText     = Color.FromRgb(240,140,80),
            ColumnBorder    = Color.FromRgb(50,42,28),
            RowBorder       = Color.FromRgb(40,34,22),
            SellMktColBorder= Color.FromRgb(35,30,20),
            BuyMktColBorder = Color.FromRgb(35,30,20),
            WorkingBuy      = Color.FromRgb(200,220,100),
            WorkingSell     = Color.FromRgb(240,160,80),
            CancelCross     = Color.FromRgb(80,70,50),
            TpBuy           = Color.FromRgb(60,120,40),
            TpSell          = Color.FromRgb(180,60,30),
            TpFlat          = Color.FromRgb(200,160,40),
            TpPosDisplay    = Color.FromRgb(50,60,30),
            ExecWin         = Color.FromRgb(160,220,80),
            ExecLoss        = Color.FromRgb(240,120,60),
            ExecBuyBg       = Color.FromRgb(50,80,40),
            ExecSellBg      = Color.FromRgb(120,45,25),
            SellMktBg       = Color.FromRgb(60,70,40),
            BuyMktBg        = Color.FromRgb(120,50,30),
            ApqText         = Color.FromRgb(200,180,80)
        };

        public static readonly ThemeColors Matrix = new ThemeColors
        {
            Name = "Matrix",
            DomBg           = Color.FromRgb(0,0,0),
            ToolbarBg       = Color.FromRgb(5,12,5),
            ColumnHeaderBg  = Color.FromRgb(8,16,8),
            ColumnHeaderBorder = Color.FromRgb(15,30,15),
            TpBg            = Color.FromRgb(5,12,5),
            TpBorder        = Color.FromRgb(15,35,15),
            BidColumnBg     = Color.FromRgb(0,40,20),
            BidColumnBorder = Color.FromRgb(0,30,15),
            AskColumnBg     = Color.FromRgb(40,0,0),
            AskColumnBorder = Color.FromRgb(30,0,0),
            PriceBg         = Color.FromRgb(10,20,10),
            PriceText       = Color.FromRgb(0,200,0),
            PriceLastBg     = Color.FromRgb(0,60,0),
            PriceLastText   = Color.FromRgb(0,255,0),
            PriceLastRow    = Color.FromArgb(40,0,255,0),
            LambdaText      = Color.FromRgb(0,180,0),
            DeltaText       = Color.FromRgb(0,200,0),
            BidLimitText    = Color.FromRgb(0,220,0),
            AskLimitText    = Color.FromRgb(200,80,80),
            BidLimitTotal   = Color.FromRgb(0,255,0),
            AskLimitTotal   = Color.FromRgb(255,80,80),
            BuyMktText      = Color.FromRgb(0,255,0),
            SellMktText     = Color.FromRgb(255,60,60),
            ColumnBorder    = Color.FromRgb(0,30,0),
            RowBorder       = Color.FromRgb(0,25,0),
            SellMktColBorder= Color.FromRgb(0,20,0),
            BuyMktColBorder = Color.FromRgb(0,20,0),
            WorkingBuy      = Color.FromRgb(0,255,0),
            WorkingSell     = Color.FromRgb(255,80,80),
            CancelCross     = Color.FromRgb(0,80,0),
            TpBuy           = Color.FromRgb(0,100,50),
            TpSell          = Color.FromRgb(100,20,20),
            TpFlat          = Color.FromRgb(80,80,0),
            TpPosDisplay    = Color.FromRgb(0,40,20),
            ExecWin         = Color.FromRgb(0,255,0),
            ExecLoss        = Color.FromRgb(255,0,0),
            ExecBuyBg       = Color.FromRgb(0,40,20),
            ExecSellBg      = Color.FromRgb(40,0,0),
            SellMktBg       = Color.FromRgb(0,20,10),
            BuyMktBg        = Color.FromRgb(30,0,0),
            ApqText         = Color.FromRgb(0,220,0)
        };

        public static string[] ThemeNames = new[] { "Default", "Midnight", "Amber", "Matrix" };
    }

    public class ATAF_DOM : Indicator
    {
        #region Structures
        public class DepthLevel : INotifyPropertyChanged
        {
            private double price;
            private long bidPass;
            private long askPass;
            private long sellMkt;
            private long buyMkt;
            private long deltaStat;
            private long deltaCumul;
            private string bidTotalText;
            public string BidTotalText { get { return bidTotalText; } set { if (bidTotalText != value) { bidTotalText = value; OnPropertyChanged("BidTotalText"); } } }
            private string askTotalText;
            public string AskTotalText { get { return askTotalText; } set { if (askTotalText != value) { askTotalText = value; OnPropertyChanged("AskTotalText"); } } }
            private bool isBestBid;
            private bool isBestAsk;
            private bool isLastPrice;
            private string execText;
            private Brush execColor;
            private Brush execBackground = Brushes.Transparent;
            private string workingBuyText;
            private string workingSellText;
            private string positionText;
            private Brush positionColor;
            private string pnlText;

            public string PositionText { get { return positionText; } set { if (positionText != value) { positionText = value; OnPropertyChanged("PositionText"); OnPropertyChanged(string.Empty); } } }
            public Brush PositionColor { get { return positionColor; } set { if (positionColor != value) { positionColor = value; OnPropertyChanged("PositionColor"); } } }
            public string PnLText { get { return pnlText; } set { if (pnlText != value) { pnlText = value; OnPropertyChanged("PnLText"); } } }

            public double Price { get { return price; } set { if (price != value) { price = value; OnPropertyChanged("Price"); } } }
            public long BidPass { get { return bidPass; } set { if (bidPass != value) { bidPass = value; OnPropertyChanged("BidPass"); } } }
            public long AskPass { get { return askPass; } set { if (askPass != value) { askPass = value; OnPropertyChanged("AskPass"); } } }
            public long SellMkt { get { return sellMkt; } set { if (sellMkt != value) { sellMkt = value; OnPropertyChanged("SellMkt"); } } }
            public long BuyMkt { get { return buyMkt; } set { if (buyMkt != value) { buyMkt = value; OnPropertyChanged("BuyMkt"); } } }
            public long DeltaStat { get { return deltaStat; } set { if (deltaStat != value) { deltaStat = value; OnPropertyChanged("DeltaStat"); } } }
            public long DeltaCumul { get { return deltaCumul; } set { if (deltaCumul != value) { deltaCumul = value; OnPropertyChanged("DeltaCumul"); } } }

            private long volume;
            public long Volume { get { return volume; } set { if (volume != value) { volume = value; OnPropertyChanged("Volume"); } } }

            public bool IsBestBid { get { return isBestBid; } set { if (isBestBid != value) { isBestBid = value; OnPropertyChanged("IsBestBid"); } } }
            public bool IsBestAsk { get { return isBestAsk; } set { if (isBestAsk != value) { isBestAsk = value; OnPropertyChanged("IsBestAsk"); } } }
            public bool IsLastPrice { get { return isLastPrice; } set { if (isLastPrice != value) { isLastPrice = value; OnPropertyChanged("IsLastPrice"); } } }

            public string ExecText { get { return execText; } set { if (execText != value) { execText = value; OnPropertyChanged("ExecText"); } } }
            public Brush ExecColor { get { return execColor; } set { if (execColor != value) { execColor = value; OnPropertyChanged("ExecColor"); } } }
            public Brush ExecBackground { get { return execBackground; } set { if (execBackground != value) { execBackground = value; OnPropertyChanged("ExecBackground"); } } }

            public string WorkingBuyText { get { return workingBuyText; } set { if (workingBuyText != value) { workingBuyText = value; OnPropertyChanged("WorkingBuyText"); } } }
            public string WorkingSellText { get { return workingSellText; } set { if (workingSellText != value) { workingSellText = value; OnPropertyChanged("WorkingSellText"); } } }

            private bool hasWorkingOrder;
            public bool HasWorkingOrder { get { return hasWorkingOrder; } set { if (hasWorkingOrder != value) { hasWorkingOrder = value; OnPropertyChanged("HasWorkingOrder"); } } }

            private bool hasExecText;
            public bool HasExecText { get { return hasExecText; } set { if (hasExecText != value) { hasExecText = value; OnPropertyChanged("HasExecText"); } } }

            private bool isHovered;
            public bool IsHovered { get { return isHovered; } set { if (isHovered != value) { isHovered = value; OnPropertyChanged("IsHovered"); } } }

            private double deltaProfileRatio;
            public double DeltaProfileRatio { get { return deltaProfileRatio; } set { if (deltaProfileRatio != value) { deltaProfileRatio = value; OnPropertyChanged("DeltaProfileRatio"); } } }

            private double deltaStatProfileRatio;
            public double DeltaStatProfileRatio { get { return deltaStatProfileRatio; } set { if (deltaStatProfileRatio != value) { deltaStatProfileRatio = value; OnPropertyChanged("DeltaStatProfileRatio"); } } }

            private double volumeProfileRatio;
            public double VolumeProfileRatio { get { return volumeProfileRatio; } set { if (volumeProfileRatio != value) { volumeProfileRatio = value; OnPropertyChanged("VolumeProfileRatio"); } } }

            private long apqValue;
            public long ApqValue { get { return apqValue; } set { if (apqValue != value) { apqValue = value; OnPropertyChanged("ApqValue"); } } }

            private bool hasApq;
            public bool HasApq { get { return hasApq; } set { if (hasApq != value) { hasApq = value; OnPropertyChanged("HasApq"); } } }

            private double apqBarRatio;
            public double ApqBarRatio { get { return apqBarRatio; } set { if (Math.Abs(apqBarRatio - value) > 0.001) { apqBarRatio = value; OnPropertyChanged("ApqBarRatio"); } } }

            private double lambdaDeltaRatio;
            public double LambdaDeltaRatio { get { return lambdaDeltaRatio; } set { if (Math.Abs(lambdaDeltaRatio - value) > 0.001) { lambdaDeltaRatio = value; OnPropertyChanged("LambdaDeltaRatio"); } } }

            private long lambdaNet;
            public long LambdaNet { get { return lambdaNet; } set { if (lambdaNet != value) { lambdaNet = value; OnPropertyChanged("LambdaNet"); } } }

            public event PropertyChangedEventHandler PropertyChanged;
            protected void OnPropertyChanged(string name) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
        }
        #endregion

        #region Variables
        private ATAF_DOMWindow dashboardWindow;
        private DispatcherTimer uiTimer;
        private string _themeName = "Default";

        // Persistance position et taille de la fenêtre DOM
        private static readonly string DOMWindowPosFile = System.IO.Path.Combine(
            NinjaTrader.Core.Globals.UserDataDir, "templates", "ATAF_DOM_WindowPos.cfg");

        private Dictionary<double, long> aggBuy    = new Dictionary<double, long>();
        private Dictionary<double, long> aggSell   = new Dictionary<double, long>();
        // [BUG-5] Reuse these dictionaries — no new allocation every bar
        private Dictionary<double, long> barStartAggBuy  = new Dictionary<double, long>();
        private Dictionary<double, long> barStartAggSell = new Dictionary<double, long>();

        private Dictionary<double, long> bidDepth = new Dictionary<double, long>();
        private Dictionary<double, long> askDepth = new Dictionary<double, long>();

        private Dictionary<double, long> clearedBuy       = new Dictionary<double, long>();
        private Dictionary<double, long> clearedSell      = new Dictionary<double, long>();
        private Dictionary<double, long> lambdaClearedBuy  = new Dictionary<double, long>();
        private Dictionary<double, long> lambdaClearedSell = new Dictionary<double, long>();
        private Dictionary<double, long> deltaClearedBuy   = new Dictionary<double, long>();
        private Dictionary<double, long> deltaClearedSell  = new Dictionary<double, long>();

        private long   totalDeltaCumul   = 0;
        private double bestBid           = 0;
        private double bestAsk           = 0;
        private double lastPrice         = 0;
        // [BUG-8] Thread-safe cache of Close[0] — set only on the script thread
        private double _lastKnownClose   = 0;
        private readonly object dataLock = new object();
        private NinjaTrader.Cbi.Account myAccount;

        private double currentCenterPrice  = 0;
        private int    ticksSinceLastCenter = 0;
        private bool   suspendAutoCentre   = false;

        // Cached account / order data (avoids lock(Account.All) every cycle)
        private int    _cachedPosAmt       = 0;
        private double _cachedPosAvgPrice  = 0;
        private double _cachedRealizedPnL  = 0;
        private NinjaTrader.Cbi.Order[] _cachedWorkingOrders = Array.Empty<NinjaTrader.Cbi.Order>();
        private bool _cacheDirty           = true;
        private int  _cacheRefreshCounter  = 0;

        // Reusable level list (avoids per-cycle List + object allocations)
        private List<DepthLevel> _cachedLevels = new List<DepthLevel>();

        // [BUG-7] Guard against concurrent / reentrant UpdateUIData calls
        private bool _updateInProgress = false;

        // [BUG-4] Frozen brushes — created once, GC-free
        private static Brush MakeFrozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static readonly Brush _brushPosLong       = MakeFrozen(Color.FromRgb(0,   148, 255));
        private static readonly Brush _brushPosShort      = MakeFrozen(Color.FromRgb(255,  60,   0));
        private static readonly Brush _brushOrderBuyBg    = MakeFrozen(Color.FromRgb(0,   128, 181));
        private static readonly Brush _brushOrderSellBg   = MakeFrozen(Color.FromRgb(204,  51,  51));
        private static readonly Brush _brushProfitBlue    = MakeFrozen(Color.FromRgb(0,   182, 255));
        private static readonly Brush _brushLossRed       = MakeFrozen(Color.FromRgb(231,  76,  60));

        // [BUG-6] Single FontFamily instance
        internal static readonly FontFamily ConsolasFont = new FontFamily("Consolas");

        // APQ tracking
        private Dictionary<double, long>                           _apqDisplayValues = new Dictionary<double, long>();
        private Dictionary<double, Dictionary<Cbi.Order, long>>    _priceToOrderApq  = new Dictionary<double, Dictionary<Cbi.Order, long>>();
        private bool                                               _apqJustConnected = false;

        // S2P / L2P
        private bool                                               _s2pActive = false;
        private bool                                               _l2pActive = false;

        // APQ reset timer (recyclé, pas de new Timer à chaque tick)
        private Timer                                              _apqResetTimer;
        private double                                             _apqPendingResetPrice = double.MinValue;
        private double                                             _apqPreviousBid      = double.MinValue;
        private double                                             _apqPreviousAsk      = double.MinValue;

        // APQ frozen brushes
        private static readonly Brush _brushApqBarBg      = MakeFrozen(Color.FromArgb(25,  0,   217, 255));
        private static readonly Brush _brushApqBarFg      = MakeFrozen(Color.FromArgb(120, 0,   217, 255));
        private static readonly Brush _brushApqTextDefault = MakeFrozen(Color.FromRgb(0,    217, 255));
        private static readonly Brush _brushApqTextClose   = MakeFrozen(Color.FromRgb(46,   204, 113));
        private static readonly Brush _brushApqTextFar     = MakeFrozen(Color.FromRgb(255,  165, 0));
        #endregion

        private bool isAuthorized = false;

        private bool CheckLicense()
        {
            string msg;
            string mid;
            return DOMLicenseManager.IsLicenseValid(out mid, out msg);
        }

        private string GetMachineId()
        {
            return DOMLicenseManager.GetMachineId();
        }

        // ── Handler Closed nommé (permet détachement propre) ─────────────────
        private void OnDashboardWindowClosed(object sender, EventArgs e)
        {
            ATAF_DOMWindow win = sender as ATAF_DOMWindow;
            if (win != null) SaveDOMWindowBounds(win);
            dashboardWindow = null;
        }

        // ── Persistence position ET taille — ATAF DOM ─────────────────────────
        // Format : Left,Top,Width,Height (InvariantCulture)
        private void SaveDOMWindowBounds(Window win)
        {
            try
            {
                string content = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3}",
                    win.Left, win.Top, win.Width, win.Height);
                System.IO.File.WriteAllText(DOMWindowPosFile, content);
            }
            catch { /* Silencieux — non bloquant */ }
        }

        // Retourne true si la restauration a réussi, false pour utiliser les défauts
        private bool RestoreDOMWindowBounds(Window win)
        {
            try
            {
                if (!System.IO.File.Exists(DOMWindowPosFile)) return false;
                string[] parts = System.IO.File.ReadAllText(DOMWindowPosFile)
                    .Split(new[] { ',' }, StringSplitOptions.None);
                if (parts.Length < 2) return false;

                double left   = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
                double top    = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                double width  = parts.Length >= 3
                    ? double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)
                    : LargeurDashboard;
                double height = parts.Length >= 4
                    ? double.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture)
                    : HauteurDashboard;

                double screenW = System.Windows.SystemParameters.VirtualScreenWidth;
                double screenH = System.Windows.SystemParameters.VirtualScreenHeight;

                if (left >= 0 && top >= 0 && left < screenW - 50 && top < screenH - 50)
                {
                    win.Left = left;
                    win.Top  = top;
                }
                if (width  >= 200 && width  <= 3000) win.Width  = width;
                if (height >= 300 && height <= 3000) win.Height = height;
                return true;
            }
            catch { return false; }
        }

        public override string DisplayName { get { return "ATAF_DOM"; } }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description                 = @"ATAF DOM V1.1 — Carnet d'Ordres Professionnel NT8.";
                Name                        = "ATAF_DOM";
                Calculate                   = Calculate.OnEachTick;
                IsOverlay                   = true;
                isAuthorized                = false;

                NiveauxDOM                  = 25;
                LimitDisplayDepth           = 30;
                TauxRafraichissementMs      = 100;
                LargeurDashboard            = 400;
                HauteurDashboard            = 850;
                DashboardAlwaysOnTop        = true;

                AccountName                 = "Sim101";
                ShowPnLInDollars            = true;
                IncludeClosedPnL            = false;
                OrderQuantity               = 1;
                ShowLambdaProfile           = true;
                ShowDeltaProfile            = true;
                ShowLambdaDeltaRatio        = true;
                TickCompression             = CompressionValue.One;
                AutoCentre                  = true;
                AutoCentreThreshold         = 90;
                SavedColumnWidths           = "";
                _themeName                  = "Default";
                DomTheme.Apply(this, "Default");

                LambdaBuyColor          = new SolidColorBrush(Color.FromRgb(46, 204, 113));
                LambdaSellColor         = new SolidColorBrush(Color.FromRgb(231, 76, 60));
                LambdaTextSize          = 10;
                LambdaTextBold          = true;
                DeltaBuyColor           = new SolidColorBrush(Color.FromRgb(0, 204, 0));
                DeltaSellColor          = new SolidColorBrush(Color.FromRgb(204, 0, 0));
                DeltaTextSize           = 10;
                DeltaTextBold           = true;
                ExecTextSize            = 11;
                ExecTextBold            = true;
                BidLimitTextSize        = 10;
                BidLimitTextBold        = false;
                BidLimitLargeAmount     = 50;
                BidLimitLargeAmountShow = false;
                BidLimitLargeAmountColor= Brushes.Yellow;
                SellMktTextSize         = 10;
                SellMktTextBold         = true;
                PriceTextSize           = 10;
                PriceTextBold           = true;
                BuyMktTextSize          = 10;
                BuyMktTextBold          = true;
                AskLimitTextSize        = 10;
                AskLimitTextBold        = false;
                AskLimitLargeAmount     = 50;
                AskLimitLargeAmountShow = false;
                AskLimitLargeAmountColor= Brushes.Yellow;
                ShowApqColumn              = true;
                ApqTextSize                = 10;
                ApqTextBold                = true;
                ApqShowBar                 = true;
                ApqShowTextOnHover         = false;
                ApqResetOnBidAskChange     = false;
                ApqResetToleranceMs        = 2500;
                TifSelection               = TifMode.Day;
                SelectedOrderType          = OrderTypeMode.Auto;
                S2PActive                  = false;
                L2PActive                  = false;

                SellMktBgOpacity      = 0.4;
                BuyMktBgOpacity       = 0.4;
                VolumeBarOpacity     = 0.2;
                StatBarOpacity       = 0.4;
                LdRatioBarOpacity    = 0.5;

                TradeWindowWidth     = 370;
                TradeWindowHeight    = 220;
            }
            else if (State == State.Configure)
            {
                DomTheme.Apply(this, _themeName);
                isAuthorized = CheckLicense();
                Print("ATAF DOM: Licence " + (isAuthorized ? "VALIDÉE" : "ABSENTE/INVALIDE") + " | Thème: " + _themeName);

                if (!isAuthorized)
                {
                    Print("-----------------------------------------------------------");
                    Print("ATAF DOM: LICENCE NON TROUVÉE OU INVALIDE");
                    Print("ID Machine à nous envoyer : " + GetMachineId());
                    Print("Placez le fichier ATAF_License.lic dans Documents/NinjaTrader 8/templates/");
                    Print("-----------------------------------------------------------");
                }
            }
            else if (State == State.DataLoaded)
            {
                lock (NinjaTrader.Cbi.Account.All)
                {
                    myAccount = NinjaTrader.Cbi.Account.All.FirstOrDefault(a => a.Name == AccountName);
                    if (myAccount != null)
                    {
                        myAccount.OrderUpdate   += OnOrderUpdate;
                        myAccount.PositionUpdate += OnPositionUpdate;
                    }
                }
                _apqJustConnected = true;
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

                ChartControl.Dispatcher.InvokeAsync(() =>
                {
                    // Si une fenêtre existait déjà (refresh / réapplication paramètres)
                    // sauvegarder position+taille AVANT de la fermer
                    if (dashboardWindow != null && dashboardWindow.IsLoaded)
                    {
                        SaveDOMWindowBounds(dashboardWindow);
                        dashboardWindow.Closed -= OnDashboardWindowClosed;
                        dashboardWindow.Close();
                        dashboardWindow = null;
                    }

                    dashboardWindow = new ATAF_DOMWindow(this);
                    if (DashboardAlwaysOnTop) dashboardWindow.Topmost = true;

                    // Restaurer position+taille, sinon utiliser les paramètres
                    if (!RestoreDOMWindowBounds(dashboardWindow))
                    {
                        dashboardWindow.Width  = LargeurDashboard;
                        dashboardWindow.Height = HauteurDashboard;
                    }

                    dashboardWindow.Closed += OnDashboardWindowClosed;
                    dashboardWindow.Show();

                    uiTimer = new DispatcherTimer(DispatcherPriority.Background)
                    { Interval = TimeSpan.FromMilliseconds(TauxRafraichissementMs) };
                    uiTimer.Tick += (s, e) => UpdateUIData();
                    uiTimer.Start();
                });
            }
            else if (State == State.Terminated)
            {
                if (uiTimer != null) uiTimer.Stop();

                // Null check sécurisé : évite la race condition entre test et Close()
                ATAF_DOMWindow win = dashboardWindow;
                dashboardWindow = null;
                if (win != null)
                    win.Dispatcher.InvokeAsync(() =>
                    {
                        if (win.IsLoaded)
                        {
                            SaveDOMWindowBounds(win);
                            win.Closed -= OnDashboardWindowClosed;
                            win.Close();
                        }
                    });

                if (myAccount != null)
                {
                    myAccount.OrderUpdate   -= OnOrderUpdate;
                    myAccount.PositionUpdate -= OnPositionUpdate;
                    myAccount = null;
                }

                _apqResetTimer?.Dispose();
                _apqResetTimer = null;
            }
        }

        // ── Public actions called from UI buttons ─────────────────────────────
        public void ResetCumuls()
        {
            lock (dataLock)
            {
                aggBuy.Clear(); aggSell.Clear();
                clearedBuy.Clear(); clearedSell.Clear();
                lambdaClearedBuy.Clear(); lambdaClearedSell.Clear();
                deltaClearedBuy.Clear(); deltaClearedSell.Clear();
                totalDeltaCumul = 0;
                _apqDisplayValues.Clear();
                _priceToOrderApq.Clear();
            }
        }

        public void RecenterDOM()
        {
            lock (dataLock)
            {
                currentCenterPrice  = lastPrice > 0 ? lastPrice : _lastKnownClose;
                ticksSinceLastCenter = 0;
                suspendAutoCentre   = false;
            }
        }

        public void ClearTradesAboveAsk()
        {
            lock (dataLock)
            {
                if (bestAsk == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k > bestAsk).ToList())  clearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k > bestAsk).ToList()) clearedSell[k] = aggSell[k];
            }
        }

        public void ClearTradesBelowBid()
        {
            lock (dataLock)
            {
                if (bestBid == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k < bestBid).ToList())  clearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k < bestBid).ToList()) clearedSell[k] = aggSell[k];
            }
        }

        public void ClearLambdaProfileAboveAsk()
        {
            lock (dataLock)
            {
                if (bestAsk == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k > bestAsk).ToList())  lambdaClearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k > bestAsk).ToList()) lambdaClearedSell[k] = aggSell[k];
            }
        }

        public void ClearDeltaProfileBelowBid()
        {
            lock (dataLock)
            {
                if (bestBid == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k < bestBid).ToList())  deltaClearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k < bestBid).ToList()) deltaClearedSell[k] = aggSell[k];
            }
        }

        public void ClearTakersAboveAsk()
        {
            lock (dataLock)
            {
                if (bestAsk == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k > bestAsk).ToList())  deltaClearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k > bestAsk).ToList()) deltaClearedSell[k] = aggSell[k];
            }
        }

        public void ClearTakersBelowBid()
        {
            lock (dataLock)
            {
                if (bestBid == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k < bestBid).ToList())  deltaClearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k < bestBid).ToList()) deltaClearedSell[k] = aggSell[k];
            }
        }

        public void ClearMakersAboveAsk()
        {
            lock (dataLock)
            {
                if (bestAsk == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k > bestAsk).ToList())  lambdaClearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k > bestAsk).ToList()) lambdaClearedSell[k] = aggSell[k];
            }
        }

        public void ClearMakersBelowBid()
        {
            lock (dataLock)
            {
                if (bestBid == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k < bestBid).ToList())  lambdaClearedBuy[k]  = aggBuy[k];
                foreach (var k in aggSell.Keys.Where(k => k < bestBid).ToList()) lambdaClearedSell[k] = aggSell[k];
            }
        }

        public void ClearRAboveAsk()
        {
            lock (dataLock)
            {
                if (bestAsk == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k > bestAsk).ToList())
                {
                    lambdaClearedBuy[k]  = aggBuy[k];
                    deltaClearedBuy[k]   = aggBuy[k];
                }
                foreach (var k in aggSell.Keys.Where(k => k > bestAsk).ToList())
                {
                    lambdaClearedSell[k] = aggSell[k];
                    deltaClearedSell[k]  = aggSell[k];
                }
            }
        }

        public void ClearRBelowBid()
        {
            lock (dataLock)
            {
                if (bestBid == 0) return;
                foreach (var k in aggBuy.Keys.Where(k => k < bestBid).ToList())
                {
                    lambdaClearedBuy[k]  = aggBuy[k];
                    deltaClearedBuy[k]   = aggBuy[k];
                }
                foreach (var k in aggSell.Keys.Where(k => k < bestBid).ToList())
                {
                    lambdaClearedSell[k] = aggSell[k];
                    deltaClearedSell[k]  = aggSell[k];
                }
            }
        }

        public void ClearCurrentTrades()
        {
            lock (dataLock)
            {
                foreach (var kvp in aggBuy)  clearedBuy[kvp.Key]  = kvp.Value;
                foreach (var kvp in aggSell) clearedSell[kvp.Key] = kvp.Value;
            }
        }

        public void ClearAllTradesAndVolume()
        {
            lock (dataLock)
            {
                foreach (var kvp in aggBuy)  { clearedBuy[kvp.Key]  = kvp.Value; lambdaClearedBuy[kvp.Key]  = kvp.Value; deltaClearedBuy[kvp.Key]  = kvp.Value; }
                foreach (var kvp in aggSell) { clearedSell[kvp.Key] = kvp.Value; lambdaClearedSell[kvp.Key] = kvp.Value; deltaClearedSell[kvp.Key] = kvp.Value; }
                totalDeltaCumul = 0;
            }
        }

        // ── Order methods — [BUG-9] lock Account.All before enumerating ───────
        private NinjaTrader.Cbi.Account GetAccount()
        {
            lock (NinjaTrader.Cbi.Account.All)
                return NinjaTrader.Cbi.Account.All.FirstOrDefault(a => a.Name == AccountName);
        }

        public void PlaceSmartOrder(double price, NinjaTrader.Cbi.OrderAction action)
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;

            int qty = Math.Max(1, OrderQuantity);
            var tif = TifSelection == TifMode.Day ? TimeInForce.Day : TimeInForce.Gtc;

            OrderType orderType;
            double lmt = 0, stp = 0;

            switch (SelectedOrderType)
            {
                case OrderTypeMode.Limit:
                    orderType = OrderType.Limit; lmt = price; break;
                case OrderTypeMode.StopMarket:
                    orderType = OrderType.StopMarket; stp = price; break;
                case OrderTypeMode.StopLimit:
                    orderType = OrderType.StopLimit; lmt = price; stp = price; break;
                default:
                    if (action == OrderAction.Buy && lastPrice > 0 && price > lastPrice)
                        { orderType = OrderType.StopMarket; stp = price; }
                    else if (action == OrderAction.Sell && lastPrice > 0 && price < lastPrice)
                        { orderType = OrderType.StopMarket; stp = price; }
                    else
                        { orderType = OrderType.Limit; lmt = price; }
                    break;
            }

            var order = account.CreateOrder(Instrument, action, orderType,
                tif, qty, lmt, stp, string.Empty, "ATAF_DOM", null);
            account.Submit(new[] { order });
        }

        public void PlaceMarketOrder(NinjaTrader.Cbi.OrderAction action)
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;
            int qty = Math.Max(1, OrderQuantity);
            var tif = TifSelection == TifMode.Day ? TimeInForce.Day : TimeInForce.Gtc;
            var order = account.CreateOrder(Instrument, action, NinjaTrader.Cbi.OrderType.Market,
                tif, qty, 0, 0, string.Empty, "ATAF_DOM", null);
            account.Submit(new[] { order });
        }

        public void MoveStopLoss(double newPrice)
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;
            var tif = TifSelection == TifMode.Day ? TimeInForce.Day : TimeInForce.Gtc;
            var stopOrders = account.Orders.Where(o =>
                o.Instrument == Instrument &&
                IsWorkingState(o.OrderState) &&
                (o.OrderType == NinjaTrader.Cbi.OrderType.StopMarket ||
                 o.OrderType == NinjaTrader.Cbi.OrderType.StopLimit)).ToList();
            if (stopOrders.Count > 0)
            {
                foreach (var o in stopOrders)
                {
                    int remainQty = o.Quantity - o.Filled;
                    if (remainQty <= 0) continue;
                    var newO = account.CreateOrder(Instrument, o.OrderAction,
                        o.OrderType, tif, remainQty,
                        o.OrderType == OrderType.StopLimit ? o.LimitPrice : 0,
                        newPrice, "", "ATAF_DOM", null);
                    account.Cancel(new[] { o });
                    account.Submit(new[] { newO });
                }
            }
        }

        public void MoveTarget(double newPrice)
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;
            var targetOrders = account.Orders.Where(o =>
                o.Instrument == Instrument &&
                IsWorkingState(o.OrderState) &&
                (o.OrderType == NinjaTrader.Cbi.OrderType.Limit ||
                 o.OrderType == NinjaTrader.Cbi.OrderType.StopLimit)).ToList();
            if (targetOrders.Count > 0)
            {
                foreach (var o in targetOrders) o.LimitPrice = newPrice;
                account.Change(targetOrders);
            }
        }

        public void CancelAll()
        {
            var account = GetAccount(); // GetAccount() fait déjà lock(Account.All)
            if (account == null || Instrument == null) return;
            // account.Orders est thread-safe pour la lecture — pas besoin de re-lock Account.All
            var working = account.Orders.Where(o => o.Instrument == Instrument && IsWorkingState(o.OrderState)).ToList();
            if (working.Count > 0) account.Cancel(working);
        }

        public void CancelOrdersAtPrice(double price)
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;
            lock (NinjaTrader.Cbi.Account.All)
            {
                var working = account.Orders.Where(o =>
                    o.Instrument == Instrument && IsWorkingState(o.OrderState) &&
                    ((o.OrderType == NinjaTrader.Cbi.OrderType.Limit &&
                      Math.Abs(o.LimitPrice - price) < 0.000001) ||
                     ((o.OrderType == NinjaTrader.Cbi.OrderType.StopMarket ||
                       o.OrderType == NinjaTrader.Cbi.OrderType.StopLimit) &&
                      Math.Abs(o.StopPrice - price) < 0.000001))).ToList();
                if (working.Count > 0) account.Cancel(working);
            }
        }

        public void Flatten()
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;
            account.Flatten(new[] { Instrument });
        }

        internal double GetBestBid() { lock (dataLock) return bestBid; }
        internal double GetBestAsk() { lock (dataLock) return bestAsk; }

        public void PlaceOCO(double targetPrice, double stopPrice)
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;

            int qty = Math.Max(1, OrderQuantity);
            var tif = TifSelection == TifMode.Day ? TimeInForce.Day : TimeInForce.Gtc;
            var action = _cachedPosAmt > 0 ? OrderAction.Sell :
                         _cachedPosAmt < 0 ? OrderAction.Buy : OrderAction.Buy;

            lock (NinjaTrader.Cbi.Account.All)
            {
                var targetOrder = account.CreateOrder(Instrument, action, OrderType.Limit,
                    tif, qty, targetPrice, 0, "", "ATAF_DOM_OCO", null);
                var stopOrder = account.CreateOrder(Instrument, action, OrderType.StopMarket,
                    tif, qty, 0, stopPrice, "", "ATAF_DOM_OCO", null);
                account.Submit(new[] { targetOrder, stopOrder });
            }
        }

        public void CancelOCO()
        {
            var account = GetAccount();
            if (account == null || Instrument == null) return;
            lock (NinjaTrader.Cbi.Account.All)
            {
                var ocoOrders = account.Orders.Where(o =>
                    o.Instrument == Instrument &&
                    IsWorkingState(o.OrderState) &&
                    o.Name == "ATAF_DOM_OCO").ToList();
                if (ocoOrders.Count > 0) account.Cancel(ocoOrders);
            }
        }

        private static bool IsWorkingState(NinjaTrader.Cbi.OrderState s) =>
            s == NinjaTrader.Cbi.OrderState.Accepted  ||
            s == NinjaTrader.Cbi.OrderState.Working    ||
            s == NinjaTrader.Cbi.OrderState.Submitted  ||
            s == NinjaTrader.Cbi.OrderState.PartFilled;

        // ── Event handlers ────────────────────────────────────────────────────
        private void OnPositionUpdate(object sender, PositionEventArgs e)
        {
            if (e.Position.Instrument == Instrument && e.Position.Account.Name == AccountName)
            {
                _cacheDirty = true;
                ChartControl?.Dispatcher.InvokeAsync(UpdateUIData);
            }
        }

        private void OnOrderUpdate(object sender, OrderEventArgs e)
        {
            if (e.Order.Instrument == Instrument && e.Order.Account.Name == AccountName)
            {
                _cacheDirty = true;
                GetInitialOrderApq(e.Order, e.OrderState, e.LimitPrice);
                ChartControl?.Dispatcher.InvokeAsync(UpdateUIData);
            }
        }

        protected override void OnBarUpdate()
        {
            // [BUG-8] Cache Close[0] on the script thread (safe)
            _lastKnownClose = Close[0];

            if (IsFirstTickOfBar)
            {
                lock (dataLock)
                {
                    // [BUG-5] Reuse dictionaries — no heap allocation
                    barStartAggBuy.Clear();
                    foreach (var kvp in aggBuy)  barStartAggBuy[kvp.Key]  = kvp.Value;
                    barStartAggSell.Clear();
                    foreach (var kvp in aggSell) barStartAggSell[kvp.Key] = kvp.Value;
                    totalDeltaCumul = 0;
                }
            }
        }

        protected override void OnMarketDepth(MarketDepthEventArgs e)
        {
            if (!isAuthorized) return;
            lock (dataLock)
            {
                bool isBid = e.MarketDataType == MarketDataType.Bid;
                var target = isBid ? bidDepth : askDepth;
                if (e.Operation == Operation.Remove) target.Remove(e.Price);
                else target[e.Price] = e.Volume;

                if (isBid)
                {
                    if (bidDepth.Count == 0)
                        bestBid = 0;
                    else if (e.Operation == Operation.Remove)
                    {
                        if (e.Price == bestBid)
                            bestBid = bidDepth.Keys.Max();
                    }
                    else if (e.Price > bestBid)
                        bestBid = e.Price;
                }
                else
                {
                    if (askDepth.Count == 0)
                        bestAsk = 0;
                    else if (e.Operation == Operation.Remove)
                    {
                        if (e.Price == bestAsk)
                            bestAsk = askDepth.Keys.Min();
                    }
                    else if (bestAsk == 0 || e.Price < bestAsk)
                        bestAsk = e.Price;
                }

                // APQ Reset on BidAskChange
                if (ApqResetOnBidAskChange)
                {
                    if (e.MarketDataType == MarketDataType.Ask && e.Price != _apqPreviousAsk)
                    {
                        if (_apqPreviousAsk > double.MinValue)
                            ScheduleApqReset(_apqPreviousAsk);
                        _apqPreviousAsk = e.Price;
                    }
                    else if (e.MarketDataType == MarketDataType.Bid && e.Price != _apqPreviousBid)
                    {
                        if (_apqPreviousBid > double.MinValue)
                            ScheduleApqReset(_apqPreviousBid);
                        _apqPreviousBid = e.Price;
                    }
                }
            }
        }

        protected override void OnMarketData(MarketDataEventArgs e)
        {
            if (!isAuthorized) return;
            if (e.MarketDataType != MarketDataType.Last) return;
            lock (dataLock)
            {
                lastPrice = e.Price;
                if (e.Price >= bestAsk && bestAsk != 0)
                {
                    if (!aggBuy.ContainsKey(e.Price)) aggBuy[e.Price] = 0;
                    aggBuy[e.Price] += e.Volume;
                    totalDeltaCumul  += e.Volume;
                }
                else if (e.Price <= bestBid && bestBid != 0)
                {
                    if (!aggSell.ContainsKey(e.Price)) aggSell[e.Price] = 0;
                    aggSell[e.Price] += e.Volume;
                    totalDeltaCumul  -= e.Volume;
                }

                UpdateApqFromTrade(e.Price, e.Volume);
            }

            if (_s2pActive && lastPrice > 0) MoveStopLoss(lastPrice);
            if (_l2pActive && lastPrice > 0) MoveTarget(lastPrice);
        }

        // ── Main UI refresh ───────────────────────────────────────────────────
        private void UpdateUIData()
        {
            // [BUG-7] Prevent reentrant / concurrent calls queued on Dispatcher
            if (_updateInProgress) return;
            _updateInProgress = true;
            try { UpdateUIDataCore(); }
            finally { _updateInProgress = false; }
        }

        private void UpdateUIDataCore()
        {
            long   lambdaVal               = 0;
            string instrument              = Instrument != null ? Instrument.FullName : "";
            bool   hasWindow               = dashboardWindow != null;
            long   snapshotTotalDeltaCumul = 0;

            // ═══ PHASE 1 : Fast snapshot under lock ═══════════════════════════
            if (hasWindow)
            {
                lock (dataLock)
                {
                    int    comp             = (int)TickCompression;
                    double compressedTick   = TickSize * comp;
                    double initPrice        = lastPrice > 0 ? lastPrice : _lastKnownClose;

                    if (currentCenterPrice == 0) currentCenterPrice = initPrice;
                    if (AutoCentre && lastPrice > 0 && !suspendAutoCentre)
                    {
                        double diffTicks = Math.Abs(lastPrice - currentCenterPrice) / TickSize;
                        if (diffTicks >= AutoCentreThreshold)
                        {
                            currentCenterPrice   = lastPrice;
                            ticksSinceLastCenter = 0;
                        }
                    }

                    // Compute lambda (DOM imbalance vs tape)
                    long immediateBidPass = 0, immediateAskPass = 0;
                    foreach (var x in bidDepth)
                    {
                        if (bestBid > 0 && (bestBid - x.Key) / TickSize >= NiveauxDOM * comp) continue;
                        immediateBidPass += x.Value;
                    }
                    foreach (var x in askDepth)
                    {
                        if (bestAsk > 0 && (x.Key - bestAsk) / TickSize >= NiveauxDOM * comp) break;
                        immediateAskPass += x.Value;
                    }
                    lambdaVal              = (immediateBidPass - immediateAskPass) - totalDeltaCumul;
                    snapshotTotalDeltaCumul = totalDeltaCumul;

                    if (hasWindow)
                    {
                        long anchorTicks = (long)Math.Round(currentCenterPrice / TickSize);
                        long gridTicks   = (long)Math.Floor((double)anchorTicks / comp) * comp;
                        double gridCenter = Instrument.MasterInstrument.RoundToTickSize(gridTicks * TickSize);

                        long maxDeltaAbs = 0, maxDeltaStatAbs = 0, maxVolume = 0; double maxLambdaDeltaRatio = 0;
                        int levelIdx = 0;

                        for (int i = NiveauxDOM; i >= -NiveauxDOM; i--, levelIdx++)
                        {
                            double p = Instrument.MasterInstrument.RoundToTickSize(gridCenter + (i * compressedTick));

                            long bPass = 0, aPass = 0, bMkt = 0, sMkt = 0;
                            long cBuy = 0, cSell = 0, cLBuy = 0, cLSell = 0, cDBuy = 0, cDSell = 0;
                            long startBMkt = 0, startSMkt = 0;
                            bool isBstBid = false, isBstAsk = false, isLstPrc = false;
                            long val;

                            for (int k = 0; k < comp; k++)
                            {
                                double subP = Instrument.MasterInstrument.RoundToTickSize(p + (k * TickSize));

                                if (bidDepth.TryGetValue(subP, out val) &&
                                    (bestBid == 0 || Math.Round((bestBid - subP) / TickSize) < LimitDisplayDepth))
                                    bPass += val;
                                if (askDepth.TryGetValue(subP, out val) &&
                                    (bestAsk == 0 || Math.Round((subP - bestAsk) / TickSize) < LimitDisplayDepth))
                                    aPass += val;

                                if (aggBuy.TryGetValue(subP,          out val)) bMkt   += val;
                                if (aggSell.TryGetValue(subP,         out val)) sMkt   += val;
                                if (clearedBuy.TryGetValue(subP,      out val)) cBuy   += val;
                                if (clearedSell.TryGetValue(subP,     out val)) cSell  += val;
                                if (lambdaClearedBuy.TryGetValue(subP, out val)) cLBuy += val;
                                if (lambdaClearedSell.TryGetValue(subP,out val)) cLSell+= val;
                                if (deltaClearedBuy.TryGetValue(subP,  out val)) cDBuy += val;
                                if (deltaClearedSell.TryGetValue(subP, out val)) cDSell+= val;
                                if (barStartAggBuy.TryGetValue(subP,   out val)) startBMkt += val;
                                if (barStartAggSell.TryGetValue(subP,  out val)) startSMkt += val;

                                if (Math.Abs(subP - bestBid)   < 0.000001) isBstBid = true;
                                if (Math.Abs(subP - bestAsk)   < 0.000001) isBstAsk = true;
                                if (Math.Abs(subP - lastPrice) < 0.000001) isLstPrc = true;
                            }

                            long dispBuy  = bMkt - cBuy;
                            long dispSell = sMkt - cSell;
                            long volLB    = bMkt - cLBuy;
                            long volLS    = sMkt - cLSell;
                            long volDB    = bMkt - cDBuy;
                            long volDS    = sMkt - cDSell;
                            long dCumul   = volDB - volDS;
                            long dStat    = dCumul - (startBMkt - startSMkt);
                            long volume   = volLB + volLS;

                            if (Math.Abs(dCumul) > maxDeltaAbs)    maxDeltaAbs    = Math.Abs(dCumul);
                            if (Math.Abs(dStat)  > maxDeltaStatAbs) maxDeltaStatAbs = Math.Abs(dStat);
                            if (volume > maxVolume) maxVolume = volume;
                            double ldRatio = dCumul != 0 ? (double)volume / Math.Abs((double)dCumul) : (volume > 0 ? 1e6 : 0);
                            if (ldRatio > maxLambdaDeltaRatio) maxLambdaDeltaRatio = ldRatio;

                            var lvl = GetOrCreateLevel(levelIdx);
                            lvl.Price      = p;    lvl.BidPass = bPass; lvl.AskPass = aPass;
                            lvl.BuyMkt     = dispBuy;  lvl.SellMkt = dispSell;
                            lvl.Volume     = volume;
                            lvl.DeltaCumul = dCumul;   lvl.DeltaStat = dStat;
                            lvl.LambdaNet  = volLB - volLS;
                            lvl.IsBestBid  = isBstBid; lvl.IsBestAsk = isBstAsk;
                            lvl.IsLastPrice= isLstPrc;
                            lvl.ApqValue    = 0;
                            lvl.HasApq      = false;
                            lvl.ApqBarRatio = 0;
                        }

                        // Trim excess levels if NiveauxDOM was reduced
                        while (_cachedLevels.Count > levelIdx)
                            _cachedLevels.RemoveAt(_cachedLevels.Count - 1);

                        // Normalise profile ratios
                        foreach (var lvl in _cachedLevels)
                        {
                            lvl.DeltaProfileRatio    = maxDeltaAbs    > 0 ? (double)Math.Abs(lvl.DeltaCumul) / maxDeltaAbs    : 0;
                            lvl.DeltaStatProfileRatio= maxDeltaStatAbs> 0 ? (double)Math.Abs(lvl.DeltaStat)  / maxDeltaStatAbs: 0;
                            lvl.VolumeProfileRatio   = maxVolume       > 0 ? (double)lvl.Volume              / maxVolume       : 0;
                            double n = lvl.DeltaCumul != 0 ? (double)lvl.Volume / Math.Abs((double)lvl.DeltaCumul) : (lvl.Volume > 0 ? 1e6 : 0);
                            lvl.LambdaDeltaRatio     = maxLambdaDeltaRatio > 0 ? n / maxLambdaDeltaRatio : 0;
                        }

                        // APQ initialisation after connection
                        if (_apqJustConnected && myAccount != null)
                        {
                            lock (myAccount.Orders)
                            {
                                foreach (var order in myAccount.Orders)
                                    GetInitialOrderApq(order, order.OrderState, order.LimitPrice);
                            }
                            _apqJustConnected = false;
                        }

                        // APQ assign display values to levels
                        if (ShowApqColumn)
                        {
                            foreach (var lvl in _cachedLevels)
                            {
                                if (_apqDisplayValues.TryGetValue(lvl.Price, out long apq) && apq > 0)
                                {
                                    lvl.ApqValue = apq;
                                    lvl.HasApq   = true;
                                    lvl.ApqBarRatio = apq <= 1 ? 1.0 : Math.Max(0, 1.0 - (apq - 1) / 50.0);
                                }
                            }
                        }
                    }
                }
            }

            // ═══ PHASE 2 : Account / order cache (outside dataLock) ══════════
            if (hasWindow && !string.IsNullOrEmpty(AccountName))
            {
                _cacheRefreshCounter++;
                if (_cacheDirty || _cacheRefreshCounter % 10 == 0)
                {
                    _cacheDirty = false;
                    lock (NinjaTrader.Cbi.Account.All)
                    {
                        var acct = NinjaTrader.Cbi.Account.All.FirstOrDefault(a => a.Name == AccountName);
                        if (acct != null)
                        {
                            var pos = acct.Positions.FirstOrDefault(p => p.Instrument == Instrument);
                            if (pos != null)
                            {
                                _cachedPosAmt      = pos.MarketPosition == MarketPosition.Long  ?  pos.Quantity :
                                                     pos.MarketPosition == MarketPosition.Short ? -pos.Quantity : 0;
                                _cachedPosAvgPrice = pos.AveragePrice;
                            }
                            else { _cachedPosAmt = 0; _cachedPosAvgPrice = 0; }

                            if (IncludeClosedPnL)
                                _cachedRealizedPnL = acct.Get(AccountItem.RealizedProfitLoss, Currency.UsDollar);

                            _cachedWorkingOrders = acct.Orders.Where(o =>
                                o.Instrument == Instrument && IsWorkingState(o.OrderState)).ToArray();
                        }
                    }
                }
            }

            // ═══ PHASE 3 : Per-level UI properties (no lock needed here) ═════
            if (hasWindow && _cachedLevels.Count > 0)
            {
                int    comp           = (int)TickCompression;
                double compressedTick = TickSize * comp;
                int    posAmt         = _cachedPosAmt;
                double posAvgPrice    = _cachedPosAvgPrice;

                foreach (var lvl in _cachedLevels)
                {
                    // Position badge
                    if (posAmt != 0)
                    {
                        double diff = posAvgPrice - lvl.Price;
                        if (diff > -0.000001 && diff < compressedTick - 0.000001)
                        {
                            lvl.PositionText  = string.Format("{0}{1}", Math.Abs(posAmt), posAmt > 0 ? "L" : "S");
                            lvl.PositionColor = posAmt > 0 ? _brushPosLong : _brushPosShort;   // [BUG-4]
                        }
                        else { lvl.PositionText = ""; lvl.PositionColor = Brushes.Transparent; }
                    }
                    else { lvl.PositionText = ""; lvl.PositionColor = Brushes.Transparent; }

                    // Working orders
                    int  myBuyQty  = 0, mySellQty = 0;
                    bool hasStop   = false;
                    foreach (var o in _cachedWorkingOrders)
                    {
                        double oPrice = (o.OrderType == NinjaTrader.Cbi.OrderType.Limit ||
                                         o.OrderType == NinjaTrader.Cbi.OrderType.StopLimit)
                                         ? o.LimitPrice : o.StopPrice;
                        double diff = oPrice - lvl.Price;
                        if (diff > -0.000001 && diff < compressedTick - 0.000001)
                        {
                            if (o.OrderType == NinjaTrader.Cbi.OrderType.StopMarket ||
                                o.OrderType == NinjaTrader.Cbi.OrderType.StopLimit) hasStop = true;
                            if (o.OrderAction == NinjaTrader.Cbi.OrderAction.Buy ||
                                o.OrderAction == NinjaTrader.Cbi.OrderAction.BuyToCover)
                                myBuyQty  += (o.Quantity - o.Filled);
                            else
                                mySellQty += (o.Quantity - o.Filled);
                        }
                    }
                    lvl.WorkingBuyText  = myBuyQty  > 0 ? myBuyQty.ToString()  : "";
                    lvl.WorkingSellText = mySellQty > 0 ? mySellQty.ToString() : "";

                    // PnL per row
                    double pnlTicks = 0;
                    if (posAmt != 0)
                    {
                        pnlTicks = (lvl.Price - posAvgPrice) / TickSize;
                        if (posAmt < 0) pnlTicks = -pnlTicks;
                        double pnlDollar = pnlTicks * TickSize * Instrument.MasterInstrument.PointValue * Math.Abs(posAmt);
                        lvl.PnLText = ShowPnLInDollars
                            ? pnlDollar.ToString("+0.00;-0.00;0.00")
                            : pnlTicks.ToString("+0;-0;0");
                    }
                    else { lvl.PnLText = ""; }

                    // Exec column
                    if (myBuyQty > 0 || mySellQty > 0)
                    {
                        lvl.HasWorkingOrder = true;
                        lvl.ExecText        = (myBuyQty + mySellQty).ToString() + (hasStop ? " STP" : " LMT");
                        lvl.ExecColor       = Brushes.White;
                        lvl.ExecBackground  = myBuyQty > 0 ? ExecOrderBuyBg : ExecOrderSellBg;
                    }
                    else if (!string.IsNullOrEmpty(lvl.PositionText))
                    {
                        lvl.HasWorkingOrder = false;
                        // [BUG-3] Fixed: was "0.00" regardless of ShowPnLInDollars
                        lvl.ExecText        = ShowPnLInDollars ? "0.00" : "0";
                        lvl.ExecColor       = Brushes.White;
                        lvl.ExecBackground  = Brushes.Transparent;
                    }
                    else if (posAmt != 0)
                    {
                        lvl.HasWorkingOrder = false;
                        double pnlDollar    = pnlTicks * TickSize * Instrument.MasterInstrument.PointValue * Math.Abs(posAmt);
                        // [BUG-3] Fixed: was `pnlDollar + ""` (no format) — now properly formatted
                        lvl.ExecText       = ShowPnLInDollars
                            ? pnlDollar.ToString("+0.00;-0.00;0.00")
                            : pnlTicks.ToString("+0;-0;0");
                        lvl.ExecColor      = pnlTicks > 0 ? ExecWinColor :
                                             pnlTicks < 0 ? ExecLossColor   : Brushes.White;
                        lvl.ExecBackground = Brushes.Transparent;
                    }
                    else
                    {
                        lvl.HasWorkingOrder = false;
                        lvl.ExecText        = "";
                        lvl.ExecColor       = Brushes.Transparent;
                        lvl.ExecBackground  = Brushes.Transparent;
                    }
                }
            }

            // ═══ PHASE 4 : Push to windows ═══════════════════════════════════
            double snapBid, snapAsk;
            lock (dataLock) { snapBid = bestBid; snapAsk = bestAsk; }
            dashboardWindow?.Update(_cachedLevels, lambdaVal, snapshotTotalDeltaCumul, instrument, lastPrice, snapBid, snapAsk);
        }

        private DepthLevel GetOrCreateLevel(int index)
        {
            if (index < _cachedLevels.Count) return _cachedLevels[index];
            var lvl = new DepthLevel();
            _cachedLevels.Add(lvl);
            return lvl;
        }

        #region APQ Methods

        private void GetInitialOrderApq(Cbi.Order order, Cbi.OrderState orderState, double limitPrice)
        {
            if (!order.IsLimit) return;

            double price = limitPrice;

            if (!Cbi.Order.IsTerminalState(orderState))
            {
                lock (dataLock)
                {
                    if (!_priceToOrderApq.ContainsKey(price))
                        _priceToOrderApq[price] = new Dictionary<Cbi.Order, long>();

                    var ordersAtPrice = _priceToOrderApq[price];

                    if (!ordersAtPrice.ContainsKey(order))
                    {
                        long apq = 0;
                        if (!order.IsSimulatedStop)
                        {
                            bool isBuy = order.OrderAction == Cbi.OrderAction.Buy ||
                                         order.OrderAction == Cbi.OrderAction.BuyToCover;

                            if (isBuy && bidDepth.TryGetValue(price, out long bidVol))
                                apq = bidVol + 1;
                            else if (!isBuy && askDepth.TryGetValue(price, out long askVol))
                                apq = askVol + 1;
                        }
                        ordersAtPrice[order] = apq;
                        RemoveOrderFromOtherPrices(order, price);
                        UpdateApqDisplayValues();
                    }
                }
            }
            else
            {
                lock (dataLock)
                {
                    RemoveOrderFromOtherPrices(order);
                    UpdateApqDisplayValues();
                }
            }
        }

        private void RemoveOrderFromOtherPrices(Cbi.Order order, double excludePrice = double.MinValue)
        {
            foreach (var kvp in _priceToOrderApq)
            {
                if (excludePrice > double.MinValue &&
                    Math.Abs(kvp.Key - excludePrice) < 0.000001)
                    continue;
                kvp.Value.Remove(order);
            }

            var emptyPrices = _priceToOrderApq
                .Where(kvp => kvp.Value.Count == 0)
                .Select(kvp => kvp.Key)
                .ToList();
            foreach (var p in emptyPrices)
                _priceToOrderApq.Remove(p);
        }

        private void UpdateApqDisplayValues()
        {
            _apqDisplayValues.Clear();

            foreach (var kvp in _priceToOrderApq)
            {
                double price = kvp.Key;
                var ordersAtPrice = kvp.Value;

                if (ordersAtPrice.Count > 0)
                {
                    var oldest = ordersAtPrice.OrderBy(o => o.Key.Time).First();
                    _apqDisplayValues[price] = oldest.Value;
                }
            }
        }

        private void UpdateApqFromTrade(double tradePrice, long volume)
        {
            lock (dataLock)
            {
                if (_apqDisplayValues.TryGetValue(tradePrice, out long currentApq))
                {
                    ApplyApqReduction(tradePrice, volume, currentApq);
                    return;
                }

                int comp = (int)TickCompression;
                if (comp > 1)
                {
                    double compressedTick = TickSize * comp;
                    foreach (var kvp in _apqDisplayValues.ToList())
                    {
                        double diff = tradePrice - kvp.Key;
                        if (diff >= -0.000001 && diff < compressedTick - 0.000001)
                        {
                            ApplyApqReduction(kvp.Key, volume, kvp.Value);
                            return;
                        }
                    }
                }
            }
        }

        private void ApplyApqReduction(double price, long volume, long currentApq)
        {
            long newApq = currentApq - volume;
            if (newApq < currentApq && currentApq > 0)
            {
                newApq = Math.Max(1, newApq);

                if (_priceToOrderApq.TryGetValue(price, out var ordersAtPrice))
                {
                    var keys = ordersAtPrice.Keys.ToList();
                    foreach (var order in keys)
                    {
                        if (ordersAtPrice[order] > newApq)
                            ordersAtPrice[order] = newApq;
                    }
                }

                _apqDisplayValues[price] = newApq;
            }
        }

        private void ScheduleApqReset(double price)
        {
            lock (dataLock)
            {
                _apqPendingResetPrice = price;
                if (_apqResetTimer == null)
                {
                    _apqResetTimer = new Timer(OnApqResetTimer, null, ApqResetToleranceMs, Timeout.Infinite);
                }
                else
                {
                    _apqResetTimer.Change(ApqResetToleranceMs, Timeout.Infinite);
                }
            }
        }

        private void OnApqResetTimer(object state)
        {
            // Fusion en un seul bloc lock : élimine la fenêtre de race condition
            // entre la lecture de _apqPendingResetPrice et sa remise à MinValue
            lock (dataLock)
            {
                double price = _apqPendingResetPrice;
                _apqPendingResetPrice = double.MinValue;

                if (price > double.MinValue)
                {
                    if (_priceToOrderApq.TryGetValue(price, out var orders))
                    {
                        orders.Clear();
                        _priceToOrderApq.Remove(price);
                        _apqDisplayValues.Remove(price);
                    }
                }
            }
        }

        public void ResetApq()
        {
            lock (dataLock)
            {
                _apqDisplayValues.Clear();
                _priceToOrderApq.Clear();
                _apqPendingResetPrice = double.MinValue;
                _apqResetTimer?.Dispose();
                _apqResetTimer = null;
            }
        }

        #endregion

        #region Properties
        [NinjaScriptProperty][Range(1,100)][Display(Name="Niveaux DOM",GroupName="ATAF DOM",Order=0)]
        public int NiveauxDOM { get; set; }
        [NinjaScriptProperty][Range(1,100)][Display(Name="Profondeur Limite",GroupName="ATAF DOM",Order=1)]
        public int LimitDisplayDepth { get; set; }
        [NinjaScriptProperty][Range(25,500)][Display(Name="Rafraîchissement (ms)",GroupName="ATAF DOM",Order=2)]
        public int TauxRafraichissementMs { get; set; }
        [NinjaScriptProperty][Display(Name="Largeur Dashboard",GroupName="ATAF DOM",Order=3)]
        public int LargeurDashboard { get; set; }
        [NinjaScriptProperty][Display(Name="Hauteur Dashboard",GroupName="ATAF DOM",Order=4)]
        public int HauteurDashboard { get; set; }
        [NinjaScriptProperty][Display(Name="Toujours au Premier Plan",GroupName="ATAF DOM",Order=5)]
        public bool DashboardAlwaysOnTop { get; set; }
        [NinjaScriptProperty][Display(Name="Afficher Profil M",GroupName="ATAF DOM",Order=6)]
        public bool ShowLambdaProfile { get; set; }
        [NinjaScriptProperty][Display(Name="Afficher Profil T",GroupName="ATAF DOM",Order=8)]
        public bool ShowDeltaProfile { get; set; }
        [NinjaScriptProperty][Display(Name="Afficher Ratio M/T",GroupName="ATAF DOM",Order=9)]
        public bool ShowLambdaDeltaRatio { get; set; }
        [XmlIgnore] public string AccountName { get; set; }
        [NinjaScriptProperty][Display(Name="Afficher PnL en $",GroupName="ATAF DOM",Order=10)]
        public bool ShowPnLInDollars { get; set; }
        [NinjaScriptProperty][Display(Name="Inclure PnL Clôturé",GroupName="ATAF DOM",Order=11)]
        public bool IncludeClosedPnL { get; set; }
        [XmlIgnore] public int OrderQuantity { get; set; }
        [NinjaScriptProperty][Display(Name="Compression Tick",GroupName="ATAF DOM",Order=12)]
        public CompressionValue TickCompression { get; set; }
        [NinjaScriptProperty][Display(Name="Centrage Auto",GroupName="ATAF DOM",Order=13)]
        public bool AutoCentre { get; set; }
        [NinjaScriptProperty][Range(1,500)][Display(Name="Seuil Centrage (Ticks)",GroupName="ATAF DOM",Order=14)]
        public int AutoCentreThreshold { get; set; }
        [Browsable(false)] public string SavedColumnWidths { get; set; }

        [NinjaScriptProperty][Display(Name = "Afficher Colonne APQ", GroupName = "ATAF DOM", Order = 15)]
        public bool ShowApqColumn { get; set; }

        [NinjaScriptProperty][Display(Name = "TIF", GroupName = "ATAF DOM", Order = 16)]
        public TifMode TifSelection { get; set; }

        [NinjaScriptProperty][Display(Name = "Type d'Ordre", GroupName = "ATAF DOM", Order = 17)]
        public OrderTypeMode SelectedOrderType { get; set; }

        [NinjaScriptProperty][Display(Name = "S2P Actif", GroupName = "ATAF DOM", Order = 18)]
        public bool S2PActive
        {
            get { return _s2pActive; }
            set { _s2pActive = value; if (value) _l2pActive = false; }
        }

        [NinjaScriptProperty][Display(Name = "L2P Actif", GroupName = "ATAF DOM", Order = 19)]
        public bool L2PActive
        {
            get { return _l2pActive; }
            set { _l2pActive = value; if (value) _s2pActive = false; }
        }

        [NinjaScriptProperty]
        [Display(Name = "Thème (Default/Midnight/Amber/Matrix)", GroupName = "ATAF DOM", Order = 20)]
        public string ThemeName
        {
            get { return _themeName; }
            set
            {
                if (_themeName != value)
                {
                    _themeName = value ?? "Default";
                    if (State >= State.Configure)
                        DomTheme.Apply(this, _themeName);
                }
            }
        }

        #region UI Color / Font Properties
        [XmlIgnore][Display(Name="Background Color",GroupName="0. Background",Order=0)]
        public Brush DomBgColor { get; set; }
        [Browsable(false)] public string DomBgColorSerialize
        { get { return Serialize.BrushToString(DomBgColor); } set { DomBgColor = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name="Buy Color",GroupName="1. Makers Settings",Order=1)]
        public Brush LambdaBuyColor { get; set; }
        [Browsable(false)] public string LambdaBuyColorSerialize
        { get { return Serialize.BrushToString(LambdaBuyColor); } set { LambdaBuyColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Sell Color",GroupName="1. Makers Settings",Order=2)]
        public Brush LambdaSellColor { get; set; }
        [Browsable(false)] public string LambdaSellColorSerialize
        { get { return Serialize.BrushToString(LambdaSellColor); } set { LambdaSellColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Text Color",GroupName="1. Makers Settings",Order=3)]
        public Brush LambdaTextColor { get; set; }
        [Browsable(false)] public string LambdaTextColorSerialize
        { get { return Serialize.BrushToString(LambdaTextColor); } set { LambdaTextColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="1. Makers Settings",Order=4)]
        public int LambdaTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="1. Makers Settings",Order=5)]
        public bool LambdaTextBold { get; set; }

        [XmlIgnore][Display(Name="Buy Color",GroupName="2. Takers Settings",Order=1)]
        public Brush DeltaBuyColor { get; set; }
        [Browsable(false)] public string DeltaBuyColorSerialize
        { get { return Serialize.BrushToString(DeltaBuyColor); } set { DeltaBuyColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Sell Color",GroupName="2. Takers Settings",Order=2)]
        public Brush DeltaSellColor { get; set; }
        [Browsable(false)] public string DeltaSellColorSerialize
        { get { return Serialize.BrushToString(DeltaSellColor); } set { DeltaSellColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Text Color",GroupName="2. Takers Settings",Order=3)]
        public Brush DeltaTextColor { get; set; }
        [Browsable(false)] public string DeltaTextColorSerialize
        { get { return Serialize.BrushToString(DeltaTextColor); } set { DeltaTextColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="2. Takers Settings",Order=4)]
        public int DeltaTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="2. Takers Settings",Order=5)]
        public bool DeltaTextBold { get; set; }

        [XmlIgnore][Display(Name="Win Color",GroupName="3. Exec Settings",Order=1)]
        public Brush ExecWinColor { get; set; }
        [Browsable(false)] public string ExecWinColorSerialize
        { get { return Serialize.BrushToString(ExecWinColor); } set { ExecWinColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Loss Color",GroupName="3. Exec Settings",Order=2)]
        public Brush ExecLossColor { get; set; }
        [Browsable(false)] public string ExecLossColorSerialize
        { get { return Serialize.BrushToString(ExecLossColor); } set { ExecLossColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="3. Exec Settings",Order=3)]
        public int ExecTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="3. Exec Settings",Order=4)]
        public bool ExecTextBold { get; set; }

        [XmlIgnore][Display(Name="Text Color",GroupName="4. Bid Limit Settings",Order=1)]
        public Brush BidLimitTextColor { get; set; }
        [Browsable(false)] public string BidLimitTextColorSerialize
        { get { return Serialize.BrushToString(BidLimitTextColor); } set { BidLimitTextColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="4. Bid Limit Settings",Order=2)]
        public int BidLimitTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="4. Bid Limit Settings",Order=3)]
        public bool BidLimitTextBold { get; set; }
        [XmlIgnore][Display(Name="Total Color",GroupName="4. Bid Limit Settings",Order=4)]
        public Brush BidLimitTotalColor { get; set; }
        [Browsable(false)] public string BidLimitTotalColorSerialize
        { get { return Serialize.BrushToString(BidLimitTotalColor); } set { BidLimitTotalColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Large Amount",GroupName="4. Bid Limit Settings",Order=5)]
        public int BidLimitLargeAmount { get; set; }
        [NinjaScriptProperty][Display(Name="Show Large Amount",GroupName="4. Bid Limit Settings",Order=6)]
        public bool BidLimitLargeAmountShow { get; set; }
        [XmlIgnore][Display(Name="Large Amount Color",GroupName="4. Bid Limit Settings",Order=7)]
        public Brush BidLimitLargeAmountColor { get; set; }
        [Browsable(false)] public string BidLimitLargeAmountColorSerialize
        { get { return Serialize.BrushToString(BidLimitLargeAmountColor); } set { BidLimitLargeAmountColor = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name="Text Color",GroupName="5. Sell Market Settings",Order=1)]
        public Brush SellMktTextColor { get; set; }
        [Browsable(false)] public string SellMktTextColorSerialize
        { get { return Serialize.BrushToString(SellMktTextColor); } set { SellMktTextColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Background Color",GroupName="5. Sell Market Settings",Order=2)]
        public Brush SellMktBgColor { get; set; }
        [Browsable(false)] public string SellMktBgColorSerialize
        { get { return Serialize.BrushToString(SellMktBgColor); } set { SellMktBgColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Range(0.0, 1.0)][Display(Name="Background Max Opacity",GroupName="5. Sell Market Settings",Order=3)]
        public double SellMktBgOpacity { get; set; }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="5. Sell Market Settings",Order=4)]
        public int SellMktTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="5. Sell Market Settings",Order=5)]
        public bool SellMktTextBold { get; set; }

        [XmlIgnore][Display(Name="Background Color",GroupName="6. Price Settings",Order=1)]
        public Brush PriceBgColor { get; set; }
        [Browsable(false)] public string PriceBgColorSerialize
        { get { return Serialize.BrushToString(PriceBgColor); } set { PriceBgColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Text Color",GroupName="6. Price Settings",Order=2)]
        public Brush PriceTextColor { get; set; }
        [Browsable(false)] public string PriceTextColorSerialize
        { get { return Serialize.BrushToString(PriceTextColor); } set { PriceTextColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Last Price Background",GroupName="6. Price Settings",Order=3)]
        public Brush PriceLastBgColor { get; set; }
        [Browsable(false)] public string PriceLastBgColorSerialize
        { get { return Serialize.BrushToString(PriceLastBgColor); } set { PriceLastBgColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Last Price Text",GroupName="6. Price Settings",Order=4)]
        public Brush PriceLastTextColor { get; set; }
        [Browsable(false)] public string PriceLastTextColorSerialize
        { get { return Serialize.BrushToString(PriceLastTextColor); } set { PriceLastTextColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Last Price Row Background",GroupName="6. Price Settings",Order=5)]
        public Brush PriceLastRowColor { get; set; }
        [Browsable(false)] public string PriceLastRowColorSerialize
        { get { return Serialize.BrushToString(PriceLastRowColor); } set { PriceLastRowColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="6. Price Settings",Order=6)]
        public int PriceTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="6. Price Settings",Order=7)]
        public bool PriceTextBold { get; set; }

        [XmlIgnore][Display(Name="Text Color",GroupName="7. Buy Market Settings",Order=1)]
        public Brush BuyMktTextColor { get; set; }
        [Browsable(false)] public string BuyMktTextColorSerialize
        { get { return Serialize.BrushToString(BuyMktTextColor); } set { BuyMktTextColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Background Color",GroupName="7. Buy Market Settings",Order=2)]
        public Brush BuyMktBgColor { get; set; }
        [Browsable(false)] public string BuyMktBgColorSerialize
        { get { return Serialize.BrushToString(BuyMktBgColor); } set { BuyMktBgColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Range(0.0, 1.0)][Display(Name="Background Max Opacity",GroupName="7. Buy Market Settings",Order=3)]
        public double BuyMktBgOpacity { get; set; }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="7. Buy Market Settings",Order=4)]
        public int BuyMktTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="7. Buy Market Settings",Order=5)]
        public bool BuyMktTextBold { get; set; }

        [XmlIgnore][Display(Name="Text Color",GroupName="8. Ask Limit Settings",Order=1)]
        public Brush AskLimitTextColor { get; set; }
        [Browsable(false)] public string AskLimitTextColorSerialize
        { get { return Serialize.BrushToString(AskLimitTextColor); } set { AskLimitTextColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="8. Ask Limit Settings",Order=2)]
        public int AskLimitTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="8. Ask Limit Settings",Order=3)]
        public bool AskLimitTextBold { get; set; }
        [XmlIgnore][Display(Name="Total Color",GroupName="8. Ask Limit Settings",Order=4)]
        public Brush AskLimitTotalColor { get; set; }
        [Browsable(false)] public string AskLimitTotalColorSerialize
        { get { return Serialize.BrushToString(AskLimitTotalColor); } set { AskLimitTotalColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Large Amount",GroupName="8. Ask Limit Settings",Order=5)]
        public int AskLimitLargeAmount { get; set; }
        [NinjaScriptProperty][Display(Name="Show Large Amount",GroupName="8. Ask Limit Settings",Order=6)]
        public bool AskLimitLargeAmountShow { get; set; }
        [XmlIgnore][Display(Name="Large Amount Color",GroupName="8. Ask Limit Settings",Order=7)]
        public Brush AskLimitLargeAmountColor { get; set; }
        [Browsable(false)] public string AskLimitLargeAmountColorSerialize
        { get { return Serialize.BrushToString(AskLimitLargeAmountColor); } set { AskLimitLargeAmountColor = Serialize.StringToBrush(value); } }

        [XmlIgnore][Display(Name="Text Color",GroupName="9. APQ Settings",Order=1)]
        public Brush ApqTextColor { get; set; }
        [Browsable(false)] public string ApqTextColorSerialize
        { get { return Serialize.BrushToString(ApqTextColor); } set { ApqTextColor = Serialize.StringToBrush(value); } }
        [NinjaScriptProperty][Display(Name="Text Size",GroupName="9. APQ Settings",Order=2)]
        public int ApqTextSize { get; set; }
        [NinjaScriptProperty][Display(Name="Text Bold",GroupName="9. APQ Settings",Order=3)]
        public bool ApqTextBold { get; set; }
        [NinjaScriptProperty][Display(Name="Afficher Barre APQ",GroupName="9. APQ Settings",Order=4)]
        public bool ApqShowBar { get; set; }
        [NinjaScriptProperty][Display(Name="Texte au Survol",GroupName="9. APQ Settings",Order=5)]
        public bool ApqShowTextOnHover { get; set; }
        [NinjaScriptProperty][Display(Name="Reset au Changement",GroupName="9. APQ Settings",Order=6)]
        public bool ApqResetOnBidAskChange { get; set; }
        [NinjaScriptProperty][Range(100, 10000)][Display(Name="Tolérance Reset (ms)",GroupName="9. APQ Settings",Order=7)]
        public int ApqResetToleranceMs { get; set; }

        // ── 10. Column Display Colors ──────────────────────────────────
        [XmlIgnore][Display(Name="Column Border Color",GroupName="10. Column Display",Order=1)]
        public Brush ColumnBorderColor { get; set; }
        [Browsable(false)] public string ColumnBorderColorSerialize
        { get { return Serialize.BrushToString(ColumnBorderColor); } set { ColumnBorderColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Sell Mkt Column Border",GroupName="10. Column Display",Order=2)]
        public Brush SellMktColumnBorder { get; set; }
        [Browsable(false)] public string SellMktColumnBorderSerialize
        { get { return Serialize.BrushToString(SellMktColumnBorder); } set { SellMktColumnBorder = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Buy Mkt Column Border",GroupName="10. Column Display",Order=3)]
        public Brush BuyMktColumnBorder { get; set; }
        [Browsable(false)] public string BuyMktColumnBorderSerialize
        { get { return Serialize.BrushToString(BuyMktColumnBorder); } set { BuyMktColumnBorder = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Row Border Color",GroupName="10. Column Display",Order=4)]
        public Brush RowBorderColor { get; set; }
        [Browsable(false)] public string RowBorderColorSerialize
        { get { return Serialize.BrushToString(RowBorderColor); } set { RowBorderColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Header Background",GroupName="10. Column Display",Order=5)]
        public Brush ColumnHeaderBg { get; set; }
        [Browsable(false)] public string ColumnHeaderBgSerialize
        { get { return Serialize.BrushToString(ColumnHeaderBg); } set { ColumnHeaderBg = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Header Border Color",GroupName="10. Column Display",Order=6)]
        public Brush ColumnHeaderBorder { get; set; }
        [Browsable(false)] public string ColumnHeaderBorderSerialize
        { get { return Serialize.BrushToString(ColumnHeaderBorder); } set { ColumnHeaderBorder = Serialize.StringToBrush(value); } }

        // ── 11. Order Area Colors ──────────────────────────────────────
        [XmlIgnore][Display(Name="Bid Column Background",GroupName="11. Order Area",Order=1)]
        public Brush BidColumnBg { get; set; }
        [Browsable(false)] public string BidColumnBgSerialize
        { get { return Serialize.BrushToString(BidColumnBg); } set { BidColumnBg = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Bid Column Border",GroupName="11. Order Area",Order=2)]
        public Brush BidColumnBorder { get; set; }
        [Browsable(false)] public string BidColumnBorderSerialize
        { get { return Serialize.BrushToString(BidColumnBorder); } set { BidColumnBorder = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Ask Column Background",GroupName="11. Order Area",Order=3)]
        public Brush AskColumnBg { get; set; }
        [Browsable(false)] public string AskColumnBgSerialize
        { get { return Serialize.BrushToString(AskColumnBg); } set { AskColumnBg = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Ask Column Border",GroupName="11. Order Area",Order=4)]
        public Brush AskColumnBorder { get; set; }
        [Browsable(false)] public string AskColumnBorderSerialize
        { get { return Serialize.BrushToString(AskColumnBorder); } set { AskColumnBorder = Serialize.StringToBrush(value); } }

        // ── 12. Working Orders Colors ──────────────────────────────────
        [XmlIgnore][Display(Name="Working Buy Text Color",GroupName="12. Working Orders",Order=1)]
        public Brush WorkingBuyColor { get; set; }
        [Browsable(false)] public string WorkingBuyColorSerialize
        { get { return Serialize.BrushToString(WorkingBuyColor); } set { WorkingBuyColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Working Sell Text Color",GroupName="12. Working Orders",Order=2)]
        public Brush WorkingSellColor { get; set; }
        [Browsable(false)] public string WorkingSellColorSerialize
        { get { return Serialize.BrushToString(WorkingSellColor); } set { WorkingSellColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Cancel Cross Color",GroupName="12. Working Orders",Order=3)]
        public Brush CancelCrossColor { get; set; }
        [Browsable(false)] public string CancelCrossColorSerialize
        { get { return Serialize.BrushToString(CancelCrossColor); } set { CancelCrossColor = Serialize.StringToBrush(value); } }

        // ── 13. Toolbar Colors ─────────────────────────────────────────
        [XmlIgnore][Display(Name="Toolbar Background",GroupName="13. Toolbar",Order=1)]
        public Brush ToolbarBgColor { get; set; }
        [Browsable(false)] public string ToolbarBgColorSerialize
        { get { return Serialize.BrushToString(ToolbarBgColor); } set { ToolbarBgColor = Serialize.StringToBrush(value); } }

        // ── 14. Trading Panel Colors ───────────────────────────────────
        [XmlIgnore][Display(Name="Panel Background",GroupName="14. Trading Panel",Order=1)]
        public Brush TpBgColor { get; set; }
        [Browsable(false)] public string TpBgColorSerialize
        { get { return Serialize.BrushToString(TpBgColor); } set { TpBgColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Panel Border Color",GroupName="14. Trading Panel",Order=2)]
        public Brush TpBorderColor { get; set; }
        [Browsable(false)] public string TpBorderColorSerialize
        { get { return Serialize.BrushToString(TpBorderColor); } set { TpBorderColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Buy Button Color",GroupName="14. Trading Panel",Order=3)]
        public Brush TpBuyColor { get; set; }
        [Browsable(false)] public string TpBuyColorSerialize
        { get { return Serialize.BrushToString(TpBuyColor); } set { TpBuyColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Sell Button Color",GroupName="14. Trading Panel",Order=4)]
        public Brush TpSellColor { get; set; }
        [Browsable(false)] public string TpSellColorSerialize
        { get { return Serialize.BrushToString(TpSellColor); } set { TpSellColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Flat/Canc Button Color",GroupName="14. Trading Panel",Order=5)]
        public Brush TpFlatColor { get; set; }
        [Browsable(false)] public string TpFlatColorSerialize
        { get { return Serialize.BrushToString(TpFlatColor); } set { TpFlatColor = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Position Display Background",GroupName="14. Trading Panel",Order=6)]
        public Brush TpPosDisplayBg { get; set; }
        [Browsable(false)] public string TpPosDisplayBgSerialize
        { get { return Serialize.BrushToString(TpPosDisplayBg); } set { TpPosDisplayBg = Serialize.StringToBrush(value); } }

        // ── 15. Exec Column Colors ────────────────────────────────────
        [XmlIgnore][Display(Name="Order Buy Background",GroupName="16. Exec Column",Order=1)]
        public Brush ExecOrderBuyBg { get; set; }
        [Browsable(false)] public string ExecOrderBuyBgSerialize
        { get { return Serialize.BrushToString(ExecOrderBuyBg); } set { ExecOrderBuyBg = Serialize.StringToBrush(value); } }
        [XmlIgnore][Display(Name="Order Sell Background",GroupName="16. Exec Column",Order=2)]
        public Brush ExecOrderSellBg { get; set; }
        [Browsable(false)] public string ExecOrderSellBgSerialize
        { get { return Serialize.BrushToString(ExecOrderSellBg); } set { ExecOrderSellBg = Serialize.StringToBrush(value); } }

        // ── 16. Opacity Settings ───────────────────────────────────────
        [NinjaScriptProperty][Range(0.0, 1.0)][Display(Name="Opacité Barre Volume",GroupName="16. Opacité",Order=1)]
        public double VolumeBarOpacity { get; set; }
        [NinjaScriptProperty][Range(0.0, 1.0)][Display(Name="Opacité Barre Stat",GroupName="16. Opacité",Order=2)]
        public double StatBarOpacity { get; set; }
        [NinjaScriptProperty][Range(0.0, 1.0)][Display(Name="Opacité Barre Ratio",GroupName="16. Opacité",Order=3)]
        public double LdRatioBarOpacity { get; set; }

        // ── 17. Trade Window Settings ──────────────────────────────────
        [NinjaScriptProperty][Range(200, 800)][Display(Name="Largeur Trade Window",GroupName="17. Trade Window",Order=1)]
        public double TradeWindowWidth { get; set; }
        [NinjaScriptProperty][Range(150, 600)][Display(Name="Hauteur Trade Window",GroupName="17. Trade Window",Order=2)]
        public double TradeWindowHeight { get; set; }
        #endregion
        #endregion

        #region WPF Windows
        public class ATAF_DOMWindow : Window
        {
            private ATAF_DOM indicator;
            private ItemsControl listDOM;
            private ScrollViewer innerVertScroll;
            private ObservableCollection<DepthLevel> _domItems = new ObservableCollection<DepthLevel>();
            private TextBlock _stInstrument, _stLastPrice, _stSpread, _stDelta, _stLambda;

            public ATAF_DOMWindow(ATAF_DOM parent)
            {
                indicator  = parent;
                Title      = "ATAF DOM V1.1 - " + indicator.Instrument.FullName;
                Background = indicator.DomBgColor;
                // Width/Height définis par RestoreDOMWindowBounds() ou par LargeurDashboard/HauteurDashboard
                // Ne pas hardcoder ici pour respecter la persistence et les paramètres utilisateur
                WindowStyle    = WindowStyle.None;
                ResizeMode     = ResizeMode.CanResizeWithGrip;
                BorderThickness= new Thickness(0);
                System.Windows.Shell.WindowChrome.SetWindowChrome(this,
                    new System.Windows.Shell.WindowChrome {
                        CaptionHeight = 0, UseAeroCaptionButtons = false,
                        ResizeBorderThickness = new Thickness(5),
                        GlassFrameThickness   = new Thickness(-1),
                        CornerRadius          = new CornerRadius(8) });

                // Le handler Closed est attaché via OnDashboardWindowClosed dans OnStateChange
                // pour permettre le détachement propre et éviter les memory leaks

                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    Direction = 270,
                    ShadowDepth = 4,
                    BlurRadius = 12,
                    Opacity = 0.6
                };

                TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
                TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

                var mainGrid = new Grid();
                mainGrid.PreviewMouseWheel += (s, e) => {
                    lock (indicator.dataLock)
                    {
                        double steps       = e.Delta / 120.0;
                        double tickMove    = steps * 2 * Math.Max(1, (int)indicator.TickCompression);
                        indicator.currentCenterPrice += tickMove * indicator.TickSize;
                        indicator.suspendAutoCentre   = true;
                        e.Handled = true;
                    }
                    Dispatcher.BeginInvoke(new Action(indicator.UpdateUIData));
                };

                mainGrid.SetValue(Grid.IsSharedSizeScopeProperty, true);
                mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                // ── Title bar ────────────────────────────────────────────────
                var titleBar = new Grid { Background = Brushes.Black, Height = 25 };
                titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleText = new TextBlock { Text = Title, Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10,0,0,0),
                    FontSize = 12, FontWeight = FontWeights.Bold };
                Grid.SetColumn(titleText, 0);
                titleBar.Children.Add(titleText);

                var btnsPanel = new StackPanel { Orientation = Orientation.Horizontal };
                Action<Button,string> styleTitleBtn = (btn, content) => {
                    btn.Content = content; btn.Background = Brushes.Black; btn.Foreground = Brushes.White;
                    btn.BorderThickness = new Thickness(0); btn.Width = 25; btn.Height = 25;
                    btn.Margin = btn.Padding = new Thickness(0); btn.FontSize = 12; };

                var flipBtn  = new Button(); styleTitleBtn(flipBtn, "T");   flipBtn.ToolTip = "Toggle horizontal/vertical layout";
                flipBtn.Click += (s,e) => { double w = Width; Width = Height; Height = w; };
                var minBtn   = new Button(); styleTitleBtn(minBtn, "—");   minBtn.Click   += (s,e) => WindowState = WindowState.Minimized;
                var maxBtn   = new Button(); styleTitleBtn(maxBtn, "☐");   maxBtn.Click   += (s,e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                var closeBtn = new Button(); styleTitleBtn(closeBtn, "✕"); closeBtn.Click += (s,e) => Close();
                btnsPanel.Children.Add(flipBtn); btnsPanel.Children.Add(minBtn); btnsPanel.Children.Add(maxBtn); btnsPanel.Children.Add(closeBtn);
                Grid.SetColumn(btnsPanel, 1);
                titleBar.Children.Add(btnsPanel);
                titleBar.MouseLeftButtonDown += (s,e) => {
                    if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    else if (e.ChangedButton == MouseButton.Left) DragMove();
                };
                Grid.SetRow(titleBar, 0); mainGrid.Children.Add(titleBar);

                // ── Toolbar ──────────────────────────────────────────────────
                var tbRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Background = indicator.ToolbarBgColor,
                    Margin = new Thickness(0, 0, 0, 2)
                };

                var sep = new TextBlock { Text = " | ", Foreground = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };

                Action<Button, string, string, Brush, Brush, Action> tbBtn = (btn, txt, tip, bg, fg, act) =>
                {
                    btn.Content = txt; btn.ToolTip = tip;
                    btn.Background = bg; btn.Foreground = fg;
                    btn.BorderThickness = new Thickness(0);
                    btn.Padding = new Thickness(5, 2, 5, 2); btn.FontSize = 14;
                    btn.MinWidth = 0; btn.Cursor = Cursors.Hand; btn.FontFamily = ConsolasFont;
                    btn.Click += (s, e) => act();
                    btn.MouseEnter += (s, e) => { btn.Background = fg; btn.Foreground = bg; };
                    btn.MouseLeave += (s, e) => { btn.Background = bg; btn.Foreground = fg; };
                };

                Func<byte, byte, byte, SolidColorBrush> rb = (r, g, b) => new SolidColorBrush(Color.FromRgb(r, g, b));
                Brush bgNav     = rb(30, 60, 90);
                Brush fgNav     = rb(80, 180, 255);
                Brush bgClear   = rb(60, 25, 25);
                Brush fgClear   = rb(255, 120, 100);
                Brush bgTakers  = rb(20, 50, 80);
                Brush fgTakers  = rb(0,   148, 255);
                Brush bgMakers  = rb(20, 55, 35);
                Brush fgMakers  = rb(46,  204, 113);
                Brush bgRatio   = rb(55, 40, 15);
                Brush fgRatio   = rb(255, 165, 0);
                Brush bgTool    = rb(30, 30, 35);
                Brush fgTool    = rb(180, 180, 190);

                var btnCenter = new Button();          tbBtn(btnCenter, "⌖",   "Centrer sur le prix",            bgNav, fgNav, () => indicator.RecenterDOM());
                var btnClearAll = new Button();        tbBtn(btnClearAll, "🗑","Tout effacer",                   bgClear, fgClear, () => indicator.ClearAllTradesAndVolume());
                var btnClearUp = new Button();         tbBtn(btnClearUp, "⇧",  "Trades au-dessus Ask",           bgClear, fgClear, () => indicator.ClearTradesAboveAsk());
                var btnClearDown = new Button();       tbBtn(btnClearDown, "⇩","Trades en-dessous Bid",          bgClear, fgClear, () => indicator.ClearTradesBelowBid());
                var btnClearCurrent = new Button();    tbBtn(btnClearCurrent, "🖌","Trades courants",            bgClear, fgClear, () => indicator.ClearCurrentTrades());
                var btnClearAlerts = new Button();     tbBtn(btnClearAlerts, "🔔","Réinit. alertes",             bgClear, fgClear, () => indicator.OnResetAlerts());
                var btnTakersUp = new Button();        tbBtn(btnTakersUp, "T⇧","Takers au-dessus Ask",           bgTakers, fgTakers, () => indicator.ClearTakersAboveAsk());
                var btnTakersDown = new Button();      tbBtn(btnTakersDown, "T⇩","Takers en-dessous Bid",        bgTakers, fgTakers, () => indicator.ClearTakersBelowBid());
                var btnMakersUp = new Button();        tbBtn(btnMakersUp, "M⇧","Makers au-dessus Ask",           bgMakers, fgMakers, () => indicator.ClearMakersAboveAsk());
                var btnMakersDown = new Button();      tbBtn(btnMakersDown, "M⇩","Makers en-dessous Bid",        bgMakers, fgMakers, () => indicator.ClearMakersBelowBid());
                var btnRUp = new Button();              tbBtn(btnRUp, "R⇧",    "Ratio au-dessus Ask",            bgRatio, fgRatio, () => indicator.ClearRAboveAsk());
                var btnRDown = new Button();            tbBtn(btnRDown, "R⇩",  "Ratio en-dessous Bid",           bgRatio, fgRatio, () => indicator.ClearRBelowBid());
                var btnSettings = new Button();        tbBtn(btnSettings, "⚙","Paramètres",                      bgTool, fgTool, () => { });
                var btnTradingWin = new Button();      tbBtn(btnTradingWin, "📈","Fenêtre de trading",            bgTool, fgTool, () => indicator.OpenTradingPanel());

                tbRow.Children.Add(btnCenter);     tbRow.Children.Add(btnClearAll);
                tbRow.Children.Add(btnClearUp);    tbRow.Children.Add(btnClearDown);
                tbRow.Children.Add(btnClearCurrent); tbRow.Children.Add(btnClearAlerts);
                tbRow.Children.Add(btnTakersUp);    tbRow.Children.Add(btnTakersDown);
                tbRow.Children.Add(btnMakersUp);    tbRow.Children.Add(btnMakersDown);
                tbRow.Children.Add(btnRUp);         tbRow.Children.Add(btnRDown);
                tbRow.Children.Add(btnSettings);   tbRow.Children.Add(sep);
                tbRow.Children.Add(btnTradingWin);

                Grid.SetRow(tbRow, 1); mainGrid.Children.Add(tbRow);

                // ── Column headers ────────────────────────────────────────────
                string[] titles = { "MAKERS","TAKERS","EXEC","APQ","BID","SELL","PRICE","BUY","ASK","R" };
                string[] savedWidths = string.IsNullOrEmpty(indicator.SavedColumnWidths)
                    ? new string[0] : indicator.SavedColumnWidths.Split(',');

                var colHeaders = new Grid { Margin=new Thickness(5,5,5,0), Height=35,
                    Background=indicator.ColumnHeaderBg };
                colHeaders.Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    Direction = 270,
                    ShadowDepth = 2,
                    BlurRadius = 5,
                    Opacity = 0.4
                };

                for (int i = 0; i < titles.Length + 1; i++)
                {
                    var cd = new ColumnDefinition { SharedSizeGroup = "Col" + i };
                    double w = 0;
                    if      (i == 0 && !indicator.ShowLambdaProfile) cd.Width = new GridLength(0);
                    else if (i == 1 && !indicator.ShowDeltaProfile)  cd.Width = new GridLength(0);
                    else if (i == 3 && !indicator.ShowApqColumn)     cd.Width = new GridLength(0);
                    else if (i == 9 && !indicator.ShowLambdaDeltaRatio) cd.Width = new GridLength(0);
                    else if (i < titles.Length && i < savedWidths.Length &&
                             double.TryParse(savedWidths[i], System.Globalization.NumberStyles.Any,
                             System.Globalization.CultureInfo.InvariantCulture, out w) && w > 0)
                        cd.Width = new GridLength(w);
                    else
                        cd.Width = (i == 0 || i == 1) ? new GridLength(53) :
                                    i == 2             ? new GridLength(53) :
                                    i == 6             ? new GridLength(55) :
                                    i == 9             ? new GridLength(53) :
                                    i < titles.Length  ? new GridLength(45) :
                                                         new GridLength(1, GridUnitType.Star);
                    colHeaders.ColumnDefinitions.Add(cd);
                }

                for (int i = 0; i < titles.Length; i++)
                {
                    var border = new Border { BorderThickness=new Thickness(0,0,1,1),
                        BorderBrush=indicator.ColumnHeaderBorder };
                    border.Child = new TextBlock {
                        Text=titles[i], Foreground=Brushes.Gray, FontSize=9,
                        FontWeight=FontWeights.Bold, HorizontalAlignment=HorizontalAlignment.Center,
                        VerticalAlignment=VerticalAlignment.Center, FontFamily=ConsolasFont };
                    Grid.SetColumn(border, i);
                    colHeaders.Children.Add(border);

                    int iCapture = i;
                    border.SizeChanged += (s,e) => {
                        if (!e.WidthChanged) return;
                        var sb = new StringBuilder();
                        for (int c = 0; c < titles.Length; c++)
                        {
                            sb.Append(colHeaders.ColumnDefinitions[c].ActualWidth.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            if (c < titles.Length - 1) sb.Append(',');
                        }
                        indicator.SavedColumnWidths = sb.ToString();
                    };

                    var splitter = new GridSplitter {
                        Width=6, HorizontalAlignment=HorizontalAlignment.Right,
                        VerticalAlignment=VerticalAlignment.Stretch,
                        Background=new SolidColorBrush(Color.FromArgb(1,255,255,255)),
                        ResizeDirection=GridResizeDirection.Columns,
                        ResizeBehavior=GridResizeBehavior.CurrentAndNext,
                        Cursor=Cursors.SizeWE };
                    Grid.SetColumn(splitter, i);
                    System.Windows.Controls.Panel.SetZIndex(splitter, 100);
                    colHeaders.Children.Add(splitter);
                }

                // ── DOM content area ─────────────────────────────────────────
                var outerHoriz = new ScrollViewer {
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
                    VerticalScrollBarVisibility  =ScrollBarVisibility.Disabled };

                var domContent = new Grid();
                domContent.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
                domContent.RowDefinitions.Add(new RowDefinition { Height=new GridLength(1,GridUnitType.Star) });

                Grid.SetRow(colHeaders, 0); domContent.Children.Add(colHeaders);

                listDOM = new ItemsControl { Margin=new Thickness(5,5,5,5), ItemsSource=_domItems };
                listDOM.ItemTemplate = CreateDOMTemplate();

                innerVertScroll = new ScrollViewer {
                    Content=listDOM,
                    VerticalScrollBarVisibility  =ScrollBarVisibility.Hidden,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };

                Grid.SetRow(innerVertScroll, 1); domContent.Children.Add(innerVertScroll);
                outerHoriz.Content = domContent;
                Grid.SetRow(outerHoriz, 2); mainGrid.Children.Add(outerHoriz);

                // ── Status bar ─────────────────────────────────────────────────
                var statusGrid = new Grid { Height = 22, Background = new SolidColorBrush(Color.FromRgb(17, 22, 24)) };
                statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Fix [BUG-STATUS] : index 5 pour Lambda

                Func<string, TextBlock> mkSt = (txt) => new TextBlock
                {
                    Text = txt, Foreground = new SolidColorBrush(Color.FromRgb(140, 140, 150)),
                    FontSize = 10, FontFamily = ConsolasFont,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0)
                };

                _stInstrument = mkSt(indicator.Instrument.FullName);
                _stLastPrice  = mkSt("");
                _stSpread     = mkSt("");
                _stDelta      = mkSt("");
                _stLambda     = mkSt("");

                Grid.SetColumn(_stInstrument, 0);
                Grid.SetColumn(_stLastPrice,  2);
                Grid.SetColumn(_stSpread,     3);
                Grid.SetColumn(_stDelta,      4);
                Grid.SetColumn(_stLambda,     5);
                statusGrid.Children.Add(_stInstrument);
                statusGrid.Children.Add(_stLastPrice);
                statusGrid.Children.Add(_stSpread);
                statusGrid.Children.Add(_stDelta);
                statusGrid.Children.Add(_stLambda);
                Grid.SetRow(statusGrid, 3);
                mainGrid.Children.Add(statusGrid);

                // Keyboard shortcuts
                mainGrid.Focusable = true;
                this.PreviewKeyDown += (s,e) => {
                    if (e.Key == Key.Space) { indicator.Flatten(); e.Handled = true; }
                    else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { indicator.CancelAll(); e.Handled = true; }
                    else if (e.Key == Key.N) { indicator.RecenterDOM(); e.Handled = true; }
                };

                this.Content = mainGrid;
            }

            private DataTemplate CreateDOMTemplate()
            {
                var template = new DataTemplate();
                var lvlGrid  = new FrameworkElementFactory(typeof(Grid));
                lvlGrid.SetValue(Grid.HeightProperty, 18.0);
                var bgBind = new Binding { Converter = new HighlightConverter(indicator) };
                lvlGrid.SetBinding(Grid.BackgroundProperty, bgBind);

                for (int i = 0; i < 11; i++)
                {
                    var cd = new FrameworkElementFactory(typeof(ColumnDefinition));
                    cd.SetValue(ColumnDefinition.SharedSizeGroupProperty, "Col" + i);
                    lvlGrid.AppendChild(cd);
                }

                // 0. LAMBDA PROFILE
                var lambdaGrid = new FrameworkElementFactory(typeof(Grid));
                if (!indicator.ShowLambdaProfile) lambdaGrid.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
                var lbc1 = new FrameworkElementFactory(typeof(ColumnDefinition));
                lbc1.SetBinding(ColumnDefinition.WidthProperty, new Binding("VolumeProfileRatio") { Converter = new RatioToStarConverter() });
                var lbc2 = new FrameworkElementFactory(typeof(ColumnDefinition));
                lbc2.SetBinding(ColumnDefinition.WidthProperty, new Binding("VolumeProfileRatio") { Converter = new InverseRatioToStarConverter() });
                var lBarGrid = new FrameworkElementFactory(typeof(Grid));
                lBarGrid.AppendChild(lbc1); lBarGrid.AppendChild(lbc2);
                var lBar = new FrameworkElementFactory(typeof(Border));
                lBar.SetBinding(Border.BackgroundProperty, new Binding("LambdaNet") { Converter = new OpacityStatColorConverter(indicator.LambdaBuyColor, indicator.LambdaSellColor, indicator.VolumeBarOpacity) });
                lBar.SetValue(Border.MarginProperty, new Thickness(0,4,0,4));
                lBar.SetValue(Grid.ColumnProperty, 0);
                lBarGrid.AppendChild(lBar);
                lambdaGrid.AppendChild(lBarGrid);
                var lTxt = new FrameworkElementFactory(typeof(TextBlock));
                lTxt.SetBinding(TextBlock.TextProperty, new Binding("Volume") { Converter = new ZeroToEmptyConverter() });
                lTxt.SetValue(TextBlock.MarginProperty,             new Thickness(2,0,0,0));
                lTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                lTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                lTxt.SetValue(TextBlock.ForegroundProperty,         indicator.LambdaTextColor);
                lTxt.SetValue(TextBlock.FontSizeProperty,           (double)indicator.LambdaTextSize);
                lTxt.SetValue(TextBlock.FontFamilyProperty,         ConsolasFont);   // [BUG-6]
                lTxt.SetValue(TextBlock.FontWeightProperty,         indicator.LambdaTextBold ? FontWeights.Bold : FontWeights.Normal);
                lambdaGrid.AppendChild(lTxt);
                lambdaGrid.SetValue(Grid.ColumnProperty, 0);
                lvlGrid.AppendChild(lambdaGrid);

                // 1. DELTA PROFILE
                var deltaBorder = new FrameworkElementFactory(typeof(Border));
                deltaBorder.SetValue(Border.BorderBrushProperty,    indicator.ColumnBorderColor);
                deltaBorder.SetValue(Border.BorderThicknessProperty,new Thickness(1,0,0,0));
                if (!indicator.ShowDeltaProfile) deltaBorder.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
                var dGrid = new FrameworkElementFactory(typeof(Grid));
                var dbc1  = new FrameworkElementFactory(typeof(ColumnDefinition));
                dbc1.SetBinding(ColumnDefinition.WidthProperty, new Binding("DeltaProfileRatio") { Converter = new RatioToStarConverter() });
                var dbc2  = new FrameworkElementFactory(typeof(ColumnDefinition));
                dbc2.SetBinding(ColumnDefinition.WidthProperty, new Binding("DeltaProfileRatio") { Converter = new InverseRatioToStarConverter() });
                var dBarGrid = new FrameworkElementFactory(typeof(Grid));
                dBarGrid.AppendChild(dbc1); dBarGrid.AppendChild(dbc2);
                var dBar = new FrameworkElementFactory(typeof(Border));
                dBar.SetBinding(Border.BackgroundProperty, new Binding("DeltaCumul") { Converter = new OpacityStatColorConverter(indicator.DeltaBuyColor, indicator.DeltaSellColor, indicator.StatBarOpacity) });
                dBar.SetValue(Border.MarginProperty, new Thickness(0,4,0,4));
                dBar.SetValue(Grid.ColumnProperty, 0);
                dBarGrid.AppendChild(dBar);
                dGrid.AppendChild(dBarGrid);
                var dTxt = new FrameworkElementFactory(typeof(TextBlock));
                dTxt.SetBinding(TextBlock.TextProperty, new Binding("DeltaCumul") { StringFormat="{0:+0;-0;''}" });
                dTxt.SetValue(TextBlock.ForegroundProperty,         indicator.DeltaTextColor);
                dTxt.SetValue(TextBlock.FontSizeProperty,           (double)indicator.DeltaTextSize);
                dTxt.SetValue(TextBlock.MarginProperty,             new Thickness(2,0,0,0));
                dTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                dTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                dTxt.SetValue(TextBlock.FontFamilyProperty,         ConsolasFont);   // [BUG-6]
                dTxt.SetValue(TextBlock.FontWeightProperty,         indicator.DeltaTextBold ? FontWeights.Bold : FontWeights.Normal);
                dGrid.AppendChild(dTxt);
                deltaBorder.AppendChild(dGrid);
                deltaBorder.SetValue(Grid.ColumnProperty, 1);
                lvlGrid.AppendChild(deltaBorder);

                // 2. EXEC COLUMN
                var execBorder = new FrameworkElementFactory(typeof(Border));
                execBorder.SetValue(Border.BorderBrushProperty,    indicator.ColumnBorderColor);
                execBorder.SetValue(Border.BorderThicknessProperty,new Thickness(1,0,0,0));
                execBorder.SetBinding(Border.BackgroundProperty,   new Binding("ExecBackground"));
                var execContent = new FrameworkElementFactory(typeof(Grid));
                execContent.SetValue(Grid.BackgroundProperty, Brushes.Transparent);
                var ec1 = new FrameworkElementFactory(typeof(ColumnDefinition));
                ec1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
                var ec2 = new FrameworkElementFactory(typeof(ColumnDefinition));
                ec2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
                execContent.AppendChild(ec1); execContent.AppendChild(ec2);
                var execTxt = new FrameworkElementFactory(typeof(TextBlock));
                execTxt.SetBinding(TextBlock.TextProperty,       new Binding("ExecText"));
                execTxt.SetBinding(TextBlock.ForegroundProperty, new Binding("ExecColor"));
                execTxt.SetValue(TextBlock.MarginProperty,             new Thickness(2,0,2,0));
                execTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                execTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                execTxt.SetValue(TextBlock.FontFamilyProperty,         ConsolasFont);
                execTxt.SetValue(TextBlock.FontWeightProperty,         indicator.ExecTextBold ? FontWeights.Bold : FontWeights.Normal);
                execTxt.SetValue(TextBlock.FontSizeProperty,           (double)indicator.ExecTextSize);
                execTxt.SetValue(Grid.ColumnProperty, 0);
                execContent.AppendChild(execTxt);
                var cancelBlk = new FrameworkElementFactory(typeof(TextBlock));
                cancelBlk.SetValue(TextBlock.TextProperty,             "✕");
                cancelBlk.SetValue(TextBlock.ForegroundProperty,       indicator.CancelCrossColor);
                cancelBlk.SetValue(TextBlock.MarginProperty,           new Thickness(0,0,2,0));
                cancelBlk.SetValue(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center);
                cancelBlk.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Right);
                cancelBlk.SetValue(TextBlock.FontSizeProperty,         12.0);
                cancelBlk.SetValue(FrameworkElement.CursorProperty,    Cursors.Hand);
                cancelBlk.SetBinding(TextBlock.VisibilityProperty,
                    new Binding("HasWorkingOrder") { Converter = new System.Windows.Controls.BooleanToVisibilityConverter() });
                cancelBlk.SetValue(Grid.ColumnProperty, 1);
                execBorder.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,
                    new MouseButtonEventHandler((s,e) => {
                        var lvl = (s as FrameworkElement)?.DataContext as DepthLevel;
                        if (lvl != null)
                        {
                            if (lvl.HasWorkingOrder) { indicator.CancelOrdersAtPrice(lvl.Price); e.Handled = true; }
                            else if (!string.IsNullOrEmpty(lvl.PositionText))
                            {
                                string posText = lvl.PositionText.TrimEnd('L', 'S');
                                if (int.TryParse(posText, out int posQty) && posQty > 0)
                                {
                                    indicator.OrderQuantity = posQty;
                                    e.Handled = true;
                                }
                            }
                        }
                    }));
                execContent.AppendChild(cancelBlk);
                execBorder.AppendChild(execContent);
                execBorder.SetValue(Grid.ColumnProperty, 2);
                lvlGrid.AppendChild(execBorder);

                // 3. APQ COLUMN
                if (indicator.ShowApqColumn)
                {
                    var apqBorder = new FrameworkElementFactory(typeof(Border));
                    apqBorder.SetValue(Border.BorderBrushProperty,    indicator.ColumnBorderColor);
                    apqBorder.SetValue(Border.BorderThicknessProperty,new Thickness(1,0,0,0));
                    apqBorder.SetBinding(Border.BackgroundProperty, new Binding("HasApq")
                    {
                        Converter = new ApqBackgroundConverter()
                    });

                    var apqContent = new FrameworkElementFactory(typeof(Grid));

                    if (indicator.ApqShowBar)
                    {
                        var apqBarBg = new FrameworkElementFactory(typeof(Border));
                        apqBarBg.SetValue(Border.BackgroundProperty, _brushApqBarBg);
                        apqBarBg.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
                        apqBarBg.SetValue(Border.ClipToBoundsProperty, true);
                        apqBarBg.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Stretch);
                        apqBarBg.SetValue(Border.MarginProperty, new Thickness(1,2,1,2));
                        apqBarBg.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));

                        var apqBarFg = new FrameworkElementFactory(typeof(Border));
                        apqBarFg.SetBinding(Border.WidthProperty, new Binding("ApqBarRatio")
                        {
                            Converter = new ApqBarWidthConverter(),
                            ConverterParameter = 0.0
                        });
                        apqBarFg.SetValue(Border.BackgroundProperty, _brushApqBarFg);
                        apqBarFg.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
                        apqBarFg.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Stretch);
                        apqBarFg.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));

                        apqBarBg.AppendChild(apqBarFg);
                        apqContent.AppendChild(apqBarBg);
                    }

                    var apqTxt = new FrameworkElementFactory(typeof(TextBlock));
                    apqTxt.SetBinding(TextBlock.TextProperty, new Binding("ApqValue")
                    {
                        Converter = new ZeroToEmptyConverter()
                    });
                    apqTxt.SetBinding(TextBlock.ForegroundProperty, new MultiBinding
                    {
                        Converter = new ApqTextColorConverter(),
                        Bindings = { new Binding("ApqValue"), new Binding("HasApq") }
                    });
                    apqTxt.SetValue(TextBlock.FontSizeProperty, (double)indicator.ApqTextSize);
                    apqTxt.SetValue(TextBlock.FontWeightProperty, indicator.ApqTextBold ? FontWeights.Bold : FontWeights.Normal);
                    apqTxt.SetValue(TextBlock.FontFamilyProperty, ConsolasFont);
                    apqTxt.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                    apqTxt.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                    apqTxt.SetValue(TextBlock.MarginProperty, new Thickness(1,0,1,0));

                    if (!indicator.ApqShowTextOnHover)
                    {
                        apqTxt.SetValue(TextBlock.VisibilityProperty, Visibility.Visible);
                    }
                    else
                    {
                        apqTxt.SetBinding(TextBlock.VisibilityProperty, new Binding("HasApq")
                        {
                            Converter = new System.Windows.Controls.BooleanToVisibilityConverter()
                        });
                    }

                    apqContent.AppendChild(apqTxt);

                    apqBorder.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,
                        new MouseButtonEventHandler((s, e) => {
                            var lvl = (s as FrameworkElement)?.DataContext as DepthLevel;
                            if (lvl != null && lvl.HasApq)
                            {
                                indicator.CancelOrdersAtPrice(lvl.Price);
                                e.Handled = true;
                            }
                        }));

                    apqBorder.AppendChild(apqContent);
                    apqBorder.SetValue(Grid.ColumnProperty, 3);
                    lvlGrid.AppendChild(apqBorder);
                }
                else
                {
                    var emptyCol = new FrameworkElementFactory(typeof(Border));
                    emptyCol.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
                    emptyCol.SetValue(Grid.ColumnProperty, 3);
                    lvlGrid.AppendChild(emptyCol);
                }

                // 4. BID LIMIT
                var bidGrid = new FrameworkElementFactory(typeof(Border));
                bidGrid.SetValue(Border.BackgroundProperty,    indicator.BidColumnBg);
                bidGrid.SetValue(Border.BorderBrushProperty,   indicator.BidColumnBorder);
                bidGrid.SetValue(Border.BorderThicknessProperty, new Thickness(0,0,0,1));
                bidGrid.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
                var bidContent = new FrameworkElementFactory(typeof(Grid));
                var bidTxt = new FrameworkElementFactory(typeof(TextBlock));
                bidTxt.SetBinding(TextBlock.TextProperty,       new Binding("BidPass") { Converter = new ZeroToEmptyConverter() });
                bidTxt.SetBinding(TextBlock.ForegroundProperty, new Binding("BidPass") { Converter = new BidLimitForegroundConverter(indicator) });
                bidTxt.SetValue(TextBlock.FontSizeProperty,           (double)indicator.BidLimitTextSize);
                bidTxt.SetValue(TextBlock.FontWeightProperty,         indicator.BidLimitTextBold ? FontWeights.Bold : FontWeights.Normal);
                bidTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                bidTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Right);
                bidTxt.SetValue(TextBlock.MarginProperty,             new Thickness(0,0,2,0));
                bidTxt.SetValue(TextBlock.FontFamilyProperty,         ConsolasFont);
                var wBuyTxt = new FrameworkElementFactory(typeof(TextBlock));
                wBuyTxt.SetBinding(TextBlock.TextProperty,      new Binding("WorkingBuyText"));
                wBuyTxt.SetValue(TextBlock.ForegroundProperty,       indicator.WorkingBuyColor);
                wBuyTxt.SetValue(TextBlock.FontWeightProperty,       FontWeights.Bold);
                wBuyTxt.SetValue(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center);
                wBuyTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                wBuyTxt.SetValue(TextBlock.MarginProperty,           new Thickness(2,0,0,0));
                var bidTotalTxt = new FrameworkElementFactory(typeof(TextBlock));
                bidTotalTxt.SetBinding(TextBlock.TextProperty, new Binding("BidTotalText"));
                bidTotalTxt.SetValue(TextBlock.ForegroundProperty,        Brushes.Yellow);
                bidTotalTxt.SetValue(TextBlock.FontSizeProperty,          12.0);
                bidTotalTxt.SetValue(TextBlock.FontWeightProperty,        FontWeights.Bold);
                bidTotalTxt.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                bidTotalTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Right);
                bidTotalTxt.SetValue(TextBlock.MarginProperty,            new Thickness(0,0,2,0));
                bidContent.AppendChild(bidTxt); bidContent.AppendChild(wBuyTxt); bidContent.AppendChild(bidTotalTxt);
                bidGrid.AppendChild(bidContent);
                bidGrid.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,
                    new MouseButtonEventHandler((s,e) => {
                        var lvl = (s as FrameworkElement)?.DataContext as DepthLevel;
                        if (lvl != null) { indicator.PlaceSmartOrder(lvl.Price, NinjaTrader.Cbi.OrderAction.Buy); e.Handled = true; }
                    }));
                bidGrid.SetValue(Grid.ColumnProperty, 4);
                lvlGrid.AppendChild(bidGrid);

                // 5. SELL MKT
                var sellGrid = new FrameworkElementFactory(typeof(Border));
                sellGrid.SetValue(Border.BorderThicknessProperty,new Thickness(0,0,1,1));
                sellGrid.SetValue(Border.BorderBrushProperty,    indicator.SellMktColumnBorder);
                sellGrid.SetBinding(Border.BackgroundProperty,   new Binding("SellMkt") { Converter = new VolumeBgConverter(indicator, true) });
                sellGrid.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
                var sellTxt = new FrameworkElementFactory(typeof(TextBlock));
                sellTxt.SetBinding(TextBlock.TextProperty, new Binding("SellMkt") { Converter = new ZeroToEmptyConverter() });
                sellTxt.SetValue(TextBlock.ForegroundProperty,        indicator.SellMktTextColor);
                sellTxt.SetValue(TextBlock.FontSizeProperty,          (double)indicator.SellMktTextSize);
                sellTxt.SetValue(TextBlock.FontFamilyProperty,        ConsolasFont);
                sellTxt.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                sellTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Right);
                sellTxt.SetValue(TextBlock.MarginProperty,            new Thickness(0,0,2,0));
                sellTxt.SetValue(TextBlock.FontWeightProperty,        indicator.SellMktTextBold ? FontWeights.Bold : FontWeights.Normal);
                sellGrid.AppendChild(sellTxt);
                sellGrid.SetValue(Grid.ColumnProperty, 5);
                lvlGrid.AppendChild(sellGrid);

                // 6. PRICE
                var priceGrid = new FrameworkElementFactory(typeof(Grid));
                priceGrid.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
                priceGrid.SetBinding(Grid.BackgroundProperty, new Binding { Converter = new JigsawPriceBgConverter(indicator) });
                var priceTxt = new FrameworkElementFactory(typeof(TextBlock));
                priceTxt.SetBinding(TextBlock.TextProperty,       new Binding("Price") { StringFormat="{0:F2}" });
                priceTxt.SetBinding(TextBlock.ForegroundProperty, new Binding { Converter = new JigsawPriceFgConverter(indicator) });
                priceTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                priceTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Center);
                priceTxt.SetValue(TextBlock.FontSizeProperty,           (double)indicator.PriceTextSize);
                priceTxt.SetValue(TextBlock.FontFamilyProperty,         ConsolasFont);
                priceTxt.SetValue(TextBlock.FontWeightProperty,         indicator.PriceTextBold ? FontWeights.Bold : FontWeights.Normal);
                priceTxt.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,
                    new MouseButtonEventHandler((s,e) => {
                        var lvl = (s as FrameworkElement)?.DataContext as DepthLevel;
                        if (lvl != null) { indicator.MoveStopLoss(lvl.Price); e.Handled = true; }
                    }));
                priceTxt.AddHandler(UIElement.PreviewMouseRightButtonDownEvent,
                    new MouseButtonEventHandler((s,e) => {
                        var lvl = (s as FrameworkElement)?.DataContext as DepthLevel;
                        if (lvl != null) { indicator.MoveTarget(lvl.Price); e.Handled = true; }
                    }));
                priceGrid.AppendChild(priceTxt);
                priceGrid.SetValue(Grid.ColumnProperty, 6);
                lvlGrid.AppendChild(priceGrid);

                // 7. BUY MKT
                var buyGrid = new FrameworkElementFactory(typeof(Border));
                buyGrid.SetValue(Border.BorderThicknessProperty,new Thickness(0,0,1,1));
                buyGrid.SetValue(Border.BorderBrushProperty,    indicator.BuyMktColumnBorder);
                buyGrid.SetBinding(Border.BackgroundProperty,   new Binding("BuyMkt") { Converter = new VolumeBgConverter(indicator, false) });
                buyGrid.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
                var buyTxt = new FrameworkElementFactory(typeof(TextBlock));
                buyTxt.SetBinding(TextBlock.TextProperty, new Binding("BuyMkt") { Converter = new ZeroToEmptyConverter() });
                buyTxt.SetValue(TextBlock.ForegroundProperty,        indicator.BuyMktTextColor);
                buyTxt.SetValue(TextBlock.FontSizeProperty,          (double)indicator.BuyMktTextSize);
                buyTxt.SetValue(TextBlock.FontFamilyProperty,        ConsolasFont);
                buyTxt.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                buyTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                buyTxt.SetValue(TextBlock.MarginProperty,            new Thickness(2,0,0,0));
                buyTxt.SetValue(TextBlock.FontWeightProperty,        indicator.BuyMktTextBold ? FontWeights.Bold : FontWeights.Normal);
                buyGrid.AppendChild(buyTxt);
                buyGrid.SetValue(Grid.ColumnProperty, 7);
                lvlGrid.AppendChild(buyGrid);

                // 8. ASK LIMIT
                var askGrid = new FrameworkElementFactory(typeof(Border));
                askGrid.SetValue(Border.BackgroundProperty,    indicator.AskColumnBg);
                askGrid.SetValue(Border.BorderBrushProperty,   indicator.AskColumnBorder);
                askGrid.SetValue(Border.BorderThicknessProperty,new Thickness(0,0,0,1));
                askGrid.SetValue(FrameworkElement.CursorProperty,Cursors.Hand);
                var askContent = new FrameworkElementFactory(typeof(Grid));
                var askTxt = new FrameworkElementFactory(typeof(TextBlock));
                askTxt.SetBinding(TextBlock.TextProperty,       new Binding("AskPass") { Converter = new ZeroToEmptyConverter() });
                askTxt.SetBinding(TextBlock.ForegroundProperty, new Binding("AskPass") { Converter = new AskLimitForegroundConverter(indicator) });
                askTxt.SetValue(TextBlock.FontSizeProperty,           (double)indicator.AskLimitTextSize);
                askTxt.SetValue(TextBlock.FontWeightProperty,         indicator.AskLimitTextBold ? FontWeights.Bold : FontWeights.Normal);
                askTxt.SetValue(TextBlock.FontFamilyProperty,         ConsolasFont);
                askTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                askTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                askTxt.SetValue(TextBlock.MarginProperty,             new Thickness(2,0,0,0));
                var wSellTxt = new FrameworkElementFactory(typeof(TextBlock));
                wSellTxt.SetBinding(TextBlock.TextProperty,    new Binding("WorkingSellText"));
                wSellTxt.SetValue(TextBlock.ForegroundProperty,         indicator.WorkingSellColor);
                wSellTxt.SetValue(TextBlock.FontWeightProperty,         FontWeights.Bold);
                wSellTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                wSellTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Right);
                wSellTxt.SetValue(TextBlock.MarginProperty,             new Thickness(0,0,2,0));
                var askTotalTxt = new FrameworkElementFactory(typeof(TextBlock));
                askTotalTxt.SetBinding(TextBlock.TextProperty, new Binding("AskTotalText"));
                askTotalTxt.SetValue(TextBlock.ForegroundProperty,         Brushes.Yellow);
                askTotalTxt.SetValue(TextBlock.FontSizeProperty,           12.0);
                askTotalTxt.SetValue(TextBlock.FontWeightProperty,         FontWeights.Bold);
                askTotalTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                askTotalTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                askTotalTxt.SetValue(TextBlock.MarginProperty,             new Thickness(2,0,0,0));
                askContent.AppendChild(askTxt); askContent.AppendChild(wSellTxt); askContent.AppendChild(askTotalTxt);
                askGrid.AppendChild(askContent);
                askGrid.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,
                    new MouseButtonEventHandler((s,e) => {
                        var lvl = (s as FrameworkElement)?.DataContext as DepthLevel;
                        if (lvl != null) { indicator.PlaceSmartOrder(lvl.Price, NinjaTrader.Cbi.OrderAction.Sell); e.Handled = true; }
                    }));
                askGrid.SetValue(Grid.ColumnProperty, 8);
                lvlGrid.AppendChild(askGrid);

                // 9. M/T RATIO (bar = persistent Volume, color = Takers bias)
                var ldBorder = new FrameworkElementFactory(typeof(Border));
                ldBorder.SetValue(Border.BorderBrushProperty,    indicator.ColumnBorderColor);
                ldBorder.SetValue(Border.BorderThicknessProperty,new Thickness(1,0,0,0));
                if (!indicator.ShowLambdaDeltaRatio) ldBorder.SetValue(FrameworkElement.VisibilityProperty, Visibility.Collapsed);
                var ldGrid = new FrameworkElementFactory(typeof(Grid));
                var ldc1  = new FrameworkElementFactory(typeof(ColumnDefinition));
                ldc1.SetBinding(ColumnDefinition.WidthProperty, new Binding("VolumeProfileRatio") { Converter = new RatioToStarConverter() });
                var ldc2  = new FrameworkElementFactory(typeof(ColumnDefinition));
                ldc2.SetBinding(ColumnDefinition.WidthProperty, new Binding("VolumeProfileRatio") { Converter = new InverseRatioToStarConverter() });
                var ldBarGrid = new FrameworkElementFactory(typeof(Grid));
                ldBarGrid.AppendChild(ldc1); ldBarGrid.AppendChild(ldc2);
                var ldBar = new FrameworkElementFactory(typeof(Border));
                ldBar.SetBinding(Border.BackgroundProperty, new Binding("DeltaCumul") { Converter = new OpacityStatColorConverter(indicator.DeltaBuyColor, indicator.DeltaSellColor, indicator.LdRatioBarOpacity) });
                ldBar.SetValue(Border.MarginProperty, new Thickness(0,4,0,4));
                ldBar.SetValue(Border.OpacityProperty, indicator.LdRatioBarOpacity);
                ldBar.SetValue(Grid.ColumnProperty, 0);
                ldBarGrid.AppendChild(ldBar);
                ldGrid.AppendChild(ldBarGrid);
                var ldTxt = new FrameworkElementFactory(typeof(TextBlock));
                ldTxt.SetBinding(TextBlock.TextProperty, new Binding("LambdaDeltaRatio") { StringFormat="{0:N2}" });
                ldTxt.SetValue(TextBlock.ForegroundProperty,         Brushes.Gray);
                ldTxt.SetValue(TextBlock.FontSizeProperty,           10.0);
                ldTxt.SetValue(TextBlock.MarginProperty,             new Thickness(2,0,0,0));
                ldTxt.SetValue(TextBlock.VerticalAlignmentProperty,  VerticalAlignment.Center);
                ldTxt.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Left);
                ldTxt.SetValue(TextBlock.FontFamilyProperty,         ConsolasFont);
                ldTxt.SetValue(TextBlock.FontWeightProperty,         FontWeights.Normal);
                ldGrid.AppendChild(ldTxt);
                ldBorder.AppendChild(ldGrid);
                ldBorder.SetValue(Grid.ColumnProperty, 9);
                lvlGrid.AppendChild(ldBorder);

                var outer = new FrameworkElementFactory(typeof(Border));
                outer.SetValue(Border.BorderThicknessProperty,new Thickness(0,0,0,1));
                outer.SetValue(Border.BorderBrushProperty,    indicator.RowBorderColor);
                outer.AddHandler(UIElement.MouseEnterEvent, new MouseEventHandler((s, e) =>
                {
                    if ((s as FrameworkElement)?.DataContext is DepthLevel lvl) lvl.IsHovered = true;
                }));
                outer.AddHandler(UIElement.MouseLeaveEvent, new MouseEventHandler((s, e) =>
                {
                    if ((s as FrameworkElement)?.DataContext is DepthLevel lvl) lvl.IsHovered = false;
                }));
                outer.AppendChild(lvlGrid);
                template.VisualTree = outer;
                return template;
            }

            // ── [BUG-1] & [BUG-2] Fixed Update method ────────────────────────
            public void Update(List<DepthLevel> levels, long lambdaVal, long totalDelta, string instrument,
                double lastPrice, double bestBid, double bestAsk)
            {
                // ── Compute totals & set BidTotalText / AskTotalText ──────────
                long sumAsk = 0, sumBid = 0;
                int topmostAsk = -1, bottommostBid = -1;

                // [BUG-2] Clear ALL total texts first — prevents stale text on
                //         rows that are no longer the topmost ask / bottommost bid
                for (int i = 0; i < levels.Count; i++)
                {
                    levels[i].AskTotalText = "";
                    levels[i].BidTotalText = "";
                    sumAsk += levels[i].AskPass;
                    sumBid += levels[i].BidPass;
                    if (topmostAsk < 0 && levels[i].AskPass > 0) topmostAsk = i;
                    if (levels[i].BidPass > 0) bottommostBid = i;
                }

                if (topmostAsk > 0)
                    levels[topmostAsk - 1].AskTotalText = sumAsk > 0 ? sumAsk.ToString() : "";
                if (bottommostBid >= 0 && bottommostBid < levels.Count - 1)
                    levels[bottommostBid + 1].BidTotalText = sumBid > 0 ? sumBid.ToString() : "";

                Dispatcher.InvokeAsync(() =>
                {
                    // [BUG-1] In-place sync — WPF rows are reused, only count changes
                    //         trigger adds/removes; INotifyPropertyChanged handles the rest.
                    while (_domItems.Count > levels.Count)
                        _domItems.RemoveAt(_domItems.Count - 1);
                    for (int i = _domItems.Count; i < levels.Count; i++)
                        _domItems.Add(levels[i]);

                    // Status bar
                    double spread = bestAsk > 0 && bestBid > 0 ? bestAsk - bestBid : 0;
                    _stLastPrice.Text = string.Format("Last: {0:F2}", lastPrice);
                    _stSpread.Text    = spread > 0 ? string.Format("Spread: {0:F2}", spread) : "";
                    _stDelta.Text     = string.Format("Δ: {0:+0;-0;0}", totalDelta);
                    _stLambda.Text    = string.Format("Λ: {0:+0;-0;0}", lambdaVal);

                    // Auto-centre scroll (interpolation fluide)
                    if (innerVertScroll != null && listDOM.ActualHeight > innerVertScroll.ViewportHeight)
                    {
                        double target = (listDOM.ActualHeight - innerVertScroll.ViewportHeight) / 2;
                        double cur   = innerVertScroll.VerticalOffset;
                        double diff  = target - cur;
                        if (Math.Abs(diff) > 2)
                            innerVertScroll.ScrollToVerticalOffset(cur + diff * 0.3);
                        else
                            innerVertScroll.ScrollToVerticalOffset(target);
                    }
                });
            }
        }

        // ── Trading Panel Window ───────────────────────────────────────────────
        public void OpenTradingPanel()
        {
            if (_tradingPanel == null)
            {
                if (ChartControl == null) return;
                ChartControl.Dispatcher.InvokeAsync(() =>
                {
                    _tradingPanel = new TradingPanelWindow(this, (int)TradeWindowWidth, (int)TradeWindowHeight);
                    _tradingPanel.Show();
                });
            }
            else
            {
                _tradingPanel.Dispatcher.Invoke(() =>
                {
                    _tradingPanel.Focus();
                    if (_tradingPanel.WindowState == WindowState.Minimized)
                        _tradingPanel.WindowState = WindowState.Normal;
                });
            }
        }

        public void OnResetAlerts()
        {
            // Print non-bloquant — évite de freezer le thread UI avec MessageBox.Show
            Print("ATAF DOM: Alertes réinitialisées à " + DateTime.Now.ToString("HH:mm:ss"));
        }

        private TradingPanelWindow _tradingPanel;

        public class TradingPanelWindow : Window
        {
            private ATAF_DOM _indicator;
            private ComboBox _cmbAccount;
            private TextBlock _posDisplay;
            private TextBox _txtQty;
            private ComboBox _cmbTif;
            private ComboBox _cmbOcoTarget;
            private ComboBox _cmbOcoStop;
            private bool _isCompact = false;
            private List<UIElement> _extendedSections = new List<UIElement>();
            private Button _toggleBtn;

            public TradingPanelWindow(ATAF_DOM indicator, int winWidth = 370, int winHeight = 220)
            {
                _indicator = indicator;
                Title = "Trading Window";
                Width = winWidth;
                Height = winHeight;
                MinWidth = Math.Max(280, winWidth - 40);
                MinHeight = Math.Max(160, winHeight - 60);
                WindowStyle = WindowStyle.None;
                Background = indicator.TpBgColor;
                ResizeMode = ResizeMode.CanResizeWithGrip;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;

                var chrome = new System.Windows.Shell.WindowChrome
                {
                    CaptionHeight = 0,
                    ResizeBorderThickness = new Thickness(5),
                    CornerRadius = new CornerRadius(6),
                    GlassFrameThickness = new Thickness(0),
                    UseAeroCaptionButtons = false
                };
                System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);

                this.Closed += (s, e) => indicator._tradingPanel = null;
                this.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key == Key.Escape) Close();
                };

                BuildUI();
            }

            private static Brush _sectionBorder = new SolidColorBrush(Color.FromRgb(50, 50, 55));
            private static Brush _labelColor = new SolidColorBrush(Color.FromRgb(160, 160, 170));

            private static FrameworkElement MkSep(double h = 6)
            {
                return new Border { Height = h, Opacity = 0 };
            }

            private static Border MkSection(string title, UIElement content)
            {
                var border = new Border
                {
                    BorderBrush = _sectionBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                    Margin = new Thickness(2, 2, 2, 2),
                    Padding = new Thickness(6, 4, 6, 4)
                };
                var stack = new StackPanel();
                if (!string.IsNullOrEmpty(title))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = title,
                        Foreground = _labelColor,
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                        Margin = new Thickness(0, 0, 0, 4)
                    });
                }
                stack.Children.Add(content);
                border.Child = stack;
                return border;
            }

            private Button TpBtn(string text, double w, Brush bg, Action click)
            {
                var btn = new Button
                {
                    Content = text, Width = w, Height = 24,
                    Background = bg, Foreground = Brushes.White,
                    BorderThickness = new Thickness(1), BorderBrush = Brushes.Black,
                    FontSize = 10, FontWeight = FontWeights.Bold, Cursor = Cursors.Hand,
                    Padding = new Thickness(0), Margin = new Thickness(2, 1, 2, 1)
                };
                btn.Click += (s, e) => click();
                return btn;
            }

            private ComboBox TpCmb(double w)
            {
                return new ComboBox
                {
                    Width = w, Height = 24,
                    Background = Brushes.Black, Foreground = Brushes.White,
                    BorderThickness = new Thickness(1), BorderBrush = _indicator.TpBorderColor,
                    Margin = new Thickness(2, 1, 2, 1),
                    FontSize = 10
                };
            }

            private NinjaTrader.Cbi.Account TpAccount()
            {
                lock (NinjaTrader.Cbi.Account.All)
                    return NinjaTrader.Cbi.Account.All.FirstOrDefault(a => a.Name == _indicator.AccountName);
            }

            private void TpExec(NinjaTrader.Cbi.OrderAction action)
            {
                if (string.IsNullOrEmpty(_indicator.AccountName)) return;
                var acct = TpAccount();
                if (acct == null) return;
                int qty = Math.Max(1, _indicator.OrderQuantity);
                var tif = _indicator.TifSelection == TifMode.Day ? TimeInForce.Day : TimeInForce.Gtc;
                try
                {
                    var order = acct.CreateOrder(_indicator.Instrument, action, OrderType.Market,
                        tif, qty, 0, 0, string.Empty, "ATAF_TP", null);
                    acct.Submit(new[] { order });
                }
                catch { }
            }

            private void BuildUI()
            {
                var root = new Grid();
                root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                // ── Title bar ────────────────────────────────────────────
                var titleBar = new Grid { Background = new SolidColorBrush(Color.FromRgb(12, 12, 14)), Height = 24 };
                titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleText = new TextBlock
                {
                    Text = "TRADE", Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0),
                    FontSize = 10, FontWeight = FontWeights.Bold
                };
                Grid.SetColumn(titleText, 0);
                titleBar.Children.Add(titleText);

                var btnsPanel = new StackPanel { Orientation = Orientation.Horizontal };
                _toggleBtn = new Button
                {
                    Content = "⤢", Background = Brushes.Transparent, Foreground = Brushes.Gray,
                    BorderThickness = new Thickness(0), Width = 22, Height = 24, FontSize = 12,
                    ToolTip = "Mode étendu", Cursor = Cursors.Hand
                };
                _toggleBtn.Click += (s, e) => ToggleCompactMode();
                var closeBtn = new Button
                {
                    Content = "✕", Background = Brushes.Transparent, Foreground = Brushes.Gray,
                    BorderThickness = new Thickness(0), Width = 22, Height = 24, FontSize = 11,
                    Cursor = Cursors.Hand
                };
                closeBtn.Click += (s, e) => Close();
                btnsPanel.Children.Add(_toggleBtn);
                btnsPanel.Children.Add(closeBtn);
                Grid.SetColumn(btnsPanel, 1);
                titleBar.Children.Add(btnsPanel);
                titleBar.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    else DragMove();
                };
                Grid.SetRow(titleBar, 0);
                root.Children.Add(titleBar);

                // ── Content ──────────────────────────────────────────────
                var scroll = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Margin = new Thickness(2)
                };
                var content = new StackPanel { Margin = new Thickness(2) };

                // ═══ SECTION 1: Account + Qty (merged) ═══════════════════
                var topRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                _cmbAccount = new ComboBox
                {
                    Width = 100, Height = 22,
                    Background = Brushes.Black, Foreground = Brushes.White,
                    BorderThickness = new Thickness(1), BorderBrush = _indicator.TpBorderColor,
                    Margin = new Thickness(2, 1, 2, 1), FontSize = 10
                };
                foreach (var acct in NinjaTrader.Cbi.Account.All) _cmbAccount.Items.Add(acct.Name);
                if (_cmbAccount.Items.Count > 0)
                {
                    var name = _indicator.AccountName;
                    _cmbAccount.SelectedItem = _cmbAccount.Items.Contains(name) ? name : _cmbAccount.Items[0];
                }
                _cmbAccount.SelectionChanged += (s, e) =>
                {
                    if (_cmbAccount.SelectedItem != null)
                        _indicator.AccountName = _cmbAccount.SelectedItem.ToString();
                };
                topRow.Children.Add(_cmbAccount);

                topRow.Children.Add(new TextBlock
                {
                    Text = "Pos:", Foreground = _labelColor,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 9,
                    Margin = new Thickness(2, 0, 1, 0)
                });
                _posDisplay = new TextBlock
                {
                    Text = "0", Width = 36, Height = 22,
                    Background = _indicator.TpPosDisplayBg,
                    Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.Bold,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 1, 2, 1),
                    Cursor = Cursors.Hand, ToolTip = "Click to set order qty to position size"
                };
                _posDisplay.MouseLeftButtonDown += (s, e) =>
                {
                    int pos = Math.Abs(_indicator._cachedPosAmt);
                    if (pos > 0) { _indicator.OrderQuantity = pos; _txtQty.Text = pos.ToString(); }
                };
                topRow.Children.Add(_posDisplay);

                topRow.Children.Add(new TextBlock
                {
                    Text = "Qty:", Foreground = _labelColor,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 9,
                    Margin = new Thickness(2, 0, 1, 0)
                });
                _txtQty = new TextBox
                {
                    Width = 32, Height = 22, Text = _indicator.OrderQuantity.ToString(),
                    TextAlignment = TextAlignment.Center,
                    Background = Brushes.Black, Foreground = Brushes.White,
                    BorderThickness = new Thickness(1), BorderBrush = _indicator.TpBorderColor,
                    Margin = new Thickness(1, 1, 2, 1), FontSize = 10,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                _txtQty.TextChanged += (s, e) =>
                { int q; if (int.TryParse(_txtQty.Text, out q) && q > 0) _indicator.OrderQuantity = q; };
                topRow.Children.Add(_txtQty);

                // Quick qty buttons (extended only)
                foreach (int q in new[] { 1, 3, 5, 10 })
                {
                    int qty = q;
                    var qBtn = new Button
                    {
                        Content = q, Width = 22, Height = 22,
                        Background = Brushes.Black, Foreground = Brushes.White,
                        BorderThickness = new Thickness(1), BorderBrush = _indicator.TpBorderColor,
                        FontSize = 8, Cursor = Cursors.Hand, Margin = new Thickness(1, 1, 1, 1),
                        Padding = new Thickness(0)
                    };
                    qBtn.Click += (s, e) => { _indicator.OrderQuantity = qty; _txtQty.Text = qty.ToString(); };
                    qBtn.ToolTip = "Set qty to " + q;
                    _extendedSections.Add(qBtn);
                    topRow.Children.Add(qBtn);
                }

                content.Children.Add(MkSection("COMPTE", topRow));

                // ═══ SECTION 2: Order Type & TIF (extended) ══════════════
                var typeRow = new WrapPanel { Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };

                string[] types = { "Stop", "SL", "Limit", "Auto" };
                for (int i = 0; i < types.Length; i++)
                {
                    int idx = i;
                    var rb = new System.Windows.Controls.RadioButton
                    {
                        Content = types[i], GroupName = "ordType",
                        IsChecked = (int)_indicator.SelectedOrderType == idx,
                        Foreground = Brushes.White, FontSize = 9,
                        Margin = new Thickness(2, 0, 1, 0)
                    };
                    rb.Checked += (s, e) => _indicator.SelectedOrderType = (OrderTypeMode)idx;
                    typeRow.Children.Add(rb);
                }

                typeRow.Children.Add(new Border
                {
                    Width = 1, Height = 16,
                    Background = _sectionBorder,
                    Margin = new Thickness(4, 0, 4, 0)
                });

                typeRow.Children.Add(new TextBlock
                {
                    Text = "TIF:", Foreground = _labelColor,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 9,
                    Margin = new Thickness(0, 0, 1, 0)
                });
                _cmbTif = TpCmb(50);
                _cmbTif.FontSize = 9;
                _cmbTif.Items.Add("DAY"); _cmbTif.Items.Add("GTC");
                _cmbTif.SelectedIndex = _indicator.TifSelection == TifMode.Day ? 0 : 1;
                _cmbTif.SelectionChanged += (s, e) =>
                    _indicator.TifSelection = _cmbTif.SelectedIndex == 0 ? TifMode.Day : TifMode.Gtc;
                typeRow.Children.Add(_cmbTif);

                var typeSection = MkSection("TYPE", typeRow);
                _extendedSections.Add(typeSection);
                content.Children.Add(typeSection);

                // ═══ SECTION 3: Orders - Buy / Sell en 2 colonnes ════════
                var buyColor = _indicator.TpBuyColor;
                var sellColor = _indicator.TpSellColor;

                var orderGrid = new Grid();
                orderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                orderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                orderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var buyPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                buyPanel.Children.Add(new TextBlock
                {
                    Text = "BUY", Foreground = buyColor, FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0),
                    FontSize = 10, Width = 28
                });
                buyPanel.Children.Add(TpBtn("Mkt", 28, buyColor, () => TpExec(NinjaTrader.Cbi.OrderAction.Buy)));
                buyPanel.Children.Add(TpBtn("Ask", 28, buyColor, () => _indicator.PlaceSmartOrder(_indicator.GetBestAsk(), NinjaTrader.Cbi.OrderAction.Buy)));
                buyPanel.Children.Add(TpBtn("Bid", 28, buyColor, () => _indicator.PlaceSmartOrder(_indicator.GetBestBid(), NinjaTrader.Cbi.OrderAction.Buy)));
                Grid.SetColumn(buyPanel, 0);
                orderGrid.Children.Add(buyPanel);

                orderGrid.Children.Add(new Border
                {
                    Width = 1, Height = 20,
                    Background = _sectionBorder,
                    Margin = new Thickness(2, 0, 2, 0)
                });

                var sellPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                sellPanel.Children.Add(new TextBlock
                {
                    Text = "SELL", Foreground = sellColor, FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0),
                    FontSize = 10, Width = 28
                });
                sellPanel.Children.Add(TpBtn("Mkt", 28, sellColor, () => TpExec(NinjaTrader.Cbi.OrderAction.Sell)));
                sellPanel.Children.Add(TpBtn("Bid", 28, sellColor, () => _indicator.PlaceSmartOrder(_indicator.GetBestBid(), NinjaTrader.Cbi.OrderAction.Sell)));
                sellPanel.Children.Add(TpBtn("Ask", 28, sellColor, () => _indicator.PlaceSmartOrder(_indicator.GetBestAsk(), NinjaTrader.Cbi.OrderAction.Sell)));
                Grid.SetColumn(sellPanel, 2);
                orderGrid.Children.Add(sellPanel);

                content.Children.Add(MkSection("ORDERS", orderGrid));

                // ═══ SECTION 4: Protections & OCO (extended) ══════════════
                var utilsRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var s2pBtn = new System.Windows.Controls.Primitives.ToggleButton
                {
                    Content = "S2P", ToolTip = "Stop To Price",
                    Background = Brushes.Transparent, Foreground = Brushes.Gray,
                    BorderThickness = new Thickness(1), BorderBrush = _indicator.TpBorderColor,
                    Padding = new Thickness(2, 1, 2, 1), FontSize = 8, FontWeight = FontWeights.Bold,
                    Cursor = Cursors.Hand, IsChecked = _indicator.S2PActive, Height = 22,
                    Margin = new Thickness(1, 1, 1, 1)
                };
                s2pBtn.Checked += (s, e) => _indicator.S2PActive = true;
                s2pBtn.Unchecked += (s, e) => _indicator.S2PActive = false;
                var s2pBorder = new Border
                {
                    BorderBrush = s2pBtn.IsChecked == true ? new SolidColorBrush(Color.FromRgb(0, 180, 255)) : Brushes.Transparent,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
                    Child = s2pBtn
                };
                s2pBtn.Checked += (s, e) => s2pBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0, 180, 255));
                s2pBtn.Unchecked += (s, e) => s2pBorder.BorderBrush = Brushes.Transparent;

                var l2pBtn = new System.Windows.Controls.Primitives.ToggleButton
                {
                    Content = "L2P", ToolTip = "Limit To Price",
                    Background = Brushes.Transparent, Foreground = Brushes.Gray,
                    BorderThickness = new Thickness(1), BorderBrush = _indicator.TpBorderColor,
                    Padding = new Thickness(2, 1, 2, 1), FontSize = 8, FontWeight = FontWeights.Bold,
                    Cursor = Cursors.Hand, IsChecked = _indicator.L2PActive, Height = 22,
                    Margin = new Thickness(1, 1, 1, 1)
                };
                l2pBtn.Checked += (s, e) => _indicator.L2PActive = true;
                l2pBtn.Unchecked += (s, e) => _indicator.L2PActive = false;
                var l2pBorder = new Border
                {
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
                    Child = l2pBtn
                };
                l2pBtn.Checked += (s, e) => l2pBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0, 180, 255));
                l2pBtn.Unchecked += (s, e) => l2pBorder.BorderBrush = Brushes.Transparent;

                utilsRow.Children.Add(s2pBorder);
                utilsRow.Children.Add(l2pBorder);

                utilsRow.Children.Add(new Border
                {
                    Width = 1, Height = 18,
                    Background = _sectionBorder,
                    Margin = new Thickness(4, 0, 4, 0)
                });

                utilsRow.Children.Add(new TextBlock
                {
                    Text = "Tgt:", Foreground = _labelColor,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 9,
                    Margin = new Thickness(0, 0, 1, 0)
                });
                // IsEditable=true : permet la saisie libre d'un prix OCO (était vide et non éditable)
                _cmbOcoTarget = TpCmb(50);
                _cmbOcoTarget.IsEditable = true;
                _cmbOcoTarget.FontSize = 8;
                _cmbOcoTarget.ToolTip = "Prix Target (saisie libre ou clic sur niveau DOM)";
                utilsRow.Children.Add(_cmbOcoTarget);

                utilsRow.Children.Add(new TextBlock
                {
                    Text = "Stp:", Foreground = _labelColor,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 9,
                    Margin = new Thickness(2, 0, 1, 0)
                });
                // IsEditable=true : même correction pour le Stop OCO
                _cmbOcoStop = TpCmb(50);
                _cmbOcoStop.IsEditable = true;
                _cmbOcoStop.FontSize = 8;
                _cmbOcoStop.ToolTip = "Prix Stop (saisie libre ou clic sur niveau DOM)";
                utilsRow.Children.Add(_cmbOcoStop);

                var ocoSubmit = new Button
                {
                    Content = "▶", Width = 22, Height = 22,
                    Background = new SolidColorBrush(Color.FromRgb(30, 30, 35)),
                    Foreground = new SolidColorBrush(Color.FromRgb(0, 200, 255)),
                    BorderThickness = new Thickness(1), BorderBrush = _sectionBorder,
                    FontSize = 8, FontWeight = FontWeights.Bold, Cursor = Cursors.Hand,
                    Margin = new Thickness(2, 1, 1, 1), Padding = new Thickness(0),
                    ToolTip = "Submit OCO order"
                };
                ocoSubmit.Click += (s, e) =>
                {
                    double t, st;
                    if (double.TryParse(_cmbOcoTarget?.Text, out t) && double.TryParse(_cmbOcoStop?.Text, out st))
                        _indicator.PlaceOCO(t, st);
                };
                utilsRow.Children.Add(ocoSubmit);

                var utilsSection = MkSection("PROTECTIONS", utilsRow);
                _extendedSections.Add(utilsSection);
                content.Children.Add(utilsSection);

                // ═══ SECTION 5: Actions ═══════════════════════════════════
                var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var flatBtn = TpBtn("FLAT", 50, new SolidColorBrush(Color.FromRgb(180, 140, 0)),
                    () => _indicator.Flatten());
                flatBtn.ToolTip = "Close all positions & cancel orders";
                flatBtn.FontSize = 8;
                actionsRow.Children.Add(flatBtn);

                var cancBtn = TpBtn("CANCEL", 55, new SolidColorBrush(Color.FromRgb(180, 80, 0)),
                    () => _indicator.CancelAll());
                cancBtn.ToolTip = "Cancel all working orders";
                cancBtn.FontSize = 8;
                actionsRow.Children.Add(cancBtn);

                actionsRow.Children.Add(new Border
                {
                    Width = 1, Height = 18,
                    Background = _sectionBorder,
                    Margin = new Thickness(4, 0, 4, 0)
                });

                var atmCb = new System.Windows.Controls.CheckBox
                {
                    Content = "ATM", Foreground = Brushes.White,
                    FontSize = 9, Margin = new Thickness(1, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var atmCmb = TpCmb(80);
                atmCmb.FontSize = 9;
                atmCmb.Items.Add("ES 5C"); atmCmb.Items.Add("ES 1C");
                atmCmb.Items.Add("NQ 2C"); atmCmb.Items.Add("Custom");
                atmCb.Checked += (s, e) => atmCmb.IsEnabled = true;
                atmCb.Unchecked += (s, e) => atmCmb.IsEnabled = false;
                atmCmb.IsEnabled = false;
                actionsRow.Children.Add(atmCb);
                actionsRow.Children.Add(atmCmb);

                content.Children.Add(MkSection("ACTIONS", actionsRow));

                scroll.Content = content;
                Grid.SetRow(scroll, 1);
                root.Children.Add(scroll);
                Content = root;
            }

            private void ToggleCompactMode()
            {
                _isCompact = !_isCompact;
                _toggleBtn.Content = _isCompact ? "⤡" : "⤢";
                _toggleBtn.ToolTip = _isCompact ? "Mode étendu" : "Mode compact";
                foreach (var el in _extendedSections)
                    el.Visibility = _isCompact ? Visibility.Collapsed : Visibility.Visible;
                Height = _isCompact ? Math.Min(Height, 240) : Math.Max(Height, 320);
            }
        }

        // ── Value Converters ──────────────────────────────────────────────────
        public class RatioToStarConverter : IValueConverter
        {
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { double r = Math.Max(0, Math.Min(1, (double)v)); return new GridLength(r, GridUnitType.Star); }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class InverseRatioToStarConverter : IValueConverter
        {
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { double r = Math.Max(0, Math.Min(1, (double)v)); return new GridLength(1.0 - r, GridUnitType.Star); }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class OpacityStatColorConverter : IValueConverter
        {
            private readonly Brush buy, sell;
            public OpacityStatColorConverter(Brush b, Brush s, double opacity = 0.4)
            {
                buy  = b != null ? MakeSemiTransparent(b, opacity) : Brushes.Transparent;
                sell = s != null ? MakeSemiTransparent(s, opacity) : Brushes.Transparent;
            }
            private static Brush MakeSemiTransparent(Brush src, double opacity)
            { var c = src.CloneCurrentValue() as Brush; if (c != null) { c.Opacity = opacity; c.Freeze(); } return c ?? Brushes.Transparent; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { long val = (v is long) ? (long)v : 0; return val > 0 ? buy : val < 0 ? sell : Brushes.Transparent; }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class OpacityVolumeColorConverter : IValueConverter
        {
            private readonly Brush buy;
            public OpacityVolumeColorConverter(Brush b, Brush s, double opacity = 0.2)
            { buy = b != null ? MakeSemiTransparent(b, opacity) : Brushes.Transparent; }
            private static Brush MakeSemiTransparent(Brush src, double opacity)
            { var c = src.CloneCurrentValue() as Brush; if (c != null) { c.Opacity = opacity; c.Freeze(); } return c ?? Brushes.Transparent; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { long val = (v is long) ? (long)v : 0; return val > 0 ? buy : Brushes.Transparent; }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class ZeroToEmptyConverter : IValueConverter
        {
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            {
                if (v is long   l && l == 0) return "";
                if (v is int    i && i == 0) return "";
                if (v is double d && d == 0) return "";
                return v?.ToString() ?? "";
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class BidLimitForegroundConverter : IValueConverter
        {
            private readonly ATAF_DOM ind;
            public BidLimitForegroundConverter(ATAF_DOM i) { ind = i; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { long val = v is long l ? l : 0; return ind.BidLimitLargeAmountShow && val >= ind.BidLimitLargeAmount ? ind.BidLimitLargeAmountColor : ind.BidLimitTextColor; }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class AskLimitForegroundConverter : IValueConverter
        {
            private readonly ATAF_DOM ind;
            public AskLimitForegroundConverter(ATAF_DOM i) { ind = i; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { long val = v is long l ? l : 0; return ind.AskLimitLargeAmountShow && val >= ind.AskLimitLargeAmount ? ind.AskLimitLargeAmountColor : ind.AskLimitTextColor; }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class JigsawPriceBgConverter : IValueConverter
        {
            private static readonly Brush _posBg = MakeFrozen(Color.FromRgb(200, 180, 0));
            private static Brush MakeFrozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
            private readonly ATAF_DOM ind;
            public JigsawPriceBgConverter(ATAF_DOM i) { ind = i; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            {
                var lvl = v as DepthLevel;
                if (lvl == null) return ind.PriceBgColor;
                if (!string.IsNullOrEmpty(lvl.PositionText)) return _posBg;
                return lvl.IsLastPrice ? ind.PriceLastBgColor : ind.PriceBgColor;
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class JigsawPriceFgConverter : IValueConverter
        {
            private readonly ATAF_DOM ind;
            public JigsawPriceFgConverter(ATAF_DOM i) { ind = i; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { var lvl = v as DepthLevel; return lvl != null && lvl.IsLastPrice ? ind.PriceLastTextColor : ind.PriceTextColor; }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class HighlightConverter : IValueConverter
        {
            private static Brush HoverBrush() { var b = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)); b.Freeze(); return b; }
            private static readonly Brush _hoverBrush = HoverBrush();
            private readonly ATAF_DOM ind;
            public HighlightConverter(ATAF_DOM i) { ind = i; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            {
                var lvl = v as DepthLevel;
                if (lvl == null) return Brushes.Transparent;
                if (lvl.IsLastPrice) return ind.PriceLastRowColor;
                if (lvl.IsHovered) return _hoverBrush;
                return Brushes.Transparent;
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        public class ApqBackgroundConverter : IValueConverter
        {
            private static readonly Brush _apqBgBrush = MakeFrozen(Color.FromArgb(20, 0, 217, 255));
            private static Brush MakeFrozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            {
                bool hasApq = v is bool b && b;
                return hasApq ? _apqBgBrush : Brushes.Transparent;
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c)
            { throw new NotImplementedException(); }
        }

        public class ApqBarWidthConverter : IValueConverter
        {
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            {
                double ratio = v is double d ? d : 0;
                return Math.Min(ratio, 1.0) * 100.0;
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c)
            { throw new NotImplementedException(); }
        }

        public class ApqTextColorConverter : IMultiValueConverter
        {
            private static readonly Brush _brushClose   = MakeFrozen(Color.FromRgb(46,  204, 113));
            private static readonly Brush _brushDefault = MakeFrozen(Color.FromRgb(0,   217, 255));
            private static readonly Brush _brushFar     = MakeFrozen(Color.FromRgb(255, 165, 0));
            private static Brush MakeFrozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

            public object Convert(object[] values, Type t, object p, System.Globalization.CultureInfo c)
            {
                if (values.Length < 2) return Brushes.Transparent;

                long apq    = values[0] is long l ? l : 0;
                bool hasApq = values[1] is bool b && b;

                if (!hasApq || apq <= 0) return Brushes.Transparent;
                if (apq <= 3)  return _brushClose;
                if (apq <= 20) return _brushDefault;
                return _brushFar;
            }
            public object[] ConvertBack(object v, Type[] t, object p, System.Globalization.CultureInfo c)
            { throw new NotImplementedException(); }
        }

        public class VolumeBgConverter : IValueConverter
        {
            private readonly ATAF_DOM _ind;
            private readonly bool _isSellMkt;
            private readonly ConcurrentDictionary<(byte, Color, double), Brush> _brushCache = new ConcurrentDictionary<(byte, Color, double), Brush>();

            public VolumeBgConverter(ATAF_DOM ind, bool isSellMkt)
            { _ind = ind; _isSellMkt = isSellMkt; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            {
                if (!(v is long val) || val <= 0) return Brushes.Transparent;
                var brush = _isSellMkt ? _ind.SellMktBgColor : _ind.BuyMktBgColor;
                double opacity = _isSellMkt ? _ind.SellMktBgOpacity : _ind.BuyMktBgOpacity;
                var scb = brush as SolidColorBrush;
                if (scb == null) return Brushes.Transparent;
                var col = scb.Color;
                byte alpha = (byte)(Math.Min(1.0, Math.Abs(val) / 100.0) * opacity * 255);
                var key = (alpha, col, opacity);
                if (_brushCache.TryGetValue(key, out Brush cached)) return cached;
                // Purge du cache si trop grand (évite la croissance non bornée sur longue session)
                if (_brushCache.Count >= 512)
                    foreach (var k in _brushCache.Keys.Take(128).ToList())
                        _brushCache.TryRemove(k, out _);
                return _brushCache.GetOrAdd(key, k =>
                {
                    var b = new SolidColorBrush(Color.FromArgb(k.Item1, k.Item2.R, k.Item2.G, k.Item2.B));
                    b.Freeze();
                    return b;
                });
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotImplementedException(); }
        }

        // Kept for potential external use; not used internally any more
        public class StatColorConverter : IValueConverter
        {
            // Brushes statiques frozen — évite new SolidColorBrush() à chaque Convert()
            private static readonly Brush _buy  = MakeFrozen(Color.FromRgb(46,  204, 113));
            private static readonly Brush _sell = MakeFrozen(Color.FromRgb(231,  76,  60));
            private static Brush MakeFrozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            { long val = v is long l ? l : 0; return val > 0 ? _buy : val < 0 ? _sell : (Brush)Brushes.Gray; }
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
		private ATAF_DOM[] cacheATAF_DOM;
		public ATAF_DOM ATAF_DOM(int niveauxDOM, int limitDisplayDepth, int tauxRafraichissementMs, int largeurDashboard, int hauteurDashboard, bool dashboardAlwaysOnTop, bool showLambdaProfile, bool showDeltaProfile, bool showLambdaDeltaRatio, bool showPnLInDollars, bool includeClosedPnL, CompressionValue tickCompression, bool autoCentre, int autoCentreThreshold, bool showApqColumn, TifMode tifSelection, OrderTypeMode selectedOrderType, bool s2PActive, bool l2PActive, string themeName, int lambdaTextSize, bool lambdaTextBold, int deltaTextSize, bool deltaTextBold, int execTextSize, bool execTextBold, int bidLimitTextSize, bool bidLimitTextBold, int bidLimitLargeAmount, bool bidLimitLargeAmountShow, double sellMktBgOpacity, int sellMktTextSize, bool sellMktTextBold, int priceTextSize, bool priceTextBold, double buyMktBgOpacity, int buyMktTextSize, bool buyMktTextBold, int askLimitTextSize, bool askLimitTextBold, int askLimitLargeAmount, bool askLimitLargeAmountShow, int apqTextSize, bool apqTextBold, bool apqShowBar, bool apqShowTextOnHover, bool apqResetOnBidAskChange, int apqResetToleranceMs, double volumeBarOpacity, double statBarOpacity, double ldRatioBarOpacity, double tradeWindowWidth, double tradeWindowHeight)
		{
			return ATAF_DOM(Input, niveauxDOM, limitDisplayDepth, tauxRafraichissementMs, largeurDashboard, hauteurDashboard, dashboardAlwaysOnTop, showLambdaProfile, showDeltaProfile, showLambdaDeltaRatio, showPnLInDollars, includeClosedPnL, tickCompression, autoCentre, autoCentreThreshold, showApqColumn, tifSelection, selectedOrderType, s2PActive, l2PActive, themeName, lambdaTextSize, lambdaTextBold, deltaTextSize, deltaTextBold, execTextSize, execTextBold, bidLimitTextSize, bidLimitTextBold, bidLimitLargeAmount, bidLimitLargeAmountShow, sellMktBgOpacity, sellMktTextSize, sellMktTextBold, priceTextSize, priceTextBold, buyMktBgOpacity, buyMktTextSize, buyMktTextBold, askLimitTextSize, askLimitTextBold, askLimitLargeAmount, askLimitLargeAmountShow, apqTextSize, apqTextBold, apqShowBar, apqShowTextOnHover, apqResetOnBidAskChange, apqResetToleranceMs, volumeBarOpacity, statBarOpacity, ldRatioBarOpacity, tradeWindowWidth, tradeWindowHeight);
		}

		public ATAF_DOM ATAF_DOM(ISeries<double> input, int niveauxDOM, int limitDisplayDepth, int tauxRafraichissementMs, int largeurDashboard, int hauteurDashboard, bool dashboardAlwaysOnTop, bool showLambdaProfile, bool showDeltaProfile, bool showLambdaDeltaRatio, bool showPnLInDollars, bool includeClosedPnL, CompressionValue tickCompression, bool autoCentre, int autoCentreThreshold, bool showApqColumn, TifMode tifSelection, OrderTypeMode selectedOrderType, bool s2PActive, bool l2PActive, string themeName, int lambdaTextSize, bool lambdaTextBold, int deltaTextSize, bool deltaTextBold, int execTextSize, bool execTextBold, int bidLimitTextSize, bool bidLimitTextBold, int bidLimitLargeAmount, bool bidLimitLargeAmountShow, double sellMktBgOpacity, int sellMktTextSize, bool sellMktTextBold, int priceTextSize, bool priceTextBold, double buyMktBgOpacity, int buyMktTextSize, bool buyMktTextBold, int askLimitTextSize, bool askLimitTextBold, int askLimitLargeAmount, bool askLimitLargeAmountShow, int apqTextSize, bool apqTextBold, bool apqShowBar, bool apqShowTextOnHover, bool apqResetOnBidAskChange, int apqResetToleranceMs, double volumeBarOpacity, double statBarOpacity, double ldRatioBarOpacity, double tradeWindowWidth, double tradeWindowHeight)
		{
			if (cacheATAF_DOM != null)
				for (int idx = 0; idx < cacheATAF_DOM.Length; idx++)
					if (cacheATAF_DOM[idx] != null && cacheATAF_DOM[idx].NiveauxDOM == niveauxDOM && cacheATAF_DOM[idx].LimitDisplayDepth == limitDisplayDepth && cacheATAF_DOM[idx].TauxRafraichissementMs == tauxRafraichissementMs && cacheATAF_DOM[idx].LargeurDashboard == largeurDashboard && cacheATAF_DOM[idx].HauteurDashboard == hauteurDashboard && cacheATAF_DOM[idx].DashboardAlwaysOnTop == dashboardAlwaysOnTop && cacheATAF_DOM[idx].ShowLambdaProfile == showLambdaProfile && cacheATAF_DOM[idx].ShowDeltaProfile == showDeltaProfile && cacheATAF_DOM[idx].ShowLambdaDeltaRatio == showLambdaDeltaRatio && cacheATAF_DOM[idx].ShowPnLInDollars == showPnLInDollars && cacheATAF_DOM[idx].IncludeClosedPnL == includeClosedPnL && cacheATAF_DOM[idx].TickCompression == tickCompression && cacheATAF_DOM[idx].AutoCentre == autoCentre && cacheATAF_DOM[idx].AutoCentreThreshold == autoCentreThreshold && cacheATAF_DOM[idx].ShowApqColumn == showApqColumn && cacheATAF_DOM[idx].TifSelection == tifSelection && cacheATAF_DOM[idx].SelectedOrderType == selectedOrderType && cacheATAF_DOM[idx].S2PActive == s2PActive && cacheATAF_DOM[idx].L2PActive == l2PActive && cacheATAF_DOM[idx].ThemeName == themeName && cacheATAF_DOM[idx].LambdaTextSize == lambdaTextSize && cacheATAF_DOM[idx].LambdaTextBold == lambdaTextBold && cacheATAF_DOM[idx].DeltaTextSize == deltaTextSize && cacheATAF_DOM[idx].DeltaTextBold == deltaTextBold && cacheATAF_DOM[idx].ExecTextSize == execTextSize && cacheATAF_DOM[idx].ExecTextBold == execTextBold && cacheATAF_DOM[idx].BidLimitTextSize == bidLimitTextSize && cacheATAF_DOM[idx].BidLimitTextBold == bidLimitTextBold && cacheATAF_DOM[idx].BidLimitLargeAmount == bidLimitLargeAmount && cacheATAF_DOM[idx].BidLimitLargeAmountShow == bidLimitLargeAmountShow && cacheATAF_DOM[idx].SellMktBgOpacity == sellMktBgOpacity && cacheATAF_DOM[idx].SellMktTextSize == sellMktTextSize && cacheATAF_DOM[idx].SellMktTextBold == sellMktTextBold && cacheATAF_DOM[idx].PriceTextSize == priceTextSize && cacheATAF_DOM[idx].PriceTextBold == priceTextBold && cacheATAF_DOM[idx].BuyMktBgOpacity == buyMktBgOpacity && cacheATAF_DOM[idx].BuyMktTextSize == buyMktTextSize && cacheATAF_DOM[idx].BuyMktTextBold == buyMktTextBold && cacheATAF_DOM[idx].AskLimitTextSize == askLimitTextSize && cacheATAF_DOM[idx].AskLimitTextBold == askLimitTextBold && cacheATAF_DOM[idx].AskLimitLargeAmount == askLimitLargeAmount && cacheATAF_DOM[idx].AskLimitLargeAmountShow == askLimitLargeAmountShow && cacheATAF_DOM[idx].ApqTextSize == apqTextSize && cacheATAF_DOM[idx].ApqTextBold == apqTextBold && cacheATAF_DOM[idx].ApqShowBar == apqShowBar && cacheATAF_DOM[idx].ApqShowTextOnHover == apqShowTextOnHover && cacheATAF_DOM[idx].ApqResetOnBidAskChange == apqResetOnBidAskChange && cacheATAF_DOM[idx].ApqResetToleranceMs == apqResetToleranceMs && cacheATAF_DOM[idx].VolumeBarOpacity == volumeBarOpacity && cacheATAF_DOM[idx].StatBarOpacity == statBarOpacity && cacheATAF_DOM[idx].LdRatioBarOpacity == ldRatioBarOpacity && cacheATAF_DOM[idx].TradeWindowWidth == tradeWindowWidth && cacheATAF_DOM[idx].TradeWindowHeight == tradeWindowHeight && cacheATAF_DOM[idx].EqualsInput(input))
						return cacheATAF_DOM[idx];
			return CacheIndicator<ATAF_DOM>(new ATAF_DOM(){ NiveauxDOM = niveauxDOM, LimitDisplayDepth = limitDisplayDepth, TauxRafraichissementMs = tauxRafraichissementMs, LargeurDashboard = largeurDashboard, HauteurDashboard = hauteurDashboard, DashboardAlwaysOnTop = dashboardAlwaysOnTop, ShowLambdaProfile = showLambdaProfile, ShowDeltaProfile = showDeltaProfile, ShowLambdaDeltaRatio = showLambdaDeltaRatio, ShowPnLInDollars = showPnLInDollars, IncludeClosedPnL = includeClosedPnL, TickCompression = tickCompression, AutoCentre = autoCentre, AutoCentreThreshold = autoCentreThreshold, ShowApqColumn = showApqColumn, TifSelection = tifSelection, SelectedOrderType = selectedOrderType, S2PActive = s2PActive, L2PActive = l2PActive, ThemeName = themeName, LambdaTextSize = lambdaTextSize, LambdaTextBold = lambdaTextBold, DeltaTextSize = deltaTextSize, DeltaTextBold = deltaTextBold, ExecTextSize = execTextSize, ExecTextBold = execTextBold, BidLimitTextSize = bidLimitTextSize, BidLimitTextBold = bidLimitTextBold, BidLimitLargeAmount = bidLimitLargeAmount, BidLimitLargeAmountShow = bidLimitLargeAmountShow, SellMktBgOpacity = sellMktBgOpacity, SellMktTextSize = sellMktTextSize, SellMktTextBold = sellMktTextBold, PriceTextSize = priceTextSize, PriceTextBold = priceTextBold, BuyMktBgOpacity = buyMktBgOpacity, BuyMktTextSize = buyMktTextSize, BuyMktTextBold = buyMktTextBold, AskLimitTextSize = askLimitTextSize, AskLimitTextBold = askLimitTextBold, AskLimitLargeAmount = askLimitLargeAmount, AskLimitLargeAmountShow = askLimitLargeAmountShow, ApqTextSize = apqTextSize, ApqTextBold = apqTextBold, ApqShowBar = apqShowBar, ApqShowTextOnHover = apqShowTextOnHover, ApqResetOnBidAskChange = apqResetOnBidAskChange, ApqResetToleranceMs = apqResetToleranceMs, VolumeBarOpacity = volumeBarOpacity, StatBarOpacity = statBarOpacity, LdRatioBarOpacity = ldRatioBarOpacity, TradeWindowWidth = tradeWindowWidth, TradeWindowHeight = tradeWindowHeight }, input, ref cacheATAF_DOM);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.ATAF_DOM ATAF_DOM(int niveauxDOM, int limitDisplayDepth, int tauxRafraichissementMs, int largeurDashboard, int hauteurDashboard, bool dashboardAlwaysOnTop, bool showLambdaProfile, bool showDeltaProfile, bool showLambdaDeltaRatio, bool showPnLInDollars, bool includeClosedPnL, CompressionValue tickCompression, bool autoCentre, int autoCentreThreshold, bool showApqColumn, TifMode tifSelection, OrderTypeMode selectedOrderType, bool s2PActive, bool l2PActive, string themeName, int lambdaTextSize, bool lambdaTextBold, int deltaTextSize, bool deltaTextBold, int execTextSize, bool execTextBold, int bidLimitTextSize, bool bidLimitTextBold, int bidLimitLargeAmount, bool bidLimitLargeAmountShow, double sellMktBgOpacity, int sellMktTextSize, bool sellMktTextBold, int priceTextSize, bool priceTextBold, double buyMktBgOpacity, int buyMktTextSize, bool buyMktTextBold, int askLimitTextSize, bool askLimitTextBold, int askLimitLargeAmount, bool askLimitLargeAmountShow, int apqTextSize, bool apqTextBold, bool apqShowBar, bool apqShowTextOnHover, bool apqResetOnBidAskChange, int apqResetToleranceMs, double volumeBarOpacity, double statBarOpacity, double ldRatioBarOpacity, double tradeWindowWidth, double tradeWindowHeight)
		{
			return indicator.ATAF_DOM(Input, niveauxDOM, limitDisplayDepth, tauxRafraichissementMs, largeurDashboard, hauteurDashboard, dashboardAlwaysOnTop, showLambdaProfile, showDeltaProfile, showLambdaDeltaRatio, showPnLInDollars, includeClosedPnL, tickCompression, autoCentre, autoCentreThreshold, showApqColumn, tifSelection, selectedOrderType, s2PActive, l2PActive, themeName, lambdaTextSize, lambdaTextBold, deltaTextSize, deltaTextBold, execTextSize, execTextBold, bidLimitTextSize, bidLimitTextBold, bidLimitLargeAmount, bidLimitLargeAmountShow, sellMktBgOpacity, sellMktTextSize, sellMktTextBold, priceTextSize, priceTextBold, buyMktBgOpacity, buyMktTextSize, buyMktTextBold, askLimitTextSize, askLimitTextBold, askLimitLargeAmount, askLimitLargeAmountShow, apqTextSize, apqTextBold, apqShowBar, apqShowTextOnHover, apqResetOnBidAskChange, apqResetToleranceMs, volumeBarOpacity, statBarOpacity, ldRatioBarOpacity, tradeWindowWidth, tradeWindowHeight);
		}

		public Indicators.ATAF_DOM ATAF_DOM(ISeries<double> input , int niveauxDOM, int limitDisplayDepth, int tauxRafraichissementMs, int largeurDashboard, int hauteurDashboard, bool dashboardAlwaysOnTop, bool showLambdaProfile, bool showDeltaProfile, bool showLambdaDeltaRatio, bool showPnLInDollars, bool includeClosedPnL, CompressionValue tickCompression, bool autoCentre, int autoCentreThreshold, bool showApqColumn, TifMode tifSelection, OrderTypeMode selectedOrderType, bool s2PActive, bool l2PActive, string themeName, int lambdaTextSize, bool lambdaTextBold, int deltaTextSize, bool deltaTextBold, int execTextSize, bool execTextBold, int bidLimitTextSize, bool bidLimitTextBold, int bidLimitLargeAmount, bool bidLimitLargeAmountShow, double sellMktBgOpacity, int sellMktTextSize, bool sellMktTextBold, int priceTextSize, bool priceTextBold, double buyMktBgOpacity, int buyMktTextSize, bool buyMktTextBold, int askLimitTextSize, bool askLimitTextBold, int askLimitLargeAmount, bool askLimitLargeAmountShow, int apqTextSize, bool apqTextBold, bool apqShowBar, bool apqShowTextOnHover, bool apqResetOnBidAskChange, int apqResetToleranceMs, double volumeBarOpacity, double statBarOpacity, double ldRatioBarOpacity, double tradeWindowWidth, double tradeWindowHeight)
		{
			return indicator.ATAF_DOM(input, niveauxDOM, limitDisplayDepth, tauxRafraichissementMs, largeurDashboard, hauteurDashboard, dashboardAlwaysOnTop, showLambdaProfile, showDeltaProfile, showLambdaDeltaRatio, showPnLInDollars, includeClosedPnL, tickCompression, autoCentre, autoCentreThreshold, showApqColumn, tifSelection, selectedOrderType, s2PActive, l2PActive, themeName, lambdaTextSize, lambdaTextBold, deltaTextSize, deltaTextBold, execTextSize, execTextBold, bidLimitTextSize, bidLimitTextBold, bidLimitLargeAmount, bidLimitLargeAmountShow, sellMktBgOpacity, sellMktTextSize, sellMktTextBold, priceTextSize, priceTextBold, buyMktBgOpacity, buyMktTextSize, buyMktTextBold, askLimitTextSize, askLimitTextBold, askLimitLargeAmount, askLimitLargeAmountShow, apqTextSize, apqTextBold, apqShowBar, apqShowTextOnHover, apqResetOnBidAskChange, apqResetToleranceMs, volumeBarOpacity, statBarOpacity, ldRatioBarOpacity, tradeWindowWidth, tradeWindowHeight);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.ATAF_DOM ATAF_DOM(int niveauxDOM, int limitDisplayDepth, int tauxRafraichissementMs, int largeurDashboard, int hauteurDashboard, bool dashboardAlwaysOnTop, bool showLambdaProfile, bool showDeltaProfile, bool showLambdaDeltaRatio, bool showPnLInDollars, bool includeClosedPnL, CompressionValue tickCompression, bool autoCentre, int autoCentreThreshold, bool showApqColumn, TifMode tifSelection, OrderTypeMode selectedOrderType, bool s2PActive, bool l2PActive, string themeName, int lambdaTextSize, bool lambdaTextBold, int deltaTextSize, bool deltaTextBold, int execTextSize, bool execTextBold, int bidLimitTextSize, bool bidLimitTextBold, int bidLimitLargeAmount, bool bidLimitLargeAmountShow, double sellMktBgOpacity, int sellMktTextSize, bool sellMktTextBold, int priceTextSize, bool priceTextBold, double buyMktBgOpacity, int buyMktTextSize, bool buyMktTextBold, int askLimitTextSize, bool askLimitTextBold, int askLimitLargeAmount, bool askLimitLargeAmountShow, int apqTextSize, bool apqTextBold, bool apqShowBar, bool apqShowTextOnHover, bool apqResetOnBidAskChange, int apqResetToleranceMs, double volumeBarOpacity, double statBarOpacity, double ldRatioBarOpacity, double tradeWindowWidth, double tradeWindowHeight)
		{
			return indicator.ATAF_DOM(Input, niveauxDOM, limitDisplayDepth, tauxRafraichissementMs, largeurDashboard, hauteurDashboard, dashboardAlwaysOnTop, showLambdaProfile, showDeltaProfile, showLambdaDeltaRatio, showPnLInDollars, includeClosedPnL, tickCompression, autoCentre, autoCentreThreshold, showApqColumn, tifSelection, selectedOrderType, s2PActive, l2PActive, themeName, lambdaTextSize, lambdaTextBold, deltaTextSize, deltaTextBold, execTextSize, execTextBold, bidLimitTextSize, bidLimitTextBold, bidLimitLargeAmount, bidLimitLargeAmountShow, sellMktBgOpacity, sellMktTextSize, sellMktTextBold, priceTextSize, priceTextBold, buyMktBgOpacity, buyMktTextSize, buyMktTextBold, askLimitTextSize, askLimitTextBold, askLimitLargeAmount, askLimitLargeAmountShow, apqTextSize, apqTextBold, apqShowBar, apqShowTextOnHover, apqResetOnBidAskChange, apqResetToleranceMs, volumeBarOpacity, statBarOpacity, ldRatioBarOpacity, tradeWindowWidth, tradeWindowHeight);
		}

		public Indicators.ATAF_DOM ATAF_DOM(ISeries<double> input , int niveauxDOM, int limitDisplayDepth, int tauxRafraichissementMs, int largeurDashboard, int hauteurDashboard, bool dashboardAlwaysOnTop, bool showLambdaProfile, bool showDeltaProfile, bool showLambdaDeltaRatio, bool showPnLInDollars, bool includeClosedPnL, CompressionValue tickCompression, bool autoCentre, int autoCentreThreshold, bool showApqColumn, TifMode tifSelection, OrderTypeMode selectedOrderType, bool s2PActive, bool l2PActive, string themeName, int lambdaTextSize, bool lambdaTextBold, int deltaTextSize, bool deltaTextBold, int execTextSize, bool execTextBold, int bidLimitTextSize, bool bidLimitTextBold, int bidLimitLargeAmount, bool bidLimitLargeAmountShow, double sellMktBgOpacity, int sellMktTextSize, bool sellMktTextBold, int priceTextSize, bool priceTextBold, double buyMktBgOpacity, int buyMktTextSize, bool buyMktTextBold, int askLimitTextSize, bool askLimitTextBold, int askLimitLargeAmount, bool askLimitLargeAmountShow, int apqTextSize, bool apqTextBold, bool apqShowBar, bool apqShowTextOnHover, bool apqResetOnBidAskChange, int apqResetToleranceMs, double volumeBarOpacity, double statBarOpacity, double ldRatioBarOpacity, double tradeWindowWidth, double tradeWindowHeight)
		{
			return indicator.ATAF_DOM(input, niveauxDOM, limitDisplayDepth, tauxRafraichissementMs, largeurDashboard, hauteurDashboard, dashboardAlwaysOnTop, showLambdaProfile, showDeltaProfile, showLambdaDeltaRatio, showPnLInDollars, includeClosedPnL, tickCompression, autoCentre, autoCentreThreshold, showApqColumn, tifSelection, selectedOrderType, s2PActive, l2PActive, themeName, lambdaTextSize, lambdaTextBold, deltaTextSize, deltaTextBold, execTextSize, execTextBold, bidLimitTextSize, bidLimitTextBold, bidLimitLargeAmount, bidLimitLargeAmountShow, sellMktBgOpacity, sellMktTextSize, sellMktTextBold, priceTextSize, priceTextBold, buyMktBgOpacity, buyMktTextSize, buyMktTextBold, askLimitTextSize, askLimitTextBold, askLimitLargeAmount, askLimitLargeAmountShow, apqTextSize, apqTextBold, apqShowBar, apqShowTextOnHover, apqResetOnBidAskChange, apqResetToleranceMs, volumeBarOpacity, statBarOpacity, ldRatioBarOpacity, tradeWindowWidth, tradeWindowHeight);
		}
	}
}

#endregion
