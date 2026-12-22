// This file is subject to the terms and conditions defined
// in file 'LICENSE', which is part of this source code package.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.CDN;

namespace StarDepotDownloader
{
    /// <summary>
    /// CDNClientPool provides a pool of connections to CDN endpoints, requesting CDN tokens as needed
    /// </summary>
    class CDNClientPool
    {
        private readonly Steam3Session steamSession;
        private readonly uint appId;
        public Client CDNClient { get; }
        public Server ProxyServer { get; private set; }

        private readonly List<Server> servers = [];
        private int nextServer;

        public CDNClientPool(Steam3Session steamSession, uint appId)
        {
            this.steamSession = steamSession;
            this.appId = appId;
            CDNClient = new Client(steamSession.steamClient);
        }

        public async Task UpdateServerList(CancellationToken cancellationToken)
        {
            SddOutput.Prepare("server_list");
            IReadOnlyCollection<Server> servers;

            if (ProxyConfig.BypassDownloadEnabled)
            {
                try
                {
                    servers = await ContentServerDirectoryService.LoadAsync(
                        steamSession.DirectWebApiConfiguration,
                        steamSession.steamClient.CellID ?? 0,
                        cancellationToken
                    ).WaitAsync(TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var reason = ex is TimeoutException ? "请求超时。" : ex.Message;
                    throw new SddException(
                        SddErrorCodes.DownloadFailed,
                        $"无法直连获取 Steam 下载服务器列表：{reason} 请检查直连网络，或关闭「游戏下载时不使用代理服务器」后重试。",
                        1
                    );
                }
            }
            else
            {
                try
                {
                    servers = await this.steamSession.steamContent.GetServersForSteamPipe()
                        .WaitAsync(TimeSpan.FromSeconds(20), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var reason = ex is TimeoutException or TaskCanceledException ? "请求超时。" : ex.Message;
                    throw new SddException(
                        SddErrorCodes.DownloadFailed,
                        $"无法获取 Steam 下载服务器列表：{reason} 请检查网络或代理设置后重试。",
                        1
                    );
                }
            }

            Console.WriteLine("已获取 {0} 个 Steam 下载服务器。", servers.Count);

            ProxyServer = servers.Where(x => x.UseAsProxy).FirstOrDefault();

            var weightedCdnServers = servers
                .Where(server =>
                {
                    var isEligibleForApp = server.AllowedAppIds.Length == 0 || server.AllowedAppIds.Contains(appId);
                    return isEligibleForApp && (server.Type == "SteamCache" || server.Type == "CDN");
                })
                .Select(server =>
                {
                    AccountSettingsStore.Instance.ContentServerPenalty.TryGetValue(server.Host, out var penalty);

                    return (server, penalty);
                })
                .OrderBy(pair => pair.penalty).ThenBy(pair => pair.server.WeightedLoad);

            foreach (var (server, weight) in weightedCdnServers)
            {
                for (var i = 0; i < server.NumEntries; i++)
                {
                    this.servers.Add(server);
                }
            }

            if (this.servers.Count == 0)
            {
                throw new SddException(SddErrorCodes.DownloadFailed, "未能获取任何可用的下载服务器。", 1);
            }
        }

        public Server GetConnection()
        {
            return servers[nextServer % servers.Count];
        }

        public void ReturnConnection(Server server)
        {
            if (server == null) return;

            // nothing to do, maybe remove from ContentServerPenalty?
        }

        public void ReturnBrokenConnection(Server server)
        {
            if (server == null) return;

            lock (servers)
            {
                if (servers[nextServer % servers.Count] == server)
                {
                    nextServer++;

                    // TODO: Add server to ContentServerPenalty
                }
            }
        }
    }
}
