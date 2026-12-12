using CefSharp;
using CefSharp.WinForms;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Yove.Proxy;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>
    /// Launches the installed Firefox through geckodriver (W3C WebDriver over plain HTTP).
    /// geckodriver is downloaded once into the "geckodriver" folder next to the exe.
    /// </summary>
    internal class AccountBrowser
    {
        private const string GeckoVersion = "0.35.0";

        private static Dictionary<int, Vector2> ScreenGrid;
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        private static readonly string GeckoFolder = Path.Combine(Environment.CurrentDirectory, "geckodriver");
        private static readonly string GeckoExe = Path.Combine(GeckoFolder, "geckodriver.exe");

        private ProxyClient Proxy = null;
        private Process Driver;
        private string BaseUrl, SessionId;
        private string Password;
        private bool Closed;

        public Vector2 Size = new Vector2(880, 740), Position;
        public int Index = -1;

        public AccountBrowser() { }

        public AccountBrowser(Account account, string Url = null, string Script = null, Func<AccountBrowser, Task> PostNavigation = null)
        {
            _ = LaunchSafely(Url ?? string.Empty, Script, PostNavigation, async () =>
            {
                // A cookie can only be set while on the domain, so load a tiny roblox.com page first.
                await Navigate("https://www.roblox.com/robots.txt");
                await Command("POST", "cookie", new JObject
                {
                    ["cookie"] = new JObject
                    {
                        ["name"] = ".ROBLOSECURITY",
                        ["value"] = account.SecurityToken,
                        ["domain"] = ".roblox.com",
                        ["path"] = "/",
                        ["secure"] = true,
                        ["httpOnly"] = true,
                        ["expiry"] = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds()
                    }
                });
            });
        }

        private async Task LaunchSafely(string Url, string Script, Func<AccountBrowser, Task> PostNavigation, Func<Task> PostPageCreation)
        {
            try { await LaunchBrowser(Url, PostPageCreation, PostNavigation, Script); }
            catch (Exception ex)
            {
                Program.Logger.Error($"[Firefox] Failed to open browser: {ex}");
                MessageBox.Show($"Couldn't open Firefox:\n\n{ex.Message}", "Open Browser", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Clean up geckodriver once the user closes the Firefox window.
        private async Task WatchWindow()
        {
            while (!Closed)
            {
                await Task.Delay(3000);

                try { await Command("GET", "window"); } catch { Close(); }
            }
        }

        public static string FindFirefox()
        {
            string[] Candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Mozilla Firefox", "firefox.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Mozilla Firefox", "firefox.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mozilla Firefox", "firefox.exe"),
                @"C:\Program Files\Mozilla Firefox\firefox.exe"
            };

            return Candidates.FirstOrDefault(File.Exists);
        }

        private static async Task EnsureGeckoDriver()
        {
            if (File.Exists(GeckoExe)) return;

            string Arch = Environment.Is64BitOperatingSystem ? "win64" : "win32";
            string Url = $"https://github.com/mozilla/geckodriver/releases/download/v{GeckoVersion}/geckodriver-v{GeckoVersion}-{Arch}.zip";
            string Zip = Path.GetTempFileName();

            File.WriteAllBytes(Zip, await Http.GetByteArrayAsync(Url));

            Directory.CreateDirectory(GeckoFolder);
            using (var Archive = ZipFile.OpenRead(Zip))
                Archive.GetEntry("geckodriver.exe").ExtractToFile(GeckoExe, true);

            File.Delete(Zip);
        }

        private static int FreePort()
        {
            var Listener = new TcpListener(IPAddress.Loopback, 0);

            Listener.Start();
            int Port = ((IPEndPoint)Listener.LocalEndpoint).Port;
            Listener.Stop();

            return Port;
        }

        private async Task<JToken> Command(string Method, string Path, JObject Body = null)
        {
            string Url = Path == "session" ? BaseUrl + "/session" : $"{BaseUrl}/session/{SessionId}" + (Path == "" ? "" : "/" + Path);

            var Request = new HttpRequestMessage(new HttpMethod(Method), Url);
            if (Method == "POST") Request.Content = new StringContent((Body ?? new JObject()).ToString(), Encoding.UTF8, "application/json");

            var Response = await Http.SendAsync(Request);
            var Json = JObject.Parse(await Response.Content.ReadAsStringAsync());

            if (!Response.IsSuccessStatusCode) throw new Exception(Json["value"]?["message"]?.ToString() ?? "WebDriver error");

            return Json["value"];
        }

        private Task Navigate(string Url) => Command("POST", "url", new JObject { ["url"] = Url });

        public async Task<JToken> Execute(string Script, params object[] Args) =>
            await Command("POST", "execute/sync", new JObject { ["script"] = Script, ["args"] = new JArray(Args) });

        public async Task LaunchBrowser(string Url = "https://roblox.com/", Func<Task> PostPageCreation = null, Func<AccountBrowser, Task> PostNavigation = null, string Script = null, string[] Arguments = null)
        {
            if (string.IsNullOrEmpty(Url)) Url = "https://roblox.com/";

            string Firefox = FindFirefox();

            if (Firefox == null) throw new FileNotFoundException("Firefox is not installed. Install it from https://www.mozilla.org/firefox/ and try again.");

            await EnsureGeckoDriver();

            if (Position != null && Index >= 0 && ScreenGrid != null && ScreenGrid.Count > 0)
                Position = ScreenGrid[Index % (ScreenGrid.Count - 1)];
            else
                Position = new Vector2(Screen.PrimaryScreen.WorkingArea.Width / 2 - (Size.X / 2), Screen.PrimaryScreen.WorkingArea.Height / 2 - (Size.Y / 2));

            var Prefs = new JObject();

            string ProxiesPath = Path.Combine(Environment.CurrentDirectory, "proxies.txt");
            string ProxyString = string.Empty, Username = string.Empty, ProxyPassword = string.Empty;
            ProxyType Protocol = ProxyType.Http;

            if (AccountManager.General.Get<bool>("UseProxies") && File.Exists(ProxiesPath))
            { // Format: [optional protocol://]ip:port@user:pass / socks5://1.2.3.4:999@user:pass
                Random Rng = new Random();
                int Timeout = AccountManager.General.Exists("ProxyTimeout") ? AccountManager.General.Get<int>("ProxyTimeout") : 3000;
                int Limit = AccountManager.General.Exists("ProxyTestLimit") ? AccountManager.General.Get<int>("ProxyTestLimit") : 10;
                List<string> Proxies = File.ReadAllLines(ProxiesPath).OrderBy(x => Rng.Next()).ToList();

                for (int i = 0; i < Limit; i++)
                {
                    if (i > Proxies.Count - 1) break;

                    ProxyString = Proxies[i];

                    string _Proxy = ProxyString;

                    if (_Proxy.Contains("://"))
                        _Proxy = _Proxy.Substring(_Proxy.IndexOf("://") + 3);

                    Uri ProxyUrl = new Uri($"http://{(_Proxy.Contains("@") ? _Proxy.Substring(0, _Proxy.IndexOf('@')) : _Proxy)}");

                    if (ProxyString.Contains("@") && ProxyString.Substring(ProxyString.IndexOf('@')).Contains(':'))
                    {
                        string Combo = ProxyString.Substring(ProxyString.IndexOf('@') + 1);

                        ProxyString = ProxyString.Substring(0, ProxyString.IndexOf('@'));
                        Username = Combo.Substring(0, Combo.IndexOf(':'));
                        ProxyPassword = Combo.Substring(Combo.IndexOf(':') + 1);
                    }

                    Protocol = ProxyType.Http;

                    if (ProxyString.StartsWith("socks5://"))
                        Protocol = ProxyType.Socks5;
                    else if (ProxyString.StartsWith("socks4://"))
                        Protocol = ProxyType.Socks4;

                    Proxy = new ProxyClient(ProxyUrl.Host, ProxyUrl.Port, Username, ProxyPassword, Protocol);

                    using (var Handler = new HttpClientHandler() { Proxy = Proxy })
                    using (var Client = new HttpClient(Handler) { Timeout = TimeSpan.FromMilliseconds(Timeout) })
                        try { (await Client.GetAsync("https://auth.roblox.com/")).EnsureSuccessStatusCode(); } catch { ProxyString = string.Empty; }

                    if (!string.IsNullOrEmpty(ProxyString)) break;
                }

                if (!string.IsNullOrEmpty(ProxyString))
                {
                    // Same local endpoint the old Chromium launcher used.
                    ProxyString = Proxy?.GetProxy(null).Authority ?? ProxyString;

                    if (ProxyString.StartsWith("http://") || ProxyString.StartsWith("https://"))
                        ProxyString = ProxyString.Substring(ProxyString.IndexOf("://") + 3);

                    string Host = ProxyString.Substring(0, ProxyString.LastIndexOf(':'));
                    int Port = int.Parse(ProxyString.Substring(ProxyString.LastIndexOf(':') + 1));

                    Prefs["network.proxy.type"] = 1;
                    Prefs["network.proxy.http"] = Host;
                    Prefs["network.proxy.http_port"] = Port;
                    Prefs["network.proxy.ssl"] = Host;
                    Prefs["network.proxy.ssl_port"] = Port;
                }
            }

            int DriverPort = FreePort();

            Driver = Process.Start(new ProcessStartInfo(GeckoExe, $"--port {DriverPort} --log fatal")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            BaseUrl = $"http://127.0.0.1:{DriverPort}";

            for (int i = 0; i < 50; i++)
            {
                try { await Http.GetAsync(BaseUrl + "/status"); break; } catch { await Task.Delay(100); }
            }

            var Capabilities = new JObject
            {
                ["capabilities"] = new JObject
                {
                    ["alwaysMatch"] = new JObject
                    {
                        ["browserName"] = "firefox",
                        ["acceptInsecureCerts"] = true,
                        ["moz:firefoxOptions"] = new JObject
                        {
                            ["binary"] = Firefox,
                            ["prefs"] = Prefs
                        }
                    }
                }
            };

            try
            {
                var Session = await Command("POST", "session", Capabilities);
                SessionId = Session["sessionId"].ToString();

                await Command("POST", "window/rect", new JObject { ["x"] = (int)Position.X, ["y"] = (int)Position.Y, ["width"] = (int)Size.X, ["height"] = (int)Size.Y });

                if (PostPageCreation != null) try { await PostPageCreation(); } catch (Exception ex) { Program.Logger.Error($"[Firefox] PostPageCreation failed: {ex}"); }

                try { await Navigate(Url); } catch { }

                if (!string.IsNullOrEmpty(Script)) try { await Execute(Script); } catch { }

                if (PostNavigation != null) try { await PostNavigation(this); } catch { }

                _ = WatchWindow();
            }
            catch
            {
                Close();
                throw;
            }
        }

        public void Close()
        {
            if (Closed) return;

            Closed = true;
            Proxy?.Dispose();

            try { if (SessionId != null) Command("DELETE", "").Wait(2000); } catch { }
            try { if (Driver != null && !Driver.HasExited) Driver.Kill(); } catch { }
        }

        public async Task Login(string Username = "", string Password = "", string[] Arguments = null) => await LaunchBrowser("https://roblox.com/login", Arguments: Arguments, PostNavigation: async (b) => await LoginTask(Username, Password));

        /// <summary>Optionally fills the login form, then waits for the .ROBLOSECURITY cookie and adds the account.</summary>
        public async Task LoginTask(string Username = "", string Password = "")
        {
            try
            {
                if (!string.IsNullOrEmpty(Username) && !string.IsNullOrEmpty(Password))
                    await Execute(@"
                        const [u, p] = arguments;
                        const fill = (sel, val) => new Promise(res => {
                            const t = Date.now();
                            const i = setInterval(() => {
                                const el = document.querySelector(sel);
                                if (el || Date.now() - t > 8000) { clearInterval(i); if (el) { const s = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set; s.call(el, val); el.dispatchEvent(new Event('input', { bubbles: true })); } res(); }
                            }, 200);
                        });
                        fill('#login-username', u).then(() => fill('#login-password', p)).then(() => setTimeout(() => { const b = document.querySelector('#login-button'); if (b) b.click(); }, 300));
                    ", Username, Password);
            }
            catch (Exception ex) { Program.Logger.Error($"An exception was caught while trying to automatically log in: {ex}"); }

            _ = WatchForLogin();
        }

        private async Task WatchForLogin()
        {
            try
            {
                while (!Closed)
                {
                    await Task.Delay(700);

                    // Remember what was typed so the account is saved with its password.
                    try
                    {
                        string Typed = (await Execute("const e = document.querySelector('#login-password'); return e ? e.value : null;"))?.ToString();

                        if (!string.IsNullOrEmpty(Typed)) Password = Typed;
                    }
                    catch (Exception ex) when (ex.Message.Contains("session") || ex.Message.Contains("closed")) { throw; }
                    catch { }

                    var Cookies = await Command("GET", "cookie") as JArray;
                    string Token = Cookies?.FirstOrDefault(c => c["name"]?.ToString() == ".ROBLOSECURITY")?["value"]?.ToString();

                    if (string.IsNullOrEmpty(Token)) continue;

                    if (Proxy == null)
                        AccountManager.AddAccount(Token, Password);
                    else
                        AccountManager.AddAccount(Token, Password, (await Execute("return fetch('/my/account/json').then(x => x.text());")).ToString());

                    Password = null;
                    break;
                }
            }
            catch { } // browser was closed by the user
            finally { Close(); }
        }

        public static void CreateGrid(Vector2 Size)
        {
            ScreenGrid = new Dictionary<int, Vector2>();

            for (int x = 0; x < SystemInformation.VirtualScreen.Width; x += (int)Size.X)
                for (int y = 0; y < SystemInformation.VirtualScreen.Height - (Size.Y / 2); y += (int)Size.Y)
                    ScreenGrid.Add(ScreenGrid.Count, new Vector2(x, y));
        }
    }

    internal class CefBrowser : Form
    {
        public static CefBrowser Instance
        {
            get
            {
                BrowserForm ??= new CefBrowser();

                return BrowserForm;
            }
        }
        private static CefBrowser BrowserForm;
        public ChromiumWebBrowser browser { get; private set; }
        public bool BrowserMode = false;
        private string Password;

        private CefBrowser(string Url = "https://roblox.com/")
        {
            if (!Directory.Exists(Path.Combine(Environment.CurrentDirectory, "x86"))) throw new DirectoryNotFoundException("Unable to locate CefSharp dependency folder");
            if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "x86", "CefSharp.dll"))) throw new FileNotFoundException("Unable to locate CefSharp.dll");

            Size = new System.Drawing.Size(880, 740);

            FormClosing += (s, e) =>
            {
                e.Cancel = true;
                Hide();
                Cef.GetGlobalCookieManager().DeleteCookies();
            };

            AccountManager.SetDarkBar(Handle);

            browser = new ChromiumWebBrowser(Url);
            browser.AddressChanged += OnNavigated;
            browser.FrameLoadEnd += OnPageLoaded;

            Controls.Add(browser);
        }

        public void Login()
        {
            Cef.GetGlobalCookieManager().DeleteCookies();
            
            BrowserMode = false;

            browser.Load("https://roblox.com/login");

            Show();
        }

        public void EnterBrowserMode(Account account, string URL = null)
        {
            Cef.GetGlobalCookieManager().SetCookie("https://roblox.com", new CefSharp.Cookie()
            {
                Name = ".ROBLOSECURITY",
                Domain = ".roblox.com",
                Expires = DateTime.Now.AddYears(1),
                HttpOnly = true,
                Secure = true,
                Value = account.SecurityToken
            });

            BrowserMode = true;

            browser.Load(URL ?? "https://roblox.com/home");

            Show();
        }

        private async void OnNavigated(object sender, AddressChangedEventArgs args)
        {
            Program.Logger.Info($"Browser Navigated to {args.Address}"); // someone has an issue where they land on a home page and nothing happens

            string url = args.Address;

            if (url.Contains("/home") && !BrowserMode)
            {
                var cookieManager = Cef.GetGlobalCookieManager();

                await cookieManager.VisitAllCookiesAsync().ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion)
                    {
                        List<CefSharp.Cookie> cookies = t.Result;

                        CefSharp.Cookie RSec = cookies.Find(x => x.Name == ".ROBLOSECURITY");

                        if (RSec != null)
                        {
                            AccountManager.AddAccount(RSec.Value, Password);

                            Cef.GetGlobalCookieManager().DeleteCookies();

                            this.InvokeIfRequired(() => Hide());
                        }

                        Password = string.Empty;
                    }
                });
            }
        }

        private void OnPageLoaded(object sender, FrameLoadEndEventArgs args)
        {
            Task.Factory.StartNew(async () =>
            {
                await Task.Delay(200);

                while (Visible && args.Url == browser.Address)
                {
                    JavascriptResponse response = await browser.EvaluateScriptAsync("document.getElementById('login-password').value");

                    if (!response.Success)
                        response = await browser.EvaluateScriptAsync("document.getElementById('signup-password').value");

                    if (response.Success)
                        Password = (string)response.Result;

                    await Task.Delay(50);
                }
            });

            browser.ExecuteScriptAsyncWhenPageLoaded(@"document.body.classList.remove(""light-theme"");document.body.classList.add(""dark-theme"");");
        }
    }
}
