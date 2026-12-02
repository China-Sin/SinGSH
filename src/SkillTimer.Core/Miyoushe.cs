using System.ComponentModel;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SkillTimer.Core;

/// <summary>米游社自动签到与实时便笺的本地状态。Cookie 与 SToken 均只以 DPAPI 密文形式落盘。</summary>
public sealed class MiyousheState
{
    public string ProtectedCookie { get; set; } = "";
    public string ProtectedStoken { get; set; } = "";
    public string Uid { get; set; } = "";
    public string Region { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string LastSignDate { get; set; } = "";
    public string LastMessage { get; set; } = "";
    public string AttemptDate { get; set; } = "";
    public int AttemptsToday { get; set; }
    public bool SessionExpired { get; set; }
    public string StatusDate { get; set; } = "";
    public bool StatusSigned { get; set; }
    public int StatusTotalDays { get; set; }
    public string DeviceId { get; set; } = "";
    public string DeviceFp { get; set; } = "";
    public MiyousheDeviceProfile? DeviceProfile { get; set; }
}

/// <summary>
/// 持久化的一台虚拟安卓终端画像（用于米游社 getFp platform=2 与战绩/实时便笺请求头一致）。
/// 首次生成后随 miyoushe.json 落盘复用，仅在 5003 设备指纹失效或版本升级时刷新。
/// </summary>
public sealed class MiyousheDeviceProfile
{
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public string AndroidId { get; set; } = "";
    public string BbsDeviceId { get; set; } = "";
    public string SeedId { get; set; } = "";
    public string SeedTime { get; set; } = "";
    public string DeviceFp { get; set; } = "";

