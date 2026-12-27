using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Remote;

public static partial class Tests
{
    static HttpRequest SbReq(string method, string path, string body, string ip, string token)
    {
        var req = new HttpRequest { Method = method, RawTarget = path, Path = path, RemoteAddress = IPAddress.Parse(ip) };
        req.Headers["Host"] = "192.168.1.20:8765";
        if (body != null) { req.Body = Encoding.UTF8.GetBytes(body); req.Headers["Content-Type"] = "application/json"; }
        if (token != null) req.Headers["Authorization"] = "Bearer " + token;
        return req;
    }

    static string SbField(HttpResponse r, string key)
    {
        object v;
        var d = Core_Json(Encoding.UTF8.GetString(r.Body));
        return d != null && d.TryGetValue(key, out v) && v != null ? v.ToString() : null;
    }

    /// <summary>The phone helper: what a phone gets while Anvil Aide is closed. Requests are handled directly; nothing listens or starts.</summary>
    [TestGroup("Standby")]
    static void StandbyTests()
    {
        const string phone = "192.168.1.30", start = "/api/standby/start";
        using (var f = new RmFixture())
        {
            string token = f.Pair();
            var options = new RemoteOptions { Enabled = true };
            var starts = new List<bool>();
            var api = new StandbyApi(() => f.Tokens, () => options, new WebAssets(null, Path.Combine(project, "web")), "9.9.9");
            api.StartRequested = g => starts.Add(g);

            var session = api.Handle(SbReq("GET", "/api/session", null, phone, token));
            Check(session.Status == 200 && SbField(session, "standby") == "True", "Standby: a paired phone is told the app is closed");
            var unpaired = api.Handle(SbReq("GET", "/api/session", null, phone, null));
            Check(unpaired.Status == 401 && SbField(unpaired, "error") == "standby-unpaired", "Standby: an unpaired phone is refused with its own code");
            Equal(200, api.Handle(SbReq("GET", "/", null, phone, null)).Status, "Standby: the phone page is served");
            Equal(200, api.Handle(SbReq("GET", "/app.js", null, phone, null)).Status, "Standby: and its script");
            var status = api.Handle(SbReq("GET", "/api/status", null, phone, token));
            Check(status.Status == 503 && SbField(status, "error") == "standby", "Standby: app routes answer 503 standby");
            Equal(503, api.Handle(SbReq("POST", "/api/tap", "{}", phone, token)).Status, "Standby: taps do nothing");
            Equal(0, starts.Count, "Standby: opening the page starts nothing");

            Equal(401, api.Handle(SbReq("POST", start, "{\"game\":true}", phone, null)).Status, "Standby: an unpaired phone cannot start the app");
            Equal(401, api.Handle(SbReq("POST", start, "{\"game\":true}", phone, new string('0', 32))).Status, "Standby: nor can a wrong token");
            Equal(405, api.Handle(SbReq("GET", start, null, phone, token)).Status, "Standby: starting needs POST");
            var evil = SbReq("POST", start, "{\"game\":true}", phone, token);
            evil.Headers["Origin"] = "http://evil.example";
            Equal(403, api.Handle(evil).Status, "Standby: another site cannot start the app");
            Equal(0, starts.Count, "Standby: refused requests start nothing");

            Equal(200, api.Handle(SbReq("POST", start, "{\"game\":true}", phone, token)).Status, "Standby: a paired phone starts the app");
            Equal(200, api.Handle(SbReq("POST", start, "{\"game\":false}", phone, token)).Status, "Standby: a second press is accepted");
            Check(starts.SequenceEqual(new[] { true }), "Standby: but it starts once, with the game as first asked");
            var only = new List<bool>();
            var api2 = new StandbyApi(() => f.Tokens, () => options, new WebAssets(null, Path.Combine(project, "web")), "9.9.9");
            api2.StartRequested = g => only.Add(g);
            api2.Handle(SbReq("POST", start, "{\"game\":false}", phone, token));
            Check(only.SequenceEqual(new[] { false }), "Standby: the other button starts only the app");

            options.Enabled = false;
            Equal(403, api.Handle(SbReq("GET", "/", null, phone, null)).Status, "Standby: phone access off serves nothing to the network");

            // the running app answers the same route
            Equal(401, f.Call("POST", start, new Dictionary<string, object> { { "game", true } }).Status, "The running app also needs a paired phone for the start route");
            Equal(200, f.Call("POST", start, new Dictionary<string, object> { { "game", false } }, token).Status, "The running app accepts the start route");
            Equal(200, f.Call("POST", start, new Dictionary<string, object> { { "game", true } }, token).Status, "and opens the game through openInstance");
        }

        // the option is on by default, survives a save, and older files without it read as on
        Check(new RemoteOptions().PhoneStartsApp && !new RemoteOptions().Enabled, "Phone start is on by default, phone access is not");
        string file = Path.Combine(scratch, "standby-remote.json");
        new RemoteOptions { Enabled = true, PhoneStartsApp = false }.Save(file);
        Check(!RemoteOptions.Load(file).PhoneStartsApp, "Phone start off is saved");
        File.WriteAllText(file, "{\"Enabled\":true,\"Port\":8765}");
        Check(RemoteOptions.Load(file).PhoneStartsApp && RemoteOptions.Load(file).Enabled, "An older remote.json reads as phone start on");

        // the page: buttons only
        string js = File.ReadAllText(Path.Combine(project, "web", "app.js"));
        Check(js.Contains("'Start Anvil Aide and the game'") && js.Contains("'Start Anvil Aide only'"), "The closed page has both start buttons");
        Check(Regex.Matches(js, @"\bstartApp\(").Count == 3 && Regex.Matches(js, @"function \(\) \{ startApp\((true|false)\); \}").Count == 2, "Only the two buttons start anything");

        // addresses: Tailscale first, home network next, virtual adapters hidden
        Func<string, string, bool, string, RemoteService.NetAddress> net = (adapter, suffix, gateway, ip) => new RemoteService.NetAddress { Adapter = adapter, DnsSuffix = suffix, HasGateway = gateway, Address = IPAddress.Parse(ip) };
        var wsl = net("vEthernet (WSL) Hyper-V", "", false, "172.22.112.1");
        var lan = net("Ethernet Intel", "", true, "192.168.1.20");
        var urls = RemoteService.PhoneUrls(new[] { wsl, lan, net("Tailscale Tailscale Tunnel", "example.ts.net", false, "100.64.0.5"), net("Wi-Fi", "", false, "169.254.3.4") }, "MY-PC", 8765).Select(u => u.Url).ToArray();
        Check(urls.SequenceEqual(new[] { "http://my-pc.example.ts.net:8765/", "http://100.64.0.5:8765/", "http://192.168.1.20:8765/" }), "Addresses: Tailscale name, Tailscale number, home network: " + string.Join(" ", urls));
        Check(RemoteService.PhoneUrls(new[] { wsl, lan }, "MY-PC", 8765).Select(u => u.Url).SequenceEqual(new[] { "http://192.168.1.20:8765/" }), "Addresses: without Tailscale, only the home network");
        Equal(1, RemoteService.PhoneUrls(new[] { wsl }, "MY-PC", 8765).Count, "Addresses: with nothing better, whatever exists is shown");
    }
}
