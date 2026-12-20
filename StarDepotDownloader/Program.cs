// This file is subject to the terms and conditions defined
// in file 'LICENSE', which is part of this source code package.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.CDN;

namespace StarDepotDownloader
{
    class Program
    {
        private static bool[] consumedArgs;

        static async Task<int> Main(string[] args)
        {
            try
            {
                return await RunAsync(args);
            }
            catch (SddException ex)
            {
                Report(ex.Code, ex.Message);
                return ex.ExitCode;
            }
            catch (ContentDownloaderException ex)
            {
                Report(SddErrorCodes.DownloadFailed, ex.Message);
                return 1;
            }
            catch (OperationCanceledException)
            {
                Report(SddErrorCodes.Canceled, "下载已取消。");
                return 1;
            }
            catch (Exception ex)
            {
                Report(SddErrorCodes.Internal, ex.Message);
                return 1;
            }
        }

        static async Task<int> RunAsync(string[] args)
        {
            if (args.Length == 0)
            {
                PrintVersion();
                PrintUsage();

                if (OperatingSystem.IsWindowsVersionAtLeast(5, 0))
                {
                    PlatformUtilities.VerifyConsoleLaunch();
                }

                return 0;
            }

            Ansi.Init();

            DebugLog.Enabled = false;

            consumedArgs = new bool[args.Length];
            SddOutput.Initialize(HasParameter(args, "--json"));

            // Not using HasParameter because it is case insensitive
            if (args.Length == 1 && (args[0] == "-V" || args[0] == "--version"))
            {
                PrintVersion(true);
                return 0;
            }

            var accountFile = GetParameter<string>(args, "-account-file");
            AccountSettingsStore.LoadFromFile(accountFile ?? "account.config");

            if (HasParameter(args, "-debug"))
            {
                PrintVersion(true);

                DebugLog.Enabled = true;
                DebugLog.AddListener((category, message) =>
                {
                    Console.WriteLine("[{0}] {1}", category, message);
                });

                var httpEventListener = new HttpDiagnosticEventListener();
            }

            var username = GetParameter<string>(args, "-username") ?? GetParameter<string>(args, "-user");
            var password = GetParameter<string>(args, "-password") ?? GetParameter<string>(args, "-pass");
            ContentDownloader.Config.RememberPassword = HasParameter(args, "-remember-password");
            ContentDownloader.Config.UseQrCode = HasParameter(args, "-qr");
            ContentDownloader.Config.SkipAppConfirmation = HasParameter(args, "-no-mobile");
            ContentDownloader.Config.Interactive = !SddOutput.JsonMode;

            if (username == null)
            {
                if (ContentDownloader.Config.RememberPassword && !ContentDownloader.Config.UseQrCode)
                {
                    throw new SddException(SddErrorCodes.InvalidArguments, "错误：-remember-password 必须配合 -username 或 -qr 使用。", 1);
                }
            }
            else if (ContentDownloader.Config.UseQrCode)
            {
                throw new SddException(SddErrorCodes.InvalidArguments, "错误：-qr 不能与 -username 同时使用。", 1);
            }

            ContentDownloader.Config.DownloadManifestOnly = HasParameter(args, "-manifest-only");

            var cellId = GetParameter(args, "-cellid", -1);
            if (cellId == -1)
            {
                cellId = 0;
            }

            ContentDownloader.Config.CellID = cellId;

            var proxy = GetParameter<string>(args, "-proxy");

            if (proxy != null)
            {
                ProxyConfig.Apply(proxy);
            }

            ProxyConfig.ApplyBypassDownload(HasParameter(args, "-proxy-bypass-download"));

            var fileList = GetParameter<string>(args, "-filelist");

            if (fileList != null)
            {
                const string RegexPrefix = "regex:";

                try
                {
                    ContentDownloader.Config.UsingFileList = true;
                    ContentDownloader.Config.FilesToDownload = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    ContentDownloader.Config.FilesToDownloadRegex = [];

                    var files = await File.ReadAllLinesAsync(fileList);

                    foreach (var fileEntry in files)
                    {
                        if (string.IsNullOrWhiteSpace(fileEntry))
                        {
                            continue;
                        }

                        if (fileEntry.StartsWith(RegexPrefix))
                        {
                            var rgx = new Regex(fileEntry[RegexPrefix.Length..], RegexOptions.Compiled | RegexOptions.IgnoreCase);
                            ContentDownloader.Config.FilesToDownloadRegex.Add(rgx);
                        }
                        else
                        {
                            ContentDownloader.Config.FilesToDownload.Add(fileEntry.Replace('\\', '/'));
                        }
                    }

                    Console.WriteLine("使用文件列表：'{0}'。", fileList);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("警告：无法加载文件列表：{0}", ex);
                }
            }

            ContentDownloader.Config.InstallDirectory = GetParameter<string>(args, "-dir");
            ContentDownloader.Config.MetadataDirectory = GetParameter<string>(args, "-config-dir");

            ContentDownloader.Config.VerifyAll = HasParameter(args, "-verify-all") || HasParameter(args, "-verify_all") || HasParameter(args, "-validate");

            if (HasParameter(args, "-use-lancache"))
            {
                await Client.DetectLancacheServerAsync();
                if (Client.UseLancacheServer)
                {
                    Console.WriteLine("检测到 Lancache 服务器！下载将通过 Lancache 进行。");

                    // Increasing the number of concurrent downloads when the cache is detected since the downloads will likely
                    // be served much faster than over the internet.  Steam internally has this behavior as well.
                    if (!HasParameter(args, "-max-downloads"))
                    {
                        ContentDownloader.Config.MaxDownloads = 25;
                    }
                }
            }

            ContentDownloader.Config.MaxDownloads = GetParameter(args, "-max-downloads", 8);
            ContentDownloader.Config.LoginID = HasParameter(args, "-loginid") ? GetParameter<uint>(args, "-loginid") : null;

            if (HasParameter(args, "-auth-status"))
            {
                return await HandleAuthStatus(username, HasParameter(args, "-online"));
            }

            if (HasParameter(args, "-logout"))
            {
                return HandleLogout();
            }

            if (HasParameter(args, "-login-only"))
            {
                return HandleLoginOnly(username, password);
            }

            var appId = GetParameter(args, "-app", ContentDownloader.INVALID_APP_ID);
            if (appId == ContentDownloader.INVALID_APP_ID)
            {
                throw new SddException(SddErrorCodes.InvalidArguments, "错误：未指定 -app！", 1);
            }

            var pubFile = GetParameter(args, "-pubfile", ContentDownloader.INVALID_MANIFEST_ID);
            var ugcId = GetParameter(args, "-ugc", ContentDownloader.INVALID_MANIFEST_ID);
            Func<Task> download;
            if (pubFile != ContentDownloader.INVALID_MANIFEST_ID)
            {
                download = () => ContentDownloader.DownloadPubfileAsync(appId, pubFile);
            }
            else if (ugcId != ContentDownloader.INVALID_MANIFEST_ID)
            {
                download = () => ContentDownloader.DownloadUGCAsync(appId, ugcId);
            }
            else
            {
                var branch = GetParameter<string>(args, "-branch") ?? GetParameter<string>(args, "-beta") ?? ContentDownloader.DEFAULT_BRANCH;
                ContentDownloader.Config.BetaPassword = GetParameter<string>(args, "-branchpassword") ?? GetParameter<string>(args, "-betapassword");

                if (!string.IsNullOrEmpty(ContentDownloader.Config.BetaPassword) && string.IsNullOrEmpty(branch))
                {
                    throw new SddException(SddErrorCodes.InvalidArguments, "错误：未指定 -branch 时不能指定 -branchpassword。", 1);
                }

                ContentDownloader.Config.DownloadAllPlatforms = HasParameter(args, "-all-platforms");

                var os = GetParameter<string>(args, "-os");

                if (ContentDownloader.Config.DownloadAllPlatforms && !string.IsNullOrEmpty(os))
                {
                    throw new SddException(SddErrorCodes.InvalidArguments, "错误：指定 -all-platforms 时不能指定 -os。", 1);
                }

                ContentDownloader.Config.DownloadAllArchs = HasParameter(args, "-all-archs");

                var arch = GetParameter<string>(args, "-osarch");

                if (ContentDownloader.Config.DownloadAllArchs && !string.IsNullOrEmpty(arch))
                {
                    throw new SddException(SddErrorCodes.InvalidArguments, "错误：指定 -all-archs 时不能指定 -osarch。", 1);
                }

                ContentDownloader.Config.DownloadAllLanguages = HasParameter(args, "-all-languages");
                var language = GetParameter<string>(args, "-language");

                if (ContentDownloader.Config.DownloadAllLanguages && !string.IsNullOrEmpty(language))
                {
                    throw new SddException(SddErrorCodes.InvalidArguments, "错误：指定 -all-languages 时不能指定 -language。", 1);
                }

                var lv = HasParameter(args, "-lowviolence");

                var depotManifestIds = new List<(uint, ulong)>();

                var depotIdList = GetParameterList<uint>(args, "-depot");
                var manifestIdList = GetParameterList<ulong>(args, "-manifest");
                if (manifestIdList.Count > 0)
                {
                    if (depotIdList.Count != manifestIdList.Count)
                    {
                        throw new SddException(SddErrorCodes.InvalidArguments, "错误：每个 -depot 都需要对应的 -manifest id", 1);
                    }

                    var zippedDepotManifest = depotIdList.Zip(manifestIdList, (depotId, manifestId) => (depotId, manifestId));
                    depotManifestIds.AddRange(zippedDepotManifest);
                }
                else
                {
                    depotManifestIds.AddRange(depotIdList.Select(depotId => (depotId, ContentDownloader.INVALID_MANIFEST_ID)));
                }

                download = () => ContentDownloader.DownloadAppAsync(appId, depotManifestIds, branch, os, arch, language, lv, false);
            }

            PrintUnconsumedArgs(args);

            if (!InitializeSteam(username, password))
            {
                throw CreateAuthException("无法获取 Steam3 凭据。");
            }

            if (SddOutput.JsonMode)
            {
                SddOutput.Auth(ContentDownloader.AccountName);
            }

            try
            {
                await download().ConfigureAwait(false);
            }
            finally
            {
                ContentDownloader.ShutdownSteam3();
            }

            return 0;
        }