    public string Board { get; set; } = "";
    public string Brand { get; set; } = "";
    public string Hardware { get; set; } = "";
    public string DeviceType { get; set; } = "";
    public string Display { get; set; } = "";
    public string Hostname { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string Model { get; set; } = "";
    public string DeviceInfo { get; set; } = "";
    public string SdkVersion { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public string BuildUser { get; set; } = "";
    public string BuildTime { get; set; } = "";
    public string ScreenSize { get; set; } = "";
    public string RomCapacity { get; set; } = "512";
    public string RamCapacity { get; set; } = "469679";
    public string AppMemory { get; set; } = "512";
    public int SdCapacity { get; set; } = 469679;
    public string DeviceName { get; set; } = "";
    public string Oaid { get; set; } = "";
    public string Vaid { get; set; } = "";
    public long AppInstallTimeDiff { get; set; }
    public long AppUpdateTimeDiff { get; set; }

    private sealed record DeviceTemplate(
        string Board, string Brand, string Hardware, string DeviceType, string Display,
        string Hostname, string Manufacturer, string ProductName, string Model, string DeviceInfo,
        string SdkVersion, string OsVersion, string BuildUser, string BuildTime, string ScreenSize,
        string DeviceName);

    private static readonly DeviceTemplate[] Templates =
    [
        new("sun", "Xiaomi", "qcom", "hongkong", "OS4.0.27.0.XFRCNXM", "c5-miui-ota-bd133.bj",
            "Xiaomi", "hongkong", "2609BPN61G",
            "Xiaomi/hongkong/hongkong:17/CQ2A.260712.001-CP2A.260605.016/OS4.0.27.0.XFRCNXM:user/release-keys",
            "37", "17", "builder", "1792368000000", "1120x2436", "Xiaomi 18 Pro"),
        new("sun", "OnePlus", "qcom", "PYB110", "PYB110_17.0.1.201(CN01)", "ABF8443",
            "OnePlus", "PYB110", "PYB110",
            "OnePlus/PYB110/PYB110:17/CP2A.260605.016/PYB110_17.0.1.201(CN01):user/release-keys",
            "37", "17", "builder", "1794009600000", "1272x2772", "OnePlus 16"),
        new("mt6995", "OPPO", "mt6995", "OP659FL1", "PMX110_17.0.0.114(CN01)", "build-01",
            "OPPO", "PMX110", "PMX110",
            "OPPO/PMX110/OP659FL1:17/CP2A.260605.016/C.38f6ffe-1304225-1318233:user/release-keys",
            "37", "17", "root", "1789430400000", "1272x2772", "OPPO Find X10 Pro Max"),
        new("mt6995", "vivo", "mt6995", "V2608A", "PD2608_A_17.0.10.1.W10.V000L1", "build-01",
            "vivo", "V2608A", "V2608A",
            "vivo/V2608A/V2608A:17/CP2A.260605.016/PD2608_A_17.0.10.1.W10.V000L1:user/release-keys",
            "37", "17", "compiler", "1789862400000", "1216x2660", "vivo X500 Pro"),
        new("sun", "Xiaomi", "qcom", "xuanyuan", "BP2A.250605.031.A3", "c5-miui-ota-bd088.bj",
            "Xiaomi", "xuanyuan", "25010PN30C",
            "Xiaomi/xuanyuan/xuanyuan:16/BP2A.250605.031.A3/OS3.0.303.0.WOACNXM:user/release-keys",
            "36", "16", "builder", "1790553600000", "1440x3200", "Xiaomi 15 Ultra"),
        new("mi3q", "samsung", "qcom", "mi3q", "BP2A.250605.031", "SWDD6821",
            "samsung", "mi3qxxx", "SM-S9480",
            "samsung/mi3qxxx/mi3q:16/BP2A.250605.031/S9480ZCU5AZJ2:user/release-keys",
            "36", "16", "dpi", "1793404800000", "1440x3120", "Galaxy S26 Ultra"),
    ];

    public static MiyousheDeviceProfile CreateRandom(long appReleaseTimestampSec = 1795579200)
    {
        var t = Templates[RandomNumberGenerator.GetInt32(Templates.Length)];
        var androidId = RandomHex(16);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var baseMs = appReleaseTimestampSec * 1000L;
        var installDiff = nowMs > baseMs
            ? baseMs + RandomNumberGenerator.GetInt32(0, (int)Math.Min(int.MaxValue, nowMs - baseMs + 1))
            : baseMs;

        return new MiyousheDeviceProfile
        {
            Version = CurrentVersion,
            AndroidId = androidId,
            BbsDeviceId = GuidVersion3(androidId),
            SeedId = Guid.NewGuid().ToString("D"),
            SeedTime = nowMs.ToString(),
            DeviceFp = RandomNumberGenerator.GetInt32(100000000, 999999999).ToString() + "0",
            Board = t.Board,
            Brand = t.Brand,
            Hardware = t.Hardware,
            DeviceType = t.DeviceType,
            Display = t.Display,
            Hostname = t.Hostname,
            Manufacturer = t.Manufacturer,
            ProductName = t.ProductName,
            Model = t.Model,
            DeviceInfo = t.DeviceInfo,
            SdkVersion = t.SdkVersion,
            OsVersion = t.OsVersion,
            BuildUser = t.BuildUser,
            BuildTime = t.BuildTime,
            ScreenSize = t.ScreenSize,
            DeviceName = t.DeviceName,
            Oaid = Guid.NewGuid().ToString("D"),
            Vaid = RandomHex(32),
            AppInstallTimeDiff = installDiff,
            AppUpdateTimeDiff = installDiff,
        };
    }

    public bool IsValid => Version >= CurrentVersion
                           && !string.IsNullOrWhiteSpace(AndroidId)
                           && !string.IsNullOrWhiteSpace(BbsDeviceId)
                           && !string.IsNullOrWhiteSpace(Model)
                           && !string.IsNullOrWhiteSpace(DeviceInfo);

    public string GetUserAgent(string appVersion)
    {
        var splits = DeviceInfo.Split('/');
        if (splits.Length > 3 && !string.IsNullOrWhiteSpace(OsVersion) && !string.IsNullOrWhiteSpace(Model))
        {
            return $"Mozilla/5.0 (Linux; Android {OsVersion}; {Model} Build/{splits[3]}) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/157.0.0.0 Mobile Safari/537.36 miHoYoBBS/{appVersion}";
        }

        return $"Mozilla/5.0 (Linux; Android 17) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/157.0.0.0 Mobile Safari/537.36 miHoYoBBS/{appVersion}";
    }

    public string GetRpcDeviceName()
    {
        var mfr = Manufacturer ?? "";
        var mdl = Model ?? "";
        var result = mdl.StartsWith(mfr, StringComparison.OrdinalIgnoreCase) || mfr.Length == 0
            ? mdl
            : $"{mfr} {mdl}";
        if (result.Length > 0)
        {
            result = char.ToUpperInvariant(result[0]) + result[1..];
        }

        return Uri.EscapeDataString(result);
    }

    public string BuildExtFieldsJson(string packageVersion)
    {
        var sdRemain = (int)(SdCapacity * (0.35 + Random.Shared.NextDouble() * 0.25));
        var battery = Random.Shared.Next(25, 96);
        var ext = new Dictionary<string, object>
        {
            ["androidId"] = AndroidId,
            ["serialNumber"] = "unknown",
            ["board"] = Board,
            ["brand"] = Brand,
            ["hardware"] = Hardware,
            ["cpuType"] = "arm64-v8a",
            ["deviceType"] = DeviceType,
            ["display"] = Display,
            ["hostname"] = Hostname,
            ["manufacturer"] = Manufacturer,
            ["productName"] = ProductName,
            ["model"] = Model,
            ["deviceInfo"] = DeviceInfo,
            ["sdkVersion"] = SdkVersion,
            ["osVersion"] = OsVersion,
            ["devId"] = "REL",
            ["buildTags"] = "release-keys",
            ["buildType"] = "user",
            ["buildUser"] = BuildUser,
            ["buildTime"] = BuildTime,
            ["screenSize"] = ScreenSize,
            ["vendor"] = "中国移动",
            ["romCapacity"] = RomCapacity,
            ["ramCapacity"] = RamCapacity,
            ["appMemory"] = AppMemory,
            ["isTablet"] = 0,
            ["simState"] = 5,
            ["ui_mode"] = "UI_MODE_TYPE_NORMAL",
            ["sdCapacity"] = SdCapacity,
            ["hasKeyboard"] = 0,
            ["appInstallTimeDiff"] = AppInstallTimeDiff,
            ["appUpdateTimeDiff"] = AppUpdateTimeDiff,
            ["deviceName"] = DeviceName,
            ["oaid"] = Oaid,
            ["vaid"] = Vaid,
            ["aaid"] = "",
            ["packageName"] = "com.mihoyo.hyperion",
            ["packageVersion"] = packageVersion,
            ["networkType"] = "WiFi",
            ["romRemain"] = Random.Shared.Next(120, 340).ToString(),
            ["ramRemain"] = sdRemain.ToString(),
            ["accelerometer"] = NextVector(9.6, 9.9, "F9"),
            ["magnetometer"] = NextVector(40.0, 60.0, "F4"),
            ["gyroscope"] = $"{NextSmall():F6}x{NextSmall():F6}x{NextSmall():F6}",
            ["sdRemain"] = sdRemain,
            ["ringMode"] = 2,
            ["isAirMode"] = 0,
            ["batteryStatus"] = battery,
            ["chargeStatus"] = battery < 45 ? 1 : 0,
            ["isRoot"] = 0,
            ["debugStatus"] = 0,
            ["proxyStatus"] = 0,
            ["emulatorStatus"] = 0,
            ["isMockLocation"] = 0,
        };
        return JsonSerializer.Serialize(ext, new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    private static string GuidVersion3(string value)
    {
        var md5 = MD5.HashData(Encoding.UTF8.GetBytes(value));
        md5[6] &= 0x0f;
        md5[6] |= 0x30;
        md5[8] &= 0x3f;
        md5[8] |= 0x80;
        return new Guid(md5).ToString("D");
    }

    private static string RandomHex(int length)
    {
        var bytes = new byte[(length + 1) / 2];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant()[..length];
    }

    private static double NextSmall() => -0.02 + Random.Shared.NextDouble() * 0.04;

    private static string NextVector(double minMag, double maxMag, string fmt)
    {
        var x = -1.0 + Random.Shared.NextDouble() * 2.0;
        var y = -1.0 + Random.Shared.NextDouble() * 2.0;
        var z = -1.0 + Random.Shared.NextDouble() * 2.0;
        var len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-6) len = 1.0;
        var mag = minMag + Random.Shared.NextDouble() * (maxMag - minMag);
        return $"{(x / len * mag).ToString(fmt)}x{(y / len * mag).ToString(fmt)}x{(z / len * mag).ToString(fmt)}";
    }
}

public sealed record MiyousheRole(string Uid, string Region, string Nickname);

public sealed record MiyousheLoginResult(bool Ok, string Message, IReadOnlyList<MiyousheRole> Roles)
{
    public static MiyousheLoginResult Fail(string message) => new(false, message, []);
}

public sealed record MiyousheSignResult(bool Ok, bool AlreadySigned, bool NeedLogin, string Message, int Retcode);

public sealed record MiyousheSignStatus(bool Ok, bool Signed, int TotalDays, string Message, bool NeedLogin);

public sealed record MiyousheDailyNote(
    int CurrentResin,
    int MaxResin,
    int ResinRecoverySeconds,
    int FinishedTasks,
    int TotalTasks,
    bool ExtraTaskRewardReceived,
    int CurrentHomeCoin,
    int MaxHomeCoin,
    int HomeCoinRecoverySeconds,
    bool TransformerObtained,
    bool TransformerReady,
    int TransformerDays,
    int TransformerHours,
    int TransformerMinutes,
    DateTimeOffset FetchedAt);

public sealed record MiyousheDailyNoteResult(
    bool Ok,
    bool NeedLogin,
    bool NeedChallenge,
    string Message,
    MiyousheDailyNote? Note);

public enum MiyousheQrStatus
{
    Waiting,
    Scanned,
    Confirmed,
    Expired,
    Error,
}

public sealed record MiyousheQrCreateResult(
    bool Ok,
    string Message,
    string? Url,
    string? Ticket,
    string DeviceId);

public sealed record MiyousheQrPollResult(
    MiyousheQrStatus Status,
    string Message,
    string? Stuid,
    string? Stoken,
    string? Mid);

/// <summary>
/// 米游社国服原神每日签到与实时便笺。支持米游社 App 扫码登录（SToken）+ 小组件 widget/v2 接口；
/// Cookie 与 SToken 均用 Windows DPAPI 加密后单独存 <c>miyoushe.json</c>，不写进配置表，也绝不进日志。
/// </summary>
public sealed class MiyousheService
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

    public static MiyousheSignResult Classify(int retcode, string message, JsonElement? data, bool challenge)
    {
        if (challenge || retcode == 1034)
        {
            return new MiyousheSignResult(false, false, false,
                "需要人机验证：请先在米游社手动签到一次，明天再自动签", retcode);
        }

        if (retcode == 0)
        {
            var successMessage = "签到成功";

            if (data is { } body
                && body.TryGetProperty("message", out var m)
                && m.GetString() is { Length: > 0 } text)
            {
                successMessage = text;
            }

            return new MiyousheSignResult(true, false, false, successMessage, 0);
        }

        if (retcode == -5003)
        {
            return new MiyousheSignResult(true, true, false, "今日已签到", retcode);
        }

        if (retcode is -100 or 10001)
        {
            return new MiyousheSignResult(false, false, true, "Cookie 已失效，请重新登录", retcode);
        }

        return new MiyousheSignResult(false, false, false, $"签到失败（{retcode}）：{message}", retcode);
    }

    /// <summary>DS1：md5("salt=...&t=...&r=...")，返回 "t,r,md5"。测试可直接调。</summary>
    public static string BuildDs(string salt, long t, string r)
    {
        var hash = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes($"salt={salt}&t={t}&r={r}")))
            .ToLowerInvariant();
        return $"{t},{r},{hash}";
    }

