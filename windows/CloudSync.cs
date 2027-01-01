using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Sends a small read-only summary to the signed-in user's own Firebase record,
// so the phone can see the UPS away from home. Commands never go through the cloud.
class CloudConfig
{
    public const string Firebase = "https://lithiumups-3f674-default-rtdb.europe-west1.firebasedatabase.app";
    public const string ApiKey = "AIzaSyBPt97Sl7ypiNQCH5IQKKZRrNl6hOiWFrw"; // the project's Web API key (public), see CLOUD.md

    // OAuth "Desktop app" client. The values are filled in by the release workflow from GitHub secrets.
    public const string GoogleId = "__GOOGLE_PC_ID__";
    public const string GoogleSecret = "__GOOGLE_PC_SECRET__";

    public bool Enabled { get; set; } // each user chooses to send readings; off by default
    public string Email { get; set; } = "";
    public string Uid { get; set; } = "";
    public string Refresh { get; set; } = ""; // sign-in token; the password is never stored

    static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LithiumUPS", "cloud.json");

    public static CloudConfig Load()
    {
        try { return JsonSerializer.Deserialize<CloudConfig>(File.ReadAllText(Store)) ?? new(); }
        catch (Exception) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
        File.WriteAllText(Store, JsonSerializer.Serialize(this));
    }
}

