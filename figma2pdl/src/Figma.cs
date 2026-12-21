using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Figma2Pdl
{
    public sealed class FigmaLink
    {
        public string FileKey, NodeId, Name;
        /// <summary>Accepts figma.com/file|design|proto|board/KEY[/branch/BRANCHKEY]/Name?node-id=1-2 or a bare file key.</summary>
        public static FigmaLink Parse(string url, string nodeOverride)
        {
            var link = new FigmaLink();
            string u = (url ?? "").Trim();
            Match m = Regex.Match(u, @"figma\.com/(?:file|design|proto|board|make)/([A-Za-z0-9]+)(?:/branch/([A-Za-z0-9]+))?(?:/([^?#]*))?", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                link.FileKey = m.Groups[2].Success && m.Groups[2].Value.Length > 0 ? m.Groups[2].Value : m.Groups[1].Value;
                link.Name = Uri.UnescapeDataString(m.Groups[3].Value ?? "");
                Match n = Regex.Match(u, @"[?&]node-id=([^&#]+)", RegexOptions.IgnoreCase);
                if (n.Success) link.NodeId = NormalizeId(Uri.UnescapeDataString(n.Groups[1].Value));
            }
            else if (Regex.IsMatch(u, "^[A-Za-z0-9]{10,64}$")) link.FileKey = u;
            else throw new ArgumentException("Not a Figma file/design link: " + url);
            if (!string.IsNullOrEmpty(nodeOverride)) link.NodeId = NormalizeId(nodeOverride);
            return link;
        }
        public static string NormalizeId(string id)
        {
            id = (id ?? "").Trim();
            if (Regex.IsMatch(id, @"^\d+-\d+$")) id = id.Replace('-', ':');
            return id;
        }
    }

    /// <summary>Minimal Figma REST client (read-only). Responses are cached on disk per job.</summary>
    public sealed class FigmaClient
    {
        const string Api = "https://api.figma.com";
        readonly string token, cacheDir; readonly bool offline;
        public int Requests;

        public FigmaClient(string token, string cacheDir, bool offline)
        {
            this.token = token; this.cacheDir = cacheDir; this.offline = offline;
            if (!offline && string.IsNullOrEmpty(token)) throw new ArgumentException("A Figma access token is required (personal access token, X-Figma-Token).");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 8);
            Directory.CreateDirectory(cacheDir);
        }

        public Dictionary<string, object> GetJson(string pathAndQuery)
        {
            string cache = Path.Combine(cacheDir, "api_" + Hash(pathAndQuery) + ".json");
            if (offline)
            {
                if (File.Exists(cache)) return J.Obj(J.ParseFile(cache));
                throw new FileNotFoundException("Offline mode: no cached response for " + pathAndQuery);
            }
            string text = Encoding.UTF8.GetString(Request(Api + pathAndQuery, true));
            var obj = J.Obj(J.Parse(text));
            if (obj == null) throw new InvalidDataException("Unexpected Figma response for " + pathAndQuery);
            object err;
            if (obj.TryGetValue("err", out err) && err != null) throw new InvalidOperationException("Figma API error: " + err);
            File.WriteAllText(cache, text, new UTF8Encoding(false));
            File.AppendAllText(Path.Combine(cacheDir, "api_index.txt"), Hash(pathAndQuery) + "  " + pathAndQuery + Environment.NewLine);
            return obj;
        }

        public Dictionary<string, object> GetNodes(string fileKey, IList<string> ids)
        {
            return GetJson("/v1/files/" + fileKey + "/nodes?ids=" + Uri.EscapeDataString(string.Join(",", ids)) + "&geometry=paths");
        }

        public Dictionary<string, object> GetFileOutline(string fileKey)
        {
            return GetJson("/v1/files/" + fileKey + "?depth=2");
        }

        /// <summary>Renders nodes to PNG/SVG via /v1/images. Returns id -> local file (null when Figma returned no image).</summary>
        public Dictionary<string, string> Render(string fileKey, IList<string> ids, string format, double scale, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var result = new Dictionary<string, string>();
            var pending = new List<string>();
            foreach (string id in ids)
            {
                string file = Path.Combine(outDir, SafeId(id) + "." + format);
                if (File.Exists(file) && new FileInfo(file).Length > 0) result[id] = file; else pending.Add(id);
            }
            for (int i = 0; i < pending.Count; )
            {
                // as many ids per request as the URL allows (Figma image renders are a rate-limited endpoint)
                var batch = new List<string>(); int len = 0;
                while (i < pending.Count && (batch.Count == 0 || len + Uri.EscapeDataString(pending[i]).Length + 3 < 6000)) { len += Uri.EscapeDataString(pending[i]).Length + 3; batch.Add(pending[i++]); }
                string q = "/v1/images/" + fileKey + "?ids=" + Uri.EscapeDataString(string.Join(",", batch)) + "&format=" + format + "&scale=" + scale.ToString(CultureInfo.InvariantCulture);
                if (format == "svg") q += "&svg_outline_text=true&svg_include_id=false&svg_simplify_stroke=true";
                var resp = GetJson(q);
                var images = J.Obj(resp, "images");
                foreach (string id in batch)
                {
                    object url = null;
                    if (images != null) images.TryGetValue(id, out url);
                    if (url == null) { result[id] = null; continue; }
                    string file = Path.Combine(outDir, SafeId(id) + "." + format);
                    File.WriteAllBytes(file, Request(Convert.ToString(url, CultureInfo.InvariantCulture), false));
                    result[id] = file;
                }
            }
            return result;
        }

        /// <summary>imageRef -> URL for original image fills.</summary>
        public Dictionary<string, string> ImageFills(string fileKey)
        {
            var map = new Dictionary<string, string>();
            var resp = GetJson("/v1/files/" + fileKey + "/images");
            var images = J.Obj(J.Obj(resp, "meta"), "images");
            if (images != null) foreach (var kv in images) if (kv.Value != null) map[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
            return map;
        }

        public string DownloadImageFill(string fileKey, string imageRef, string outDir)
        {
            Directory.CreateDirectory(outDir);
            string file = Path.Combine(outDir, "fill_" + SafeId(imageRef) + ".img");
            if (File.Exists(file) && new FileInfo(file).Length > 0) return file;
            if (offline) return null;
            string url;
            if (!ImageFills(fileKey).TryGetValue(imageRef, out url)) return null;
            File.WriteAllBytes(file, Request(url, false));
            return file;
        }

        byte[] Request(string url, bool api)
        {
            for (int attempt = 1; ; attempt++)
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET"; req.Timeout = 120000; req.ReadWriteTimeout = 120000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.UserAgent = "Figma2Pdl/1.0 (WinCC V8.1 converter)";
                if (api) req.Headers["X-Figma-Token"] = token;
                try
                {
                    Requests++;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var s = resp.GetResponseStream())
                    using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
                }
                catch (WebException ex)
                {
                    var r = ex.Response as HttpWebResponse;
                    int code = r != null ? (int)r.StatusCode : 0;
                    string body = "";
                    if (r != null) try { using (var sr = new StreamReader(r.GetResponseStream())) body = sr.ReadToEnd(); } catch (Exception) { }
                    int retryAfter = -1;
                    if (r != null && r.Headers["Retry-After"] != null) int.TryParse(r.Headers["Retry-After"], out retryAfter);
                    if (code == 429 && retryAfter > 120)
                        throw new InvalidOperationException("Figma rate limit reached; retry after " + retryAfter + " s" + (r.Headers["X-Figma-Rate-Limit-Type"] != null ? " (limit type " + r.Headers["X-Figma-Rate-Limit-Type"] + ", plan tier " + r.Headers["X-Figma-Plan-Tier"] + ")" : "") + ". Cached data can be reused with -Offline.", ex);
                    bool retry = code == 429 || code >= 500 || code == 0;
                    if (!retry || attempt >= 5)
                    {
                        string hint = code == 403 ? " (token invalid/expired or no access to this file; the token needs file_content:read scope)" : code == 404 ? " (file key or node id not found)" : code == 429 ? " (rate limited)" : "";
                        throw new InvalidOperationException("HTTP " + code + hint + " for " + (api ? url : "image download") + " " + Trim(body), ex);
                    }
                    int wait = 2000 * attempt;
                    if (retryAfter > 0) wait = Math.Min(120, retryAfter) * 1000;
                    Log.Warn("Figma request failed (" + code + "), retry " + attempt + " in " + wait / 1000 + " s");
                    System.Threading.Thread.Sleep(wait);
                }
            }
        }

        static string Trim(string s) { s = s ?? ""; return s.Length > 300 ? s.Substring(0, 300) : s; }
        public static string SafeId(string id) { return Regex.Replace(id ?? "", "[^A-Za-z0-9_-]", "_"); }
        static string Hash(string s)
        {
            using (var sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(); for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2")); return sb.ToString();
            }
        }
    }
}