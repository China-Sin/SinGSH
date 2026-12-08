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

public sealed record MiyousheDailyNoteAlert(
    bool ResinHigh,
    bool HomeCoinHigh,
    bool ShouldPopup,
    string Title,
    string Message)
{
    public bool HasAlert => ResinHigh || HomeCoinHigh;
}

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