        static bool InitializeSteam(string username, string password)
        {
            if (!ContentDownloader.Config.UseQrCode)
            {
                if (username != null && password == null && (!ContentDownloader.Config.RememberPassword || !AccountSettingsStore.Instance.HasLoginToken(username)))
                {
                    if (!ContentDownloader.Config.Interactive)
                    {
                        ContentDownloader.SetAuthFailure(SddErrorCodes.AuthRequired);
                        throw new SddException(SddErrorCodes.AuthRequired, "已保存的凭据不可用，且交互式登录已禁用。", 2);
                    }

                    if (AccountSettingsStore.Instance.HasLoginToken(username))
                    {
                        Console.WriteLine($"账号 \"{username}\" 已有保存的凭据。是否忘记指定 -remember-password？");
                    }

                    do
                    {
                        Console.Write("请输入账号 \"{0}\" 的密码：", username);
                        if (Console.IsInputRedirected)
                        {
                            password = Console.ReadLine();
                        }
                        else
                        {
                            // Avoid console echoing of password
                            password = Util.ReadPassword();
                        }

                        Console.WriteLine();
                    } while (string.Empty == password);
                }
                else if (username == null)
                {
                    Console.WriteLine("未提供用户名，将使用具备专用服务器订阅的匿名账号。");
                }
            }

            if (!string.IsNullOrEmpty(password))
            {
                const int MAX_PASSWORD_SIZE = 64;

                if (password.Length > MAX_PASSWORD_SIZE)
                {
                    Console.Error.WriteLine($"警告：密码长度超过 {MAX_PASSWORD_SIZE} 个字符，Steam 不支持。");
                }

                if (!password.All(char.IsAscii))
                {
                    Console.Error.WriteLine("警告：密码包含非 ASCII 字符，Steam 不支持。");
                }
            }

            return ContentDownloader.InitializeSteam3(username, password);
        }

