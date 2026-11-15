// This file is subject to the terms and conditions defined
// in file 'LICENSE', which is part of this source code package.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.IsolatedStorage;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using ProtoBuf;

namespace StarDepotDownloader
{
    [ProtoContract]
    public class AccountSettingsStore
    {
        // Member 1 was a Dictionary<string, byte[]> for SentryData.

        [ProtoMember(2, IsRequired = false)]
        public ConcurrentDictionary<string, int> ContentServerPenalty { get; private set; }

        // Member 3 was a Dictionary<string, string> for LoginKeys.

        /// <summary>账号名 → DPAPI 加密后的 Steam refresh token。</summary>
        [ProtoMember(4, IsRequired = false)]
        public Dictionary<string, string> StoredLoginTokens { get; private set; }

        /// <summary>账号名 → DPAPI 加密后的 Steam Guard 机器令牌。</summary>
        [ProtoMember(5, IsRequired = false)]
        public Dictionary<string, string> StoredGuardData { get; private set; }

        string FileName;

        AccountSettingsStore()
        {
            ContentServerPenalty = new ConcurrentDictionary<string, int>();
            StoredLoginTokens = new(StringComparer.OrdinalIgnoreCase);
            StoredGuardData = new(StringComparer.OrdinalIgnoreCase);
        }

        static bool Loaded
        {
            get { return Instance != null; }
        }

        public static AccountSettingsStore Instance;
        static readonly IsolatedStorageFile IsolatedStorage = IsolatedStorageFile.GetUserStoreForAssembly();

        // 绝对路径走普通文件，其余沿用旧版 IsolatedStorage，避免破坏 CLI 历史行为
        static bool UsesDirectFile(string filename) => Path.IsPathRooted(filename);

        public static void LoadFromFile(string filename)
        {
            if (Loaded)
                throw new Exception("Config already loaded");

            if (Exists(filename))
            {
                try
                {
                    using var fs = OpenRead(filename);
                    using var ds = new DeflateStream(fs, CompressionMode.Decompress);
                    Instance = ProtobufModel.Instance.Deserialize<AccountSettingsStore>(ds);
                }
                catch (IOException ex)
                {
                    Console.WriteLine("Failed to load account settings: {0}", ex.Message);
                    Instance = new AccountSettingsStore();
                }
            }
            else
            {
                Instance = new AccountSettingsStore();
            }

            Instance.PruneUnreadableCredentials();
            Instance.FileName = filename;
        }

        public static void Save()
        {
            if (!Loaded)
                throw new Exception("Saved config before loading");

            try
            {
                if (!UsesDirectFile(Instance.FileName))
                {
                    using var isolated = IsolatedStorage.OpenFile(Instance.FileName, FileMode.Create, FileAccess.Write);
                    WriteTo(isolated);
                    return;
                }

                string filename = Instance.FileName;
                string directory = Path.GetDirectoryName(filename);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                // 先写临时文件再替换，避免写入中断毁掉整个凭据文件
                string temporary = filename + ".tmp";
                using (var fs = File.Open(temporary, FileMode.Create, FileAccess.Write))
                {
                    WriteTo(fs);
                }

                File.Move(temporary, filename, overwrite: true);
            }
            catch (IOException ex)
            {
                Console.WriteLine("Failed to save account settings: {0}", ex.Message);
            }
        }

        static void WriteTo(Stream stream)
        {
            using var ds = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true);
            ProtobufModel.Instance.Serialize(ds, Instance);
        }

        static bool Exists(string filename) =>
            UsesDirectFile(filename) ? File.Exists(filename) : IsolatedStorage.FileExists(filename);

        static Stream OpenRead(string filename) =>
            UsesDirectFile(filename)
                ? File.Open(filename, FileMode.Open, FileAccess.Read)
                : IsolatedStorage.OpenFile(filename, FileMode.Open, FileAccess.Read);

        public bool TryGetLoginToken(string account, out string token) =>
            TryRead(StoredLoginTokens, account, out token);

        public bool HasLoginToken(string account) => TryGetLoginToken(account, out _);

        public void SetLoginToken(string account, string token) =>
            StoredLoginTokens[account] = ProtectValue(account, token);

        public void RemoveLoginToken(string account) => StoredLoginTokens.Remove(account);

        public IReadOnlyCollection<string> LoginAccounts => StoredLoginTokens.Keys;

        public bool TryGetGuardData(string account, out string data) =>
            TryRead(StoredGuardData, account, out data);

        public void SetGuardData(string account, string data) =>
            StoredGuardData[account] = ProtectValue(account, data);

        public void RemoveGuardData(string account) => StoredGuardData.Remove(account);

        public void ClearCredentials()
        {
            StoredLoginTokens.Clear();
            StoredGuardData.Clear();
        }

        const string ProtectedPrefix = "dpapi:v1:";
        const string EntropySalt = "StarDepotDownloader/account.config";

        static readonly Lazy<string> MachineId = new(() =>
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) as string
                ?? string.Empty);

        static bool TryRead(Dictionary<string, string> entries, string account, out string value)
        {
            value = null;
            if (!entries.TryGetValue(account, out string stored))
            {
                return false;
            }

            value = TryUnprotect(account, stored);
            return value != null;
        }

        void PruneUnreadableCredentials()
        {
            Prune(StoredLoginTokens);
            Prune(StoredGuardData);

            static void Prune(Dictionary<string, string> entries)
            {
                foreach (string account in entries.Keys.ToArray())
                {
                    if (TryUnprotect(account, entries[account]) is null)
                    {
                        entries.Remove(account);
                    }
                }
            }
        }

        static string ProtectValue(string account, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            byte[] blob = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(value),
                CreateEntropy(account),
                DataProtectionScope.CurrentUser
            );

            return ProtectedPrefix + Convert.ToHexString(blob);
        }

        static string TryUnprotect(string account, string value)
        {
            // 旧版明文不再接受；解密失败说明换机/换用户或文件损坏
            if (string.IsNullOrEmpty(value) || !value.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
            {
                return null;
            }

            try
            {
                byte[] blob = Convert.FromHexString(value[ProtectedPrefix.Length..]);
                return Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(blob, CreateEntropy(account), DataProtectionScope.CurrentUser)
                );
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return null;
            }
        }

        static byte[] CreateEntropy(string account) =>
            Encoding.UTF8.GetBytes($"{account.ToLowerInvariant()}|{MachineId.Value}|{EntropySalt}");
    }
}
