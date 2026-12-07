using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SkillTimer.Core;

/// <summary>
/// 米游社国服原神每日签到与实时便笺。支持米游社 App 扫码登录（SToken）+ 小组件 widget/v2 接口；
/// Cookie 与 SToken 均用 Windows DPAPI 加密后单独存 <c>miyoushe.json</c>，不写进配置表，也绝不进日志。
/// </summary>
public sealed partial class MiyousheService
{
    public const string ActId = "e202311201442471";
    public const int MaxAttemptsPerDay = 3;
    public const string HyperionAppVersion = "2.119.2";
    public const string HyperionSdkVersion = "2.44.0";

    private const long AppReleaseTimestamp = 1795579200;
    private const string BaseUrl = "https://api-takumi.mihoyo.com";
    private const string MiyousheApiBaseUrl = "https://api-takumi.miyoushe.com";
    private const string PassportBaseUrl = "https://passport-api.mihoyo.com";
    private const string RecordBaseUrl = "https://api-takumi-record.mihoyo.com";
    private const string DeviceFpUrl = "https://public-data-api.mihoyo.com/device-fp/api/getFp";
    private const string Lk2Salt = "sidQFEglajEz7FA0Aj7HQPV88zpf17SO";
    private const string WebSalt1 = "8fb73233f73e200aa1f818b5705d4442";
    private const string Ds2Salt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string AppSalt1 = "24cf11fb14a84f0683e7cadf7c788ba2";
    private const string AppSalt2 = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v";
    private const string PassportSalt = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";
    private static readonly string LifeCycleId = Guid.NewGuid().ToString("D");
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) miHoYoBBS/" + HyperionAppVersion;
    private const string DefaultMobileRecordUserAgent =
        "Mozilla/5.0 (Linux; Android 17) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/157.0.0.0 Mobile Safari/537.36 miHoYoBBS/" + HyperionAppVersion;

    private static readonly HttpClient Http = CreateHttp();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _statePath;
    private readonly Func<DateTime> _clock;

    public MiyousheService(string statePath, Func<DateTime>? clock = null)
    {
        _statePath = statePath;
        _clock = clock ?? (() => DateTime.Now);
    }

    public MiyousheState State { get; private set; } = new();

    /// <summary>读盘失败时的说明；没有失败就是 null。</summary>
    public string? LoadWarning { get; private set; }

    public bool HasStoken => TryGetStoken(out _, out _, out _);

    public bool IsLoggedIn => !State.SessionExpired
                              && State.Uid.Length > 0
                              && (HasStoken || TryGetCookie(out _));

    public string DisplayName => State.Nickname.Length > 0 ? State.Nickname : State.Uid;

    public void Load()
    {
        LoadWarning = null;
        State = new MiyousheState();

        if (!File.Exists(_statePath))
        {
            return;
        }

        try
        {
            State = JsonSerializer.Deserialize<MiyousheState>(File.ReadAllText(_statePath), JsonOptions)
                    ?? new MiyousheState();
        }
        catch (Exception e)
        {
            State = new MiyousheState();
            LoadWarning = "读取米游社登录状态失败：" + e.Message;
            return;
        }

        var cookieOk = State.ProtectedCookie.Length == 0 || TryGetCookie(out _);
        var stokenOk = State.ProtectedStoken.Length == 0 || TryGetStoken(out _, out _, out _);
        if (!cookieOk && !stokenOk)
        {
            State.SessionExpired = true;
            LoadWarning = "米游社登录状态无法解密（换过 Windows 账户？），请重新扫码登录";
        }
    }

    public void Logout()
    {
        State = new MiyousheState();

        try
        {
            // 先覆盖成空状态，不能只删文件：删失败时旧 Cookie 会在下次启动被重新读回来
            Save();
        }
        catch
        {
            try
            {
                File.Delete(_statePath);
            }
            catch
            {
                // 写盘/删除都失败只能靠内存清空；下次启动仍可能读回旧文件
            }
        }
    }

    /// <summary>把浏览器 Cookie 换成原神国服角色列表；不落盘。</summary>
    public async Task<MiyousheLoginResult> FetchRolesAsync(string rawCookie, CancellationToken token = default)
    {
        var cookie = NormalizeCookie(rawCookie);

        if (cookie is null)
        {
            return MiyousheLoginResult.Fail("Cookie 不完整：至少要有 ltoken 和 ltuid（或 account_id、ltoken_v2/ltuid_v2）");
        }

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get,
                BaseUrl + "/binding/api/getUserGameRolesByCookie?game_biz=hk4e_cn");
            AddCommonHeaders(request, cookie, signGame: false);

            var (retcode, message, data) = await SendAsync(request, token).ConfigureAwait(false);

            if (retcode != 0)
            {
                return MiyousheLoginResult.Fail(retcode is -100 or 10001
                    ? "Cookie 已失效或不是米游社登录态，请重新登录"
                    : $"读取游戏角色失败（{retcode}）：{message}");
            }

            var roles = new List<MiyousheRole>();

            if (data is { } body
                && body.TryGetProperty("list", out var list)
                && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in list.EnumerateArray())
                {
                    var uid = item.TryGetProperty("game_uid", out var u) ? u.GetString() : null;
                    var region = item.TryGetProperty("region", out var r) ? r.GetString() : null;
                    var nickname = item.TryGetProperty("nickname", out var n) ? n.GetString() : null;

                    if (uid is { Length: > 0 } && region is { Length: > 0 }
                        && region.StartsWith("cn_", StringComparison.Ordinal))
                    {
                        roles.Add(new MiyousheRole(uid, region, nickname ?? ""));
                    }
                }
            }

            return roles.Count == 0
                ? MiyousheLoginResult.Fail("这个 Cookie 下没有找到原神国服角色")
                : new MiyousheLoginResult(true, "登录成功", roles);
        }
        catch (Exception e)
        {
            return MiyousheLoginResult.Fail("连接米游社失败：" + e.Message);
        }
    }

    /// <summary>向米游社 Passport 申请一次 App 扫码登录二维码。</summary>
    public async Task<MiyousheQrCreateResult> CreateQrLoginAsync(CancellationToken token = default)
    {
        var deviceId = Guid.NewGuid().ToString("D");
        var deviceFp = !string.IsNullOrWhiteSpace(State.DeviceProfile?.DeviceFp)
            ? State.DeviceProfile!.DeviceFp
            : !string.IsNullOrWhiteSpace(State.DeviceFp) ? State.DeviceFp : "38d81e3b25e81";

        try
        {
            var req = new HttpRequestMessage(HttpMethod.Post,
                PassportBaseUrl + "/account/ma-cn-passport/app/createQRLogin")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            AddPassportDesktopHeaders(req, deviceId, deviceFp);

            var (retcode, message, data) = await SendAsync(req, token).ConfigureAwait(false);
            if (retcode == 0 && data is { ValueKind: JsonValueKind.Object } body)
            {
                var url = body.TryGetProperty("url", out var u) ? u.GetString() : null;
                var ticket = body.TryGetProperty("ticket", out var tk) ? tk.GetString() : null;
                if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(ticket))
                {
                    return new MiyousheQrCreateResult(true, "OK", url, ticket, deviceId);
                }

                return new MiyousheQrCreateResult(false, "米游社未返回二维码数据", null, null, deviceId);
            }

            return new MiyousheQrCreateResult(false, $"获取二维码失败（{retcode}）：{message}", null, null, deviceId);
        }
        catch (Exception e)
        {
            return new MiyousheQrCreateResult(false, "连接米游社失败：" + e.Message, null, null, deviceId);
        }
    }

    /// <summary>轮询米游社 App 扫码登录状态；Confirmed 时提取 stuid / stoken / mid。</summary>
    public async Task<MiyousheQrPollResult> QueryQrLoginStatusAsync(
        string ticket, string deviceId, CancellationToken token = default)
    {
        var deviceFp = !string.IsNullOrWhiteSpace(State.DeviceProfile?.DeviceFp)
            ? State.DeviceProfile!.DeviceFp
            : !string.IsNullOrWhiteSpace(State.DeviceFp) ? State.DeviceFp : "38d81e3b25e81";

        try
        {
            var payload = JsonSerializer.Serialize(new { ticket });
            var req = new HttpRequestMessage(HttpMethod.Post,
                PassportBaseUrl + "/account/ma-cn-passport/app/queryQRLoginStatus")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            AddPassportDesktopHeaders(req, deviceId, deviceFp);

            var (retcode, message, data) = await SendAsync(req, token).ConfigureAwait(false);
            if (retcode == -106 || message.Contains("过期", StringComparison.Ordinal) || message.Contains("expired", StringComparison.OrdinalIgnoreCase))
            {
                return new MiyousheQrPollResult(MiyousheQrStatus.Expired, "二维码已过期", null, null, null);
            }

            if (retcode != 0 || data is not { ValueKind: JsonValueKind.Object } body)
            {
                return new MiyousheQrPollResult(MiyousheQrStatus.Error, $"查询扫码状态失败（{retcode}）：{message}", null, null, null);
            }

            var status = body.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
            if (status.Equals("Created", StringComparison.OrdinalIgnoreCase)
                || status.Equals("Init", StringComparison.OrdinalIgnoreCase))
            {
                return new MiyousheQrPollResult(MiyousheQrStatus.Waiting, "等待扫码", null, null, null);
            }

            if (status.Equals("Scanned", StringComparison.OrdinalIgnoreCase))
            {
                return new MiyousheQrPollResult(MiyousheQrStatus.Scanned, "已扫码，请在手机确认", null, null, null);
            }

            if (status.Equals("Confirmed", StringComparison.OrdinalIgnoreCase))
            {
                string? stoken = null;
                if (body.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in tokens.EnumerateArray())
                    {
                        var tt = item.TryGetProperty("token_type", out var ttn) && ttn.TryGetInt32(out var tv) ? tv : 0;
                        var tvStr = item.TryGetProperty("token", out var tn) ? tn.GetString() : null;
                        if (tt == 1 && !string.IsNullOrWhiteSpace(tvStr))
                        {
                            stoken = tvStr;
                            break;
                        }

                        if (stoken is null && !string.IsNullOrWhiteSpace(tvStr))
                        {
                            stoken = tvStr;
                        }
                    }
                }

                string? stuid = null;
                string? mid = null;
                if (body.TryGetProperty("user_info", out var ui) && ui.ValueKind == JsonValueKind.Object)
                {
                    if (ui.TryGetProperty("aid", out var aidNode))
                    {
                        stuid = aidNode.ValueKind switch
                        {
                            JsonValueKind.String => aidNode.GetString(),
                            JsonValueKind.Number => aidNode.GetRawText(),
                            _ => null,
                        };
                    }

                    if (ui.TryGetProperty("mid", out var midNode))
                    {
                        mid = midNode.GetString();
                    }
                }

                return new MiyousheQrPollResult(MiyousheQrStatus.Confirmed, "扫码成功", stuid, stoken, mid);
            }

            return new MiyousheQrPollResult(MiyousheQrStatus.Expired, "二维码已失效", null, null, null);
        }
        catch (Exception e)
        {
            return new MiyousheQrPollResult(MiyousheQrStatus.Error, "网络错误：" + e.Message, null, null, null);
        }
    }

    /// <summary>用 SToken（扫码获得）换取网页端 LToken + CookieToken，供每日签到与网页桥接使用。</summary>
    public async Task<string?> ExchangeCookieByStokenAsync(
        string stuid, string stoken, string mid, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(stuid) || string.IsNullOrWhiteSpace(stoken) || string.IsNullOrWhiteSpace(mid))
        {
            return null;
        }

        await EnsureDeviceFpAsync(forceRefresh: false, token).ConfigureAwait(false);
        var ltoken = await ExchangeSingleTokenAsync(2, stoken, mid, token).ConfigureAwait(false);
        var cookieToken = await ExchangeSingleTokenAsync(4, stoken, mid, token).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(ltoken) && string.IsNullOrWhiteSpace(cookieToken))
        {
            return null;
        }

        var parts = new List<string>
        {
            $"ltuid_v2={stuid}",
            $"account_id_v2={stuid}",
            $"account_mid_v2={mid}",
            $"ltmid_v2={mid}",
            $"ltuid={stuid}",
            $"account_id={stuid}",
        };
        if (!string.IsNullOrWhiteSpace(ltoken))
        {
            parts.Add($"ltoken_v2={ltoken}");
            parts.Add($"ltoken={ltoken}");
        }
        if (!string.IsNullOrWhiteSpace(cookieToken))
        {
            parts.Add($"cookie_token_v2={cookieToken}");
            parts.Add($"cookie_token={cookieToken}");
        }

        return string.Join("; ", parts);
    }

    private async Task<string?> ExchangeSingleTokenAsync(
        int dstTokenType, string stoken, string mid, CancellationToken token)
    {
        var payload = JsonSerializer.Serialize(new
        {
            dst_token_type = dstTokenType,
            mid,
            src_token = new
            {
                token_type = 1,
                token = stoken,
            },
        });

        var req = new HttpRequestMessage(HttpMethod.Post, PassportBaseUrl + "/account/ma-cn-session/app/exchange")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };

        var p = State.DeviceProfile;
        req.Headers.TryAddWithoutValidation("DS", CreatePassportDs(payload));
        req.Headers.TryAddWithoutValidation("x-rpc-app_id", "ddxf5qt290cg");
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
        req.Headers.TryAddWithoutValidation("x-rpc-game_biz", "bbs_cn");
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", HyperionAppVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-sdk_version", HyperionSdkVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-account_version", HyperionSdkVersion);
        req.Headers.TryAddWithoutValidation("x-rpc-lifecycle_id", LifeCycleId);
        req.Headers.TryAddWithoutValidation("x-rpc-device_id", p is { AndroidId.Length: > 0 } ? p.AndroidId : State.DeviceId);
        req.Headers.TryAddWithoutValidation("x-rpc-device_fp", p is { DeviceFp.Length: > 0 } ? p.DeviceFp : State.DeviceFp);
        req.Headers.TryAddWithoutValidation("x-rpc-device_name", (p?.DeviceName ?? "Xiaomi 18 Pro").Replace(' ', '+'));
        req.Headers.TryAddWithoutValidation("x-rpc-device_model", p?.Model ?? "2609BPN61G");
        req.Headers.TryAddWithoutValidation("x-rpc-sys_version", p?.OsVersion ?? "17");

        var (retcode, _, data) = await SendAsync(req, token).ConfigureAwait(false);
        if (retcode == 0 && data is { ValueKind: JsonValueKind.Object } body
            && body.TryGetProperty("token", out var tkNode) && tkNode.ValueKind == JsonValueKind.Object
            && tkNode.TryGetProperty("token", out var valNode))
        {
            return valNode.GetString();
        }

        return null;
    }

    /// <summary>用 SToken 获取账号下绑定的原神国服角色，并顺带换取用于每日签到的 Cookie。</summary>
    public async Task<(MiyousheLoginResult RolesResult, string? ExchangedCookie)> FetchRolesByStokenAsync(
        string stuid, string stoken, string mid, CancellationToken token = default)
    {
        try
        {
            await EnsureDeviceFpAsync(forceRefresh: false, token).ConfigureAwait(false);
            var exchangedCookie = await ExchangeCookieByStokenAsync(stuid, stoken, mid, token).ConfigureAwait(false);

            var req = new HttpRequestMessage(HttpMethod.Get,
                MiyousheApiBaseUrl + "/binding/api/getUserGameRolesByStoken");
            req.Headers.TryAddWithoutValidation("Cookie", $"stuid={stuid};stoken={stoken};mid={mid};");
            req.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
            req.Headers.TryAddWithoutValidation("x-rpc-app_id", "ddxf5qt290cg");
            req.Headers.TryAddWithoutValidation("DS", CreateAppDs1());
            req.Headers.TryAddWithoutValidation("x-rpc-app_version", HyperionAppVersion);
            req.Headers.TryAddWithoutValidation("User-Agent", GetRecordUserAgent());
            req.Headers.TryAddWithoutValidation("Referer", "https://app.mihoyo.com");
            AddAndroidDeviceHeaders(req, useAndroidIdAsDeviceId: true);

            var (retcode, message, data) = await SendAsync(req, token).ConfigureAwait(false);
            if (retcode == 0 && data is { ValueKind: JsonValueKind.Object } body
                && body.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                var roles = new List<MiyousheRole>();
                foreach (var item in list.EnumerateArray())
                {
                    var biz = item.TryGetProperty("game_biz", out var gb) ? gb.GetString() ?? "" : "";
                    var uid = item.TryGetProperty("game_uid", out var u) ? u.GetString() : null;
                    var region = item.TryGetProperty("region", out var r) ? r.GetString() : null;
                    var nickname = item.TryGetProperty("nickname", out var n) ? n.GetString() : null;

                    if (uid is { Length: > 0 } && region is { Length: > 0 }
                        && region.StartsWith("cn_", StringComparison.Ordinal)
                        && (biz.Length == 0 || biz.Equals("hk4e_cn", StringComparison.OrdinalIgnoreCase)))
                    {
                        roles.Add(new MiyousheRole(uid, region, nickname ?? ""));
                    }
                }

                if (roles.Count > 0)
                {
                    return (new MiyousheLoginResult(true, "登录成功", roles), exchangedCookie);
                }
            }

            // 兜底：若 getUserGameRolesByStoken 未返回国服原神角色，用换出的 Cookie 再查一次
            if (!string.IsNullOrWhiteSpace(exchangedCookie))
            {
                var fallback = await FetchRolesAsync(exchangedCookie, token).ConfigureAwait(false);
                if (fallback.Ok)
                {
                    return (fallback, exchangedCookie);
                }
            }

            var errMsg = retcode != 0
                ? $"读取游戏角色失败（{retcode}）：{message}"
                : "这个米游社账号下没有找到原神国服角色";
            return (MiyousheLoginResult.Fail(errMsg), exchangedCookie);
        }
        catch (Exception e)
        {
            return (MiyousheLoginResult.Fail("连接米游社失败：" + e.Message), null);
        }
    }

    /// <summary>保存米游社 App 扫码登录态（DPAPI 加密存储 SToken 与换取的 Cookie，保留已生成设备画像）。</summary>
    public string? SaveStokenLogin(
        string stuid, string stoken, string mid, string? exchangedCookie, MiyousheRole role)
    {
        if (string.IsNullOrWhiteSpace(stuid) || string.IsNullOrWhiteSpace(stoken))
        {
            return "SToken 不完整，无法保存";
        }

        string protectedStoken;
        try
        {
            var stokenJson = JsonSerializer.Serialize(new { stuid, stoken, mid });
            protectedStoken = Convert.ToBase64String(Dpapi.Protect(Encoding.UTF8.GetBytes(stokenJson)));
        }
        catch (Exception e)
        {
            return "SToken 加密失败：" + e.Message;
        }

        var protectedCookie = "";
        var normalized = NormalizeCookie(exchangedCookie);
        if (normalized is not null)
        {
            try
            {
                protectedCookie = Convert.ToBase64String(Dpapi.Protect(Encoding.UTF8.GetBytes(normalized)));
            }
            catch
            {
                // Cookie 加密失败不阻断 SToken 保存，后续签到时会自动再换
            }
        }

        var previous = State;
        State = new MiyousheState
        {
            ProtectedStoken = protectedStoken,
            ProtectedCookie = protectedCookie,
            Uid = role.Uid,
            Region = role.Region,
            Nickname = role.Nickname,
            DeviceId = previous.DeviceId,
            DeviceFp = previous.DeviceFp,
            DeviceProfile = previous.DeviceProfile,
        };

        try
        {
            Save();
            return null;
        }
        catch (Exception e)
        {
            State = previous;
            return "写入登录状态失败：" + e.Message;
        }
    }

    /// <summary>使用已保存的 SToken 自动刷新网页 Cookie（用于每日签到续期）；失败返回 null。</summary>
    public async Task<string?> RefreshCookieFromStokenAsync(CancellationToken token = default)
    {
        if (!TryGetStoken(out var stuid, out var stoken, out var mid))
        {
            return null;
        }

        var exchanged = await ExchangeCookieByStokenAsync(stuid, stoken, mid, token).ConfigureAwait(false);
        var normalized = NormalizeCookie(exchanged);
        if (normalized is null)
        {
            return null;
        }

        try
        {
            State.ProtectedCookie = Convert.ToBase64String(Dpapi.Protect(Encoding.UTF8.GetBytes(normalized)));
            State.SessionExpired = false;
            SaveQuietly();
            return normalized;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>保存登录信息；返回 null 表示成功。</summary>
    public string? SaveLogin(string rawCookie, MiyousheRole role)
    {
        var cookie = NormalizeCookie(rawCookie);

        if (cookie is null)
        {
            return "Cookie 不完整，无法保存";
        }

        try
        {
            var blob = Dpapi.Protect(Encoding.UTF8.GetBytes(cookie));
            State.ProtectedCookie = Convert.ToBase64String(blob);
        }
        catch (Exception e)
        {
            return "Cookie 加密失败：" + e.Message;
        }

        var protectedCookie = State.ProtectedCookie;
        var previous = State;
        State = new MiyousheState
        {
            ProtectedCookie = protectedCookie,
            Uid = role.Uid,
            Region = role.Region,
            Nickname = role.Nickname,
        };

        try
        {
            Save();
            return null;
        }
        catch (Exception e)
        {
            State = previous;
            return "写入登录状态失败：" + e.Message;
        }
    }

    /// <summary>今天是否已签到：本机签过，或状态接口确认过。</summary>
    public bool IsSignedToday(DateTime now)
    {
        var today = now.ToString("yyyy-MM-dd");
        return State.LastSignDate == today || (State.StatusDate == today && State.StatusSigned);
    }

    /// <summary>今天还该不该自动签（已签/未登录/今天已试 3 次都不该）。</summary>
    public bool ShouldSignToday(DateTime now)
    {
        if (!IsLoggedIn || IsSignedToday(now))
        {
            return false;
        }

        var today = now.ToString("yyyy-MM-dd");

        if (State.AttemptDate != today)
        {
            return true;
        }

        return State.AttemptsToday < MaxAttemptsPerDay;
    }

    /// <summary>向米游社查今天的签到状态；不签到也能查，用来把菜单显示成已签到/未签到。</summary>
    public async Task<MiyousheSignStatus> GetStatusAsync(CancellationToken token = default)
    {
        if (!IsLoggedIn)
        {
            return new MiyousheSignStatus(false, false, 0, "未登录米游社", true);
        }

        if (!TryGetCookie(out var cookie))
        {
            if (HasStoken)
            {
                cookie = await RefreshCookieFromStokenAsync(token).ConfigureAwait(false) ?? "";
            }

            if (string.IsNullOrEmpty(cookie))
            {
                State.SessionExpired = true;
                SaveQuietly();
                return new MiyousheSignStatus(false, false, 0, "登录状态无法解密，请重新扫码登录", true);
            }
        }

        var today = _clock().ToString("yyyy-MM-dd");

        try
        {
            async Task<(int Retcode, string Message, JsonElement? Data)> SendOnce(string ck)
            {
                var url = BaseUrl + "/event/luna/info?act_id=" + ActId
                          + "&region=" + Uri.EscapeDataString(State.Region)
                          + "&uid=" + Uri.EscapeDataString(State.Uid)
                          + "&lang=zh-cn";
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                AddCommonHeaders(request, ck, signGame: true);
                AddDsIfNeeded(request, ck);
                return await SendAsync(request, token).ConfigureAwait(false);
            }

            var (retcode, message, data) = await SendOnce(cookie).ConfigureAwait(false);
            if (retcode is -100 or 10001 && HasStoken)
            {
                var refreshed = await RefreshCookieFromStokenAsync(token).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(refreshed))
                {
                    (retcode, message, data) = await SendOnce(refreshed).ConfigureAwait(false);
                }
            }

            if (retcode == 0 && data is { } body)
            {
                var signed = ReadBool(body, "is_sign");
                var total = ReadInt(body, "total_sign_day");

                State.StatusDate = today;
                State.StatusSigned = signed;

                if (total > 0)
                {
                    State.StatusTotalDays = total;
                }

                if (signed)
                {
                    State.LastSignDate = today;
                }

                SaveQuietly();

                var detail = signed
                    ? $"今日已签到（已签 {State.StatusTotalDays} 天）"
                    : State.StatusTotalDays > 0
                        ? $"今日未签到（已签 {State.StatusTotalDays} 天）"
                        : "今日未签到";
                return new MiyousheSignStatus(true, signed, State.StatusTotalDays, detail, false);
            }

            if (retcode is -100 or 10001)
            {
                State.SessionExpired = true;
                SaveQuietly();
                return new MiyousheSignStatus(false, false, 0, "Cookie 已失效，请重新登录", true);
            }

            if (HasChallenge(data) || retcode == 1034)
            {
                return new MiyousheSignStatus(false, false, 0, "需要人机验证：请先在米游社手动签到一次", false);
            }

            return new MiyousheSignStatus(false, false, 0, $"读取签到状态失败（{retcode}）：{message}", false);
        }
        catch (Exception e)
        {
            return new MiyousheSignStatus(false, false, 0, "网络错误：" + e.Message, false);
        }
    }

    /// <summary>签一次。网络失败/风控都记录到 LastMessage，调用方只看返回值即可。</summary>
    public async Task<MiyousheSignResult> SignAsync(CancellationToken token = default)
    {
        if (!IsLoggedIn)
        {
            return new MiyousheSignResult(false, false, true, "未登录米游社", -1);
        }

        var now = _clock();
        var today = now.ToString("yyyy-MM-dd");

        if (IsSignedToday(now))
        {
            return new MiyousheSignResult(true, true, false, "今日已签到", 0);
        }

        if (State.AttemptDate != today)
        {
            State.AttemptDate = today;
            State.AttemptsToday = 0;
        }

        if (State.AttemptsToday >= MaxAttemptsPerDay)
        {
            return new MiyousheSignResult(false, false, false, "今天已尝试 3 次，明天再试", -1);
        }

        if (!TryGetCookie(out var cookie))
        {
            if (HasStoken)
            {
                cookie = await RefreshCookieFromStokenAsync(token).ConfigureAwait(false) ?? "";
            }

            if (string.IsNullOrEmpty(cookie))
            {
                State.SessionExpired = true;
                SaveQuietly();
                return new MiyousheSignResult(false, false, true, "登录状态无法解密，请重新扫码登录", -1);
            }
        }

        try
        {
            var request = BuildSignRequest(cookie);
            var (retcode, message, data) = await SendAsync(request, token).ConfigureAwait(false);
            if (retcode is -100 or 10001 && HasStoken)
            {
                var refreshed = await RefreshCookieFromStokenAsync(token).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(refreshed))
                {
                    (retcode, message, data) = await SendAsync(BuildSignRequest(refreshed), token).ConfigureAwait(false);
                }
            }
            var challenge = HasChallenge(data);
            var result = Classify(retcode, message, data, challenge);

            if (result.Ok || result.AlreadySigned)
            {
                State.LastSignDate = today;
                State.StatusDate = today;
                State.StatusSigned = true;
                State.AttemptsToday = 0;

                if (data is { } body)
                {
                    var total = ReadInt(body, "total_sign_day");

                    if (total > 0)
                    {
                        State.StatusTotalDays = total;
                    }
                }
            }
            else
            {
                State.AttemptsToday++;
                State.SessionExpired = result.NeedLogin;

                if (challenge || retcode == 1034)
                {
                    State.AttemptsToday = MaxAttemptsPerDay;
                }
            }

            State.LastMessage = result.Message;
            SaveQuietly();
            return result;
        }
        catch (Exception e)
        {
            State.AttemptsToday++;
            State.LastMessage = "网络错误：" + e.Message;
            SaveQuietly();
            return new MiyousheSignResult(false, false, false, "网络错误：" + e.Message, -1);
        }
    }


    /// <summary>仅在内存内解密 Cookie 键值表，供内嵌米游社官方战绩页注入使用；绝不落盘、不进日志。</summary>
    public bool TryGetCookieMap(out IReadOnlyDictionary<string, string> cookies)
    {
        if (TryGetCookie(out var raw))
        {
            cookies = ParseCookie(raw);
            return cookies.Count > 0;
        }

        cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>返回与当前虚拟安卓设备画像一致的 User-Agent，确保后台请求与内嵌战绩页指纹统一。</summary>
    public string GetRecordUserAgent()
        => State.DeviceProfile is { IsValid: true } profile
            ? profile.GetUserAgent(HyperionAppVersion)
            : DefaultMobileRecordUserAgent;

    /// <summary>返回供米游社官方战绩页 MiHoYoJSInterface.getHTTPRequestHeaders 使用的统一设备请求头。</summary>
    public IReadOnlyDictionary<string, string> GetBridgeHeaders()
    {
        var p = State.DeviceProfile;
        return new Dictionary<string, string>
        {
            ["x-rpc-client_type"] = "2",
            ["x-rpc-app_version"] = HyperionAppVersion,
            ["x-rpc-sys_version"] = p is { OsVersion.Length: > 0 } ? p.OsVersion : "17",
            ["x-rpc-channel"] = "miyousheluodi",
            ["x-rpc-device_id"] = !string.IsNullOrWhiteSpace(p?.BbsDeviceId) ? p!.BbsDeviceId : State.DeviceId,
            ["x-rpc-device_fp"] = !string.IsNullOrWhiteSpace(p?.DeviceFp) ? p!.DeviceFp : State.DeviceFp,
            ["x-rpc-device_name"] = p?.DeviceName ?? "",
            ["x-rpc-device_model"] = p?.Model ?? "",
            ["Referer"] = "https://app.mihoyo.com",
        };
    }

    /// <summary>确保已建立新版安卓设备画像（platform=2）并从米游社 getFp 获取有效 device_fp。</summary>
    public Task EnsureDeviceProfileAsync(bool forceRefresh = false, CancellationToken token = default)
        => EnsureDeviceFpAsync(forceRefresh, token);

    /// <summary>
    /// 查询原神国服实时便笺（原粹树脂、每日委托/历练点、洞天宝钱、参量质变仪）。
    /// 优先使用扫码得到的 SToken 走官方手机桌面小组件接口（widget/v2），与 Hutao 一致免 1034 风控；
    /// 老网页 Cookie 则回退至 dailyNote 接口。
    /// </summary>
    public async Task<MiyousheDailyNoteResult> FetchDailyNoteAsync(CancellationToken token = default)
    {
        if (!IsLoggedIn)
        {
            return new MiyousheDailyNoteResult(false, true, false, "未登录米游社", null);
        }

        if (TryGetStoken(out var stuid, out var stoken, out var mid))
        {
            try
            {
                await EnsureDeviceFpAsync(forceRefresh: false, token).ConfigureAwait(false);
                var (retcode, message, data) = await SendWidgetV2OnceAsync(stuid, stoken, mid, token).ConfigureAwait(false);

                if (retcode == 5003)
                {
                    await EnsureDeviceFpAsync(forceRefresh: true, token).ConfigureAwait(false);
                    (retcode, message, data) = await SendWidgetV2OnceAsync(stuid, stoken, mid, token).ConfigureAwait(false);
                }

                if (retcode == 0 && data is { ValueKind: JsonValueKind.Object } body)
                {
                    var note = ParseDailyNote(body, DateTimeOffset.Now);
                    return note is not null
                        ? new MiyousheDailyNoteResult(true, false, false, "已更新", note)
                        : new MiyousheDailyNoteResult(false, false, false, "实时便笺数据解析失败", null);
                }

                if (retcode is -100 or 10001)
                {
                    State.SessionExpired = true;
                    SaveQuietly();
                    return new MiyousheDailyNoteResult(false, true, false, "登录已失效，请重新用米游社 App 扫码登录", null);
                }

                if (retcode is 1034 or 5003 || HasChallenge(data))
                {
                    return new MiyousheDailyNoteResult(false, false, true,
                        $"触发米游社人机验证（{retcode}），点击右侧「人机验证」在米游社战绩页手动验证后自动同步", null);
                }

                if (retcode == 10102)
                {
                    return new MiyousheDailyNoteResult(false, false, false,
                        "请先在米游社 App 原神战绩中开启「实时便笺」权限", null);
                }

                return new MiyousheDailyNoteResult(false, false, false,
                    $"获取实时便笺失败（{retcode}）：{message}", null);
            }
            catch (Exception e)
            {
                return new MiyousheDailyNoteResult(false, false, false, "网络错误：" + e.Message, null);
            }
        }

        if (!TryGetCookie(out var cookie))
        {
            State.SessionExpired = true;
            SaveQuietly();
            return new MiyousheDailyNoteResult(false, true, false, "登录状态无法解密，请重新扫码登录", null);
        }

        try
        {
            await EnsureDeviceFpAsync(forceRefresh: false, token).ConfigureAwait(false);
            var (retcode, message, data) = await SendDailyNoteOnceAsync(cookie, token).ConfigureAwait(false);

            // retcode 5003 常为设备指纹缺失/失效：刷新一次安卓 device_fp 后重试
            if (retcode == 5003)
            {
                await EnsureDeviceFpAsync(forceRefresh: true, token).ConfigureAwait(false);
                (retcode, message, data) = await SendDailyNoteOnceAsync(cookie, token).ConfigureAwait(false);
            }

            if (retcode == 0 && data is { ValueKind: JsonValueKind.Object } body)
            {
                var note = ParseDailyNote(body, DateTimeOffset.Now);
                return note is not null
                    ? new MiyousheDailyNoteResult(true, false, false, "已更新", note)
                    : new MiyousheDailyNoteResult(false, false, false, "实时便笺数据解析失败", null);
            }

            if (retcode is -100 or 10001)
            {
                State.SessionExpired = true;
                SaveQuietly();
                return new MiyousheDailyNoteResult(false, true, false, "Cookie 已失效，请点上方「账号」重新扫码登录", null);
            }

            if (retcode is 1034 or 5003 || HasChallenge(data))
            {
                return new MiyousheDailyNoteResult(false, false, true,
                    "旧版网页登录易触发 1034，请点上方「账号」用米游社 App 扫码登录即可免验证", null);
            }

            if (retcode == 10102)
            {
                return new MiyousheDailyNoteResult(false, false, false,
                    "请先在米游社 App 原神战绩中开启「实时便笺」权限", null);
            }

            return new MiyousheDailyNoteResult(false, false, false,
                $"获取实时便笺失败（{retcode}）：{message}", null);
        }
        catch (Exception e)
        {
            return new MiyousheDailyNoteResult(false, false, false, "网络错误：" + e.Message, null);
        }
    }

    private async Task<(int Retcode, string Message, JsonElement? Data)> SendWidgetV2OnceAsync(
        string stuid, string stoken, string mid, CancellationToken token)
    {
        var url = RecordBaseUrl + "/game_record/genshin/aapi/widget/v2";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        var cookie = string.IsNullOrWhiteSpace(mid)
            ? $"stuid={stuid}; stoken={stoken};"
            : $"stuid={stuid}; stoken={stoken}; mid={mid};";

        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("User-Agent", GetRecordUserAgent());
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Referer", "https://app.mihoyo.com");
        request.Headers.TryAddWithoutValidation("x-rpc-client_type", "2");
        request.Headers.TryAddWithoutValidation("x-rpc-app_version", HyperionAppVersion);
        request.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");
        AddAndroidDeviceHeaders(request, useAndroidIdAsDeviceId: false);
        request.Headers.TryAddWithoutValidation("DS", CreateAppDs2("", ""));
        return await SendAsync(request, token).ConfigureAwait(false);
    }

    private void AddAndroidDeviceHeaders(HttpRequestMessage request, bool useAndroidIdAsDeviceId)
    {
        var profile = State.DeviceProfile;
        var deviceId = useAndroidIdAsDeviceId
            ? (!string.IsNullOrWhiteSpace(profile?.AndroidId) ? profile!.AndroidId : State.DeviceId)
            : (!string.IsNullOrWhiteSpace(profile?.BbsDeviceId) ? profile!.BbsDeviceId : State.DeviceId);
        var deviceFp = !string.IsNullOrWhiteSpace(profile?.DeviceFp) ? profile!.DeviceFp : State.DeviceFp;

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            request.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        }

        if (!string.IsNullOrWhiteSpace(deviceFp))
        {
            request.Headers.TryAddWithoutValidation("x-rpc-device_fp", deviceFp);
        }

        if (profile is { IsValid: true })
        {
            var rpcName = profile.GetRpcDeviceName();
            if (rpcName.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("x-rpc-device_name", rpcName);
            }

            if (!string.IsNullOrWhiteSpace(profile.Model))
            {
                request.Headers.TryAddWithoutValidation("x-rpc-device_model", profile.Model);
            }

            if (!string.IsNullOrWhiteSpace(profile.OsVersion))
            {
                request.Headers.TryAddWithoutValidation("x-rpc-sys_version", profile.OsVersion);
            }
        }
    }

    private static void AddPassportDesktopHeaders(HttpRequestMessage request, string deviceId, string deviceFp)
    {
        request.Headers.TryAddWithoutValidation("x-rpc-app_id", "ddxf5qt290cg");
        request.Headers.TryAddWithoutValidation("x-rpc-client_type", "3");
        request.Headers.TryAddWithoutValidation("x-rpc-game_biz", "hyp_cn");
        request.Headers.TryAddWithoutValidation("x-rpc-sdk_version", "2.55.2");
        request.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        request.Headers.TryAddWithoutValidation("x-rpc-device_fp", deviceFp);
        request.Headers.TryAddWithoutValidation("x-rpc-device_model", "x86_64");
        request.Headers.TryAddWithoutValidation("x-rpc-device_name", Environment.MachineName);
        request.Headers.TryAddWithoutValidation("x-rpc-device_os",
            Environment.OSVersion.Version.Build >= 22000 ? "Windows 11 Version 2009" : "Windows 10 Version 1909");
    }

    private async Task<(int Retcode, string Message, JsonElement? Data)> SendDailyNoteOnceAsync(
        string cookie, CancellationToken token)
    {
        var query = "server=" + Uri.EscapeDataString(State.Region)
                    + "&role_id=" + Uri.EscapeDataString(State.Uid);
        var url = RecordBaseUrl + "/game_record/app/genshin/api/dailyNote?" + query;
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddRecordHeaders(request, cookie, body: "", query: query);
        return await SendAsync(request, token).ConfigureAwait(false);
    }

    private void AddRecordHeaders(HttpRequestMessage request, string cookie, string body, string query)
    {
        var profile = State.DeviceProfile;
        var deviceId = !string.IsNullOrWhiteSpace(profile?.BbsDeviceId) ? profile!.BbsDeviceId : State.DeviceId;
        var deviceFp = !string.IsNullOrWhiteSpace(profile?.DeviceFp) ? profile!.DeviceFp : State.DeviceFp;

        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("User-Agent", GetRecordUserAgent());
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Referer", "https://webstatic.mihoyo.com/");
        request.Headers.TryAddWithoutValidation("x-rpc-client_type", "5");
        request.Headers.TryAddWithoutValidation("x-rpc-app_version", HyperionAppVersion);
        request.Headers.TryAddWithoutValidation("x-rpc-channel", "miyousheluodi");

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            request.Headers.TryAddWithoutValidation("x-rpc-device_id", deviceId);
        }

        if (!string.IsNullOrWhiteSpace(deviceFp))
        {
            request.Headers.TryAddWithoutValidation("x-rpc-device_fp", deviceFp);
        }

        if (profile is { IsValid: true })
        {
            var rpcName = profile.GetRpcDeviceName();
            if (rpcName.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("x-rpc-device_name", rpcName);
            }

            if (!string.IsNullOrWhiteSpace(profile.Model))
            {
                request.Headers.TryAddWithoutValidation("x-rpc-device_model", profile.Model);
            }

            if (!string.IsNullOrWhiteSpace(profile.OsVersion))
            {
                request.Headers.TryAddWithoutValidation("x-rpc-sys_version", profile.OsVersion);
            }
        }

        request.Headers.TryAddWithoutValidation("DS", CreateWebDs2(body, query));
    }

    private async Task EnsureDeviceFpAsync(bool forceRefresh, CancellationToken token)
    {
        var needsNewProfile = State.DeviceProfile is not { IsValid: true };
        if (needsNewProfile)
        {
            State.DeviceProfile = MiyousheDeviceProfile.CreateRandom(AppReleaseTimestamp);
            State.DeviceId = State.DeviceProfile.BbsDeviceId;
            State.DeviceFp = "";
            forceRefresh = true;
        }

        var profile = State.DeviceProfile!;
        if (!forceRefresh && !string.IsNullOrWhiteSpace(profile.DeviceFp) && profile.DeviceFp.Length >= 13)
        {
            State.DeviceId = profile.BbsDeviceId;
            State.DeviceFp = profile.DeviceFp;
            return;
        }

        try
        {
            profile.SeedId = Guid.NewGuid().ToString("D");
            profile.SeedTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
            var extFields = profile.BuildExtFieldsJson(HyperionSdkVersion);

            var payload = JsonSerializer.Serialize(new
            {
                device_id = profile.AndroidId,
                seed_id = profile.SeedId,
                seed_time = profile.SeedTime,
                platform = "2",
                device_fp = string.IsNullOrWhiteSpace(profile.DeviceFp) ? "38d7f00000000" : profile.DeviceFp,
                app_name = "bbs_cn",
                ext_fields = extFields,
                bbs_device_id = profile.BbsDeviceId,
            });

            var req = new HttpRequestMessage(HttpMethod.Post, DeviceFpUrl)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("User-Agent", profile.GetUserAgent(HyperionAppVersion));
            var (retcode, _, data) = await SendAsync(req, token).ConfigureAwait(false);
            if (retcode == 0 && data is { ValueKind: JsonValueKind.Object } body
                && body.TryGetProperty("device_fp", out var fpNode)
                && fpNode.GetString() is { Length: > 0 } fp)
            {
                profile.DeviceFp = fp;
                State.DeviceId = profile.BbsDeviceId;
                State.DeviceFp = fp;
                SaveQuietly();
            }
        }
        catch
        {
            // 获取设备指纹失败不阻断后续流程
        }
    }

}
