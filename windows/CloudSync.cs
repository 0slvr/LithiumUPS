using System.Text;
using System.Text.Json;

// Sends a small read-only summary to Firebase (main) and Supabase (backup),
// so the phone can see the UPS away from home. Commands never go through the cloud.
class CloudConfig
{
    // The owner's shared project, used by every user who leaves the boxes empty. Public values only.
    public const string DefaultFirebase = "https://lithiumups-3f674-default-rtdb.europe-west1.firebasedatabase.app";
    public const string DefaultSupabase = "https://vkcmfvtcxswprcmmuuvl.supabase.co";
    public const string DefaultSupabaseKey = "sb_publishable_chTpe8VEsWrHDypGOKGzCQ_f1-KB7hg"; // publishable or anon, never service_role

    public bool Enabled { get; set; } // each user chooses to send readings; off by default
    public string Firebase { get; set; } = "";
    public string Supabase { get; set; } = "";
    public string SupabaseKey { get; set; } = "";
    public string Key { get; set; } = ""; // random secret that names this home's record

    static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LithiumUPS", "cloud.json");

    public static CloudConfig Load()
    {
        CloudConfig c;
        try { c = JsonSerializer.Deserialize<CloudConfig>(File.ReadAllText(Store)) ?? new(); }
        catch (Exception) { c = new(); }
        if (c.Key == "")
        {
            c.Key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
            try { c.Save(); } catch (Exception e) { Program.Log(e); }
        }
        return c;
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
    static readonly string[] Keys = { "flags", "status", "line", "in", "load", "temp", "batt", "usoc", "bsoc", "bvolt", "bcur", "bdiff", "btemp", "brem", "berr", "bsrc" };
    // A change in one of these is sent at once; everything else waits for the 5 minute heartbeat.
    static readonly string[] Important = { "flags", "line", "bsoc", "berr" };

    public static volatile CloudConfig Config = CloudConfig.Load();

    class Target { public string Sent = ""; public DateTime At, Tried; public bool Busy; }
    static readonly Target fire = new(), supa = new();

    public static void Reload()
    {
        Config = CloudConfig.Load();
        fire.At = supa.At = default;
    }

    public static void Push(Dictionary<string, string> data)
    {
        var c = Config;
        if (!c.Enabled) return;
        var firebase = c.Firebase != "" ? c.Firebase : CloudConfig.DefaultFirebase;
        var supabase = c.Supabase != "" ? c.Supabase : CloudConfig.DefaultSupabase;
        var supabaseKey = c.Supabase != "" ? c.SupabaseKey : CloudConfig.DefaultSupabaseKey;
        var sign = string.Join("|", Important.Select(k => data.GetValueOrDefault(k, "")));
        var small = Keys.Where(data.ContainsKey).ToDictionary(k => k, k => data[k]);
        small["t"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var body = JsonSerializer.Serialize(small);
        if (firebase != "")
            Send(fire, sign, () => new HttpRequestMessage(HttpMethod.Put, $"{firebase.TrimEnd('/')}/ups/{c.Key}.json")
            { Content = Json(JsonSerializer.Serialize(body)) }); // stored as one short string
        if (supabase != "" && supabaseKey != "")
            Send(supa, sign, () =>
            {
                var r = new HttpRequestMessage(HttpMethod.Post, $"{supabase.TrimEnd('/')}/rest/v1/rpc/set_ups")
                { Content = Json(JsonSerializer.Serialize(new { p_k = c.Key, p_d = body })) };
                r.Headers.Add("apikey", supabaseKey);
                if (supabaseKey.StartsWith("eyJ")) r.Headers.Add("Authorization", "Bearer " + supabaseKey);
                return r;
            });
    }

    static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");

    static async void Send(Target t, string sign, Func<HttpRequestMessage> make)
    {
        var now = DateTime.UtcNow;
        if (t.Busy || now - t.Tried < TimeSpan.FromSeconds(10)) return;
        if (sign == t.Sent && now - t.At < TimeSpan.FromMinutes(5)) return;
        t.Busy = true;
        t.Tried = now;
        try
        {
            using var request = make();
            using var reply = await http.SendAsync(request);
            reply.EnsureSuccessStatusCode();
            t.Sent = sign;
            t.At = now;
        }
        catch (Exception e) { Program.Log("cloud: " + e.Message); }
        finally { t.Busy = false; }
    }
}