    /// <summary>DS2（战绩/实时便笺接口用）：md5("salt=...&t=...&r=...&b=...&q=...")，返回 "t,r,md5"。</summary>
    public static string BuildDs2(string salt, long t, int r, string body, string query)
    {
        var raw = $"salt={salt}&t={t}&r={r}&b={body}&q={query}";
        var hash = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        return $"{t},{r},{hash}";
    }

    /// <summary>将查询字符串参数按字典序稳定排序，供 DS2 计算与单测复用。</summary>
    public static string SortQueryString(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return "";
        }

        return string.Join('&', query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .OrderBy(p => p, StringComparer.Ordinal));
    }

    /// <summary>生成米游社网页桥接 / 战绩页用 Web DS1。</summary>
    public static string CreateWebDs1()
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomString(6);
        return BuildDs(WebSalt1, t, r);
    }

    /// <summary>生成米游社战绩/实时便笺接口用 Web DS2（自动排序查询参数）。</summary>
    public static string CreateWebDs2(string? body, string? query)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomNumberGenerator.GetInt32(100000, 200001);
        return BuildDs2(Ds2Salt, t, r, body ?? "", SortQueryString(query));
    }

    /// <summary>生成米游社 App（Hyperion）DS1。</summary>
    public static string CreateAppDs1()
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomString(6);
        return BuildDs(AppSalt1, t, r);
    }

    /// <summary>生成米游社 App（Hyperion / widget/v2 小组件）DS2。</summary>
    public static string CreateAppDs2(string? body, string? query)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomNumberGenerator.GetInt32(100000, 200001);
        return BuildDs2(AppSalt2, t, r, body ?? "", SortQueryString(query));
    }

    /// <summary>生成米哈游通行证 Passport（SToken 换取 Cookie）DS。</summary>
    public static string CreatePassportDs(string body)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var chars = new char[6];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        var r = new string(chars);
        var raw = $"salt={PassportSalt}&t={t}&r={r}&b={body}&q=";
        var hash = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        return $"{t},{r},{hash}";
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

    /// <summary>解析 dailyNote 接口返回的 data 对象；兼容老字段与新版 daily_task（历练点）结构。</summary>
    public static MiyousheDailyNote? ParseDailyNote(JsonElement body, DateTimeOffset fetchedAt)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var currentResin = ReadInt(body, "current_resin");
        var maxResin = ReadInt(body, "max_resin");
        if (maxResin <= 0)
        {
            maxResin = 200;
        }

        var resinRecovery = Math.Max(0, ReadIntFlexible(body, "resin_recovery_time"));

        var finishedTasks = ReadInt(body, "finished_task_num");
        var totalTasks = ReadInt(body, "total_task_num");
        var extraClaimed = ReadBool(body, "is_extra_task_reward_received");

        if (body.TryGetProperty("daily_task", out var dt) && dt.ValueKind == JsonValueKind.Object)
        {
            var dtTotal = ReadInt(dt, "total_num");
            if (dtTotal > 0)
            {
                totalTasks = dtTotal;
            }

            var dtFinished = ReadInt(dt, "finished_num");
            if (dtFinished > finishedTasks)
            {
                finishedTasks = dtFinished;
            }

            if (ReadBool(dt, "is_extra_reward_received"))
            {
                extraClaimed = true;
            }

            // 玩家用历练点领每日奖励时 finished_num 可能仍为 0，同步统计 attendance_rewards 已领数量
            if (dt.TryGetProperty("attendance_rewards", out var att) && att.ValueKind == JsonValueKind.Array)
            {
                var taken = 0;
                foreach (var item in att.EnumerateArray())
                {
                    if (item.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String)
                    {
                        var sv = st.GetString() ?? "";
                        if (sv.Contains("TakenAward", StringComparison.OrdinalIgnoreCase))
                        {
                            taken++;
                        }
                    }
                }

                if (taken > finishedTasks)
                {
                    finishedTasks = taken;
                }
            }
        }

        if (totalTasks <= 0)
        {
            totalTasks = 4;
        }

        finishedTasks = Math.Clamp(finishedTasks, 0, totalTasks);

        var currentCoin = ReadInt(body, "current_home_coin");
        var maxCoin = ReadInt(body, "max_home_coin");
        var coinRecovery = Math.Max(0, ReadIntFlexible(body, "home_coin_recovery_time"));

        var transObtained = false;
        var transReady = false;
        var transDays = 0;
        var transHours = 0;
        var transMinutes = 0;

        if (body.TryGetProperty("transformer", out var tr) && tr.ValueKind == JsonValueKind.Object)
        {
            transObtained = ReadBool(tr, "obtained");
            if (tr.TryGetProperty("recovery_time", out var rt) && rt.ValueKind == JsonValueKind.Object)
            {
                transReady = ReadBool(rt, "reached");
                transDays = ReadInt(rt, "Day");
                transHours = ReadInt(rt, "Hour");
                transMinutes = ReadInt(rt, "Minute");
            }
        }

        return new MiyousheDailyNote(
            CurrentResin: currentResin,
            MaxResin: maxResin,
            ResinRecoverySeconds: resinRecovery,
            FinishedTasks: finishedTasks,
            TotalTasks: totalTasks,
            ExtraTaskRewardReceived: extraClaimed,
            CurrentHomeCoin: currentCoin,
            MaxHomeCoin: maxCoin,
            HomeCoinRecoverySeconds: coinRecovery,
            TransformerObtained: transObtained,
            TransformerReady: transReady,
            TransformerDays: transDays,
            TransformerHours: transHours,
            TransformerMinutes: transMinutes,
            FetchedAt: fetchedAt);
    }

    /// <summary>按已流逝时间本地推算当前树脂与剩余回满秒数（每 8 分钟回 1 点），避免频繁请求接口。</summary>
    public static MiyousheDailyNote EstimateCurrentNote(MiyousheDailyNote note, DateTimeOffset now)
    {
        var elapsedSec = (int)Math.Max(0, (now - note.FetchedAt).TotalSeconds);
        if (elapsedSec <= 0)
        {
            return note;
        }

        var remainResinSec = Math.Max(0, note.ResinRecoverySeconds - elapsedSec);
        int estResin;
        if (note.CurrentResin >= note.MaxResin || remainResinSec == 0)
        {
            estResin = note.MaxResin;
            remainResinSec = 0;
        }
        else
        {
            var missing = (remainResinSec + 479) / 480;
            estResin = Math.Clamp(note.MaxResin - missing, note.CurrentResin, note.MaxResin);
        }

        var remainCoinSec = Math.Max(0, note.HomeCoinRecoverySeconds - elapsedSec);
        return note with
        {
            CurrentResin = estResin,
            ResinRecoverySeconds = remainResinSec,
            HomeCoinRecoverySeconds = remainCoinSec,
        };
    }

    public static string FormatDurationShort(int seconds)
    {
        if (seconds <= 0)
        {
            return "已满";
        }

        var totalMin = (seconds + 59) / 60;
        var hours = totalMin / 60;
        var mins = totalMin % 60;
        return hours > 0 ? $"{hours}h{mins:00}m" : $"{mins}m";
    }

    private static int ReadIntFlexible(JsonElement body, string name)
    {
        if (!body.TryGetProperty(name, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n))
        {
            return n;
        }

        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var s))
        {
            return s;
        }

        return 0;
    }

    /// <summary>解析 Cookie 头；键名不区分大小写。</summary>
    public static IReadOnlyDictionary<string, string> ParseCookie(string? raw)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return map;
        }

        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var index = part.IndexOf('=');

            if (index <= 0)
            {
                continue;
            }

            var key = part[..index].Trim();
            var value = part[(index + 1)..].Trim();

            if (key.Length > 0)
            {
                map[key] = value;
            }
        }

        return map;
    }

    /// <summary>接受整段 Cookie；去掉浏览器复制时带的换行，拒绝缺 token / 缺 UID。</summary>
    public static string? NormalizeCookie(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Trim();

        if (text.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[7..].Trim();
        }

        text = text.Replace("\r", "").Replace("\n", "").Trim();

        if (text.Length < 10 || text.Length > 8192
            || text.Any(c => c < 0x20 && c != '\t'))
        {
            return null;
        }

        var map = ParseCookie(text);
        var hasToken = map.ContainsKey("ltoken") || map.ContainsKey("ltoken_v2");
        var hasUid = map.ContainsKey("ltuid") || map.ContainsKey("ltuid_v2") || map.ContainsKey("account_id");

        return hasToken && hasUid ? text : null;
    }

    /// <summary>日志/界面用：只留键名，值一律不输出。</summary>
    public static string MaskCookie(string? raw)
    {
        var keys = ParseCookie(raw).Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        return keys.Count == 0 ? "（空）" : string.Join("; ", keys.Select(k => k + "=***"));
    }

    private static HttpClient CreateHttp()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
        };

        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
    }

    private static void AddCommonHeaders(HttpRequestMessage request, string cookie, bool signGame)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
        request.Headers.TryAddWithoutValidation("Origin", "https://act.mihoyo.com");
        request.Headers.TryAddWithoutValidation("Referer", "https://act.mihoyo.com/");

        if (signGame)
        {
            request.Headers.TryAddWithoutValidation("x-rpc-signgame", "hk4e");
        }
    }

    private static HttpRequestMessage BuildSignRequest(string cookie, MiyousheState state)
    {
        var body = JsonSerializer.Serialize(new
        {
            act_id = ActId,
            region = state.Region,
            uid = state.Uid,
            lang = "zh-cn",
        });

        var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/event/luna/sign")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        AddCommonHeaders(request, cookie, signGame: true);

        AddDsIfNeeded(request, cookie);
        return request;
    }

    /// <summary>
    /// 浏览器 Cookie 通常带 login_ticket/cookie_token，luna 接口直接认；
    /// 只有纯 ltoken 的登录态才补 DS，避免盐值过期时反而把能用的请求签坏。
    /// </summary>
    private static void AddDsIfNeeded(HttpRequestMessage request, string cookie)
    {
        if (HasLoginTicket(cookie))
        {
            return;
        }

        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomString(6);
        request.Headers.TryAddWithoutValidation("DS", BuildDs(Lk2Salt, t, r));
        request.Headers.TryAddWithoutValidation("x-rpc-client_type", "4");
        request.Headers.TryAddWithoutValidation("x-rpc-app_version", "2.95.1");
    }

    private HttpRequestMessage BuildSignRequest(string cookie)
        => BuildSignRequest(cookie, State);

    private static bool HasLoginTicket(string cookie)
    {
        var map = ParseCookie(cookie);
        return map.ContainsKey("login_ticket") || map.ContainsKey("cookie_token");
    }

    private static async Task<(int Retcode, string Message, JsonElement? Data)> SendAsync(
        HttpRequestMessage request, CancellationToken token)
    {
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, token)
            .ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(text))
        {
            return ((int)response.StatusCode, "服务器返回空内容", null);
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var retcode = root.TryGetProperty("retcode", out var code) && code.TryGetInt32(out var n)
                ? n
                : (int)response.StatusCode;
            var message = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            var data = root.TryGetProperty("data", out var d) ? d.Clone() : (JsonElement?)null;
            return (retcode, message, data);
        }
        catch (JsonException)
        {
            return ((int)response.StatusCode, "服务器返回的不是 JSON（可能被风控或网络拦截）", null);
        }
    }

    private static bool ReadBool(JsonElement body, string name)
    {
        if (!body.TryGetProperty(name, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetInt32(out var n) && n != 0,
            _ => false,
        };
    }

    private static int ReadInt(JsonElement body, string name)
        => body.TryGetProperty(name, out var value) && value.TryGetInt32(out var n) ? n : 0;

    private static bool HasChallenge(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } body)
        {
            return false;
        }

        var hasGt = body.TryGetProperty("gt", out var gt) && gt.ValueKind == JsonValueKind.String
                    && gt.GetString() is { Length: > 0 };
        var hasChallenge = body.TryGetProperty("challenge", out var challenge)
                           && challenge.ValueKind == JsonValueKind.String
                           && challenge.GetString() is { Length: > 0 };
        return hasGt || hasChallenge;
    }

    private static string RandomString(int length)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
        var chars = new char[length];

        for (var i = 0; i < length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(chars);
    }

    private bool TryGetStoken(out string stuid, out string stoken, out string mid)
    {
        stuid = "";
        stoken = "";
        mid = "";

        if (string.IsNullOrEmpty(State.ProtectedStoken))
        {
            return false;
        }

        try
        {
            var blob = Convert.FromBase64String(State.ProtectedStoken);
            var raw = Encoding.UTF8.GetString(Dpapi.Unprotect(blob));
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            stuid = root.TryGetProperty("stuid", out var u) ? u.GetString() ?? "" : "";
            stoken = root.TryGetProperty("stoken", out var s) ? s.GetString() ?? "" : "";
            mid = root.TryGetProperty("mid", out var m) ? m.GetString() ?? "" : "";
            return stuid.Length > 0 && stoken.Length > 0;
        }
        catch
        {
            stuid = "";
            stoken = "";
            mid = "";
            return false;
        }
    }

    private bool TryGetCookie(out string cookie)
    {
        cookie = "";

        if (string.IsNullOrEmpty(State.ProtectedCookie))
        {
            return false;
        }

        try
        {
            var blob = Convert.FromBase64String(State.ProtectedCookie);
            var raw = Encoding.UTF8.GetString(Dpapi.Unprotect(blob));
            var normalized = NormalizeCookie(raw);

            if (normalized is null)
            {
                return false;
            }

            cookie = normalized;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SaveQuietly()
    {
        try
        {
            Save();
        }
        catch
        {
            // 写盘失败不能影响签到结果；下一次状态变化会再试
        }
    }

    private void Save()
    {
        var directory = Path.GetDirectoryName(_statePath);

        if (directory is { Length: > 0 })
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(State, JsonOptions);
        var temp = _statePath + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(false));
        File.Move(temp, _statePath, true);
    }
}