        static void Report(string code, string message)
        {
            SddOutput.Error(code, message);
            Console.Error.WriteLine(message);
        }

        static SddException CreateAuthException(string message)
        {
            string code = ContentDownloader.LastAuthFailureCode ?? SddErrorCodes.AuthFailed;
            int exitCode = code == SddErrorCodes.AuthRequired ? 2 : 3;
            string reason = ContentDownloader.LastAuthFailureReason;
            return new SddException(code, string.IsNullOrEmpty(reason) ? message : $"{message} {reason}", exitCode);
        }

        static async Task<int> HandleAuthStatus(string username, bool online)
        {
            var accounts = AccountSettingsStore.Instance.LoginAccounts;
            string account =
                username is null
                    ? accounts.FirstOrDefault()
                    : AccountSettingsStore.Instance.HasLoginToken(username) ? username : null;

            if (online && account is not null)
            {
                if (!ContentDownloader.Config.RememberPassword)
                {
                    throw new SddException(
                        SddErrorCodes.InvalidArguments,
                        "错误：-online 需要配合 -remember-password 使用。",
                        1
                    );
                }

                return await HandleOnlineAuthStatus(account);
            }

            EmitAuthStatus(account is not null, account);
            return 0;
        }

        static async Task<int> HandleOnlineAuthStatus(string account)
        {
            if (!AccountSettingsStore.Instance.TryGetLoginToken(account, out string token) || string.IsNullOrEmpty(token))
            {
                EmitAuthStatus(false, account);
                return 0;
            }

            // 解析不出 sub 说明缓存不是本工具产出的 token，直接按内部错误处理，不回退到 CM 登录
            if (!SteamTokenValidator.TryReadClaims(token, out ulong steamId, out DateTimeOffset? expiresAt))
            {
                throw new SddException(SddErrorCodes.Internal, "已保存的凭据不是可读取的 Steam 令牌。", 3);
            }

            if (expiresAt is { } expiry && expiry <= DateTimeOffset.UtcNow)
            {
                AccountSettingsStore.Instance.RemoveLoginToken(account);
                AccountSettingsStore.Save();
                throw new SddException(SddErrorCodes.AuthRequired, $"账号 \"{account}\" 的缓存凭据已过期。", 2);
            }

            var validation = await SteamTokenValidator.ValidateAsync(steamId, token).ConfigureAwait(false);

            switch (validation.Status)
            {
                case SteamTokenValidationStatus.Accepted:
                    if (!string.IsNullOrEmpty(validation.RenewedToken) && validation.RenewedToken != token)
                    {
                        AccountSettingsStore.Instance.SetLoginToken(account, validation.RenewedToken);
                        AccountSettingsStore.Save();
                    }

                    EmitAuthStatus(true, account);
                    return 0;

                case SteamTokenValidationStatus.Rejected:
                    AccountSettingsStore.Instance.RemoveLoginToken(account);
                    AccountSettingsStore.Save();
                    throw new SddException(
                        SddErrorCodes.AuthRequired,
                        $"Steam 拒绝了账号 \"{account}\" 的缓存凭据（{validation.Result}）。",
                        2
                    );

                default:
                    throw new SddException(
                        SddErrorCodes.Internal,
                        $"无法校验缓存的 Steam 凭据：{validation.Error}",
                        3
                    );
            }
        }

