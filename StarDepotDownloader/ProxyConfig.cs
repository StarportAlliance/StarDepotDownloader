// This file is subject to the terms and conditions defined
// in file 'LICENSE', which is part of this source code package.

using System;

namespace StarDepotDownloader
{
    enum ProxyMode
    {
        Off,
        System,
        Custom
    }

    static class ProxyConfig
    {
        public static ProxyMode Mode { get; private set; } = ProxyMode.Off;

        public static Uri Address { get; private set; } = null;

        public static bool Enabled => Mode != ProxyMode.Off;

        public static bool BypassDownload { get; private set; }

        public static bool BypassDownloadEnabled => Enabled && BypassDownload;

        public static void ApplyBypassDownload(bool value)
        {
            BypassDownload = value;
        }

        public static void Apply(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                Mode = ProxyMode.Off;
                Address = null;
                return;
            }

            if (value.Equals("system", StringComparison.OrdinalIgnoreCase))
            {
                Mode = ProxyMode.System;
                Address = null;
                return;
            }

            if (!Uri.TryCreate(value, UriKind.Absolute, out var address)
                || address.Scheme != Uri.UriSchemeHttp
                || address.Port <= 0)
            {
                throw new SddException(
                    SddErrorCodes.InvalidArguments,
                    $"错误：无法识别的代理设置 '{value}'，应填写 off、system 或 http://host:port。",
                    1);
            }

            Mode = ProxyMode.Custom;
            Address = address;
        }
    }
}
