using System.IO.Compression;
using System.Text;

namespace SkillTimer.Core;

/// <summary>
/// 一键在线更新包解压、安全校验与自替换脚本生成。
/// 严格保护用户配置与个人数据（<c>user-config.json</c>、<c>user-lists.json</c>、<c>miyoushe.json</c>、<c>data-update-log.json</c>、<c>Data/</c>、<c>logs/</c>、<c>backup/</c>）。
/// </summary>
public static class AppUpdateInstaller
{
    private static readonly HashSet<string> ProtectedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "user-config.json",
        "user-lists.json",
        "miyoushe.json",
        "data-update-log.json",
    };

    private static readonly string[] ProtectedRootDirs = ["Data", "logs", "backup"];

    public sealed record ExtractResult(bool Ok, string? PayloadRoot, string? Error);

    /// <summary>判断某相对路径是否属于用户个人数据，更新时严禁覆盖或删除。</summary>
    public static bool ShouldPreserveRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0)
        {
            return false;
        }

        if (normalized.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var firstSlash = normalized.IndexOf('/');
        var firstSeg = firstSlash >= 0 ? normalized[..firstSlash] : normalized;
        foreach (var dir in ProtectedRootDirs)
        {
            if (string.Equals(firstSeg, dir, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var fileName = Path.GetFileName(normalized);
        return ProtectedFileNames.Contains(fileName);
    }

    /// <summary>
    /// 解压并校验更新 zip 包：防路径穿越、自动剥离单层顶层目录、剔除任何受保护用户数据，并校验 <c>SinGSH.exe</c> 存在。
    /// </summary>
    public static ExtractResult ExtractAndValidatePackage(string zipPath, string stagingDir, string exeName = "SinGSH.exe")
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            return new ExtractResult(false, null, "找不到下载的更新压缩包");
        }

        try
        {
            if (Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, recursive: true);
            }
            Directory.CreateDirectory(stagingDir);

            var fullStaging = Path.GetFullPath(stagingDir);
            if (!fullStaging.EndsWith(Path.DirectorySeparatorChar))
            {
                fullStaging += Path.DirectorySeparatorChar;
            }

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    var destPath = Path.GetFullPath(Path.Combine(stagingDir, entry.FullName));
                    if (!destPath.StartsWith(fullStaging, StringComparison.OrdinalIgnoreCase))
                    {
                        return new ExtractResult(false, null, $"更新包包含非法路径：{entry.FullName}");
                    }

                    var dir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }

            // 若压缩包内包裹了单层版本目录（如 SinGSH-v0.7.315/SinGSH.exe），自动定位到该子目录
            var payloadRoot = stagingDir;
            if (!File.Exists(Path.Combine(payloadRoot, exeName)))
            {
                var subDirs = Directory.GetDirectories(stagingDir);
                if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], exeName)))
                {
                    payloadRoot = subDirs[0];
                }
            }

            if (!File.Exists(Path.Combine(payloadRoot, exeName)))
            {
                return new ExtractResult(false, null, $"更新包内未找到 {exeName}，已取消安装");
            }

            // 保险起见，清除暂存目录中任何命中受保护名单的用户文件
            foreach (var file in Directory.GetFiles(payloadRoot, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(payloadRoot, file);
                if (ShouldPreserveRelativePath(rel))
                {
                    File.Delete(file);
                }
            }

            return new ExtractResult(true, payloadRoot, null);
        }
        catch (Exception e)
        {
            return new ExtractResult(false, null, "解压更新包失败：" + e.Message);
        }
    }

    /// <summary>生成外部 PowerShell 更新脚本：等待旧进程退出 → 覆盖出厂文件 → 重启新版本 → 清理临时目录。</summary>
    public static string WriteApplyScript(
        string scriptPath,
        int waitPid,
        string payloadRoot,
        string targetDir,
        string cleanupDir,
        string exeName = "SinGSH.exe")
    {
        static string Esc(string s) => s.Replace("'", "''");

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$waitPid = {waitPid}");
        sb.AppendLine($"$src = '{Esc(payloadRoot)}'");
        sb.AppendLine($"$dst = '{Esc(targetDir)}'");
        sb.AppendLine($"$cleanup = '{Esc(cleanupDir)}'");
        sb.AppendLine($"$exe = Join-Path $dst '{Esc(exeName)}'");
        sb.AppendLine("for ($i = 0; $i -lt 40; $i++) {");
        sb.AppendLine("  if (-not (Get-Process -Id $waitPid -ErrorAction SilentlyContinue)) { break }");
        sb.AppendLine("  Start-Sleep -Milliseconds 500");
        sb.AppendLine("}");
        sb.AppendLine("Start-Sleep -Milliseconds 400");
        sb.AppendLine("$files = Get-ChildItem -Path $src -Recurse -File");
        sb.AppendLine("foreach ($f in $files) {");
        sb.AppendLine("  $rel = $f.FullName.Substring($src.Length).TrimStart('\\', '/')");
        sb.AppendLine("  $out = Join-Path $dst $rel");
        sb.AppendLine("  $outDir = Split-Path -Parent $out");
        sb.AppendLine("  if ($outDir -and -not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }");
        sb.AppendLine("  Copy-Item -LiteralPath $f.FullName -Destination $out -Force");
        sb.AppendLine("}");
        sb.AppendLine("if (Test-Path $exe) { Start-Process -FilePath $exe -WorkingDirectory $dst }");
        sb.AppendLine("Start-Sleep -Seconds 2");
        sb.AppendLine("Remove-Item -LiteralPath $cleanup -Recurse -Force -ErrorAction SilentlyContinue");

        var parent = Path.GetDirectoryName(scriptPath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        // 带 UTF-8 BOM 落盘，确保 Windows PowerShell 5.1 正确解析中文路径
        File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return scriptPath;
    }
}