        static void EmitAuthStatus(bool hasCredentials, string account)
        {
            if (SddOutput.JsonMode)
            {
                SddOutput.Status(hasCredentials, account);
            }
            else
            {
                Console.WriteLine(hasCredentials ? $"已登录为 {account}。" : "未登录。");
            }
        }

        static int HandleLogout()
        {
            AccountSettingsStore.Instance.ClearCredentials();
            AccountSettingsStore.Save();

            if (SddOutput.JsonMode)
            {
                SddOutput.Status(false, null);
            }
            else
            {
                Console.WriteLine("已退出登录。");
            }

            return 0;
        }

        static int HandleLoginOnly(string username, string password)
        {
            if (username is null && !ContentDownloader.Config.UseQrCode)
            {
                throw new SddException(SddErrorCodes.AuthRequired, "错误：-login-only 需要 -username 或 -qr。", 2);
            }

            if (username is not null && ContentDownloader.Config.UseQrCode)
            {
                throw new SddException(SddErrorCodes.InvalidArguments, "错误：-qr 不能与 -username 同时使用。", 1);
            }

            if (!InitializeSteam(username, password))
            {
                throw CreateAuthException("无法获取 Steam3 凭据。");
            }

            try
            {
                if (SddOutput.JsonMode)
                {
                    SddOutput.Auth(ContentDownloader.AccountName);
                }
            }
            finally
            {
                ContentDownloader.ShutdownSteam3();
            }

            return 0;
        }

