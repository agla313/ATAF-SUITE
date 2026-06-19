using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ATAF.LicenseGenerator
{
    public class Product
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string LicenseFile { get; set; }
        public string SubPath { get; set; }
    }

    class Program
    {
        static List<Product> Products;
        static string DocsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        static string NtDir = Path.Combine(DocsDir, "NinjaTrader 8");
        static string DefaultKeyPath = @"C:\Users\agla\Desktop\ATAF_License\RSA_PRIVATE_KEY.xml";
        static string ExeDir;
        static string ConfigFile;

        static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            ExeDir = Path.GetDirectoryName(typeof(Program).Assembly.Location);
            ConfigFile = Path.Combine(ExeDir, "products.json");

            if (!File.Exists(ConfigFile))
            {
                Console.WriteLine("Fichier introuvable : {0}", ConfigFile);
                Console.WriteLine("Placez le fichier products.json a cote de l'exe.");
                Console.ReadKey();
                return;
            }

            string json = File.ReadAllText(ConfigFile, Encoding.UTF8);
            var serializer = new JavaScriptSerializer();
            Products = serializer.Deserialize<List<Product>>(json);

            if (Products == null || Products.Count == 0)
            {
                Console.WriteLine("Aucun produit trouve dans products.json");
                Console.ReadKey();
                return;
            }

            if (args.Length > 0)
                RunCommandLine(args);
            else
                RunInteractive();
        }

        static void RunCommandLine(string[] args)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < args.Length; i += 2)
                if (i + 1 < args.Length) dict[args[i]] = args[i + 1];

            string productId = dict.ContainsKey("-p") ? dict["-p"] : null;
            string machineId = dict.ContainsKey("-m") ? dict["-m"] : GetLocalMachineId();
            string expiry = dict.ContainsKey("-e") ? dict["-e"] : "LIFETIME";
            string keyPath = dict.ContainsKey("-k") ? dict["-k"] : DefaultKeyPath;
            string licId = dict.ContainsKey("-l") ? dict["-l"] : "";

            if (productId == null) { Console.WriteLine("Usage: -p ProductId [-m MachineId] [-e Expiry] [-k KeyPath] [-l LicenseId]"); return; }

            var prod = Products.FirstOrDefault(p => p.Id.Equals(productId, StringComparison.OrdinalIgnoreCase));
            if (prod == null) { Console.WriteLine("Produit inconnu : {0}", productId); return; }

            GenerateLicense(prod, machineId, ParseExpiry(expiry), keyPath, licId);
        }

        static void RunInteractive()
        {
            while (true)
            {
                Console.Clear();
                Console.WriteLine("================================================");
                Console.WriteLine("     ATAF LICENSE GENERATOR v2.0");
                Console.WriteLine("     Generateur universel de licences RSA");
                Console.WriteLine("================================================");
                Console.WriteLine();
                Console.WriteLine("Produits disponibles :");
                for (int i = 0; i < Products.Count; i++)
                    Console.WriteLine("  [{0}] {1,-25} ({2})", i + 1, Products[i].Name, Products[i].Id);
                Console.WriteLine("  [A] Tous les produits");
                Console.WriteLine("  [Q] Quitter");
                Console.WriteLine();
                Console.Write("Choix : ");
                string choice = Console.ReadLine();
                if (choice == null) choice = "Q";
                choice = choice.Trim().ToUpper();

                if (choice == "Q") return;
                if (choice == "" || choice == "A")
                {
                    Console.WriteLine();
                    GenerateAllLicenses();
                    Console.WriteLine();
                    Console.Write("Appuyez sur Entree pour continuer...");
                    Console.ReadLine();
                    continue;
                }

                int idx;
                if (int.TryParse(choice, out idx) && idx >= 1 && idx <= Products.Count)
                {
                    var prod = Products[idx - 1];
                    Console.WriteLine();
                    GenerateSingleMenu(prod);
                    Console.WriteLine();
                    Console.Write("Appuyez sur Entree pour continuer...");
                    Console.ReadLine();
                }
            }
        }

        static void GenerateSingleMenu(Product prod)
        {
            string machineId = GetLocalMachineId();
            Console.WriteLine("Machine ID detectee : {0}", machineId);
            Console.Write("Utiliser cette Machine ID ? (O/n) : ");
            string resp = Console.ReadLine();
            if (resp == null) resp = "";
            resp = resp.Trim().ToUpper();
            if (resp == "N" || resp == "NON")
            {
                Console.Write("Entrer la Machine ID : ");
                machineId = Console.ReadLine();
                if (machineId == null) machineId = "";
                machineId = machineId.Trim();
            }

            Console.Write("Expiration (LIFETIME, 1M, 3M, 6M, 1Y, 2Y, yyyyMMdd) [LIFETIME] : ");
            string expInput = Console.ReadLine();
            if (expInput == null) expInput = "";
            expInput = expInput.Trim();
            if (string.IsNullOrEmpty(expInput)) expInput = "LIFETIME";
            string expiry = ParseExpiry(expInput);

            Console.Write("Chemin cle privee [{0}] : ", DefaultKeyPath);
            string keyPath = Console.ReadLine();
            if (keyPath == null) keyPath = "";
            keyPath = keyPath.Trim();
            if (string.IsNullOrEmpty(keyPath)) keyPath = DefaultKeyPath;

            if (!File.Exists(keyPath))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("Fichier de cle introuvable.");
                Console.ResetColor();
                return;
            }

            Console.Write("License ID (optionnel, pour validation online) : ");
            string licId = Console.ReadLine();
            if (licId == null) licId = "";
            licId = licId.Trim();

            GenerateLicense(prod, machineId, expiry, keyPath, licId);
        }

        static void GenerateAllLicenses()
        {
            string machineId = GetLocalMachineId();
            Console.WriteLine("Machine ID detectee : {0}", machineId);
            Console.Write("Utiliser cette Machine ID ? (O/n) : ");
            string resp = Console.ReadLine();
            if (resp == null) resp = "";
            resp = resp.Trim().ToUpper();
            if (resp == "N" || resp == "NON")
            {
                Console.Write("Entrer la Machine ID : ");
                machineId = Console.ReadLine();
                if (machineId == null) machineId = "";
                machineId = machineId.Trim();
            }

            Console.Write("Expiration (LIFETIME, 1M, 3M, 6M, 1Y, 2Y, yyyyMMdd) [LIFETIME] : ");
            string expInput = Console.ReadLine();
            if (expInput == null) expInput = "";
            expInput = expInput.Trim();
            if (string.IsNullOrEmpty(expInput)) expInput = "LIFETIME";
            string expiry = ParseExpiry(expInput);

            Console.Write("Chemin cle privee [{0}] : ", DefaultKeyPath);
            string keyPath = Console.ReadLine();
            if (keyPath == null) keyPath = "";
            keyPath = keyPath.Trim();
            if (string.IsNullOrEmpty(keyPath)) keyPath = DefaultKeyPath;

            if (!File.Exists(keyPath))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("Fichier de cle introuvable.");
                Console.ResetColor();
                return;
            }

            Console.Write("License ID (optionnel, pour validation online) : ");
            string licId = Console.ReadLine();
            if (licId == null) licId = "";
            licId = licId.Trim();

            foreach (var prod in Products)
                GenerateLicense(prod, machineId, expiry, keyPath, licId);
        }

        static void GenerateLicense(Product prod, string machineId, string expiry, string keyPath, string licId = "")
        {
            Console.WriteLine();
            Console.WriteLine(new string('=', 50));
            Console.WriteLine("  Produit : {0} ({1})", prod.Name, prod.Id);

            string payload = string.Format("{0}|{1}|{2}", prod.Id, machineId, expiry);
            string signedData = payload;
            string prefix = "";
            if (!string.IsNullOrEmpty(licId))
            {
                prefix = licId + "|";
                signedData = licId + "|" + payload;
                Console.WriteLine("  License ID : {0}", licId);
            }

            try
            {
                string keyXml = File.ReadAllText(keyPath, Encoding.UTF8);
                using (var rsa = new RSACryptoServiceProvider(2048))
                {
                    rsa.FromXmlString(keyXml);
                    byte[] dataBytes = Encoding.UTF8.GetBytes(signedData);
                    byte[] signature = rsa.SignData(dataBytes, CryptoConfig.MapNameToOID("SHA256"));
                    bool verified = rsa.VerifyData(dataBytes, CryptoConfig.MapNameToOID("SHA256"), signature);

                    if (!verified)
                    {
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine("  ERREUR : Auto-verification echouee");
                        Console.ResetColor();
                        return;
                    }

                    string sigB64 = Convert.ToBase64String(signature);
                    string licenseContent = string.Format("{0}{1}|{2}", prefix, payload, sigB64);

                    string outputDir = Path.Combine(NtDir, prod.SubPath);
                    Directory.CreateDirectory(outputDir);
                    string outputPath = Path.Combine(outputDir, prod.LicenseFile);
                    File.WriteAllText(outputPath, licenseContent, new UTF8Encoding(false));

                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("  Licence generee : {0}", outputPath);
                    Console.ResetColor();
                    Console.WriteLine("  Signature : {0}...", sigB64.Substring(0, 40));
                }
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("  ERREUR : {0}", ex.Message);
                Console.ResetColor();
            }
        }

        static string GetLocalMachineId()
        {
            try
            {
                using (var mc = new ManagementClass("Win32_ComputerSystemProduct"))
                using (var moc = mc.GetInstances())
                    foreach (ManagementObject mo in moc)
                    {
                        string uuid = mo["UUID"] as string;
                        if (uuid == null) uuid = "";
                        if (!string.IsNullOrEmpty(uuid) && uuid != "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")
                            return uuid.ToUpperInvariant();
                    }
            }
            catch { }

            try
            {
                string cpu = "";
                using (var mc = new ManagementClass("Win32_Processor"))
                using (var moc = mc.GetInstances())
                    foreach (ManagementObject mo in moc)
                    { cpu = mo["ProcessorId"] as string; if (cpu == null) cpu = ""; break; }
                string raw = Environment.MachineName + "|" + cpu;
                using (var sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                    return BitConverter.ToString(hash).Replace("-", "").Substring(0, 32);
                }
            }
            catch { return "UNKNOWN"; }
        }

        static string ParseExpiry(string input)
        {
            switch (input.ToUpperInvariant())
            {
                case "LIFETIME": return "LIFETIME";
                case "1M": return DateTime.Now.AddMonths(1).ToString("yyyyMMdd");
                case "3M": return DateTime.Now.AddMonths(3).ToString("yyyyMMdd");
                case "6M": return DateTime.Now.AddMonths(6).ToString("yyyyMMdd");
                case "1Y": return DateTime.Now.AddYears(1).ToString("yyyyMMdd");
                case "2Y": return DateTime.Now.AddYears(2).ToString("yyyyMMdd");
                default:
                    if (input.Length == 8 && input.All(char.IsDigit)) return input;
                    throw new FormatException(string.Format("Format invalide : {0}", input));
            }
        }
    }
}
