// This file is subject to the terms and conditions defined
// in file 'LICENSE', which is part of this source code package.

using System;
using System.Threading.Tasks;
using SteamKit2.Authentication;

namespace StarDepotDownloader
{
    // This is practically copied from https://github.com/SteamRE/SteamKit/blob/master/SteamKit2/SteamKit2/Steam/Authentication/UserConsoleAuthenticator.cs
    internal class ConsoleAuthenticator : IAuthenticator
    {
        /// <inheritdoc />
        public Task<string> GetDeviceCodeAsync(bool previousCodeWasIncorrect)
        {
            EnsureInteractive();
            if (previousCodeWasIncorrect)
            {
                Console.Error.WriteLine("你之前输入的两步验证码不正确。");
            }

            string code;

            do
            {
                Console.Error.Write("Steam Guard！请输入身份验证器应用中的两步验证码：");
                code = Console.ReadLine()?.Trim();

                if (code == null)
                {
                    break;
                }
            }
            while (string.IsNullOrEmpty(code));

            return Task.FromResult(code!);
        }

        /// <inheritdoc />
        public Task<string> GetEmailCodeAsync(string email, bool previousCodeWasIncorrect)
        {
            EnsureInteractive();
            if (previousCodeWasIncorrect)
            {
                Console.Error.WriteLine("你之前输入的两步验证码不正确。");
            }

            string code;

            do
            {
                Console.Error.Write($"Steam Guard！请输入发送到 {email} 邮箱的验证码：");
                code = Console.ReadLine()?.Trim();

                if (code == null)
                {
                    break;
                }
            }
            while (string.IsNullOrEmpty(code));

            return Task.FromResult(code!);
        }

        /// <inheritdoc />
        public Task<bool> AcceptDeviceConfirmationAsync()
        {
            EnsureInteractive();
            if (ContentDownloader.Config.SkipAppConfirmation)
            {
                return Task.FromResult(false);
            }

            Console.Error.WriteLine("Steam Guard！请在 Steam 手机应用中确认登录...");

            return Task.FromResult(true);
        }

        static void EnsureInteractive()
        {
            if (ContentDownloader.Config.Interactive)
            {
                return;
            }

            ContentDownloader.SetAuthFailure(SddErrorCodes.AuthRequired);
            throw new SddException(
                SddErrorCodes.AuthRequired,
                "Steam 要求交互式验证，但交互式登录已禁用。",
                2
            );
        }
    }
}