        static int IndexOfParam(string[] args, string param)
        {
            for (var x = 0; x < args.Length; ++x)
            {
                if (args[x].Equals(param, StringComparison.OrdinalIgnoreCase))
                {
                    consumedArgs[x] = true;
                    return x;
                }
            }

            return -1;
        }

        static bool HasParameter(string[] args, string param)
        {
            return IndexOfParam(args, param) > -1;
        }

        static T GetParameter<T>(string[] args, string param, T defaultValue = default) where T : IParsable<T>
        {
            var index = IndexOfParam(args, param);

            if (index == -1 || index == (args.Length - 1))
                return defaultValue;

            var strParam = args[index + 1];

            consumedArgs[index + 1] = true;
            return T.Parse(strParam, CultureInfo.InvariantCulture);
        }

        static List<T> GetParameterList<T>(string[] args, string param) where T : IParsable<T>
        {
            var list = new List<T>();
            var index = IndexOfParam(args, param);

            if (index == -1 || index == (args.Length - 1))
                return list;

            index++;

            while (index < args.Length)
            {
                var strParam = args[index];

                if (strParam[0] == '-') break;

                consumedArgs[index] = true;
                list.Add(T.Parse(strParam, CultureInfo.InvariantCulture));

                index++;
            }

            return list;
        }

        static void PrintUnconsumedArgs(string[] args)
        {
            var printError = false;

            for (var index = 0; index < consumedArgs.Length; index++)
            {
                if (!consumedArgs[index])
                {
                    printError = true;
                    Console.Error.WriteLine($"参数 #{index + 1} {args[index]} 未被使用。");
                }
            }

            if (printError)
            {
                Console.Error.WriteLine("请确认参数填写正确，可使用 --help 查看正确用法。");
                Console.Error.WriteLine();
            }
        }

