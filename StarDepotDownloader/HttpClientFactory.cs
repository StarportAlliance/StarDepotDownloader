// This file is subject to the terms and conditions defined
// in file 'LICENSE', which is part of this source code package.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;

namespace StarDepotDownloader
{
    // This is based on the dotnet issue #44686 and its workaround at https://github.com/dotnet/runtime/issues/44686#issuecomment-733797994
    // We don't know if the IPv6 stack is functional.
    class HttpClientFactory
    {
        public static HttpClient CreateHttpClient(HttpClientPurpose purpose)
        {
            if (purpose == HttpClientPurpose.CDN && ProxyConfig.BypassDownloadEnabled)
            {
                return CreateHttpClient(ProxyMode.Off, null);
            }

            return CreateHttpClient(ProxyConfig.Mode, ProxyConfig.Address);
        }

        public static HttpClient CreateDirectHttpClient()
        {
            return CreateHttpClient(ProxyMode.Off, null);
        }

        static HttpClient CreateHttpClient(ProxyMode mode, Uri address)
        {
            var handler = new SocketsHttpHandler
            {
                ConnectCallback = IPv4ConnectAsync
            };

            switch (mode)
            {
                case ProxyMode.Off:
                    handler.UseProxy = false;
                    break;
                case ProxyMode.System:
                    handler.UseProxy = true;
                    break;
                case ProxyMode.Custom:
                    handler.UseProxy = true;
                    handler.Proxy = new WebProxy(address);
                    break;
            }

            var client = new HttpClient(handler);

            var assemblyVersion = typeof(HttpClientFactory).Assembly.GetName().Version.ToString(fieldCount: 3);
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("StarDepotDownloader", assemblyVersion));

            return client;
        }

        static async ValueTask<Stream> IPv4ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
        {
            // By default, we create dual-mode sockets:
            // Socket socket = new Socket(SocketType.Stream, ProtocolType.Tcp);

            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };

            try
            {
                await socket.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }
}