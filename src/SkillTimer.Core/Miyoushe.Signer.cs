using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SkillTimer.Core;

public sealed partial class MiyousheService
{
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

    /// <summary>将实时便笺格式化为托盘悬停多行摘要（总长严格控制在 127 字符上限内）。</summary>
    public static string FormatTrayTooltip(MiyousheDailyNote rawNote, DateTimeOffset now, bool stale = false)
    {
        var est = EstimateCurrentNote(rawNote, now);
        var resinStatus = est.ResinRecoverySeconds <= 0
            ? "已满"
            : $"{FormatDurationShort(est.ResinRecoverySeconds)}满";
        var resinLine = stale
            ? $"树脂 ≈{est.CurrentResin}/{est.MaxResin}（待验证）"
            : $"树脂 {est.CurrentResin}/{est.MaxResin}（{resinStatus}）";

        var taskSuffix = est.ExtraTaskRewardReceived ? "已领" : "未领";
        var taskLine = $"委托 {est.FinishedTasks}/{est.TotalTasks}（{taskSuffix}）";
        var coinLine = $"宝钱 {est.CurrentHomeCoin}/{est.MaxHomeCoin}";

        var transText = !est.TransformerObtained
            ? "未获取"
            : est.TransformerReady
                ? "已就绪"
                : est.TransformerDays > 0
                    ? $"剩{est.TransformerDays}天{est.TransformerHours}时"
                    : est.TransformerHours > 0
                        ? $"剩{est.TransformerHours}时{est.TransformerMinutes}分"
                        : $"剩{Math.Max(1, est.TransformerMinutes)}分";
        var transLine = $"质变仪 {transText}";

        return $"SinGSH · 时序原神助手\n{resinLine}\n{taskLine}\n{coinLine}\n{transLine}";
    }

    public const int ResinAlertThreshold = 150;
    public const int HomeCoinAlertThreshold = 1500;
    public static readonly TimeSpan DailyNoteAlertCooldown = TimeSpan.FromMinutes(30);
    public const int DailyNoteAlertDisplayMs = 5000;

    /// <summary>
    /// 判定实时便笺提醒状态：
    /// 体力（原粹树脂）超过 150 或洞天宝钱超过 1500 时需要图标角标提示；
    /// 文字弹窗提示受 30 分钟冷却约束（半小时最多提示一次）。
    /// </summary>
    public static MiyousheDailyNoteAlert EvaluateDailyNoteAlert(
        MiyousheDailyNote est,
        bool enabled,
        bool stale,
        DateTimeOffset nowUtc,
        DateTimeOffset lastPopupUtc)
    {
        if (!enabled || stale)
        {
            return new MiyousheDailyNoteAlert(false, false, false, "", "");
        }

        var resinHigh = est.CurrentResin > ResinAlertThreshold;
        var coinHigh = est.MaxHomeCoin > 0 && est.CurrentHomeCoin > HomeCoinAlertThreshold;
        if (!resinHigh && !coinHigh)
        {
            return new MiyousheDailyNoteAlert(false, false, false, "", "");
        }

        var parts = new List<string>(2);
        if (resinHigh)
        {
            var suffix = est.CurrentResin >= est.MaxResin
                ? "已满"
                : est.ResinRecoverySeconds > 0
                    ? $"{FormatDurationShort(est.ResinRecoverySeconds)}后满"
                    : "请及时清理";
            parts.Add($"体力 {est.CurrentResin}/{est.MaxResin}（{suffix}）");
        }

        if (coinHigh)
        {
            // widget/v2 小组件接口不返回 home_coin_recovery_time（解析为 0），必须按当前值 >= 上限判定已满
            var suffix = est.CurrentHomeCoin >= est.MaxHomeCoin
                ? "已满"
                : est.HomeCoinRecoverySeconds > 0
                    ? $"{FormatDurationShort(est.HomeCoinRecoverySeconds)}后满"
                    : "请及时收取";
            parts.Add($"宝钱 {est.CurrentHomeCoin}/{est.MaxHomeCoin}（{suffix}）");
        }

        var title = (resinHigh, coinHigh) switch
        {
            (true, true) => "体力与宝钱提醒",
            (true, false) => "体力提醒",
            _ => "宝钱提醒",
        };

        var cooldownOk = lastPopupUtc == DateTimeOffset.MinValue
                         || (nowUtc - lastPopupUtc) >= DailyNoteAlertCooldown;
        return new MiyousheDailyNoteAlert(
            resinHigh,
            coinHigh,
            cooldownOk,
            title,
            string.Join("  ·  ", parts));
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
