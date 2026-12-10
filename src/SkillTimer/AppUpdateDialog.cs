using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 应用内软件版本更新弹窗：展示 GitHub Release 更新日志，支持一键下载 zip 包、校验并保留用户个人数据后自动覆盖重启，
/// 同时保留「前往 GitHub」手动下载兜底。
/// </summary>
internal sealed class AppUpdateDialog : Window
{
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Hint = Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static readonly Brush Good = Theme.Green ?? new SolidColorBrush(Color.FromRgb(0xA6, 0xE3, 0xA1));
    private static readonly Brush Warn = Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static readonly Brush Bad = Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static readonly Brush CardBg = Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static readonly Brush CardBorder = Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));

    private readonly AppUpdateCheckResult _result;
    private readonly TextBlock _status = new();
    private readonly ProgressBar _bar = new();
    private readonly Button _installBtn;
    private readonly Button _webBtn;
    private readonly Button _closeBtn;
    private CancellationTokenSource? _cts;
    private bool _busy;

    /// <summary>更新脚本已就绪并拉起后触发，宿主收到后执行优雅退出以完成覆盖重启。</summary>
    public event Action? RestartRequested;

    public AppUpdateDialog(AppUpdateCheckResult result)
    {
        _result = result;

        Title = $"发现新版本 v{result.LatestVersion}";
        Width = 560;
        Height = 450;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new TextBlock
        {
            Text = $"SinGSH 有新版本可用：v{result.CurrentVersion} → v{result.LatestVersion}",
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Text,
        });
        header.Children.Add(new TextBlock
        {
            Text = "一键更新仅替换程序与出厂数据，自动保留 user-config.json、黑白名单与米游社登录态。",
            FontSize = 12,
            Foreground = Hint,
            Margin = new Thickness(0, 4, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var progressArea = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        _status.Text = string.IsNullOrWhiteSpace(result.DownloadUrl)
            ? "该版本未附带 zip 安装包，可点击下方前往 GitHub 手动下载。"
            : $"安装包：{result.AssetName ?? "SinGSH.zip"}（准备就绪）";
        _status.FontSize = 12.5;
        _status.Foreground = string.IsNullOrWhiteSpace(result.DownloadUrl) ? Warn : Hint;
        _status.Margin = new Thickness(0, 0, 0, 6);
        progressArea.Children.Add(_status);

        _bar.Height = 8;
        _bar.Minimum = 0;
        _bar.Maximum = 100;
        _bar.Value = 0;
        progressArea.Children.Add(_bar);
        Grid.SetRow(progressArea, 1);
        root.Children.Add(progressArea);

        var notesBox = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(result.ReleaseNotes) ? "暂无更新说明。" : result.ReleaseNotes.Trim(),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = CardBg,
            Foreground = Text,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            FontSize = 12.5,
        };
        Grid.SetRow(notesBox, 2);
        root.Children.Add(notesBox);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };

        _webBtn = new Button
        {
            Content = "前往 GitHub",
            MinWidth = 104,
            Height = 34,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(0, 0, 8, 0),
        };
        if (Theme.Ghost is { } gs) _webBtn.Style = gs;
        _webBtn.Click += (_, _) => OpenReleasePage();

        _installBtn = new Button
        {
            Content = "一键下载并更新",
            MinWidth = 126,
            Height = 34,
            Padding = new Thickness(16, 0, 16, 0),
            Margin = new Thickness(0, 0, 8, 0),
            IsEnabled = !string.IsNullOrWhiteSpace(result.DownloadUrl),
        };
        if (Theme.Primary is { } ps) _installBtn.Style = ps;
        _installBtn.Click += async (_, _) => await StartDownloadAndInstallAsync();

        _closeBtn = new Button
        {
            Content = "稍后再说",
            MinWidth = 88,
            Height = 34,
            Padding = new Thickness(14, 0, 14, 0),
        };
        if (Theme.Ghost is { } gs2) _closeBtn.Style = gs2;
        _closeBtn.Click += (_, _) =>
        {
            if (_busy)
            {
                _cts?.Cancel();
            }
            else
            {
                Close();
            }
        };

        footer.Children.Add(_webBtn);
        footer.Children.Add(_installBtn);
        footer.Children.Add(_closeBtn);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        Content = root;
        Theme.AttachChrome(this);

        Closing += (_, _) => _cts?.Cancel();
    }

    private void OpenReleasePage()
    {
        var url = _result.ReleaseUrl ?? AppUpdateChecker.ReleasesPageUrl;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            _status.Text = "无法打开浏览器：" + e.Message;
            _status.Foreground = Bad;
        }
    }

    private async Task StartDownloadAndInstallAsync()
    {
        if (_busy || string.IsNullOrWhiteSpace(_result.DownloadUrl))
        {
            return;
        }

        _busy = true;
        _installBtn.IsEnabled = false;
        _closeBtn.Content = "取消下载";
        _cts = new CancellationTokenSource();

        var workDir = Path.Combine(Path.GetTempPath(), "SinGSH-Update-" + Guid.NewGuid().ToString("N")[..8]);
        var zipPath = Path.Combine(workDir, _result.AssetName ?? "SinGSH-update.zip");
        var stagingDir = Path.Combine(workDir, "staging");

        try
        {
            _status.Foreground = Hint;
            _status.Text = "正在连接 GitHub 下载更新包…";
            _bar.IsIndeterminate = true;

            var progress = new Progress<(long Downloaded, long? Total)>(p =>
            {
                if (p.Total is > 0)
                {
                    _bar.IsIndeterminate = false;
                    _bar.Value = Math.Clamp(p.Downloaded * 100.0 / p.Total.Value, 0, 100);
                    _status.Text = $"正在下载：{p.Downloaded / 1048576.0:0.0} MB / {p.Total.Value / 1048576.0:0.0} MB";
                }
                else
                {
                    _status.Text = $"正在下载：{p.Downloaded / 1048576.0:0.0} MB…";
                }
            });

            await AppUpdateChecker.DownloadFileAsync(_result.DownloadUrl, zipPath, progress, _cts.Token);

            _bar.IsIndeterminate = true;
            _status.Text = "下载完成，正在解压并校验安装包…";

            var extracted = await Task.Run(() => AppUpdateInstaller.ExtractAndValidatePackage(zipPath, stagingDir), _cts.Token);
            if (!extracted.Ok || string.IsNullOrWhiteSpace(extracted.PayloadRoot))
            {
                _bar.IsIndeterminate = false;
                _bar.Value = 0;
                _status.Text = extracted.Error ?? "校验失败";
                _status.Foreground = Bad;
                return;
            }

            var targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var scriptPath = Path.Combine(workDir, "apply-update.ps1");
            AppUpdateInstaller.WriteApplyScript(scriptPath, Environment.ProcessId, extracted.PayloadRoot, targetDir, workDir);

            _bar.IsIndeterminate = false;
            _bar.Value = 100;
            _status.Text = "校验通过，正在自动替换并重启新版本…";
            _status.Foreground = Good;
            Log.Info($"应用内一键更新已启动：v{_result.CurrentVersion} -> v{_result.LatestVersion}，目标目录 {targetDir}");

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-WindowStyle Hidden -NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            RestartRequested?.Invoke();
            Close();
        }
        catch (OperationCanceledException)
        {
            _bar.IsIndeterminate = false;
            _bar.Value = 0;
            _status.Text = "已取消下载";
            _status.Foreground = Warn;
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
        catch (Exception e)
        {
            _bar.IsIndeterminate = false;
            _bar.Value = 0;
            _status.Text = "下载或安装失败：" + e.Message + "（可点击「前往 GitHub」手动下载）";
            _status.Foreground = Bad;
            Log.Warn($"应用内在线更新失败：{e.Message}");
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }
        finally
        {
            _busy = false;
            _installBtn.IsEnabled = !string.IsNullOrWhiteSpace(_result.DownloadUrl);
            _closeBtn.Content = "关闭";
            _cts?.Dispose();
            _cts = null;
        }
    }
}
