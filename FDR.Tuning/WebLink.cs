using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using FDR.Tools.Library;
using Microsoft.AspNetCore.WebUtilities;

namespace FDR.Tuning
{
    // To the web, where the photos get their keywords
    internal static class WebLink
    {
        // A web that runs answers much sooner, and Windows refuses only after about 2 seconds
        private static readonly TimeSpan MostWait = TimeSpan.FromMilliseconds(500);

        // As the web's page Pictures has it in its address
        private const string OrderName = "Order";

        // As the web's own settings have it
        public static string AddressOf(ConfigService configService) => Openable(configService.WebAddress ?? configService.DefaultWebAddress);

        // One for all the addresses of the computer can't be opened as it is
        internal static string Openable(string address) => Regex.Replace(address, @"^(https?://)(\*|\+|0\.0\.0\.0|\[::\])(?=[:/]|$)", "$1localhost", RegexOptions.IgnoreCase).TrimEnd('/');

        public static async Task<bool> IsRunning(string address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Port <= 0) return false;
            using var wait = new CancellationTokenSource(MostWait);
            try
            {
                // At the same time, as localhost is two addresses, and the web can listen at one of them only
                var connecting = (await Dns.GetHostAddressesAsync(uri.DnsSafeHost, wait.Token)).Select(computer => Connects(new IPEndPoint(computer, uri.Port), wait.Token)).ToList();
                await foreach (var one in Task.WhenEach(connecting))
                    if (await one) return true;
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException)
            {
            }
            return false;
        }

        private static async Task<bool> Connects(IPEndPoint place, CancellationToken wait)
        {
            using var client = new TcpClient(place.AddressFamily);
            try
            {
                await client.ConnectAsync(place, wait);
                return true;
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException)
            {
                return false;
            }
        }

        // The photos without keywords of a camera, held so, in the order; null is any
        public static string ToPhotosWithoutKeywords(string address, string? camera, string? orientation, PictureOrder? order = null) => QueryHelpers.AddQueryString($"{address}/Library/Pictures", new Dictionary<string, string?>()
        {
            [nameof(LibraryProperty.Camera)] = camera,
            [nameof(LibraryProperty.Orientation)] = orientation,
            [nameof(LibraryProperty.Keywords)] = LibraryStatistics.NotGiven,
            [OrderName] = order?.ToString()
        });
    }
}
