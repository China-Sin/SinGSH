using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QRCoder;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 米游社 App 扫码登录窗（与 Hutao 一致）：
/// 通过官方 Passport QR 接口获取二维码，用户用手机「米游社」App 扫码确认后拿到长期 SToken，
/// 实时便笺走 widget/v2 小组件接口免 1034，签到用 SToken 自动换取并续期 Cookie。
/// </summary>
internal sealed class MiyousheQrLoginWindow : Window
{
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Dim = Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static readonly Brush Hint = Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static readonly Brush Good = Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static readonly Brush Bad = Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));

    private readonly MiyousheService _service;
    private readonly Image _qrImage = new();
    private readonly TextBlock _status = new();
    private readonly StackPanel _rolePanel = new();
    private readonly ComboBox _roles = new();
    private readonly Button _confirmBtn;
    private readonly Button _refreshBtn;
    private readonly Button _logoutBtn;
    private readonly DispatcherTimer _pollTimer;
    private CancellationTokenSource _cts = new();

    private string? _ticket;
    private string? _deviceId;
    private bool _polling;
    private bool _closed;

    private string? _pendingStuid;
    private string? _pendingStoken;
    private string? _pendingMid;
    private string? _pendingCookie;
    private IReadOnlyList<MiyousheRole>? _fetchedRoles;

    public bool SavedOk { get; private set; }
    public bool LoggedOut { get; private set; }

    public MiyousheQrLoginWindow(MiyousheService service)
    {
        _service = service;

        Title = "米游社 App 扫码登录";
        Width = 420;
        Height = 520;
        MinWidth = 400;
        MinHeight = 490;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        var root = new Grid { Margin = new Thickness(24, 18, 24, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 顶部说明
        var header = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        header.Children.Add(new TextBlock
        {
            Text = "米游社 App 扫码登录",
            Foreground = Text,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        header.Children.Add(new TextBlock
        {
            Text = "打开手机「米游社」App → 我的 → 右上角扫一扫",
            Foreground = Dim,
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 2),
        });
        header.Children.Add(new TextBlock
        {
            Text = "使用官方 SToken 小组件接口，便笺长期稳定不弹验证",
            Foreground = Hint,
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // 中部二维码 + 状态 + 多角色选择
        var center = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var qrCard = new Border
        {
            Width = 236,
            Height = 236,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 14),
        };
        _qrImage.Width = 212;
        _qrImage.Height = 212;
        _qrImage.Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapScalingMode(_qrImage, BitmapScalingMode.NearestNeighbor);
        qrCard.Child = _qrImage;
        center.Children.Add(qrCard);

        _status.Text = "正在获取登录二维码…";
        _status.Foreground = Dim;
        _status.FontSize = 13;
        _status.TextAlignment = TextAlignment.Center;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.MaxWidth = 360;
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        center.Children.Add(_status);

        _rolePanel.Visibility = Visibility.Collapsed;
        _rolePanel.Margin = new Thickness(0, 12, 0, 0);
        _rolePanel.HorizontalAlignment = HorizontalAlignment.Center;
        _rolePanel.Children.Add(new TextBlock
        {
            Text = "读取到多个原神国服角色，请选择要绑定的角色：",
            Foreground = Dim,
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        _roles.FontSize = 13.5;
        _roles.MinHeight = 34;
        _roles.Width = 310;
        _rolePanel.Children.Add(_roles);
        center.Children.Add(_rolePanel);

        Grid.SetRow(center, 1);
        root.Children.Add(center);

        // 底部按钮
        var btns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
        };

        _confirmBtn = new Button
        {
            Content = "确认并开启",
            MinWidth = 110,
            Height = 36,
            FontSize = 13.5,
            Margin = new Thickness(0, 0, 8, 0),
            Style = Theme.Primary,
            Visibility = Visibility.Collapsed,
        };
        _confirmBtn.Click += (_, _) => SaveSelectedRole();
        btns.Children.Add(_confirmBtn);

        _refreshBtn = new Button
        {
            Content = "刷新二维码",
            MinWidth = 96,
            Height = 36,
            FontSize = 13,
            Margin = new Thickness(0, 0, 8, 0),
            Style = Theme.Ghost,
        };
        _refreshBtn.Click += async (_, _) => await CreateAndShowQrAsync();
        btns.Children.Add(_refreshBtn);

        _logoutBtn = new Button
        {
            Content = "退出登录",
            MinWidth = 84,
            Height = 36,
            FontSize = 13,
            Margin = new Thickness(0, 0, 8, 0),
            Style = Theme.Ghost,
            Visibility = service.IsLoggedIn ? Visibility.Visible : Visibility.Collapsed,
        };
        _logoutBtn.Click += (_, _) =>
        {
            _service.Logout();
            LoggedOut = true;
            Close();
        };
        btns.Children.Add(_logoutBtn);

        var closeBtn = new Button
        {
            Content = "关闭",
            MinWidth = 72,
            Height = 36,
            FontSize = 13,
            IsCancel = true,
            Style = Theme.Ghost,
        };
        closeBtn.Click += (_, _) => Close();
        btns.Children.Add(closeBtn);

        Grid.SetRow(btns, 2);
        root.Children.Add(btns);

        Content = root;
        Theme.AttachChrome(this);

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
        _pollTimer.Tick += async (_, _) => await PollOnceAsync();

        Loaded += async (_, _) => await CreateAndShowQrAsync();
        Closed += (_, _) => Cleanup();
    }

    private async Task CreateAndShowQrAsync()
    {
        if (_closed) return;

        _pollTimer.Stop();
        _cts.Cancel();
        _cts.Dispose();
        _cts = new CancellationTokenSource();

        _ticket = null;
        _deviceId = null;
        _polling = false;
        _rolePanel.Visibility = Visibility.Collapsed;
        _confirmBtn.Visibility = Visibility.Collapsed;
        _refreshBtn.IsEnabled = false;
        SetStatus("正在向米游社请求登录二维码…");

        try
        {
            var created = await _service.CreateQrLoginAsync(_cts.Token);
            if (_closed) return;

            if (!created.Ok || string.IsNullOrWhiteSpace(created.Url) || string.IsNullOrWhiteSpace(created.Ticket))
            {
                SetStatus(created.Message, isError: true);
                return;
            }

            _ticket = created.Ticket;
            _deviceId = created.DeviceId;
            _qrImage.Source = RenderQrBitmap(created.Url);
            SetStatus("请使用手机「米游社」App 扫描上方二维码");
            _pollTimer.Start();
        }
        catch (OperationCanceledException)
        {
            // 已取消或窗口关闭
        }
        catch (Exception e)
        {
            if (!_closed)
            {
                SetStatus("获取二维码失败：" + e.Message, isError: true);
            }
        }
        finally
        {
            if (!_closed)
            {
                _refreshBtn.IsEnabled = true;
            }
        }
    }

    private async Task PollOnceAsync()
    {
        if (_closed || _polling || string.IsNullOrWhiteSpace(_ticket) || string.IsNullOrWhiteSpace(_deviceId))
        {
            return;
        }

        _polling = true;
        try
        {
            var poll = await _service.QueryQrLoginStatusAsync(_ticket, _deviceId, _cts.Token);
            if (_closed) return;

            switch (poll.Status)
            {
                case MiyousheQrStatus.Waiting:
                    break;

                case MiyousheQrStatus.Scanned:
                    SetStatus("已扫码，请在手机上点击「确认登录」…", isGood: true);
                    break;

                case MiyousheQrStatus.Expired:
                    _pollTimer.Stop();
                    SetStatus("二维码已过期，请点击下方「刷新二维码」", isError: true);
                    break;

                case MiyousheQrStatus.Error:
                    _pollTimer.Stop();
                    SetStatus(poll.Message, isError: true);
                    break;

                case MiyousheQrStatus.Confirmed:
                    _pollTimer.Stop();
                    if (string.IsNullOrWhiteSpace(poll.Stuid) || string.IsNullOrWhiteSpace(poll.Stoken))
                    {
                        SetStatus("扫码成功但未拿到 SToken，请刷新二维码重试", isError: true);
                        return;
                    }

                    await HandleConfirmedAsync(poll.Stuid, poll.Stoken, poll.Mid ?? "");
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // 取消
        }
        catch (Exception e)
        {
            if (!_closed)
            {
                _pollTimer.Stop();
                SetStatus("查询扫码状态异常：" + e.Message, isError: true);
            }
        }
        finally
        {
            _polling = false;
        }
    }

    private async Task HandleConfirmedAsync(string stuid, string stoken, string mid)
    {
        _refreshBtn.IsEnabled = false;
        SetStatus("扫码成功，正在读取原神角色并同步凭证…", isGood: true);

        try
        {
            var (rolesResult, exchangedCookie) = await _service.FetchRolesByStokenAsync(stuid, stoken, mid, _cts.Token);
            if (_closed) return;

            if (!rolesResult.Ok || rolesResult.Roles.Count == 0)
            {
                SetStatus(rolesResult.Message, isError: true);
                return;
            }

            _pendingStuid = stuid;
            _pendingStoken = stoken;
            _pendingMid = mid;
            _pendingCookie = exchangedCookie;
            _fetchedRoles = rolesResult.Roles;

            if (rolesResult.Roles.Count == 1)
            {
                SaveRole(rolesResult.Roles[0]);
                return;
            }

            _roles.ItemsSource = rolesResult.Roles
                .Select(r => $"{r.Nickname}（{r.Uid} / {r.Region}）")
                .ToList();
            _roles.SelectedIndex = 0;
            _rolePanel.Visibility = Visibility.Visible;
            _confirmBtn.Visibility = Visibility.Visible;
            SetStatus($"读取到 {rolesResult.Roles.Count} 个原神角色，请选择后点「确认并开启」", isGood: true);
        }
        catch (OperationCanceledException)
        {
            // 已关闭
        }
        catch (Exception e)
        {
            if (!_closed)
            {
                SetStatus("读取角色失败：" + e.Message, isError: true);
            }
        }
        finally
        {
            if (!_closed)
            {
                _refreshBtn.IsEnabled = true;
            }
        }
    }

    private void SaveSelectedRole()
    {
        if (_fetchedRoles is null || _roles.SelectedIndex < 0 || _roles.SelectedIndex >= _fetchedRoles.Count)
        {
            SetStatus("请先选择要绑定的原神角色。", isError: true);
            return;
        }

        SaveRole(_fetchedRoles[_roles.SelectedIndex]);
    }

    private void SaveRole(MiyousheRole role)
    {
        if (string.IsNullOrWhiteSpace(_pendingStuid) || string.IsNullOrWhiteSpace(_pendingStoken))
        {
            SetStatus("登录凭证不完整，请重新扫码。", isError: true);
            return;
        }

        var error = _service.SaveStokenLogin(_pendingStuid, _pendingStoken, _pendingMid ?? "", _pendingCookie, role);
        if (error is not null)
        {
            SetStatus(error, isError: true);
            return;
        }

        SavedOk = true;
        Close();
    }

    private static BitmapSource RenderQrBitmap(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;
        var count = matrix.Count;
        const int quiet = 2;
        var modules = count + quiet * 2;
        const int scale = 8;
        var size = modules * scale;

        var pixels = new byte[size * size * 4];
        Array.Fill(pixels, (byte)0xFF);

        for (var y = 0; y < count; y++)
        {
            var row = matrix[y];
            for (var x = 0; x < count; x++)
            {
                if (!row[x]) continue;

                var px0 = (x + quiet) * scale;
                var py0 = (y + quiet) * scale;
                for (var dy = 0; dy < scale; dy++)
                {
                    var rowOffset = ((py0 + dy) * size + px0) * 4;
                    for (var dx = 0; dx < scale; dx++)
                    {
                        var i = rowOffset + dx * 4;
                        pixels[i] = 0x11;
                        pixels[i + 1] = 0x11;
                        pixels[i + 2] = 0x11;
                        pixels[i + 3] = 0xFF;
                    }
                }
            }
        }

        var bmp = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
        bmp.Freeze();
        return bmp;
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
        _pollTimer.Stop();
        _cts.Cancel();
        _cts.Dispose();
    }
}
