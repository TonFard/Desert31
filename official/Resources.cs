// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// 资源下载器：按 res_index.jsonl 检查本地 2016组件 的完整性，
// 对缺失/损坏的 bundle 用官方 CDN 补齐。
//
// 设计约束（沿用本项目其余部分）：
//   · 只下载，不执行任何下载来的东西
//   · 每个文件落盘前校验 SHA-256，与清单不符就丢弃重下
//   · 先写 .part 再原子改名，中断不会留下半个文件
//   · 只连 cdn.4399ssjj.com，URL 必须由清单里固定拼出，不跟随重定向到别处
//   · 并发上限 4，避免打满 CDN 触发限流（第六十四轮踩过 10061 拒绝连接）
internal sealed class Resources
{
    // ⚠️ 官方 CDN 只开 80 端口，HTTPS(443) 直接拒绝连接。
    //    verified.jsonl 里写的是 https://，但实测 443 不通、80 正常返回 200
    //    且字节数与清单一致（第六十四轮实测：ice_ax 359366 B）。
    //    所以这里统一按 http 访问，并且只允许固定域名 + 固定路径形态。
    //
    // ⚠️ 不能依赖系统 DNS：本机 hosts 里有「127.0.0.1 cdn.4399ssjj.com」
    //    （早期调试残留），玩家机器上也可能被劫持。这里直接连官方 IP，
    //    仍然带 Host: cdn.4399ssjj.com 头，行为与正常访问一致。
    internal const string Host = "cdn.4399ssjj.com";
    internal static readonly string[] Addresses =
    {
        "122.228.96.14", "122.228.6.140", "122.228.91.25"
    };
    internal const int Parallel = 4;
    internal const int Attempts = 3;

    internal sealed class Item
    {
        internal string Path, Sha, Url;
        internal long Size;
        internal bool Present, Wrong;
        internal string Error;
    }

    internal sealed class Report
    {
        internal int Total, Present, Missing, Wrong, Fixed, Failed;
        internal long NeedBytes, GotBytes;
        internal readonly List<Item> Faults = new List<Item>();
        internal bool Complete { get { return Missing == 0 && Wrong == 0 && Failed == 0; } }
    }

    internal static List<Item> Load(string indexFile)
    {
        var list = new List<Item>();
        foreach (var line in File.ReadLines(indexFile, Encoding.UTF8))
        {
            if (line.Length == 0) continue;
            var it = Parse(line);
            if (it != null) list.Add(it);
        }
        return list;
    }

    // 索引随程序以资源形式内嵌（见 build.ps1 的 /resource 行）。
    // 也可以放在 exe 同目录覆盖，方便玩家自己更新。
    internal const string IndexName = "res_index.jsonl";

