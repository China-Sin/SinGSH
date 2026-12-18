using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 米游社实时便笺官方验证窗：内嵌 WebView2 打开米游社官方原神战绩页，
/// 通过与后台请求一致的设备画像（device_id / device_fp / UA）及 MiHoYoJSInterface 桥接加载页面。
/// 如触发 1034，页面会弹出米游社官方原生人机验证，由用户本人手动完成；
/// 一旦页面成功拉取到 dailyNote（retcode=0），即自动同步最新便笺并关闭窗口。
/// </summary>
internal sealed class MiyousheVerifyWindow : Window
{
    private const string BattleChronicleUrl = "https://webstatic.mihoyo.com/app/community-game-records/?game_id=2";

    private const string MiHoYoJsInterfaceScript = """
        if (window.MiHoYoJSInterface === undefined) {
            window.MiHoYoJSInterface = {
                postMessage: function(arg) { window.chrome.webview.postMessage(arg); },
                closePage: function() { this.postMessage('{"method":"closePage"}'); }
            };
        }
        """;

    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static Brush Dim => Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static Brush Good => Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static Brush Bad => Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));

    private readonly MiyousheService _service;
    private readonly WebView2 _web = new();
    private readonly TextBlock _status = new();
    private readonly Button _reloadBtn;
    private readonly Button _doneBtn;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _profileDir;
    private IReadOnlyDictionary<string, string> _cookieMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private bool _closed;

    public bool VerifiedOk { get; private set; }
    public MiyousheDailyNote? CapturedNote { get; private set; }

    public MiyousheVerifyWindow(MiyousheService service)
    {
        _service = service;
        _profileDir = Path.Combine(Path.GetTempPath(), "SinGSH-VerifyProfile-" + Guid.NewGuid().ToString("N"));

        Title = "米游社实时便笺 · 官方验证";
        Width = 480;
        Height = 780;
        MinWidth = 420;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(_web, 0);
        root.Children.Add(_web);

        var bottom = new Border
        {
            Background = Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x16, 0x1B, 0x28)),
            BorderBrush = Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x2B, 0x35, 0x48)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 10, 14, 12),
        };

        var bottomStack = new StackPanel();
        _status.Text = "正在加载米游社官方原神战绩页…";
        _status.Foreground = Dim;
        _status.FontSize = 12.5;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 0, 0, 8);
        bottomStack.Children.Add(_status);

        var btns = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        _reloadBtn = new Button
        {
            Content = "刷新页面",
            Height = 32,
            MinWidth = 78,
            FontSize = 12.5,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 8, 0),
            Style = Theme.Ghost,
            IsEnabled = false,
        };
        _reloadBtn.Click += (_, _) => NavigateBattleChronicle();
        btns.Children.Add(_reloadBtn);

        _doneBtn = new Button
        {
            Content = "验证完成，刷新便笺",
            Height = 32,
            MinWidth = 136,
            FontSize = 12.5,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 0),
            Style = Theme.Primary,
            IsEnabled = false,
        };
        _doneBtn.Click += (_, _) =>
        {
            VerifiedOk = true;
            Close();
        };
        btns.Children.Add(_doneBtn);

        var cancel = new Button
        {
            Content = "关闭",
            Height = 32,
            MinWidth = 60,
            FontSize = 12.5,
            Padding = new Thickness(10, 0, 10, 0),
            IsCancel = true,
            Style = Theme.Ghost,
        };
        cancel.Click += (_, _) => Close();
        btns.Children.Add(cancel);

        bottomStack.Children.Add(btns);
        bottom.Child = bottomStack;
        Grid.SetRow(bottom, 1);
        root.Children.Add(bottom);

        Content = root;
        Theme.AttachChrome(this);

        Loaded += async (_, _) => await InitializeAsync();
        Closed += (_, _) => Cleanup();
    }

    private async Task InitializeAsync()
    {
        try
        {
            if (!_service.TryGetCookieMap(out var cookieMap) || cookieMap.Count == 0)
            {
                SetStatus("登录状态已失效，请关闭后重新登录米游社。", isError: true);
                return;
            }

            _cookieMap = cookieMap;
            await _service.EnsureDeviceProfileAsync(forceRefresh: false, _cts.Token);
            if (_closed) return;

            var env = await CoreWebView2Environment.CreateAsync(null, _profileDir, null);
            await _web.EnsureCoreWebView2Async(env);
            if (_closed) return;

            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.UserAgent = _service.GetRecordUserAgent();

            var cm = core.CookieManager;
            foreach (var (name, value) in _cookieMap)
            {
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                try
                {
                    cm.AddOrUpdateCookie(cm.CreateCookie(name, value, ".mihoyo.com", "/"));
                    cm.AddOrUpdateCookie(cm.CreateCookie(name, value, ".miyoushe.com", "/"));
                }
                catch
                {
                    // 忽略含异常字符的个别非关键 Cookie
                }
            }

            await core.AddScriptToExecuteOnDocumentCreatedAsync(MiHoYoJsInterfaceScript);
            if (_closed) return;

            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(e.Uri))
                {
                    core.Navigate(e.Uri);
                }
            };
            core.WebMessageReceived += OnWebMessageReceived;
            core.WebResourceResponseReceived += OnWebResourceResponseReceived;

            _reloadBtn.IsEnabled = true;
            _doneBtn.IsEnabled = true;
            SetStatus("请在上方米游社页面完成人机验证；实时便笺加载成功后会自动同步并关闭窗口。");
            NavigateBattleChronicle();
        }
        catch (OperationCanceledException)
        {
            // 窗口已关闭
        }
        catch (Exception e)
        {
            SetStatus("内嵌浏览器初始化失败：" + e.Message, isError: true);
        }
    }

    private void NavigateBattleChronicle()
    {
        if (_closed || _web.CoreWebView2 is null) return;
        _web.CoreWebView2.Navigate(BattleChronicleUrl);
    }

    private async void OnWebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (_closed || CapturedNote is not null) return;

        var uri = e.Request.Uri ?? "";
        if (!e.Request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase)
            || !uri.Contains("/game_record/app/genshin/api/dailyNote", StringComparison.OrdinalIgnoreCase)
            || e.Response.StatusCode != 200)
        {
            return;
        }

        try
        {
            using var stream = await e.Response.GetContentAsync();
            if (_closed || stream is null) return;

            using var reader = new StreamReader(stream);
            var text = await reader.ReadToEndAsync(_cts.Token);
            if (_closed || string.IsNullOrWhiteSpace(text)) return;

            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var retcode = root.TryGetProperty("retcode", out var rc) && rc.TryGetInt32(out var code) ? code : -1;

            if (retcode == 0 && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                var note = MiyousheService.ParseDailyNote(data, DateTimeOffset.Now);
                if (note is not null)
                {
                    CapturedNote = note;
                    VerifiedOk = true;
                    SetStatus($"验证通过！已同步实时便笺（树脂 {note.CurrentResin}/{note.MaxResin}），窗口即将关闭…", isGood: true);
                    await Task.Delay(500, _cts.Token);
                    if (!_closed)
                    {
                        Close();
                    }
                }
            }
            else if (retcode == 1034)
            {
                SetStatus("米游社已弹出人机验证，请在上方页面内完成验证；通过后将自动同步。");
            }
            else if (retcode == 10102)
            {
                SetStatus("请在上方米游社页面先开启「实时便笺」开关，再点刷新。", isError: true);
            }
        }
        catch
        {
            // 忽略预检/取消/非 JSON 响应
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_closed || _web.CoreWebView2 is null) return;

        try
        {
            var raw = e.TryGetWebMessageAsString();
            if (string.IsNullOrWhiteSpace(raw)) return;

            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            var method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString() ?? ""
                : "";
            var callback = root.TryGetProperty("callback", out var cb) && cb.ValueKind == JsonValueKind.String
                ? cb.GetString()
                : null;
            var hasPayload = root.TryGetProperty("payload", out var payload);

            var result = HandleBridgeMethod(method, hasPayload ? payload : default);
            if (!string.IsNullOrWhiteSpace(callback))
            {
                await InvokeBridgeCallbackAsync(callback!, result);
            }
        }
        catch
        {
            // 忽略无法识别的页面消息
        }
    }

    private object? HandleBridgeMethod(string method, JsonElement payload)
    {
        switch (method)
        {
            case "closePage":
                if (_web.CoreWebView2 is { CanGoBack: true } c)
                {
                    c.GoBack();
                }
                else
                {
                    Close();
                }
                return null;

            case "pushPage":
                if (payload.ValueKind == JsonValueKind.Object
                    && payload.TryGetProperty("page", out var p)
                    && p.ValueKind == JsonValueKind.String
                    && p.GetString() is { Length: > 0 } pageUrl)
                {
                    _web.CoreWebView2?.Navigate(pageUrl.Replace("rolePageAccessNotAllowed=&", ""));
                }
                return null;

            case "getCookieInfo":
                return BridgeOk(_cookieMap.ToDictionary(kv => kv.Key, kv => (object)kv.Value));

            case "getCookieToken":
                var token = _cookieMap.TryGetValue("cookie_token", out var ct) && ct.Length > 0
                    ? ct
                    : _cookieMap.TryGetValue("cookie_token_v2", out var ct2) ? ct2 : "";
                return BridgeOk(new Dictionary<string, object> { ["cookie_token"] = token });

            case "getHTTPRequestHeaders":
                return BridgeOk(_service.GetBridgeHeaders().ToDictionary(kv => kv.Key, kv => (object)kv.Value));

            case "getDS":
                return BridgeOk(new Dictionary<string, object> { ["DS"] = MiyousheService.CreateWebDs1() });

            case "getDS2":
                return BridgeOk(new Dictionary<string, object> { ["DS"] = ComputeBridgeDs2(payload) });

            case "getUserInfo":
                return BridgeOk(new Dictionary<string, object>
                {
                    ["id"] = _service.State.Uid,
                    ["gender"] = "",
                    ["nickname"] = _service.DisplayName,
                    ["introduce"] = "",
                    ["avatar_url"] = "",
                });

            case "getStatusBarHeight":
                return BridgeOk(new Dictionary<string, object> { ["statusBarHeight"] = 0 });

            case "getCurrentLocale":
                var offset = TimeZoneInfo.Local.BaseUtcOffset.Hours;
                var tz = offset > 0 ? $"GMT+{offset}" : offset < 0 ? $"GMT{offset}" : "GMT";
                return BridgeOk(new Dictionary<string, object>
                {
                    ["language"] = "zh-cn",
                    ["timeZone"] = tz,
                });

            default:
                return null;
        }
    }

    private static string ComputeBridgeDs2(JsonElement payload)
    {
        var body = "";
        var query = "";

        if (payload.ValueKind == JsonValueKind.Object)
        {
            if (payload.TryGetProperty("body", out var b))
            {
                body = b.ValueKind switch
                {
                    JsonValueKind.String => b.GetString() ?? "",
                    JsonValueKind.Null or JsonValueKind.Undefined => "",
                    _ => b.GetRawText(),
                };
            }

            if (payload.TryGetProperty("query", out var q))
            {
                if (q.ValueKind == JsonValueKind.Object)
                {
                    var pairs = new List<string>();
                    foreach (var prop in q.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        var val = prop.Value.ValueKind switch
                        {
                            JsonValueKind.String => prop.Value.GetString() ?? "",
                            JsonValueKind.True => "true",
                            JsonValueKind.False => "false",
                            JsonValueKind.Null or JsonValueKind.Undefined => "",
                            _ => prop.Value.GetRawText(),
                        };
                        pairs.Add($"{prop.Name}={val}");
                    }
                    query = string.Join('&', pairs);
                }
                else if (q.ValueKind == JsonValueKind.String)
                {
                    query = q.GetString() ?? "";
                }
            }
        }

        return MiyousheService.CreateWebDs2(body, query);
    }

    private static object BridgeOk(Dictionary<string, object> data) => new
    {
        retcode = 0,
        message = "",
        data,
    };

    private async Task InvokeBridgeCallbackAsync(string callback, object? result)
    {
        if (_closed || _web.CoreWebView2 is null) return;
        var cbJson = JsonSerializer.Serialize(callback, BridgeJsonOptions);
        var script = result is null
            ? $"if (typeof window.mhyWebBridge === 'function') {{ window.mhyWebBridge({cbJson}); }}"
            : $"if (typeof window.mhyWebBridge === 'function') {{ window.mhyWebBridge({cbJson}, {JsonSerializer.Serialize(result, BridgeJsonOptions)}); }}";
        try
        {
            await _web.ExecuteScriptAsync(script);
        }
        catch
        {
            // 页面跳转中忽略脚本回调异常
        }
    }

    private void SetStatus(string text, bool isError = false, bool isGood = false)
    {
        _status.Text = text;
        _status.Foreground = isError ? Bad : isGood ? Good : Dim;
    }

    private void Cleanup()
    {
        if (_closed) return;
        _closed = true;
        _cts.Cancel();
        _cts.Dispose();

        try { _web.CoreWebView2?.CookieManager.DeleteAllCookies(); } catch { }
        try { _web.Dispose(); } catch { }

        var pDir = _profileDir;
        _ = Task.Run(async () =>
        {
            await Task.Delay(700);
            try { if (Directory.Exists(pDir)) Directory.Delete(pDir, true); } catch { }
        });
    }
}
