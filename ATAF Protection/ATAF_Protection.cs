using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ATAF.Protection
{
    public static class ATAF_Protector
    {
        private static bool _integrityChecked = false;
        private static bool _integrityPassed = false;
        private static bool _tampered = false;
        private static DateTime _lastLicenseCheck = DateTime.MinValue;
        private const int CHECK_INTERVAL_SECONDS = 60;

        private static readonly byte[] EXPECTED_HASH_PART = {
            0xE5, 0x7A, 0x91, 0x3C, 0x6F, 0x8D, 0x2B, 0x44
        };

        public static bool IsTampered
        {
            get { return _tampered; }
        }

        public static bool IsDebuggerAttached()
        {
            try
            {
                if (Debugger.IsAttached) return true;
                if (Debugger.IsLogging()) return true;

                string[] suspiciousProcs = { "dnSpy", "ILSpy", "dotPeek", "de4dot", "ida64", "ida", "x64dbg", "x32dbg", "ollydbg", "ProcessHacker", "CheatEngine", "reshacker", "httppacket", "fiddler" };
                using (var searcher = new ManagementClass("Win32_Process"))
                using (var moc = searcher.GetInstances())
                {
                    foreach (ManagementObject mo in moc)
                    {
                        string name = mo["Name"] as string;
                        if (name == null) continue;
                        string lower = name.ToLowerInvariant();
                        foreach (var bad in suspiciousProcs)
                        {
                            if (lower.Contains(bad.ToLowerInvariant()))
                                return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool CheckAssemblyIntegrity()
        {
            if (_integrityChecked) return _integrityPassed && !_tampered;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                byte[] asmBytes = File.ReadAllBytes(asm.Location);
                if (asmBytes.Length < 10000)
                {
                    _tampered = true;
                    _integrityPassed = false;
                    _integrityChecked = true;
                    return false;
                }
                using (var sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(asmBytes);
                    for (int i = 0; i < EXPECTED_HASH_PART.Length && i < hash.Length; i++)
                    {
                        if (hash[i] != EXPECTED_HASH_PART[i])
                        {
                            _tampered = true;
                            _integrityPassed = false;
                            _integrityChecked = true;
                            return false;
                        }
                    }
                }
                _integrityPassed = true;
                _integrityChecked = true;
                return true;
            }
            catch
            {
                _tampered = true;
                _integrityPassed = false;
                _integrityChecked = true;
                return false;
            }
        }

        public static bool CheckSystemDate()
        {
            try
            {
                DateTime now = DateTime.Now;
                if (now.Year < 2024 || now.Year > 2035) return false;
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("http://www.google.com");
                    req.Method = "HEAD";
                    req.Timeout = 3000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        string dateHeader = resp.Headers["Date"];
                        if (!string.IsNullOrEmpty(dateHeader))
                        {
                            DateTime serverDate;
                            if (DateTime.TryParse(dateHeader, out serverDate))
                            {
                                TimeSpan diff = now - serverDate;
                                if (Math.Abs(diff.TotalHours) > 6)
                                    return false;
                            }
                        }
                    }
                }
                catch { }

                string[] roots = { "C:\\", "D:\\", "E:\\" };
                foreach (string root in roots)
                {
                    if (Directory.Exists(root))
                    {
                        try
                        {
                            DateTime lastWrite = Directory.GetLastWriteTimeUtc(root);
                            TimeSpan diff = now.ToUniversalTime() - lastWrite;
                            if (diff.TotalDays < -1 || diff.TotalDays > 365)
                                return false;
                        }
                        catch { }
                    }
                }
                return true;
            }
            catch { return true; }
        }

        public static void RandomDelay()
        {
            try
            {
                using (var rng = RandomNumberGenerator.Create())
                {
                    byte[] val = new byte[4];
                    rng.GetBytes(val);
                    int ms = (BitConverter.ToInt32(val, 0) % 1000);
                    if (ms < 0) ms = -ms;
                    if (ms > 50) Thread.Sleep(ms);
                }
            }
            catch { }
        }

        public static bool PeriodicCheck(bool licenseResult)
        {
            if (_tampered) return false;
            if (!licenseResult) return false;
            if ((DateTime.Now - _lastLicenseCheck).TotalSeconds < CHECK_INTERVAL_SECONDS)
                return true;
            _lastLicenseCheck = DateTime.Now;
            if (IsDebuggerAttached()) { _tampered = true; return false; }
            if (!CheckAssemblyIntegrity()) return false;
            return true;
        }

        public static void TriggerTamperResponse()
        {
            _tampered = true;
            Interlocked.MemoryBarrier();
            try
            {
                using (var rng = RandomNumberGenerator.Create())
                {
                    byte[] val = new byte[4];
                    rng.GetBytes(val);
                    int ms = (BitConverter.ToInt32(val, 0) % 2000);
                    if (ms < 0) ms = -ms;
                    Thread.Sleep(ms + 500);
                }
            }
            catch { }
        }

        public static void Init()
        {
            _lastLicenseCheck = DateTime.Now;
            CheckAssemblyIntegrity();
            if (IsDebuggerAttached())
            {
                _tampered = true;
            }
        }

        public static string SanitizeMachineId(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "UNKNOWN";
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw.Trim().ToUpperInvariant()));
                return BitConverter.ToString(hash).Replace("-", "").Substring(0, 32);
            }
        }
    }

    public static class ATAF_Encryption
    {
        private static readonly byte[] KEY = {
            0x9C, 0x4A, 0x7E, 0x1B, 0xD3, 0xF6, 0x28, 0x5A,
            0xE1, 0x8C, 0x47, 0xB9, 0x62, 0x3D, 0xA0, 0xF4
        };
        private static readonly byte[] IV = {
            0x1A, 0x5C, 0x93, 0x2E, 0x7B, 0x0D, 0x46, 0x8F,
            0xC4, 0x3E, 0x61, 0x9A, 0x4D, 0x2B, 0xF8, 0x75
        };

        public static string Encrypt(string plainText)
        {
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Key = KEY;
                    aes.IV = IV;
                    using (var encryptor = aes.CreateEncryptor())
                    {
                        byte[] input = Encoding.UTF8.GetBytes(plainText);
                        byte[] output = encryptor.TransformFinalBlock(input, 0, input.Length);
                        return Convert.ToBase64String(output);
                    }
                }
            }
            catch { return plainText; }
        }

        public static string Decrypt(string cipherText)
        {
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Key = KEY;
                    aes.IV = IV;
                    using (var decryptor = aes.CreateDecryptor())
                    {
                        byte[] input = Convert.FromBase64String(cipherText);
                        byte[] output = decryptor.TransformFinalBlock(input, 0, input.Length);
                        return Encoding.UTF8.GetString(output);
                    }
                }
            }
            catch { return ""; }
        }
    }

    public static class ATAF_OnlineValidator
    {
        private const string SERVER_URL = "https://votre-serveur.com/validate.php";
        private const int TIMEOUT_SECONDS = 5;
        private const int CACHE_MINUTES = 60;
        private static bool? _cachedOnlineResult = null;
        private static DateTime _cacheExpiry = DateTime.MinValue;

        public static async Task<bool> ValidateOnline(string licenseId, string machineId, string productId)
        {
            try
            {
                if (_cachedOnlineResult.HasValue && DateTime.Now < _cacheExpiry)
                    return _cachedOnlineResult.Value;

                string url = string.Format(
                    "{0}?id={1}&mid={2}&pid={3}",
                    SERVER_URL,
                    Uri.EscapeDataString(licenseId),
                    Uri.EscapeDataString(machineId),
                    Uri.EscapeDataString(productId)
                );

                using (var web = new WebClient())
                {
                    web.Timeout = TIMEOUT_SECONDS * 1000;
                    string response = await web.DownloadStringTaskAsync(url).ConfigureAwait(false);
                    response = response.Trim().ToUpperInvariant();

                    bool result = response.StartsWith("OK");
                    _cachedOnlineResult = result;
                    _cacheExpiry = DateTime.Now.AddMinutes(CACHE_MINUTES);
                    return result;
                }
            }
            catch
            {
                if (_cachedOnlineResult.HasValue)
                    return _cachedOnlineResult.Value;
                return true;
            }
        }

        public static void InvalidateCache()
        {
            _cachedOnlineResult = null;
            _cacheExpiry = DateTime.MinValue;
        }
    }
}
