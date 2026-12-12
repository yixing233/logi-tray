using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BatteryTray.Shared;

/// <summary>
/// 检查更新：从 GitHub 最新发布中选择 battery-tray 安装包。
/// 按完整资产名解析版本，忽略旧 multi-tray 及其它包。
/// 仓库仍使用现有的 yixing233/logi-tray 地址。
/// </summary>
public static class UpdateChecker
{
    public const string RepoOwner = "yixing233";
    public const string RepoName = "logi-tray";
    public const string RepoUrl = "https://github.com/" + RepoOwner + "/" + RepoName;

    private const string TagMarker = "/releases/tag/";

    /// <summary>
    /// 站点地址。正常恒等于 <see cref="RepoUrl"/>；自检里临时指向本地桩服务器，
    /// 以便把「302 取 tag → 取资产页」这条两步 HTTP 流程也验证到
    /// （只测解析函数覆盖不到重定向处理）。
    /// </summary>
    internal static string BaseUrl { get; set; } = RepoUrl;

    /// <summary>
    /// 发布资产名：形如 battery-tray-v1.2.0-setup.exe。
    ///
    /// 从 v1.7 起分发包改成 Inno Setup 编译出来的安装程序（.exe），不再是 zip。
    /// 打包脚本也只产出这一种，因此这里只认 -setup.exe：老发布上残留的 .zip
    /// 不会被选中 —— 那正是要避免的，把用户引到需要解压再手动跑批处理的旧包。
    /// </summary>
    private static readonly Regex AssetNamePattern =
        new(@">([A-Za-z0-9][A-Za-z0-9._\-]*-setup\.exe)<", RegexOptions.Compiled);

    /// <summary>一次查询的结果。</summary>
    public sealed class ReleaseLookup
    {
        /// <summary>最新发布的 tag，如 v1.4.0。</summary>
        public string Tag { get; init; } = "";

        /// <summary>本版对应的资产版本号（如 1.2.0）；该发布未包含本版资产时为 null。</summary>
        public string? AssetVersion { get; init; }

        /// <summary>本版对应的资产文件名（如 battery-tray-v1.2.0-setup.exe）。</summary>
        public string? AssetName { get; init; }

        /// <summary>
        /// 资产列表是否**成功取到并解析过**。
        ///
        /// 为什么需要它：AssetVersion 为 null 有两种完全不同的含义 ——
        /// 「该发布确实没有本版的包」（可以放心说「已是最新」）与
        /// 「资产列表这次没取到」（网络抖动，此时说「已是最新」是在撒谎）。
        /// 调用方靠这个字段区分，避免把失败说成最新。
        /// </summary>
        public bool AssetsResolved { get; init; }
    }

    /// <summary>
    /// 查询最新发布，并挑出属于 <paramref name="assetPrefix"/> 那一版的资产版本号。
    /// 网络失败或该发布没有本版资产时返回的对象里 AssetVersion 为 null。
    /// </summary>
    public static async Task<ReleaseLookup?> LookupAsync(
        string assetPrefix,
        string userAgent,
        double timeoutSeconds = 12)
    {
        string? tag;
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);

            using var resp = await http.GetAsync($"{BaseUrl}/releases/latest").ConfigureAwait(false);
            int code = (int)resp.StatusCode;

            // 没有重定向到 /releases/tag/... 说明该仓库还没有任何发布
            if (code is not (>= 300 and < 400))
            {
                return null;
            }

            tag = ParseTagFromLocation(resp.Headers.Location?.ToString());
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var lookup = new ReleaseLookup { Tag = tag! };

        // 资产列表：这一步要跟随重定向，因此用默认 handler 的独立客户端
        try
        {
            using var assetsHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
            assetsHttp.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);

            using var assets = await assetsHttp
                .GetAsync($"{BaseUrl}/releases/expanded_assets/{Uri.EscapeDataString(tag!)}")
                .ConfigureAwait(false);

            if (!assets.IsSuccessStatusCode)
            {
                return lookup;
            }

            string html = await assets.Content.ReadAsStringAsync().ConfigureAwait(false);
            var names = ParseAssetNames(html);
            string? version = ParseAssetVersion(names, assetPrefix);

            return new ReleaseLookup
            {
                Tag = tag!,
                AssetVersion = version,
                AssetName = version == null
                    ? null
                    : names.FirstOrDefault(n => ParseAssetVersion(new[] { n }, assetPrefix) == version),
                AssetsResolved = true
            };
        }
        catch
        {
            // 资产列表没取到：Tag 已经有了，但「本版有没有新包」无从判断，
            // 因此 AssetsResolved 保持 false，调用方不得把它当成「已是最新」。
            return lookup;
        }
    }

    /// <summary>从资产列表 HTML 片段里取出所有 -setup.exe 资产名。</summary>
    public static List<string> ParseAssetNames(string? html)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(html))
        {
            return result;
        }

        foreach (Match m in AssetNamePattern.Matches(html))
        {
            string name = m.Groups[1].Value;
            if (!result.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(name);
            }
        }

        return result;
    }

    /// <summary>
    /// 在资产名里找属于 <paramref name="assetPrefix"/> 那一版的版本号。
    ///
    /// 必须整名匹配（形如 {prefix}-v1.2.3-setup.exe），避免其它包前缀混入。
    /// </summary>
    public static string? ParseAssetVersion(IEnumerable<string>? assetNames, string? assetPrefix)
    {
        if (assetNames == null || string.IsNullOrWhiteSpace(assetPrefix))
        {
            return null;
        }

        var pattern = new Regex(
            "^" + Regex.Escape(assetPrefix!) + @"-v(\d+\.\d+(?:\.\d+)?)-setup\.exe$",
            RegexOptions.IgnoreCase);

        foreach (string? raw in assetNames)
        {
            var m = pattern.Match((raw ?? "").Trim());
            if (m.Success)
            {
                return m.Groups[1].Value;
            }
        }

        return null;
    }

    /// <summary>从 releases/latest 的 302 Location 里取出 tag，如 v1.4.0。</summary>
    public static string? ParseTagFromLocation(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return null;
        }

        string text = location!;
        int idx = text.IndexOf(TagMarker, StringComparison.OrdinalIgnoreCase);
        string tail;
        if (idx >= 0)
        {
            tail = text.Substring(idx + TagMarker.Length);
        }
        else
        {
            // 兜底：Location 可能是绝对路径形式，取最后一段
            tail = text;
        }

        int cut = tail.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0)
        {
            tail = tail.Substring(0, cut);
        }

        tail = tail.Trim('/');
        if (idx < 0)
        {
            int slash = tail.LastIndexOf('/');
            if (slash >= 0)
            {
                tail = tail.Substring(slash + 1);
            }
        }

        return tail.Length == 0 ? null : tail;
    }

    /// <summary>比较点分版本号，返回 a 相对 b 的大小（&gt;0 表示 a 更新）。</summary>
    public static int CompareVersions(string? a, string? b)
    {
        static int[] Parts(string? s) => (s ?? "")
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => int.TryParse(new string(p.TakeWhile(char.IsDigit).ToArray()), out int n) ? n : 0)
            .ToArray();

        int[] pa = Parts(a);
        int[] pb = Parts(b);
        int len = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < len; i++)
        {
            int va = i < pa.Length ? pa[i] : 0;
            int vb = i < pb.Length ? pb[i] : 0;
            if (va != vb)
            {
                return va - vb;
            }
        }

        return 0;
    }
}