        static void PrintUsage()
        {
            // Do not use tabs to align parameters here because tab size may differ
            Console.WriteLine();
            Console.WriteLine("用法：下载某个应用的一个或全部 Depot：");
            Console.WriteLine("       StarDepotDownloader -app <id> [-depot <id> [-manifest <id>]]");
            Console.WriteLine("                       [-username <username> [-password <password>]] [其他选项]");
            Console.WriteLine();
            Console.WriteLine("用法：通过 pubfile id 下载创意工坊项目");
            Console.WriteLine("       StarDepotDownloader -app <id> -pubfile <id> [-username <username> [-password <password>]]");
            Console.WriteLine("用法：通过 ugc id 下载创意工坊项目");
            Console.WriteLine("       StarDepotDownloader -app <id> -ugc <id> [-username <username> [-password <password>]]");
            Console.WriteLine();
            Console.WriteLine("参数：");
            Console.WriteLine("  -app <#>                 - 要下载的 AppID。");
            Console.WriteLine("  -depot <#>               - 要下载的 DepotID。");
            Console.WriteLine("  -manifest <id>           - 要下载的内容清单 ID（需要 -depot，默认：分支的当前清单）。");
            Console.WriteLine($"  -branch <branchname>    - 从指定分支下载（如果存在）（默认：{ContentDownloader.DEFAULT_BRANCH}）。");
            Console.WriteLine("  -branchpassword <pass>   - 分支密码（如适用）。");
            Console.WriteLine("  -all-platforms           - 使用 -app 时下载所有平台专用的 Depot。");
            Console.WriteLine("  -all-archs               - 使用 -app 时下载所有架构专用的 Depot。");
            Console.WriteLine("  -os <os>                 - 下载游戏所针对的操作系统（windows、macos 或 linux，默认：当前程序所在的操作系统）");
            Console.WriteLine("  -osarch <arch>           - 下载游戏所针对的架构（32 或 64，默认：主机架构）");
            Console.WriteLine("  -all-languages           - 使用 -app 时下载所有语言专用的 Depot。");
            Console.WriteLine("  -language <lang>         - 下载游戏所针对的语言（默认：english）");
            Console.WriteLine("  -lowviolence             - 使用 -app 时下载低暴力版本的 Depot。");
            Console.WriteLine();
            Console.WriteLine("  -ugc <#>                 - 要下载的 UGC ID。");
            Console.WriteLine("  -pubfile <#>             - 要下载的 PublishedFileId。（会自动解析为 UGC ID）");
            Console.WriteLine();
            Console.WriteLine("  -username <user>         - 登录受限内容所用账号的用户名。");
            Console.WriteLine("  -password <pass>         - 登录受限内容所用账号的密码。");
            Console.WriteLine("  -remember-password       - 若指定，则记住该用户的登录会话以便后续登录。");
            Console.WriteLine("                             使用 -username <username> -remember-password 作为登录凭据。");
            Console.WriteLine("  -qr                      - 显示登录二维码，供 Steam 手机应用扫码");
            Console.WriteLine("  -no-mobile               - 优先输入 2FA 验证码，而不是在 Steam 手机应用中确认");
            Console.WriteLine("  -account-file <path>     - 使用的凭据文件路径（替代按程序集隔离的存储）。");
            Console.WriteLine("  -auth-status             - 报告是否存在缓存凭据，然后退出。");
            Console.WriteLine("  -online                  - 与 -auth-status 搭配，向 Steam 校验缓存凭据（需要 -remember-password）。");
            Console.WriteLine("  -login-only              - 仅执行登录，然后退出（需要 -username 或 -qr）。");
            Console.WriteLine("  -logout                  - 清除缓存凭据，然后退出。");
            Console.WriteLine();
            Console.WriteLine("  -dir <installdir>        - 存放下载文件的目录。");
            Console.WriteLine("  -config-dir <path>       - 下载器元数据目录（默认：<installdir>/.StarDepotDownloader）。");
            Console.WriteLine("  -filelist <file.txt>     - 本地文件列表的路径，其中每行是要下载的文件（来自清单）。");
            Console.WriteLine("                             以 `regex:` 开头的行按正则匹配；每个文件路径占一行。");
            Console.WriteLine();
            Console.WriteLine("  -validate                - 对已下载的文件进行校验和验证");
            Console.WriteLine("  -manifest-only           - 仅下载将要下载的 Depot 的人类可读清单。");
            Console.WriteLine("  -cellid <#>              - 覆盖要下载的内容服务器 CellID。");
            Console.WriteLine("  -proxy <setting>         - 网络代理：off（直连）、system（系统代理）或 http://host:port（自定义）。（默认：off）");
            Console.WriteLine("  -proxy-bypass-download   - 配合 -proxy 使用：查询下载服务器与下载游戏数据时不走代理，其余流量仍走代理。");
            Console.WriteLine("  -max-downloads <#>       - 并发下载数据块的最大数量。（默认：8）");
            Console.WriteLine("  -loginid <#>             - 十进制唯一的 32 位 Steam LogonID，同时运行多个 StarDepotDownloader 实例时需要。");
            Console.WriteLine("  -use-lancache            - 强制通过局域网内的 Lancache 实例下载。");
            Console.WriteLine();
            Console.WriteLine("  -debug                   - 启用详细调试日志。");
            Console.WriteLine("  --json                   - 在 stdout 输出 NDJSON 事件，人类可读信息写到 stderr。");
            Console.WriteLine("  -V or --version          - 打印版本与运行时信息。");
        }

        static void PrintVersion(bool printExtra = false)
        {
            var version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
            Console.WriteLine($"StarDepotDownloader v{version}");

            if (!printExtra)
            {
                return;
            }

            Console.WriteLine($"运行时：{RuntimeInformation.FrameworkDescription}，系统：{RuntimeInformation.OSDescription}");
        }
    }
}
