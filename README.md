<div align="center">
  <img src="./Icon/StarDepotDownloader.svg" alt="StarDepotDownloader" width="128" height="128">
  <h1>StarDepotDownloader</h1>
  <p>基于 SteamKit2 的 Steam Depot 下载器</p>
</div>

## 安装

从 [Releases 页面](https://github.com/StarportAlliance/StarDepotDownloader/releases/latest) 下载 Windows 压缩包（x64 / Arm64），需要 Windows 10 1809 或更高版本。

## 用法

### 下载某个应用的单个或全部 Depot

```powershell
./StarDepotDownloader -app <id> [-depot <id> [-manifest <id>]]
                      [-username <username> [-password <password>]] [其他选项]
```

示例：`./StarDepotDownloader -app 730 -depot 731 -manifest 7617088375292372759`

默认使用匿名账号（[可在此查看该账号可访问的应用](https://steamdb.info/sub/17906/)）。

如需使用自己的账号，请指定 `-username <username>`。如果未指定 `-password` 参数，程序会以交互方式询问密码。

### 使用 pubfile id 下载创意工坊项目

```powershell
./StarDepotDownloader -app <id> -pubfile <id> [-username <username> [-password <password>]]
```

示例：`./StarDepotDownloader -app 730 -pubfile 1885082371`

### 使用 ugc id 下载创意工坊项目

```powershell
./StarDepotDownloader -app <id> -ugc <id> [-username <username> [-password <password>]]
```

示例：`./StarDepotDownloader -app 730 -ugc 770604181014286929`

### 账号与凭据管理

首次登录时指定 `-remember-password` 可将登录凭据保存到本机，之后无需再次输入密码或两步验证码。

```powershell
# 查看是否已保存凭据
./StarDepotDownloader -auth-status

# 在线校验并续期保存的凭据（需要 -remember-password）
./StarDepotDownloader -auth-status -online -username <username> -remember-password

# 仅登录并保存凭据，不下载
./StarDepotDownloader -login-only -username <username> -remember-password

# 清除本机保存的所有凭据
./StarDepotDownloader -logout
```

凭据使用 Windows DPAPI 加密，并绑定当前 Windows 用户与机器；复制到其他用户或机器后无法使用。

## 参数

#### 身份验证

| 参数                   | 说明                                                                                                        |
| ---------------------- | ----------------------------------------------------------------------------------------------------------- |
| `-username <user>`     | 用于访问受限内容的账号用户名。（别名 `-user`）                                                              |
| `-password <pass>`     | 用于访问受限内容的账号密码。（别名 `-pass`）                                                                |
| `-remember-password`   | 设置后会记住该用户的登录会话，供后续登录使用。（将 `-username <username> -remember-password` 作为登录凭据） |
| `-qr`                  | 显示登录二维码，可用 Steam 手机应用扫描。                                                                   |
| `-no-mobile`           | 优先输入 2FA 验证码，而不是在 Steam 手机应用中确认。                                                        |
| `-loginid <#>`         | 十进制 32 位整数形式的 Steam LogonID，并发运行多个 StarDepotDownloader 实例时必须指定。                     |
| `-account-file <path>` | 使用指定的凭据文件。绝对路径直接读写该文件，相对路径沿用独立存储。                                          |
| `-auth-status`         | 报告是否存在已保存的凭据后退出。                                                                            |
| `-online`              | 配合 `-auth-status` 在线校验并续期凭据（需要 `-remember-password`）。                                       |
| `-login-only`          | 仅执行登录后退出（需要 `-username` 或 `-qr`）。                                                             |
| `-logout`              | 清除本机保存的凭据后退出。                                                                                  |

#### 下载

| 参数                     | 说明                                                                      |
| ------------------------ | ------------------------------------------------------------------------- |
| `-app <#>`               | 要下载的 AppID。                                                          |
| `-depot <#>`             | 要下载的 DepotID。                                                        |
| `-manifest <id>`         | 要下载内容的 manifest id（需要配合 `-depot`，默认为当前分支的最新版本）。 |
| `-ugc <#>`               | 要下载的 UGC ID。                                                         |
| `-pubfile <#>`           | 要下载的 PublishedFileId。（会自动解析为 UGC id）                         |
| `-branch <branchname>`   | 如果存在则从指定分支下载（默认：Public）。（别名 `-beta`）                |
| `-branchpassword <pass>` | 分支密码（如适用）。（别名 `-betapassword`）                              |

#### 下载配置

| 参数                   | 说明                                                                                                                        |
| ---------------------- | --------------------------------------------------------------------------------------------------------------------------- |
| `-all-platforms`       | 使用 `-app` 时下载所有平台专属的 Depot。                                                                                    |
| `-os <os>`             | 下载游戏对应的操作系统（windows、macos 或 linux，默认：程序当前运行的操作系统）                                             |
| `-osarch <arch>`       | 下载游戏对应的架构（32 或 64，默认：宿主架构）                                                                              |
| `-all-archs`           | 使用 `-app` 时下载所有架构专属的 Depot。                                                                                    |
| `-all-languages`       | 使用 `-app` 时下载所有语言专属的 Depot。                                                                                    |
| `-language <lang>`     | 下载游戏对应的语言（默认：english）                                                                                         |
| `-lowviolence`         | 使用 `-app` 时下载低暴力版本 Depot。                                                                                        |
| `-dir <installdir>`    | 存放下载文件的目录。                                                                                                        |
| `-config-dir <path>`   | 下载器元数据目录（默认：`<installdir>/.StarDepotDownloader`）。                                                             |
| `-filelist <file.txt>` | 本地文件路径，该文件包含要从 manifest 下载的文件列表。如需使用正则匹配，请在文件路径前加上 `regex:`。每个文件路径独占一行。 |
| `-validate`            | 对已下载文件进行校验和验证。（别名 `-verify-all`、`-verify_all`）                                                           |
| `-manifest-only`       | 下载将下载的 Depot 的可读 manifest。                                                                                        |
| `-cellid <#>`          | 覆盖要下载的内容服务器 CellID。                                                                                             |
| `-max-downloads <#>`   | 并发下载分块的最大数量。（默认：8）                                                                                         |
| `-use-lancache`        | 强制通过局域网中的 Lancache 实例下载。                                                                                      |

#### 网络

| 参数                     | 说明                                                                                                                                                                     |
| ------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `-proxy <setting>`       | 网络代理：`off`（直连）、`system`（系统代理）或 `http://host:port`（自定义 HTTP 代理，不支持 SOCKS 与代理认证）。（默认：`off`）                                         |
| `-proxy-bypass-download` | 配合 `-proxy` 使用：查询下载服务器与下载游戏数据时不走代理（按本机网络自动选择 Steam 下载节点），登录、鉴权等其余流量仍走代理。代理为 `off` 或未指定 `-proxy` 时无效果。 |

#### 其他

| 参数                | 说明                                                   |
| ------------------- | ------------------------------------------------------ |
| `-debug`            | 启用详细的调试日志。                                   |
| `--json`            | 在标准输出输出 NDJSON 事件，人类可读信息改走标准错误。 |
| `-V` 或 `--version` | 输出版本与运行时信息。                                 |

## JSON 输出

指定 `--json` 后，标准输出只包含 NDJSON 事件（每行一个 JSON 对象），人类可读日志与错误信息全部写入标准错误。程序不会读取标准输入，需要交互的认证会直接失败并返回 `auth_required`。

| 事件       | 字段                                             | 说明                                   |
| ---------- | ------------------------------------------------ | -------------------------------------- |
| `start`    | `app`、`totalBytes`、`depots[{depot, manifest}]` | 下载开始，`manifest` 为字符串。        |
| `progress` | `downloaded`、`total`、`percent`                 | 下载进度，最多每 250ms 一次。          |
| `auth`     | `account`                                        | 登录完成。                             |
| `qr`       | `size`、`rows`                                   | 二维码矩阵，`rows` 为 0/1 字符串数组。 |
| `status`   | `hasCredentials`、`account`                      | `-auth-status` 的结果。                |
| `done`     | `bytes`                                          | 下载完成，`bytes` 为解压后大小。       |
| `error`    | `code`、`message`                                | 出错，同时以非零退出码结束。           |

常见错误码：`invalid_arguments`、`auth_required`、`auth_failed`、`depot_unavailable`、`download_failed`、`canceled`、`internal_error`。

| 退出码 | 含义                                   |
| ------ | -------------------------------------- |
| `0`    | 成功。                                 |
| `1`    | 参数错误、下载失败、被取消或内部错误。 |
| `2`    | 需要登录（`auth_required`）。          |
| `3`    | 认证失败，或无法在线校验凭据。         |
| `4`    | 请求的 Depot 不可用。                  |