/// <summary>Windows DPAPI：只允许当前 Windows 用户解密。失败就报错，绝不退回明文。</summary>
internal static class Dpapi
{
    private const uint CryptProtectUiForbidden = 0x1;

    public static byte[] Protect(byte[] data)
    {
        var input = new DataBlob();
        var output = new DataBlob();
        var inputPtr = Marshal.AllocHGlobal(data.Length);

        try
        {
            Marshal.Copy(data, 0, inputPtr, data.Length);
            input.CbData = data.Length;
            input.PbData = inputPtr;

            if (!CryptProtectData(ref input, "SkillTimer Miyoushe", IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var result = new byte[output.CbData];
            Marshal.Copy(output.PbData, result, 0, output.CbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);

            if (output.PbData != IntPtr.Zero)
            {
                LocalFree(output.PbData);
            }
        }
    }

    public static byte[] Unprotect(byte[] data)
    {
        var input = new DataBlob();
        var output = new DataBlob();
        var inputPtr = Marshal.AllocHGlobal(data.Length);

        try
        {
            Marshal.Copy(data, 0, inputPtr, data.Length);
            input.CbData = data.Length;
            input.PbData = inputPtr;

            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var result = new byte[output.CbData];
            Marshal.Copy(output.PbData, result, 0, output.CbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);

            if (output.PbData != IntPtr.Zero)
            {
                LocalFree(output.PbData);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int CbData;
        public IntPtr PbData;
    }

    [DllImport("Crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("Crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
