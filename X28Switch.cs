using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace X28Switch {
    public class RouterException : Exception { public RouterException(string text) : base(text) {} }
    public class OperatorState {
        public int Mode; public string Operator; public string Radio; public string Raw;
        public static OperatorState Parse(string raw) {
            var m = Regex.Match(raw, @"\+COPS:\s*(\d+)(?:\s*,\s*\d+\s*,\s*['"" ]?([^'"",\r\n]+)['""]?(?:\s*,\s*(\d+))?)?");
            if (!m.Success) throw new RouterException("Could not recognize the network status response.");
            return new OperatorState { Mode = int.Parse(m.Groups[1].Value), Operator = m.Groups[2].Value.Trim(), Radio = m.Groups[3].Value, Raw = raw.Trim() };
        }
        public string Name { get {
            if (Operator == "43211" || Operator.IndexOf("MCI", StringComparison.OrdinalIgnoreCase) >= 0) return "MCI (Hamrah-e Aval)";
            if (Operator == "43235" || Operator.IndexOf("Irancell", StringComparison.OrdinalIgnoreCase) >= 0) return "Irancell";
            if (Operator == "43220" || Operator.IndexOf("Rightel", StringComparison.OrdinalIgnoreCase) >= 0) return "Rightel";
            return string.IsNullOrEmpty(Operator) ? "Network registration not confirmed" : Operator;
        }}
        public bool Matches(string target) {
            if (target == "auto") return Mode == 0 && !string.IsNullOrEmpty(Operator);
            return Mode == 1 && (Operator == target || (target == "43211" && Name.Contains("MCI")) || (target == "43235" && Name.Contains("Irancell")) || (target == "43220" && Name == "Rightel"));
        }
        public string Description { get { return Name + "   |   " + (Mode == 0 ? "Automatic" : Mode == 1 ? "Manual selection" : "Mode " + Mode); } }
    }
    public sealed class RouterClient : IDisposable {
        readonly HttpClient http; readonly JavaScriptSerializer json = new JavaScriptSerializer();
        string session = "", token = ""; public bool Authenticated { get; private set; }
        public static Uri ValidateAddress(string address) {
            Uri uri; IPAddress ip;
            if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out uri) || uri.Scheme != "http" || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "" || uri.AbsolutePath != "/" || !IPAddress.TryParse(uri.Host, out ip))
                throw new RouterException("Enter a local router address, such as http://192.168.70.1.");
            var b = ip.GetAddressBytes();
            if (b.Length != 4 || !(b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)))
                throw new RouterException("Only private LAN IPv4 addresses are allowed.");
            return uri;
        }
        public RouterClient(string address) : this(address, new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false }) {}
        internal RouterClient(string address, HttpMessageHandler handler) {
            var uri = ValidateAddress(address);
            http = new HttpClient(handler);
            http.BaseAddress = uri; http.Timeout = TimeSpan.FromSeconds(100);
            http.DefaultRequestHeaders.Referrer = new Uri(uri, "index.html");
            http.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
            http.DefaultRequestHeaders.ExpectContinue = false;
            http.DefaultRequestHeaders.ConnectionClose = true;
        }
        static string Value(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : ""; }
        async Task<Dictionary<string, object>> Request(int cmd, string method, Dictionary<string, object> extra, int timeoutSeconds = 12) {
            var payload = new Dictionary<string, object> { {"cmd", cmd}, {"method", method}, {"sessionId", session}, {"language", "EN"} };
            if (method == "POST" && token != "") payload["token"] = token;
            if (extra != null) foreach (var pair in extra) payload[pair.Key] = pair.Value;
            try {
                using (var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
                using (var content = new StringContent(json.Serialize(payload), Encoding.UTF8, "application/x-www-form-urlencoded"))
                using (var response = await http.PostAsync("cgi-bin/http.cgi", content, cancellation.Token)) {
                    if (!response.IsSuccessStatusCode) throw new RouterException("Router HTTP response: " + (int)response.StatusCode);
                    var body = await response.Content.ReadAsStringAsync();
                    if (body.Length > 1000000) throw new RouterException("The router response is too large.");
                    Dictionary<string, object> result;
                    try { result = json.Deserialize<Dictionary<string, object>>(body); }
                    catch { throw new RouterException("The router API did not return valid JSON."); }
                    if (result == null) throw new RouterException("The API response is empty.");
                    var message = Value(result, "message");
                    if (message == "NO_AUTH" || message == "LOGIN_TIMEOUT") { Authenticated = false; throw new RouterException("Your session has expired. Please sign in again."); }
                    if (Value(result, "login_fail") == "fail" || Value(result, "login_fail2") == "fail")
                        throw new RouterException("Sign-in was rejected or temporarily locked. Check your password. No automatic retry.");
                    if (Value(result, "success").ToLowerInvariant() != "true" || Value(result, "cmd") != cmd.ToString())
                        throw new RouterException("The API rejected the request (command " + cmd + ").");
                    return result;
                }
            } catch (TaskCanceledException) { throw new RouterException("The router response timed out. The command outcome may be unknown."); }
            catch (HttpRequestException ex) {
                Exception cause=ex; while(cause.InnerException != null) cause=cause.InnerException;
                throw new RouterException("Connection error at command " + cmd + ": " + cause.Message);
            }
        }
        public async Task Login(string username, string password) {
            Authenticated = false; session = ""; token = "";
            var challenge = await Request(232, "GET", null);
            var nonce = Value(challenge, "token");
            if (nonce == "") throw new RouterException("No sign-in token was received.");
            int elapsed;
            if (Value(challenge, "buffer") == "0" && int.TryParse(Value(challenge, "netx_login_time"), out elapsed) && elapsed >= 0 && elapsed < 180)
                throw new RouterException("Sign-in is temporarily locked. Wait " + (180 - elapsed) + " seconds.");
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(nonce + password))).Replace("-", "").ToLowerInvariant();
            var login = await Request(100, "POST", new Dictionary<string, object> {
                {"sessionId", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")}, {"username", username}, {"passwd", hash}, {"isAutoUpgrade", "0"}, {"subcmd", 0}
            });
            session = Value(login, "sessionId");
            if (session == "") throw new RouterException("Sign-in returned no session ID.");
            Authenticated = true;
        }
        async Task<string> SendAT(string command, bool selection = false) {
            if (!Authenticated) throw new RouterException("Sign in to the router first.");
            var fresh = await Request(233, "GET", null);
            token = Value(fresh, "token");
            if (token == "") throw new RouterException("No command token was received.");
            var result = await Request(270, "POST", new Dictionary<string, object> { {"atInfo", Convert.ToBase64String(Encoding.ASCII.GetBytes(command))} }, selection ? 100 : 12);
            var raw = Value(result, "flag");
            if (Regex.IsMatch(raw, @"(?im)^\s*(?:ERROR|\+CME ERROR|\+CMS ERROR)")) throw new RouterException("The radio module rejected the command: " + raw.Trim());
            return raw;
        }
        public async Task<OperatorState> ReadState() { return OperatorState.Parse(await SendAT("AT+COPS?")); }
        public async Task Select(string target) {
            string command;
            if (target == "auto") command = "AT+COPS=0";
            else if (target == "43211" || target == "43235" || target == "43220") command = "AT+COPS=1,2,\"" + target + "\"";
            else throw new ArgumentException("Unsupported operator");
            var raw = await SendAT(command, true);
            if (!Regex.IsMatch(raw, @"(?im)^\s*OK\s*$")) throw new RouterException("No OK confirmation was received. Check the actual network status.");
        }
        public void Dispose() { http.Dispose(); session = ""; token = ""; Authenticated = false; }
    }
    public static class Settings {
        static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "X28NetworkSwitch");
        static readonly string FilePath = Path.Combine(DirectoryPath, "settings.json");
        public static Dictionary<string,string> Load() {
            try { return new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(FilePath, Encoding.UTF8)); } catch { return new Dictionary<string,string>(); }
        }
        public static string Password(Dictionary<string,string> d) {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(d["secret"]), null, DataProtectionScope.CurrentUser)); } catch { return ""; }
        }
        public static void Save(string address, string user, string password, bool remember) {
            var d = new Dictionary<string,string> { {"address", address}, {"user", user} };
            if (remember) d["secret"] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(d), Encoding.UTF8);
        }
        public static void Proof(OperatorState state, string action) {
            try {
                Directory.CreateDirectory(DirectoryPath);
                File.WriteAllText(Path.Combine(DirectoryPath,"last-check.json"), new JavaScriptSerializer().Serialize(new { timestamp = DateTimeOffset.Now.ToString("o"), action = action, mode = state.Mode, network = state.Operator, radio = state.Radio, raw = state.Raw }), Encoding.UTF8);
            } catch { }
        }
    }
    public class AboutForm : Form {
        public AboutForm() {
            Text = "About X28 Network Switch"; ClientSize = new Size(640, 580);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            Font = new Font("Segoe UI", 10); BackColor = Color.FromArgb(246,248,250);
            AutoScaleMode = AutoScaleMode.Dpi;
            Controls.Add(new Label { Text = "Why this tool exists", Font = new Font("Segoe UI", 18, FontStyle.Bold), Bounds = new Rectangle(26,18,588,42) });
            var body = new Label {
                Bounds = new Rectangle(26,76,588,424), BackColor = BackColor, Font = Font,
                Text = "THE PROBLEM\r\n" +
                    "In our tests, host-network changes requested through Shatel Mobile did not take effect while the SIM was in a ZLT X28. The same process worked when the SIM was moved to a phone. Moving the SIM each time was impractical.\r\n\r\n" +
                    "THE WORKAROUND\r\n" +
                    "Direct AT network-selection commands worked on this router. This tool offers MCI, Irancell, Rightel and Automatic buttons, without opening the router panel or moving the SIM. It sends the request through the router's local API, then reads the actual network selection to check the result.\r\n\r\n" +
                    "WHAT TO EXPECT\r\n" +
                    "This is a practical workaround, not a confirmed diagnosis or a firmware fix. The API was verified on this X28 with firmware 1.5.0. Rightel support has been tested with simulated responses; a live Rightel connection has not been verified. Network availability and SIM permissions still apply. Switching may interrupt internet service. Automatic selection lets the SIM and network choose the operator."
            };
            Controls.Add(body);
            var close = new Button { Text = "Close", Bounds = new Rectangle(510,522,104,36), DialogResult = DialogResult.OK };
            Controls.Add(close); AcceptButton = close; CancelButton = close;
        }
    }
    public class MainForm : Form {
        TextBox address = new TextBox(), username = new TextBox(), password = new TextBox(), details = new TextBox();
        CheckBox remember = new CheckBox(); Button connect = new Button(), refresh = new Button();
        Button mci = new Button(), irancell = new Button(), rightel = new Button(), automatic = new Button();
        Label current = new Label(), message = new Label(); ProgressBar progress = new ProgressBar();
        RouterClient client; bool busy; OperatorState last;
        public MainForm() {
            Text = "X28 — Network Switch"; ClientSize = new Size(680, 660); MinimumSize = new Size(696, 699); MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 10); BackColor = Color.FromArgb(246,248,250);
            AutoScaleMode = AutoScaleMode.Dpi; RightToLeft = RightToLeft.No;
            var title = new Label { Text = "Choose your network", Font = new Font("Segoe UI", 20, FontStyle.Bold), Bounds = new Rectangle(26,18,510,45), TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(title);
            var about = new Button(); ConfigureButton(about,"About",550,25,104,34);
            about.Click += delegate { using(var dialog = new AboutForm()) dialog.ShowDialog(this); };
            AddLabel("ZLT X28  |  Shatel Mobile", 26,65,628,26);
            AddLabel("Router address", 26,108,140,28); ConfigureBox(address,174,108,480); address.Text = "http://192.168.70.1";
            AddLabel("Username",26,148,140,28); ConfigureBox(username,174,148,480); username.Text = "admin";
            AddLabel("Router password",26,188,140,28); ConfigureBox(password,174,188,480); password.UseSystemPasswordChar = true;
            remember.Text = "Remember password (encrypted for this Windows account)"; remember.SetBounds(26,228,628,28); Controls.Add(remember);
            ConfigureButton(connect,"Connect && check API",26,270,310,40); ConfigureButton(refresh,"Refresh status",350,270,304,40);
            current.SetBounds(26,332,628,42); current.Text = "Not connected to the router"; current.Font = new Font(Font,FontStyle.Bold); current.TextAlign = ContentAlignment.MiddleLeft; Controls.Add(current);
            ConfigureButton(mci,"MCI",26,390,148,52); ConfigureButton(irancell,"Irancell",186,390,148,52);
            ConfigureButton(rightel,"Rightel",346,390,148,52); ConfigureButton(automatic,"Automatic",506,390,148,52);
            AddLabel("Switching may briefly interrupt your internet. Automatic selection is controlled by the SIM and network.",26,449,628,38);
            message.SetBounds(26,491,628,66); message.TextAlign = ContentAlignment.TopLeft; Controls.Add(message);
            progress.SetBounds(26,560,628,5); progress.Style = ProgressBarStyle.Marquee; progress.Visible = false; Controls.Add(progress);
            details.SetBounds(26,579,628,52); details.Multiline = true; details.ReadOnly = true; details.RightToLeft = RightToLeft.No; details.Font = new Font("Consolas",10); details.TabStop = false; Controls.Add(details);
            var settings = Settings.Load();
            if (settings.ContainsKey("address")) address.Text = settings["address"];
            if (settings.ContainsKey("user")) username.Text = settings["user"];
            password.Text = Settings.Password(settings); remember.Checked = password.Text.Length > 0;
            connect.Click += async delegate { await Connect(); }; refresh.Click += async delegate { await RefreshState(); };
            mci.Click += async delegate { await Switch("43211"); }; irancell.Click += async delegate { await Switch("43235"); }; automatic.Click += async delegate { await Switch("auto"); };
            rightel.Click += async delegate { await Switch("43220"); };
            remember.CheckedChanged += delegate { if (!remember.Checked) { try { Settings.Save(address.Text,username.Text,"",false); } catch { } } };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (busy) { e.Cancel = true; Say("An operation is still running. Please wait before closing this window.",true); }
            };
            FormClosed += delegate { if(client != null) client.Dispose(); };
            Shown += async delegate { if (remember.Checked && password.Text.Length > 0) await Connect(); };
            AcceptButton = connect; SetBusy(false);
        }
        void AddLabel(string text,int x,int y,int w,int h) { Controls.Add(new Label { Text=text, Bounds=new Rectangle(x,y,w,h), TextAlign=ContentAlignment.MiddleLeft }); }
        void ConfigureBox(TextBox box,int x,int y,int w) { box.SetBounds(x,y,w,30); box.RightToLeft=RightToLeft.No; Controls.Add(box); }
        void ConfigureButton(Button b,string text,int x,int y,int w,int h) { b.Text=text; b.SetBounds(x,y,w,h); b.FlatStyle=FlatStyle.Flat; b.FlatAppearance.BorderColor=Color.FromArgb(190,199,210); Controls.Add(b); }
        void SetBusy(bool value) {
            busy=value; progress.Visible=value; connect.Enabled=!value; address.Enabled=username.Enabled=password.Enabled=remember.Enabled=!value;
            bool ready=!value && client != null && client.Authenticated;
            refresh.Enabled=mci.Enabled=irancell.Enabled=rightel.Enabled=automatic.Enabled=ready;
            UpdateSelectionButtons();
        }
        void UpdateSelectionButtons() {
            StyleSelectionButton(mci, "MCI", last != null && last.Matches("43211"));
            StyleSelectionButton(irancell, "Irancell", last != null && last.Matches("43235"));
            StyleSelectionButton(rightel, "Rightel", last != null && last.Matches("43220"));
            StyleSelectionButton(automatic, "Automatic", last != null && last.Mode == 0);
        }
        void StyleSelectionButton(Button button, string label, bool selected) {
            bool active = button.Enabled && selected;
            button.BackColor = active ? Color.FromArgb(22,83,155) : SystemColors.Control;
            button.ForeColor = active ? Color.White : button.Enabled ? SystemColors.ControlText : SystemColors.GrayText;
            button.Text = active ? label + " (active)" : label;
        }
        void Say(string text,bool error) { message.Text=text; message.ForeColor=error ? Color.FromArgb(160,39,39) : Color.FromArgb(35,70,105); }
        void ShowState(OperatorState state,string action) { last=state; current.Text=state.Description; details.Text=state.Raw; UpdateSelectionButtons(); Settings.Proof(state,action); }
        async Task Connect() {
            if (busy) return;
            if (username.Text.Trim()=="" || password.Text=="") { Say("Enter the router username and password.",true); return; }
            last=null; SetBusy(true); Say("Signing in and checking the API. Network selection stays unchanged…",false); current.Text="Checking…";
            try {
                if(client != null) client.Dispose(); client=new RouterClient(address.Text);
                await client.Login(username.Text.Trim(),password.Text);
                ShowState(await client.ReadState(),"read-only-api-check");
                Say("Sign-in and the AT API are working. You can now choose a network.",false);
                try { Settings.Save(address.Text,username.Text.Trim(),password.Text,remember.Checked); }
                catch { Say("The API is ready, but Windows settings could not be saved.",true); }
            } catch(Exception ex) { current.Text="Check incomplete"; Say(ex.Message,true); if(client != null) {client.Dispose();client=null;} }
            finally { SetBusy(false); }
        }
        async Task RefreshState() {
            if(busy || client==null) return; SetBusy(true); Say("Reading the current network status…",false);
            try { ShowState(await client.ReadState(),"refresh"); Say("Current status received from the router.",false); }
            catch(Exception ex) { last=null; current.Text="Current status not confirmed"; Say(ex.Message,true); }
            finally { SetBusy(false); }
        }
        async Task Switch(string target) {
            if(busy || client==null) return; SetBusy(true); Say("Checking the current selection first…",false);
            bool attempted=false;
            try {
                ShowState(await client.ReadState(),"before-selection");
                if(last.Matches(target)) { Say("This selection is already active. No change command was sent.",false); return; }
                attempted=true; last=null; current.Text="Switching network…";
                Say("Sending the command once. Reconnecting may take a few minutes…",false);
                string commandError="";
                try { await client.Select(target); } catch(RouterException ex) { commandError=ex.Message; }
                bool confirmed=false; int failures=0; var deadline=DateTime.UtcNow.AddSeconds(75);
                for(int i=0;i<12 && DateTime.UtcNow < deadline;i++) {
                    await Task.Delay(5000);
                    try {
                        var state=await client.ReadState(); ShowState(state,"selection-verification");
                        failures=0;
                        if(state.Matches(target)) { confirmed=true; break; }
                    } catch(RouterException) { last=null; if(!client.Authenticated || ++failures >= 2) break; }
                }
                if(confirmed) Say("Selection confirmed by the router. Internet connectivity was not tested.",false);
                else { current.Text="Requested selection not confirmed"; Say("No retry was sent. Refresh status, or choose Automatic to return to automatic selection. " + commandError,true); }
            } catch(Exception ex) { last=null; Say(ex.Message + (attempted ? " The command will not be retried automatically." : " No change command was sent."),true); }
            finally { SetBusy(false); }
        }
    }
    public static class Program {
        [STAThread] public static void Main() {
            bool created;
            using(var mutex=new Mutex(true,"Local\\X28NetworkSwitch",out created)) {
                if(!created) { MessageBox.Show("The tool is already open. Select its X28 window on the taskbar.","X28"); return; }
                try { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainForm()); }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