static class CloudSync
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static readonly string[] Keys = { "flags", "status", "line", "in", "load", "temp", "batt", "usoc", "bsoc", "bvolt", "bcur", "bdiff", "btemp", "brem", "berr", "bsrc", "out", "freq", "psoc", "msoc" };
    // Added away from home, most useful first, only while the record stays under the database limit.
    static readonly string[] Extra = new[] { "u_warn", "u_fault", "u_mode", "u_pct", "u_mins", "x_alarms", "x_charge", "x_discharge",
            "x_mos", "x_health", "x_cycles", "x_capacity" }
        .Concat(Enumerable.Range(1, 32).Select(i => "x_cell" + i))
        .Concat(new[] { "u_beeper", "u_outamp", "u_outfreq", "infault", "x_chgstate" }).ToArray();
    // A change in one of these is sent at once; everything else waits for the 5 minute heartbeat.
    static readonly string[] Important = { "flags", "line", "bsoc", "berr", "u_warn", "u_fault" };

    public static volatile CloudConfig Config = CloudConfig.Load();

    static string sent = "", token = "", tokenFor = "";
    static DateTime at, tried, expires;
    static bool busy;

    public static volatile string Error = "";
    public static DateTime? LastSent { get; private set; }

    public static void Reload()
    {
        Error = "";
        LastSent = null;
        tried = default;
        Config = CloudConfig.Load();
        at = default;
    }

    // create = new account. Returns "" on success, otherwise Firebase's error code.
    public static async Task<string> SignIn(string email, string password, bool create)
    {
        try
        {
            var action = create ? "signUp" : "signInWithPassword";
            using var reply = await http.PostAsync($"https://identitytoolkit.googleapis.com/v1/accounts:{action}?key={CloudConfig.ApiKey}",
                Json(JsonSerializer.Serialize(new { email, password, returnSecureToken = true })));
            using var j = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
            if (!reply.IsSuccessStatusCode) return j.RootElement.GetProperty("error").GetProperty("message").GetString() ?? "error";
            var c = CloudConfig.Load();
            c.Email = email;
            c.Uid = j.RootElement.GetProperty("localId").GetString()!;
            c.Refresh = j.RootElement.GetProperty("refreshToken").GetString()!;
            c.Enabled = true;
            c.Save();
            Reload();
            return "";
        }
        catch (Exception e) { Program.Log(e); return "Connection failed"; }
    }

    // Google sign-in in the browser; the answer comes back to a temporary local port (with PKCE).
    public static async Task<string> SignInGoogle(CancellationToken stop)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            static string Url64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var verifier = Url64(RandomNumberGenerator.GetBytes(32));
            var state = Url64(RandomNumberGenerator.GetBytes(16));
            listener.Start();
            var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            var url = "https://accounts.google.com/o/oauth2/v2/auth?response_type=code&scope=openid%20email&prompt=select_account" +
                $"&client_id={CloudConfig.GoogleId}&redirect_uri={Uri.EscapeDataString(redirect)}&state={state}" +
                $"&code_challenge={Url64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))}&code_challenge_method=S256";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            var query = new Dictionary<string, string>();
            while (!query.ContainsKey("state") || query["state"] != state)
            {
                using var client = await listener.AcceptTcpClientAsync(limit.Token);
                using var stream = client.GetStream();
                var first = await new StreamReader(stream).ReadLineAsync(limit.Token) ?? "";
                var target = first.Split(' ').ElementAtOrDefault(1) ?? "";
                query = target[(target.IndexOf('?') + 1)..].Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nConnection: close\r\n\r\nYou can close this page and return to LithiumUPS."), limit.Token);
            }
            if (!query.TryGetValue("code", out var code)) return query.GetValueOrDefault("error", "error");
            using var answer = await http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = CloudConfig.GoogleId, ["client_secret"] = CloudConfig.GoogleSecret, ["code"] = code,
                ["code_verifier"] = verifier, ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code"
            }), limit.Token);
            answer.EnsureSuccessStatusCode();
            using var t = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(limit.Token));
            var id = t.RootElement.GetProperty("id_token").GetString();
            using var reply = await http.PostAsync($"https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key={CloudConfig.ApiKey}",
                Json(JsonSerializer.Serialize(new { postBody = $"id_token={id}&providerId=google.com", requestUri = "http://localhost", returnSecureToken = true })), limit.Token);
            reply.EnsureSuccessStatusCode();
            using var j = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(limit.Token));
            var c = CloudConfig.Load();
            c.Email = j.RootElement.GetProperty("email").GetString()!;
            c.Uid = j.RootElement.GetProperty("localId").GetString()!;
            c.Refresh = j.RootElement.GetProperty("refreshToken").GetString()!;
            c.Enabled = true;
            c.Save();
            Reload();
            return "";
        }
        catch (OperationCanceledException) { return "Cancelled"; }
        catch (Exception e) { Program.Log("cloud: " + e.Message); return "Connection failed"; }
        finally { listener.Stop(); }
    }

    public static void SignOut()
    {
        var c = CloudConfig.Load();
        c.Email = c.Uid = c.Refresh = "";
        c.Enabled = false;
        c.Save();
        Reload();
    }

    // ID tokens last one hour; a new one is made from the refresh token.
    static async Task<string> Token(CloudConfig c)
    {
        if (tokenFor == c.Refresh && DateTime.UtcNow < expires) return token;
        using var reply = await http.PostAsync($"https://securetoken.googleapis.com/v1/token?key={CloudConfig.ApiKey}",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = c.Refresh }));
        reply.EnsureSuccessStatusCode();
        using var j = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
        token = j.RootElement.GetProperty("id_token").GetString()!;
        tokenFor = c.Refresh;
        expires = DateTime.UtcNow.AddMinutes(50);
        return token;
    }

    public static async void Push(Dictionary<string, string> data, string key)
    {
        var c = Config;
        if (!c.Enabled || c.Refresh == "") return;
        var now = DateTime.UtcNow;
        var sign = string.Join("|", Important.Select(k => data.GetValueOrDefault(k, "")));
        if (busy || now - tried < TimeSpan.FromSeconds(10)) return;
        if (sign == sent && now - at < TimeSpan.FromMinutes(5)) return;
        busy = true;
        tried = now;
        try
        {
            var small = Keys.Where(data.ContainsKey).ToDictionary(k => k, k => data[k]);
            // The PC's home address, so the phone never has to be told it.
            try
            {
                using var udp = new UdpClient();
                udp.Connect("8.8.8.8", 53); // sends nothing, only picks the active network
                small["ip"] = ((IPEndPoint)udp.Client.LocalEndPoint!).Address.ToString();
            }
            catch (SocketException) { }
            small["pin"] = key; // control key for the owner's phone; the database rules keep it private
            small["t"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            // The database rule refuses 1000 characters or more.
            foreach (var k in Extra)
            {
                if (!data.TryGetValue(k, out var value)) continue;
                small[k] = k.StartsWith("x_cell") ? value.Split('|')[0].Trim() : value; // voltage only
                if (JsonSerializer.Serialize(small).Length >= 990) small.Remove(k);
            }
            var body = JsonSerializer.Serialize(JsonSerializer.Serialize(small)); // stored as one short string
            using var reply = await http.PutAsync($"{CloudConfig.Firebase}/users/{c.Uid}.json?auth={await Token(c)}", Json(body));
            reply.EnsureSuccessStatusCode();
            sent = sign;
            at = now;
            LastSent = now;
            Error = "";
        }
        catch (Exception e)
        {
            Program.Log("cloud: " + e.Message); // the message never holds the URL or token
            Error = e is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
                ? "Firebase refused. Publish the database rules."
                : e is HttpRequestException { StatusCode: HttpStatusCode.BadRequest }
                ? "Sign-in expired. Sign in again."
                : "Could not send. Check the internet.";
        }
        finally { busy = false; }
    }

    static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");
}
