using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinVPN.Windows.Models;

namespace WinVPN.Windows.Services;

public static class ConfigService
{
    public static Profile Parse(string raw)
    {
        raw = raw.Trim();
        if (raw.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
        {
            var payload = DecodeBase64(raw[8..]);
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            string Get(string key, string fallback = "") => root.TryGetProperty(key, out var v) ? v.ToString() : fallback;
            var name = Get("ps", "VMess");
            return new(name, raw, "VMess");
        }
        if (raw.StartsWith("vless://", StringComparison.OrdinalIgnoreCase)) return FromUri(raw, "VLESS");
        if (raw.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase)) return FromUri(raw, "Trojan");
        if (raw.StartsWith("ss://", StringComparison.OrdinalIgnoreCase)) return FromUri(raw, "Shadowsocks");
        if (raw.StartsWith("socks://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) return FromUri(raw, "SOCKS5");
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("http-proxy://", StringComparison.OrdinalIgnoreCase)) return FromUri(raw, "HTTP");
        throw new FormatException("Unsupported or invalid configuration link.");
    }

    private static Profile FromUri(string raw, string type)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host) || uri.Port is < 1 or > 65535)
            throw new FormatException("The configuration URI is invalid.");
        var name = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
        if (string.IsNullOrWhiteSpace(name)) name = type + " • " + uri.Host;
        return new(name, raw, type);
    }

    public static JsonObject BuildSingBoxConfig(string raw)
    {
        JsonObject outbound;
        if (raw.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase)) outbound = BuildVmess(raw);
        else if (raw.StartsWith("vless://", StringComparison.OrdinalIgnoreCase)) outbound = BuildUriProxy(raw, "vless");
        else if (raw.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase)) outbound = BuildUriProxy(raw, "trojan");
        else if (raw.StartsWith("ss://", StringComparison.OrdinalIgnoreCase)) outbound = BuildShadowsocks(raw);
        else if (raw.StartsWith("socks://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) outbound = BuildSimpleProxy(raw, "socks");
        else if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("http-proxy://", StringComparison.OrdinalIgnoreCase)) outbound = BuildSimpleProxy(raw, "http");
        else throw new FormatException("Unsupported configuration link.");

        outbound["tag"] = "proxy";
        return new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "warn", ["timestamp"] = true },
            ["dns"] = new JsonObject
            {
                ["servers"] = new JsonArray(new JsonObject { ["tag"] = "dns-remote", ["address"] = "https://1.1.1.1/dns-query", ["detour"] = "proxy" }, new JsonObject { ["tag"] = "dns-direct", ["address"] = "local" }),
                ["final"] = "dns-remote"
            },
            ["inbounds"] = new JsonArray(new JsonObject
            {
                ["type"] = "tun", ["tag"] = "tun-in", ["interface_name"] = "WinVPN", ["address"] = new JsonArray("172.19.0.1/30"),
                ["mtu"] = 1500, ["auto_route"] = true, ["strict_route"] = true, ["stack"] = "system", ["sniff"] = true
            }),
            ["outbounds"] = new JsonArray(outbound, new JsonObject { ["type"] = "direct", ["tag"] = "direct" }, new JsonObject { ["type"] = "block", ["tag"] = "block" }),
            ["route"] = new JsonObject { ["auto_detect_interface"] = true, ["final"] = "proxy" }
        };
    }

    private static JsonObject BuildUriProxy(string raw, string type)
    {
        var uri = new Uri(raw);
        var q = ParseQuery(uri.Query);
        var user = Uri.UnescapeDataString(uri.UserInfo);
        var result = new JsonObject { ["type"] = type, ["server"] = uri.Host, ["server_port"] = uri.Port };
        if (type == "vless") { result["uuid"] = user; result["packet_encoding"] = "xudp"; if (q.TryGetValue("flow", out var flow) && flow.Length > 0) result["flow"] = flow; }
        else result["password"] = user;
        var security = q.GetValueOrDefault("security", "none");
        if (security is "tls" or "reality")
        {
            var tls = new JsonObject { ["enabled"] = true, ["server_name"] = q.GetValueOrDefault("sni", q.GetValueOrDefault("serverName", uri.Host)), ["insecure"] = q.GetValueOrDefault("allowInsecure", "0") == "1" };
            var fp = q.GetValueOrDefault("fp", ""); if (fp.Length > 0) tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fp };
            if (security == "reality")
            {
                var pk = q.GetValueOrDefault("pbk", ""); if (pk.Length == 0) throw new FormatException("Reality public key (pbk) is missing.");
                tls["reality"] = new JsonObject { ["enabled"] = true, ["public_key"] = pk, ["short_id"] = q.GetValueOrDefault("sid", "") };
            }
            result["tls"] = tls;
        }
        var network = q.GetValueOrDefault("type", "tcp");
        if (network == "ws")
        {
            var transport = new JsonObject { ["type"] = "ws", ["path"] = q.GetValueOrDefault("path", "/") };
            var host = q.GetValueOrDefault("host", ""); if (host.Length > 0) transport["headers"] = new JsonObject { ["Host"] = host };
            result["transport"] = transport;
        }
        else if (network == "grpc") result["transport"] = new JsonObject { ["type"] = "grpc", ["service_name"] = q.GetValueOrDefault("serviceName", q.GetValueOrDefault("service_name", "")) };
        else if (network is "httpupgrade" or "xhttp") throw new FormatException($"Transport '{network}' is not enabled in this initial Windows build.");
        else if (network != "tcp") throw new FormatException($"Unsupported transport: {network}");
        return result;
    }

    private static JsonObject BuildVmess(string raw)
    {
        using var doc = JsonDocument.Parse(DecodeBase64(raw[8..].Split('#')[0]));
        var r = doc.RootElement;
        string G(string k, string d = "") => r.TryGetProperty(k, out var v) ? v.ToString() : d;
        if (!int.TryParse(G("port"), out var port) || port is < 1 or > 65535) throw new FormatException("Invalid VMess port.");
        var o = new JsonObject { ["type"] = "vmess", ["server"] = G("add"), ["server_port"] = port, ["uuid"] = G("id"), ["security"] = G("scy", "auto") };
        var net = G("net", "tcp");
        if (net == "ws") { var t = new JsonObject { ["type"] = "ws", ["path"] = G("path", "/") }; if (G("host").Length > 0) t["headers"] = new JsonObject { ["Host"] = G("host") }; o["transport"] = t; }
        else if (net == "grpc") o["transport"] = new JsonObject { ["type"] = "grpc", ["service_name"] = G("path") };
        else if (net != "tcp") throw new FormatException("Unsupported VMess transport: " + net);
        var tls = G("tls"); if (tls == "tls") o["tls"] = new JsonObject { ["enabled"] = true, ["server_name"] = G("sni", G("host", G("add"))) };
        return o;
    }


    private static JsonObject BuildSimpleProxy(string raw, string type)
    {
        var uri = new Uri(raw);
        var result = new JsonObject { ["type"] = type, ["server"] = uri.Host, ["server_port"] = uri.Port };
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var parts = Uri.UnescapeDataString(uri.UserInfo).Split(':', 2);
            if (parts.Length > 0 && parts[0].Length > 0) result["username"] = parts[0];
            if (parts.Length > 1) result["password"] = parts[1];
        }
        return result;
    }

    private static JsonObject BuildShadowsocks(string raw)
    {
        var uri = new Uri(raw); var user = Uri.UnescapeDataString(uri.UserInfo);
        if (!user.Contains(':')) user = Encoding.UTF8.GetString(Convert.FromBase64String(Pad(user)));
        var split = user.IndexOf(':'); if (split <= 0) throw new FormatException("Invalid Shadowsocks method/password.");
        return new JsonObject { ["type"] = "shadowsocks", ["server"] = uri.Host, ["server_port"] = uri.Port, ["method"] = user[..split], ["password"] = user[(split + 1)..] };
    }

    public static List<Profile> ParseSubscription(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.Contains("://")) { try { trimmed = DecodeBase64(trimmed); } catch { } }
        var profiles = new List<Profile>();
        foreach (var line in trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('#')) continue;
            try { profiles.Add(Parse(line)); } catch { }
        }
        return profiles.DistinctBy(p => p.Raw).ToList();
    }

    private static string DecodeBase64(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(Pad(value.Replace('-', '+').Replace('_', '/'))));
    private static string Pad(string value) => value + new string('=', (4 - value.Length % 4) % 4);
    private static Dictionary<string, string> ParseQuery(string query) => query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => p.Length > 1 ? Uri.UnescapeDataString(p[1].Replace('+', ' ')) : "", StringComparer.OrdinalIgnoreCase);
}
