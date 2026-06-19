using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ATAF.LicenseStudio
{
    public class Product
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string LicenseFile { get; set; }
        public string SubPath { get; set; }
    }

    public class MainForm : Form
    {
        private List<Product> _products;
        private CheckedListBox _productList;
        private TextBox _machineIdBox;
        private Button _detectBtn;
        private ComboBox _expiryCombo;
        private DateTimePicker _expiryPicker;
        private TextBox _keyPathBox;
        private Button _browseKeyBtn;
        private TextBox _licenseIdBox;
        private Button _genLicenseIdBtn;
        private Button _generateBtn;
        private Button _selectAllBtn;
        private Button _deselectAllBtn;
        private RichTextBox _logBox;
        private Label _statusLabel;

        private string _docsDir;
        private string _ntDir;
        private string _exeDir;
        private string _configFile;

        public MainForm()
        {
            _docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            _ntDir = Path.Combine(_docsDir, "NinjaTrader 8");
            _exeDir = Path.GetDirectoryName(typeof(MainForm).Assembly.Location);
            _configFile = Path.Combine(_exeDir, "products.json");

            LoadProducts();
            InitializeComponent();
            LoadDefaults();
        }

        private void LoadProducts()
        {
            _products = new List<Product>();
            if (File.Exists(_configFile))
            {
                try
                {
                    string json = File.ReadAllText(_configFile, Encoding.UTF8);
                    var ser = new JavaScriptSerializer();
                    _products = ser.Deserialize<List<Product>>(json);
                }
                catch { }
            }
            if (_products == null || _products.Count == 0)
            {
                _products = new List<Product>
                {
                    new Product { Id = "ATAF_TAPE_V31", Name = "ATAF Tape", LicenseFile = "ATAF_TAPE_License.lic", SubPath = "templates" },
                    new Product { Id = "ATAF_PM_V31", Name = "ATAF PowerMeter", LicenseFile = "ATAF_PM_License.lic", SubPath = "templates" },
                    new Product { Id = "ATAF_DOM_V31", Name = "ATAF DOM", LicenseFile = "ATAF_DOM_License.lic", SubPath = "templates" },
                    new Product { Id = "ATAF_DEPTH_V31", Name = "ATAF Depth", LicenseFile = "ATAF_DEPTH_License.lic", SubPath = "templates" },
                    new Product { Id = "ATAF_GEX_V31", Name = "ATAF GEX v6", LicenseFile = "ATAF_GEX_License.lic", SubPath = "templates" },
                    new Product { Id = "ATAF_TRIGGER_V31", Name = "ATAF Trigger v3", LicenseFile = "ATAF_Trigger_License.lic", SubPath = "templates" },
                    new Product { Id = "PULSE_OF_V31_JIGSAW", Name = "Pulse OF V3.1", LicenseFile = "PulseOF_License.lic", SubPath = "Pulse_OF_Data" },
                    new Product { Id = "PULSE_OF_V33_JIGSAW", Name = "Pulse OF V3.3", LicenseFile = "PulseOF_License.lic", SubPath = "Pulse_OF_Data" },
                };
            }
        }

        private void InitializeComponent()
        {
            Text = "ATAF License Studio v2.0";
            Size = new Size(700, 650);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(30, 30, 30);
            ForeColor = Color.White;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var mainPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(15),
                BackColor = Color.FromArgb(30, 30, 30),
                ColumnCount = 2,
                RowCount = 7,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));

            int row = 0;

            // ── Products ──
            AddLabel(mainPanel, "Produits :", row, 0);
            var prodPanel = new Panel { Dock = DockStyle.Fill };
            _productList = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(50, 50, 50),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.None,
                CheckOnClick = true,
                Font = new Font("Consolas", 10)
            };
            foreach (var p in _products)
                _productList.Items.Add(string.Format("{0} ({1})", p.Name, p.Id), false);

            var btnPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 30 };
            _selectAllBtn = new Button { Text = "Tout", Width = 60, Height = 25, BackColor = Color.FromArgb(70, 70, 70), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            _deselectAllBtn = new Button { Text = "Rien", Width = 60, Height = 25, BackColor = Color.FromArgb(70, 70, 70), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            _selectAllBtn.Click += (s, e) => { for (int i = 0; i < _productList.Items.Count; i++) _productList.SetItemChecked(i, true); };
            _deselectAllBtn.Click += (s, e) => { for (int i = 0; i < _productList.Items.Count; i++) _productList.SetItemChecked(i, false); };
            btnPanel.Controls.Add(_selectAllBtn);
            btnPanel.Controls.Add(_deselectAllBtn);

            prodPanel.Controls.Add(_productList);
            prodPanel.Controls.Add(btnPanel);
            mainPanel.Controls.Add(prodPanel, 1, row);
            mainPanel.SetColumnSpan(prodPanel, 2);
            mainPanel.SetRowSpan(prodPanel, 3);
            row += 3;

            // ── Machine ID ──
            AddLabel(mainPanel, "Machine ID :", row, 0);
            var midPanel = new FlowLayoutPanel { Dock = DockStyle.Fill };
            _machineIdBox = new TextBox
            {
                Width = 300,
                BackColor = Color.FromArgb(50, 50, 50),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10)
            };
            _detectBtn = new Button
            {
                Text = "Détecter",
                Width = 80,
                Height = 25,
                BackColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _detectBtn.Click += (s, e) => _machineIdBox.Text = GetLocalMachineId();
            midPanel.Controls.Add(_machineIdBox);
            midPanel.Controls.Add(_detectBtn);
            mainPanel.Controls.Add(midPanel, 1, row);
            mainPanel.SetColumnSpan(midPanel, 2);
            row++;

            // ── Expiry ──
            AddLabel(mainPanel, "Expiration :", row, 0);
            var expPanel = new FlowLayoutPanel { Dock = DockStyle.Fill };
            _expiryCombo = new ComboBox
            {
                Width = 150,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(50, 50, 50),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _expiryCombo.Items.AddRange(new[] { "LIFETIME", "1 mois", "3 mois", "6 mois", "1 an", "2 ans", "Date personnalisée" });
            _expiryCombo.SelectedIndex = 0;
            _expiryPicker = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyyMMdd",
                Visible = false,
                Width = 120,
                BackColor = Color.FromArgb(50, 50, 50),
                ForeColor = Color.White
            };
            _expiryCombo.SelectedIndexChanged += (s, e) => _expiryPicker.Visible = (_expiryCombo.SelectedIndex == 6);
            expPanel.Controls.Add(_expiryCombo);
            expPanel.Controls.Add(_expiryPicker);
            mainPanel.Controls.Add(expPanel, 1, row);
            mainPanel.SetColumnSpan(expPanel, 2);
            row++;

            // ── Private key ──
            AddLabel(mainPanel, "License ID :", row, 0);
            var licIdPanel = new FlowLayoutPanel { Dock = DockStyle.Fill };
            _licenseIdBox = new TextBox
            {
                Width = 300,
                BackColor = Color.FromArgb(50, 50, 50),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9)
            };
            _genLicenseIdBtn = new Button
            {
                Text = "Générer",
                Width = 70,
                Height = 25,
                BackColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _genLicenseIdBtn.Click += (s, e) =>
            {
                _licenseIdBox.Text = "LICID-" + Guid.NewGuid().ToString("N").Substring(0, 13).ToUpperInvariant();
            };
            licIdPanel.Controls.Add(_licenseIdBox);
            licIdPanel.Controls.Add(_genLicenseIdBtn);
            mainPanel.Controls.Add(licIdPanel, 1, row);
            mainPanel.SetColumnSpan(licIdPanel, 2);
            row++;

            // ── Private key ──
            AddLabel(mainPanel, "Clé privée :", row, 0);
            var keyPanel = new FlowLayoutPanel { Dock = DockStyle.Fill };
            string defaultKey = @"C:\Users\agla\Desktop\ATAF_License\RSA_PRIVATE_KEY.xml";
            _keyPathBox = new TextBox
            {
                Width = 300,
                Text = defaultKey,
                BackColor = Color.FromArgb(50, 50, 50),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9)
            };
            _browseKeyBtn = new Button
            {
                Text = "...",
                Width = 30,
                Height = 25,
                BackColor = Color.FromArgb(70, 70, 70),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _browseKeyBtn.Click += (s, e) =>
            {
                var dlg = new OpenFileDialog { Filter = "XML files|*.xml|All files|*.*", FileName = _keyPathBox.Text };
                if (dlg.ShowDialog() == DialogResult.OK) _keyPathBox.Text = dlg.FileName;
            };
            keyPanel.Controls.Add(_keyPathBox);
            keyPanel.Controls.Add(_browseKeyBtn);
            mainPanel.Controls.Add(keyPanel, 1, row);
            mainPanel.SetColumnSpan(keyPanel, 2);
            row++;

            // ── Generate ──
            _generateBtn = new Button
            {
                Text = "GÉNÉRER LES LICENCES",
                Height = 40,
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(0, 120, 200),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 12, FontStyle.Bold)
            };
            _generateBtn.Click += Generate_Click;
            mainPanel.Controls.Add(_generateBtn, 0, row);
            mainPanel.SetColumnSpan(_generateBtn, 2);
            row++;

            // ── Status ──
            _statusLabel = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(0, 200, 100),
                Font = new Font("Segoe UI", 10, FontStyle.Bold),
                Text = "Prêt"
            };
            mainPanel.Controls.Add(_statusLabel, 0, row);
            mainPanel.SetColumnSpan(_statusLabel, 2);
            row++;

            // ── Log ──
            _logBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(20, 20, 20),
                ForeColor = Color.FromArgb(200, 200, 200),
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9),
                ReadOnly = true,
                WordWrap = false
            };
            mainPanel.Controls.Add(_logBox, 0, row);
            mainPanel.SetColumnSpan(_logBox, 2);
            mainPanel.SetRowSpan(_logBox, 2);

            Controls.Add(mainPanel);
        }

        private void AddLabel(TableLayoutPanel panel, string text, int row, int col)
        {
            var lbl = new Label
            {
                Text = text,
                Dock = DockStyle.Left,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10, FontStyle.Bold),
                AutoSize = true
            };
            panel.Controls.Add(lbl, col, row);
        }

        private void LoadDefaults()
        {
            _machineIdBox.Text = GetLocalMachineId();
            Log("ATAF License Studio v2.0 démarré.");
            Log(string.Format("Produits chargés : {0}", _products.Count));
            Log(string.Format("Machine ID : {0}", _machineIdBox.Text));
        }

        private void Generate_Click(object sender, EventArgs e)
        {
            _logBox.Clear();
            _statusLabel.Text = "Génération en cours...";
            _statusLabel.ForeColor = Color.Yellow;
            Application.DoEvents();

            string keyPath = _keyPathBox.Text.Trim();
            if (!File.Exists(keyPath))
            {
                LogError("Fichier de clé introuvable : " + keyPath);
                _statusLabel.Text = "ERREUR : clé introuvable";
                _statusLabel.ForeColor = Color.Red;
                return;
            }

            string machineId = _machineIdBox.Text.Trim();
            if (string.IsNullOrEmpty(machineId))
            {
                LogError("Machine ID vide.");
                _statusLabel.Text = "ERREUR : Machine ID requis";
                _statusLabel.ForeColor = Color.Red;
                return;
            }

            string expiry = ParseExpiry();
            string keyXml;
            try { keyXml = File.ReadAllText(keyPath, Encoding.UTF8); }
            catch (Exception ex) { LogError("Erreur lecture clé : " + ex.Message); return; }

            bool anySelected = false;
            int success = 0, failed = 0;

            for (int i = 0; i < _productList.Items.Count; i++)
            {
                if (!_productList.GetItemChecked(i)) continue;
                anySelected = true;
                var prod = _products[i];

                string licId = _licenseIdBox.Text.Trim();
                string payload = string.Format("{0}|{1}|{2}", prod.Id, machineId, expiry);
                string signedData = payload;
                string prefix = "";
                if (!string.IsNullOrEmpty(licId))
                {
                    prefix = licId + "|";
                    signedData = licId + "|" + payload;
                }
                Log(string.Format("[{0}] Génération...", prod.Name));

                try
                {
                    using (var rsa = new RSACryptoServiceProvider(2048))
                    {
                        rsa.FromXmlString(keyXml);
                        byte[] dataBytes = Encoding.UTF8.GetBytes(signedData);
                        byte[] signature = rsa.SignData(dataBytes, CryptoConfig.MapNameToOID("SHA256"));
                        bool verified = rsa.VerifyData(dataBytes, CryptoConfig.MapNameToOID("SHA256"), signature);

                        if (!verified) { LogError("  Échec auto-vérification"); failed++; continue; }

                        string sigB64 = Convert.ToBase64String(signature);
                        string licenseContent = string.Format("{0}{1}|{2}", prefix, payload, sigB64);

                        string outputDir = Path.Combine(_ntDir, prod.SubPath);
                        Directory.CreateDirectory(outputDir);
                        string outputPath = Path.Combine(outputDir, prod.LicenseFile);
                        File.WriteAllText(outputPath, licenseContent, new UTF8Encoding(false));

                        LogSuccess(string.Format("  ✓ {0}", outputPath));
                        success++;
                    }
                }
                catch (Exception ex) { LogError(string.Format("  Échec : {0}", ex.Message)); failed++; }
            }

            if (!anySelected)
            {
                LogError("Aucun produit sélectionné.");
                _statusLabel.Text = "ERREUR : sélectionnez un produit";
                _statusLabel.ForeColor = Color.Red;
                return;
            }

            _statusLabel.Text = string.Format("Terminé : {0} succès, {1} échecs", success, failed);
            _statusLabel.ForeColor = (failed == 0) ? Color.FromArgb(0, 200, 100) : Color.Orange;
        }

        private string ParseExpiry()
        {
            switch (_expiryCombo.SelectedIndex)
            {
                case 0: return "LIFETIME";
                case 1: return DateTime.Now.AddMonths(1).ToString("yyyyMMdd");
                case 2: return DateTime.Now.AddMonths(3).ToString("yyyyMMdd");
                case 3: return DateTime.Now.AddMonths(6).ToString("yyyyMMdd");
                case 4: return DateTime.Now.AddYears(1).ToString("yyyyMMdd");
                case 5: return DateTime.Now.AddYears(2).ToString("yyyyMMdd");
                case 6: return _expiryPicker.Value.ToString("yyyyMMdd");
                default: return "LIFETIME";
            }
        }

        private string GetLocalMachineId()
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

        private void Log(string msg) { _logBox.AppendText(msg + "\n"); _logBox.ScrollToCaret(); }
        private void LogSuccess(string msg)
        {
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.SelectionLength = 0;
            _logBox.SelectionColor = Color.LightGreen;
            _logBox.AppendText(msg + "\n");
            _logBox.ScrollToCaret();
        }
        private void LogError(string msg)
        {
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.SelectionLength = 0;
            _logBox.SelectionColor = Color.OrangeRed;
            _logBox.AppendText(msg + "\n");
            _logBox.ScrollToCaret();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