    internal static string IndexPath()
    {
        string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, IndexName);
        if (File.Exists(beside)) return beside;
        return null;
    }

    internal static List<Item> LoadEmbedded()
    {
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        using (var s = asm.GetManifestResourceStream(IndexName))
        {
            if (s == null) throw new InvalidDataException("程序内没有资源索引，请重新安装助手。");
            using (var r = new StreamReader(s, Encoding.UTF8))
                return LoadFrom(r);
        }
    }

    static List<Item> LoadFrom(TextReader reader)
    {
        var list = new List<Item>();
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var it = Parse(line);
            if (it != null) list.Add(it);
        }
        return list;
    }

    // 优先用 exe 同目录的索引（玩家可自行更新），否则用内嵌的。
    internal static List<Item> LoadBest()
    {
        string beside = IndexPath();
        return beside != null ? Load(beside) : LoadEmbedded();
    }

    // 极简 JSON 解析：索引是固定格式，只有 path/sha/size/url 四个字段，
    // 引到 System.Text.Json 会把 .NET 4.8 的部署要求抬上去，不值得。
    //
    // 写法刻意保守：逐字符扫描，遇到 key 就读下一个字符串值或数字。
    // 之前那版用 IndexOf 来回跳，遇到 size 的数字分支后指针错位，整行解析失败。
    internal static Item ParseForTest(string line) { return Parse(line); }

    static Item Parse(string line)
    {
        var it = new Item();
        int i = 0, n = line.Length;
        while (i < n)
        {
            // 找下一个键的起始引号
            while (i < n && line[i] != '"') i++;
            if (i >= n) break;
            int start = ++i;
            while (i < n && line[i] != '"') i++;
            if (i >= n) break;
            string key = line.Substring(start, i - start);
            i++;                                    // 跳过闭合引号
            while (i < n && (line[i] == ' ' || line[i] == '\t')) i++;
            if (i >= n || line[i] != ':') continue;
            i++;
            while (i < n && (line[i] == ' ' || line[i] == '\t')) i++;
            if (i >= n) break;

            if (line[i] == '"')                     // 字符串值
            {
                i++;
                var sb = new StringBuilder();
                while (i < n && line[i] != '"')
                {
                    if (line[i] == '\\' && i + 1 < n)
                    {
                        i++;
                        char c = line[i];
                        if (c == 'n') sb.Append('\n');
                        else if (c == 't') sb.Append('\t');
                        else if (c == 'r') sb.Append('\r');
                        else if (c == 'u' && i + 4 < n)
                        {
                            int code;
                            if (int.TryParse(line.Substring(i + 1, 4),
                                NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                sb.Append((char)code);
                            i += 4;
                        }
                        else sb.Append(c);
                    }
                    else sb.Append(line[i]);
                    i++;
                }
                i++;                                // 跳过闭合引号
                string val = sb.ToString();
                if (key == "path") it.Path = val;
                else if (key == "sha") it.Sha = val;
                else if (key == "url") it.Url = val;
            }
            else                                    // 数字值
            {
                int vs = i;
                while (i < n && line[i] != ',' && line[i] != '}') i++;
                if (key == "size")
                {
                    long num;
                    if (long.TryParse(line.Substring(vs, i - vs).Trim(),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out num))
                        it.Size = num;
                }
            }
        }
        if (string.IsNullOrEmpty(it.Path) || it.Sha == null) return null;
        return it;
    }

    static string Digest(string path)
    {
        using (var sha = SHA256.Create())
        using (var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
    }

    internal static string Resolve(string root, string relative)
    {
        if (!Lobby.SafeRelative(relative)) throw new InvalidDataException("索引里的路径无效。");
        string path = root;
        foreach (var part in relative.Split('/'))
            path = Path.Combine(path, part);
        string full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.GetFullPath(root).TrimEnd('\\') + "\\",
            StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("路径越界：" + relative);
        return full;
    }

    // 先检查，不改任何文件。
    internal static Report Check(string root, List<Item> items, CancellationToken token)
    {
        var r = new Report { Total = items.Count };
        foreach (var it in items)
        {
            token.ThrowIfCancellationRequested();
            string path;
            try { path = Resolve(root, it.Path); }
            catch (Exception ex) { it.Error = ex.Message; r.Wrong++; r.Faults.Add(it); continue; }
            if (!File.Exists(path))
            {
                it.Present = false;
                r.Missing++;
                r.NeedBytes += it.Size;
                r.Faults.Add(it);
                continue;
            }
            string actual;
            try { actual = Digest(path); }
            catch (IOException ex) { it.Error = ex.Message; r.Wrong++; r.Faults.Add(it); continue; }
            catch (UnauthorizedAccessException ex) { it.Error = ex.Message; r.Wrong++; r.Faults.Add(it); continue; }
            if (actual == it.Sha)
            {
                it.Present = true;
                r.Present++;
            }
            else
            {
                it.Wrong = true;
                r.Wrong++;
                r.NeedBytes += it.Size;
                r.Faults.Add(it);
            }
        }
        return r;
    }

    // 把请求强制发到官方 IP，同时保留 Host 头。
    // 这样可以绕开被污染的 hosts/DNS，又不会真的「连错服务器」。
    static HttpWebRequest Request(string url, int address)
    {
        var u = new Uri(url);
        string ip = Addresses[address % Addresses.Length];
        var ipUri = new Uri("http://" + ip + u.PathAndQuery);
        var req = (HttpWebRequest)WebRequest.Create(ipUri);
        req.Host = Host;                        // 关键：Host 头保持官方域名
        req.Proxy = null;                       // 不走系统代理（代理会 502）
        req.AllowAutoRedirect = false;
        req.UserAgent = "Desert31-Resources/1.0";
        req.Timeout = 30000;
        req.ReadWriteTimeout = 120000;
        req.KeepAlive = false;
        req.ServicePoint.Expect100Continue = false;
        return req;
    }

    static bool Allowed(string url)
    {
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
        if (u.Host != Host || !u.IsDefaultPort) return false;
        if (u.UserInfo.Length != 0 || u.Fragment.Length != 0) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        // 只允许 /s21/Windows/ 或 /global_air/ 这两种资源前缀
        return u.AbsolutePath.StartsWith("/s21/", StringComparison.Ordinal) ||
               u.AbsolutePath.StartsWith("/global_air/", StringComparison.Ordinal);
    }

    // 索引里的地址是 https，但 CDN 只开 80 端口，取用前统一降成 http。
    static string FetchUrl(string url)
    {
        if (url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return "http://" + url.Substring(8);
        return url;
    }

    // 下载并补齐。progress(current, total, bytesDone, bytesNeed) 在调用线程外触发。
    internal static Report Download(string root, List<Item> faults, CancellationToken token,
        Action<int, int, long, long> progress)
    {
        var r = new Report { Total = faults.Count };
        long need = 0;
        foreach (var it in faults) need += it.Size;
        long done = 0;
        int finished = 0;
        int next = -1;
        var errors = new List<string>();
        var gate = new object();

        using (var sem = new SemaphoreSlim(Parallel))
        {
            var tasks = new List<Task>();
            for (int w = 0; w < Parallel; w++)
            {
                tasks.Add(Task.Run(async () =>
                {
                    await sem.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        while (true)
                        {
                            int i = Interlocked.Increment(ref next);
                            if (i >= faults.Count) break;
                            token.ThrowIfCancellationRequested();
                            var it = faults[i];
                            try
                            {
                                await Fetch(root, it, i, token).ConfigureAwait(false);
                                Interlocked.Increment(ref r.Fixed);
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                lock (gate) { it.Error = ex.Message; errors.Add(it.Path + "：" + ex.Message); }
                                Interlocked.Increment(ref r.Failed);
                            }
                            int n = Interlocked.Increment(ref finished);
                            long d = Interlocked.Add(ref done, it.Size);
                            if (progress != null) progress(n, faults.Count, d, need);
                        }
                    }
                    finally { sem.Release(); }
                }, token));
            }
            try { Task.WaitAll(tasks.ToArray(), token); }
            catch (AggregateException ex)
            {
                foreach (var inner in ex.InnerExceptions)
                    if (!(inner is OperationCanceledException)) throw inner;
                throw new OperationCanceledException(token);
            }
        }
        r.NeedBytes = need;
        r.GotBytes = done;
        r.Missing = 0;
        r.Wrong = 0;
        r.Faults.AddRange(faults);
        return r;
    }

    // 无界面自检：只核对资源索引和组件，不联网、不改文件。
    // 发布版没有 --check 的内部测试，用它单独证明内嵌索引在真程序里能读出来。
    // 返回 0 完整，1 有缺项（打印明细），2 索引读不出，3 组件不可用。
    // root 为 null 时走自动发现（和界面上的逻辑一致）。
    internal static int Diagnose(string root)
    {
        // 输出走控制台代码页。Start-Process 把 stdout 重定向到文件时，
        // 文件里是 GBK/OEM 字节，读取要按 Console.OutputEncoding 解码。
        List<Item> items;
        try { items = LoadBest(); }
        catch (Exception ex)
        {
            Console.WriteLine("索引读取失败：" + ex.Message);
            return 2;
        }
        Console.WriteLine("索引条目: " + items.Count);
        int withUrl = 0;
        foreach (var it in items) if (!string.IsNullOrEmpty(it.Url)) withUrl++;
        Console.WriteLine("带官方地址: " + withUrl);

        var rep = Inspect(root, items);
        if (rep == null) return 3;
        return Describe(rep);
    }

    // 无界面补齐：只补缺失和损坏的，逐项校验 SHA-256，已有文件不动。
    // 返回 0 补完并复查通过，1 仍有失败或无法补齐，2 索引读不出，3 组件不可用。
    internal static int Repair(string root)
    {
        List<Item> items;
        try { items = LoadBest(); }
        catch (Exception ex)
        {
            Console.WriteLine("索引读取失败：" + ex.Message);
            return 2;
        }
        Console.WriteLine("索引条目: " + items.Count);

        var rep = Inspect(root, items);
        if (rep == null) return 3;
        if (rep.Complete)
        {
            Console.WriteLine("资源完整，无需补齐");
            return 0;
        }
        Console.WriteLine("需要补齐 " + (rep.Missing + rep.Wrong) + " 项，约 " +
                          ((rep.NeedBytes + 1048575) / 1048576) + " MB");

        var fixedRep = Download(rootOfLast, rep.Faults, CancellationToken.None,
            (n, all, got, need) =>
            {
                if (n % 25 == 0 || n == all)
                    Console.WriteLine("  " + n + " / " + all + "   " +
                                      (got / 1048576) + " MB");
            });

        Console.WriteLine("补齐: 成功 " + fixedRep.Fixed + "  失败 " + fixedRep.Failed);
        foreach (var f in fixedRep.Faults)
        {
            if (f.Error == null) continue;
            Console.WriteLine("  " + f.Path + "  " + f.Error);
        }

        // 复查：重新读一遍，确认落到盘上的字节真对。
        var again = Inspect(root, items);
        if (again == null) return 3;
        if (again.Complete)
        {
            Console.WriteLine("复查通过：" + again.Present + " / " + again.Total);
            return 0;
        }
        Console.WriteLine("复查仍有 " + (again.Missing + again.Wrong) + " 项未通过");
        return 1;
    }

    static string rootOfLast;

    static Report Inspect(string root, List<Item> items)
    {
        var room = Lobby.Find(root, null, CancellationToken.None, false);
        if (room.Root == null)
        {
            Console.WriteLine("找不到房间组件：" +
                              (room.Error ?? "所选目录里没有「清单.sha256」。"));
            return null;
        }
        Console.WriteLine("组件目录: " + room.Root);
        rootOfLast = room.Root;
        return Check(room.Root, items, CancellationToken.None);
    }

    static int Describe(Report rep)
    {
        Console.WriteLine("通过 " + rep.Present + "  缺失 " + rep.Missing +
                          "  损坏 " + rep.Wrong + "  合计 " + rep.Total);
        if (rep.Complete)
        {
            Console.WriteLine("资源完整");
            return 0;
        }
        Console.WriteLine("需要补齐 " + (rep.Missing + rep.Wrong) + " 项，约 " +
                          ((rep.NeedBytes + 1048575) / 1048576) + " MB");
        int shown = 0;
        foreach (var f in rep.Faults)
        {
            if (shown++ >= 20) { Console.WriteLine("  …"); break; }
            Console.WriteLine("  " + (string.IsNullOrEmpty(f.Url) ? "无地址  " : "可下载  ") + f.Path);
        }
        return 1;
    }

    // 同步下载 + 异步让出：HttpWebRequest 在 .NET 4.0 下最稳，
    // 而且能自己控制 Host 头，HttpClient 反而做不到「连 IP、报官方域名」。
    static async Task Fetch(string root, Item it, int index, CancellationToken token)
    {
        if (string.IsNullOrEmpty(it.Url))
            throw new InvalidDataException("清单里这一项没有官方下载地址，请用完整包补齐。");
        if (!Allowed(it.Url))
            throw new InvalidDataException("下载地址不在官方域名内，已拒绝。");
        string target = FetchUrl(it.Url);
        string path = Resolve(root, it.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string part = path + ".desert31.part";

        Exception last = null;
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            bool retry = false;
            try
            {
                // 每轮换一个 IP，单节点抽风不会拖死整个下载
                var req = Request(target, index + attempt - 1);
                using (var resp = (HttpWebResponse)await Task.Factory.FromAsync<WebResponse>(
                    req.BeginGetResponse, req.EndGetResponse, null).ConfigureAwait(false))
                {
                    if (resp.StatusCode != HttpStatusCode.OK)
                        throw new InvalidDataException("HTTP " + (int)resp.StatusCode);
                    if (resp.ContentLength > 0 && it.Size > 0 && resp.ContentLength != it.Size)
                        throw new InvalidDataException("大小与清单不符：" +
                            resp.ContentLength + " / " + it.Size);
                    using (var input = resp.GetResponseStream())
                    using (var output = new FileStream(part, FileMode.Create,
                        FileAccess.Write, FileShare.None, 81920, false))
                    {
                        var buf = new byte[81920];
                        while (true)
                        {
                            token.ThrowIfCancellationRequested();
                            int n = input.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            output.Write(buf, 0, n);
                        }
                    }
                }
                if (Digest(part) != it.Sha)
                    throw new InvalidDataException("SHA-256 与清单不符");
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
                it.Present = true;
                it.Wrong = false;
                it.Error = null;
                return;
            }
            catch (OperationCanceledException) { TryDelete(part); throw; }
            catch (Exception ex)
            {
                // .NET 4.0 的 csc 不允许在 catch 体内 await，用标志位在循环外延时。
                last = ex;
                TryDelete(part);
                retry = attempt < Attempts;
            }
            if (retry)
                await Task.Delay(600 * attempt, token).ConfigureAwait(false);
        }
        throw new InvalidDataException("重试 " + Attempts + " 次仍失败：" +
            (last == null ? "未知" : last.GetType().Name + ": " + last.Message +
             (last.InnerException != null ? " / " + last.InnerException.Message : "")), last);
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
