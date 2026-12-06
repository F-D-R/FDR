using System;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;

namespace FDR.Tools.Library
{
    // The web's address in the configurations file, as ASP.NET Core's own settings: a Kestrel endpoint, and AllowedHosts with it
    public static class WebAddressSetting
    {
        // The first endpoint's, as -web opens it; null without one
        public static string? AddressOf(JObject configurations)
        {
            return WebStart.EndpointOf(configurations);
        }

        // Null when it can be saved, an empty one too, which leaves the web ASP.NET Core's own
        public static string? ErrorOf(string? address)
        {
            if (string.IsNullOrWhiteSpace(address)) return null;
            address = address.Trim();
            // Kestrel's own ways of saying every network card, which aren't addresses
            var hostStart = address.IndexOf("://", StringComparison.Ordinal) + 3;
            if (hostStart > 2 && hostStart < address.Length && (address[hostStart] == '*' || address[hostStart] == '+')) return EveryNetworkCard;
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || string.IsNullOrEmpty(uri.Host))
                return $"The web address has to start with http:// or https:// and name a computer, e.g. {WebStart.DefaultAddress}.";
            if (IPAddress.TryParse(uri.DnsSafeHost, out var ip) && (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))) return EveryNetworkCard;
            if (uri.AbsolutePath != "/" || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
                return $"The web address can only have a computer's name and a port, e.g. {WebStart.DefaultAddress}.";
            return null;
        }

        private const string EveryNetworkCard = "The web can't listen on every network card yet: give this computer's name instead.";

        // For any name but this computer's own, Kestrel listens on every network card
        public static bool IsReachableFromOtherComputers(string? address)
        {
            return !string.IsNullOrWhiteSpace(address) && Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) && !uri.IsLoopback;
        }

        // One entry, the one of the address's protocol, keeping its other settings, e.g. a certificate; the others go, so the web
        // listens only there. AllowedHosts here takes the place of appsettings.json's "localhost", which -web opens, so it has that
        // too. Without an address the entries go, for ASP.NET Core's own default.
        public static void SetInto(JObject configurations, string? address)
        {
            ArgumentNullException.ThrowIfNull(configurations);
            var error = ErrorOf(address);
            if (error != null) throw new ArgumentException(error);

            PropertyOf(configurations, "AllowedHosts")?.Remove();
            var kestrelProperty = PropertyOf(configurations, "Kestrel");
            var kestrel = kestrelProperty?.Value as JObject;
            var endpointsProperty = kestrel == null ? null : PropertyOf(kestrel, "Endpoints");
            var endpoints = endpointsProperty?.Value as JObject;
            if (string.IsNullOrWhiteSpace(address))
            {
                endpointsProperty?.Remove();
                if (kestrel != null && !kestrel.HasValues) kestrelProperty!.Remove();
                return;
            }

            address = address.Trim();
            var uri = new Uri(address);
            if (kestrel == null)
            {
                kestrelProperty?.Remove();
                kestrel = new JObject();
                configurations.Add("Kestrel", kestrel);
            }
            if (endpoints == null)
            {
                endpointsProperty?.Remove();
                endpoints = new JObject();
                kestrel.Add("Endpoints", endpoints);
            }
            var entry = endpoints.Properties().FirstOrDefault(endpoint => ProtocolOf(endpoint) == uri.Scheme);
            foreach (var other in endpoints.Properties().Where(endpoint => endpoint != entry).ToList()) other.Remove();
            if (entry != null)
                PropertyOf((JObject)entry.Value, "Url")!.Value = address;
            else
                endpoints.Add(uri.Scheme == Uri.UriSchemeHttps ? "Https" : "Http", new JObject() { ["Url"] = address });

            if (!string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)) configurations.Add("AllowedHosts", $"{uri.Host};localhost");
        }

        // As ASP.NET Core reads its settings, in any letter case
        private static JProperty? PropertyOf(JObject settings, string name)
        {
            return settings.Properties().FirstOrDefault(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private static string? ProtocolOf(JProperty endpoint)
        {
            var url = endpoint.Value is JObject settings ? PropertyOf(settings, "Url")?.Value : null;
            if (url?.Type != JTokenType.String) return null;
            var text = (string)url!;
            var end = text.IndexOf("://", StringComparison.Ordinal);
            return end > 0 ? text.Substring(0, end).ToLowerInvariant() : null;
        }
    }
}
