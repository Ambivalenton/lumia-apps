using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Lotse.Core
{
    public enum PageMode
    {
        /// <summary>Scripts are translated and run.</summary>
        Modern,
        /// <summary>No scripts of the site at all: fast, for reading.</summary>
        Fast
    }

    /// <summary>One loaded document (or frame) and everything needed to answer its requests.</summary>
    public class Page
    {
        readonly Engine engine;
        internal readonly string Id;
        public readonly PageMode Mode;
        public string Url { get; internal set; }
        public string Title { get; internal set; }
        public string Icon { get; private set; }
        public string Html { get; internal set; }
        /// <summary>Path below the root of the transport.</summary>
        public string LocalPath { get { return "/" + Id + "/d/index.html"; } }
        int blocked;
        public int Blocked { get { return blocked + frames.Sum(f => f.Blocked); } }
        internal readonly List<Page> frames = new List<Page>();
        internal string TopUrl;
        internal readonly Bridge Bridge;

        readonly CssRewriter css;
        readonly List<Task<CssRewriter.Sheet>> sheetTasks = new List<Task<CssRewriter.Sheet>>();
        readonly Dictionary<string, Task<CssRewriter.Sheet>> sheetsByUrl = new Dictionary<string, Task<CssRewriter.Sheet>>();
        readonly List<Task<CssRewriter.Sheet>> inlineSheets = new List<Task<CssRewriter.Sheet>>();
        readonly List<string> inlineScripts = new List<string>();
        readonly Dictionary<string, string> longUrls = new Dictionary<string, string>();
        string baseUrl;

        internal Page(Engine engine, string id, PageMode mode)
        {
            this.engine = engine;
            Id = id;
            Mode = mode;
            css = new CssRewriter(engine.ViewportWidth, engine.ViewportHeight);
            Bridge = new Bridge(engine, this);
        }

        // ---- addresses ----

        /// <summary>Local address for a resource. kind: s script, m module, c style, i image, f frame, r anything.</summary>
        internal string Map(string kind, string url)
        {
            string name;
            if (url.Length < 900) name = Urls.Encode(url);
            else
                lock (longUrls)
                {
                    name = "~" + longUrls.Count;
                    longUrls[name] = url;
                }
            string extension = kind == "s" || kind == "m" ? "js" : kind == "c" ? "css" : kind == "f" ? "html" : kind == "i" ? ImageExtension(url) : kind == "w" ? "woff" : "txt";
            return "/" + Id + "/" + kind + "/" + name + "/x." + extension;
        }

        static string ImageExtension(string url)
        {
            string path = url.Split('?', '#')[0].ToLowerInvariant();
            foreach (var e in new[] { "svg", "png", "gif", "ico" }) if (path.EndsWith("." + e)) return e;
            return "jpg";
        }

        internal string Unmap(string name)
        {
            if (name.StartsWith("~")) lock (longUrls) { string url; return longUrls.TryGetValue(name, out url) ? url : null; }
            return Urls.Decode(name);
        }

        string Absolute(string link) { return Urls.Resolve(baseUrl, link); }

        internal bool Blocks(string url, ResourceKind kind)
        {
            if (!engine.BlockAds || engine.IsAllowed(TopUrl) || !engine.Ads.Blocks(url, TopUrl, kind)) return false;
            Interlocked.Increment(ref blocked);
            return true;
        }

        // ---- the document ----

        static readonly Regex NeedsCss = new Regex("var\\(|url\\(|gap|grid|clamp|min\\(|max\\(|inset|inline|block-|#[0-9a-f]{8}\\b|#[0-9a-f]{4}\\b|okl|color-mix|rgb\\([^,]*\\)|[dsl]v[hw]", RegexOptions.IgnoreCase);
        static readonly Regex Modern = new Regex("=>|`|\\b(let|const|class|async|await|yield|import|export)\\b|\\.\\.\\.|\\?\\.|\\?\\?|\\*\\*|\\)\\s*\\{|\\{\\s*[\\w$]+\\s*[,}]");
        static readonly Regex Refresh = new Regex("^\\s*(\\d+)[^=]*url\\s*=\\s*['\"]?([^'\"]+)", RegexOptions.IgnoreCase);

        internal void Build(string source)
        {
            baseUrl = Url;
            var names = new HashSet<string>();
            bool legacy = FindResources(source);
            var html = new StringBuilder(source.Length + 4096);
            html.Append("<!DOCTYPE html>\n");
            var reader = new Html(source);
            bool headDone = false, viewport = false;
            int noscript = 0, picture = 0;
            string pictureSource = null;
            int sheet = 0;

            while (true)
            {
                bool more = reader.Next();
                if (reader.TextEnd > reader.TextStart)
                {
                    // The doctype is written above; anything else before the first tag is only white space or comments.
                    if (html.Length > 20) html.Append(source, reader.TextStart, reader.TextEnd - reader.TextStart);
                }
                if (!more) break;
                var tag = reader.Tag;
                string name = tag.Name;

                if (name == "noscript")
                {
                    // In fast mode the content for browsers without scripts is what we want.
                    if (Mode == PageMode.Modern) { html.Append(tag.Closing ? "</noscript>" : "<noscript>"); noscript += tag.Closing ? -1 : 1; }
                    continue;
                }
                if (tag.Closing)
                {
                    if (name == "picture") { picture = 0; pictureSource = null; }
                    if (name == "template" && Mode == PageMode.Fast) { html.Append("</div>"); continue; }
                    html.Append("</").Append(name).Append('>');
                    continue;
                }
                if (!headDone && name != "html")
                {
                    if (name == "head") { tag.Write(html); Head(html); headDone = true; continue; }
                    Head(html);
                    headDone = true;
                }

                string id = tag["id"], classes = tag["class"];
                if (!string.IsNullOrEmpty(id)) names.Add("#" + id);
                if (!string.IsNullOrEmpty(classes)) foreach (var c in classes.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)) names.Add("." + c);

                switch (name)
                {
                    case "base": continue;
                    case "meta":
                        string equiv = (tag["http-equiv"] ?? "").ToLowerInvariant();
                        if (tag["charset"] != null || equiv == "content-type" || equiv.StartsWith("content-security") || equiv == "x-ua-compatible") continue;
                        if (equiv == "refresh")
                        {
                            var m = Refresh.Match(tag["content"] ?? "");
                            string to = m.Success ? Absolute(m.Groups[2].Value) : null;
                            if (to == null || (noscript > 0)) continue;
                            tag["content"] = m.Groups[1].Value + ";url=" + to;
                        }
                        if ((tag["name"] ?? "").ToLowerInvariant() == "viewport") viewport = true;
                        break;
                    case "title":
                        string title = reader.RawContent();
                        if (Title == null) Title = Lotse.Core.Html.Unescape(title).Trim();
                        html.Append("<title>").Append(title).Append("</title>");
                        continue;
                    case "link": Link(tag, html); continue;
                    case "style":
                        reader.RawContent();
                        if ((tag["media"] ?? "").Trim() == "print") continue;
                        html.Append("<link rel=\"stylesheet\"");
                        if (id != null) html.Append(" id=\"").Append(Lotse.Core.Html.Escape(id)).Append('"');
                        html.Append(" href=\"/").Append(Id).Append("/n/").Append(sheet++).Append("/x.css\">");
                        continue;
                    case "script": Script(tag, reader.RawContent(), html, legacy); continue;
                    case "template":
                        if (Mode == PageMode.Fast) { html.Append("<div hidden style=\"display:none\">"); continue; }
                        break;
                    case "a": case "area":
                        string href = tag["href"];
                        if (href != null && !href.StartsWith("#") && !href.TrimStart().StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)) tag["href"] = Absolute(href) ?? href;
                        tag["target"] = null;
                        tag["ping"] = null;
                        break;
                    case "form":
                        tag["action"] = Absolute(tag["action"] ?? "") ?? Url;
                        tag["target"] = null;
                        break;
                    case "button": case "input":
                        if (tag["formaction"] != null) tag["formaction"] = Absolute(tag["formaction"]);
                        if (name == "input" && (tag["type"] ?? "").ToLowerInvariant() == "image" && tag["src"] != null) tag["src"] = Map("i", Absolute(tag["src"]) ?? "");
                        break;
                    case "picture": picture = 1; break;
                    case "source":
                        if (picture == 1)
                        {
                            string type = (tag["type"] ?? "").ToLowerInvariant();
                            if (pictureSource == null && !type.Contains("webp") && !type.Contains("avif") && !type.Contains("jxl") && Applies(tag["media"])) pictureSource = tag["srcset"] ?? tag["data-srcset"];
                            continue;
                        }
                        if (tag["src"] != null) tag["src"] = Absolute(tag["src"]);
                        break;
                    case "img": Image(tag, pictureSource); break;
                    case "video": case "audio":
                        if (!string.IsNullOrEmpty(tag["src"])) tag["src"] = Absolute(tag["src"]);
                        if (!string.IsNullOrEmpty(tag["poster"])) tag["poster"] = Map("i", Absolute(tag["poster"]) ?? "");
                        if (tag["controls"] == null && tag["autoplay"] == null) tag["controls"] = "";
                        break;
                    case "iframe": case "frame": Frame(tag, html); if (tag.Name == "") continue; break;
                    case "embed": case "object": case "applet": tag["src"] = null; tag["data"] = null; break;
                    case "use": case "image":
                        string reference = tag["href"] ?? tag["xlink:href"];
                        if (reference != null)
                        {
                            tag["href"] = null;
                            tag["xlink:href"] = reference.StartsWith("#") || reference.StartsWith("data:") ? reference : name == "image" ? Map("i", Absolute(reference) ?? "") : reference;
                        }
                        break;
                    case "body":
                        if (tag["background"] != null) tag["background"] = Map("i", Absolute(tag["background"]) ?? "");
                        break;
                }
                string style = tag["style"];
                if (!string.IsNullOrEmpty(style) && NeedsCss.IsMatch(style))
                {
                    if (style.Contains("var(")) WaitForSheets(6000);
                    tag["style"] = css.Inline(style, Url, MapStyleUrl);
                }
                if (tag["srcdoc"] != null) tag["srcdoc"] = null;
                tag.Write(html);
                if (Lotse.Core.Html.IsRaw(name))
                {
                    html.Append(reader.RawContent()).Append("</").Append(name).Append('>');
                }
            }

            if (engine.BlockAds && !engine.IsAllowed(TopUrl))
            {
                string hiding = engine.Ads.HidingCss(TopUrl, names);
                if (hiding != "") Insert(html, "<style>\n" + hiding + "</style>");
            }
            if (!viewport) Insert(html, "<meta name=\"viewport\" content=\"width=device-width\">");
            if (Title == null) Title = Urls.Host(Url);
            Html = html.ToString();
        }

        const string Marker = "<!--lotse-->";

        static void Insert(StringBuilder html, string text)
        {
            string start = html.ToString(0, Math.Min(html.Length, 8192));
            int at = start.IndexOf(Marker, StringComparison.Ordinal);
            if (at >= 0) html.Insert(at, text); else html.Append(text);
        }

        void Head(StringBuilder html)
        {
            html.Append("<meta charset=\"utf-8\"><meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\">");
            html.Append("<script>window.__lo={page:\"").Append(Id).Append("\",url:").Append(Json.Text(Url)).Append(",base:").Append(Json.Text(baseUrl))
                .Append(",cookie:").Append(Json.Text(engine.Http.Cookies.ForScript(Url))).Append(",storage:").Append(Mode == PageMode.Modern ? Json.Text(engine.ReadStorage(Url)) : "\"{}\"").Append(",modern:").Append(Mode == PageMode.Modern ? "1" : "0")
                .Append(",frame:").Append(TopUrl == Url ? "0" : "1").Append(",ua:").Append(Json.Text(engine.Http.UserAgent)).Append("}</script>");
            foreach (var file in Mode == PageMode.Modern ? new[] { "polyfills.js", "shim.js" } : new[] { "shim.js" })
                html.Append("<script src=\"/a/").Append(engine.AssetVersion).Append('/').Append(file).Append("\"></script>");
            html.Append("<link rel=\"stylesheet\" href=\"/a/").Append(engine.AssetVersion).Append("/page.css\">").Append(Marker);
        }

        /// <summary>
        /// Looks through the page once before writing it: starts loading the style sheets, because their variables
        /// depend on each other, and finds out whether the site offers scripts for old browsers.
        /// </summary>
        bool FindResources(string source)
        {
            var reader = new Html(source);
            bool legacy = false;
            var styles = new List<string>();
            var order = new List<Func<Task<CssRewriter.Sheet>>>();
            while (reader.Next())
            {
                var tag = reader.Tag;
                if (tag.Closing) continue;
                if (tag.Name == "base" && tag["href"] != null) baseUrl = Urls.Resolve(Url, tag["href"]) ?? Url;
                else if (tag.Name == "link" && IsSheet(tag)) { string url = Absolute(tag["href"]); if (url != null) order.Add(() => LoadSheet(url)); }
                else if (tag.Name == "style")
                {
                    string text = reader.RawContent();
                    if ((tag["media"] ?? "").Trim() == "print") continue;
                    order.Add(() =>
                    {
                        var task = Background.Run(() => ReadSheet(text, Url, 0));
                        lock (inlineSheets) inlineSheets.Add(task);
                        return task;
                    });
                }
                else if (tag.Name == "script")
                {
                    if (tag["nomodule"] != null && (tag["src"] ?? "") != "" && !(tag["src"].Contains("polyfill"))) legacy = true;
                    reader.RawContent();
                }
                else if (Lotse.Core.Html.IsRaw(tag.Name)) reader.RawContent();
            }
            foreach (var start in order) { var task = start(); lock (sheetTasks) sheetTasks.Add(task); }
            return legacy;
        }

        bool Applies(string media)
        {
            if (string.IsNullOrEmpty(media)) return true;
            var m = Regex.Match(media, "(min|max)-width:\\s*([\\d.]+)(px|em|rem)");
            double px;
            if (!m.Success || !double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out px)) return !media.Contains("dark") && !media.Contains("landscape");
            if (m.Groups[3].Value != "px") px *= 16;
            return m.Groups[1].Value == "min" ? engine.ViewportWidth >= px : engine.ViewportWidth <= px;
        }

        static bool IsSheet(Tag tag)
        {
            string rel = (tag["rel"] ?? "").ToLowerInvariant();
            if (string.IsNullOrEmpty(tag["href"])) return false;
            // Many pages load styles as "preload" and switch them on by script.
            bool preload = rel == "preload" && (tag["as"] ?? "") == "style" && tag["onload"] != null;
            if (!preload && (!rel.Contains("stylesheet") || rel.Contains("alternate"))) return false;
            return (tag["media"] ?? "").Trim() != "print" || tag["onload"] != null;
        }

        void Link(Tag tag, StringBuilder html)
        {
            string rel = (tag["rel"] ?? "").ToLowerInvariant();
            if (IsSheet(tag))
            {
                string url = Absolute(tag["href"]);
                if (url == null) return;
                tag["rel"] = "stylesheet";
                tag["as"] = tag["onload"] = tag["integrity"] = tag["crossorigin"] = null;
                if (tag["media"] == "print" || (tag["media"] != null && NewMedia(tag["media"]))) tag["media"] = null;
                tag["href"] = Map("c", url);
                tag.Write(html);
            }
            else if (rel.Contains("icon"))
            {
                string url = Absolute(tag["href"]);
                if (url != null && !url.Contains(".svg") && (Icon == null || rel.Contains("apple"))) Icon = url;
            }
            else if (rel == "canonical" || rel == "alternate" || rel == "next" || rel == "prev") { tag["href"] = Absolute(tag["href"]); tag.Write(html); }
        }

        static bool NewMedia(string media) { return media.Contains("prefers") || media.Contains("<") || media.Contains(">"); }

        void Script(Tag tag, string content, StringBuilder html, bool legacy)
        {
            string type = (tag["type"] ?? "").Trim().ToLowerInvariant(), src = tag["src"];
            bool code = type == "" || type == "module" || type.Contains("javascript") || type.Contains("ecmascript");
            if (!code)
            {
                if (type == "application/ld+json" || Mode == PageMode.Fast || type == "speculationrules") return;
                tag.Write(html);
                html.Append(content).Append("</script>");
                return;
            }
            if (Mode == PageMode.Fast) return;
            bool module = type == "module";
            if (module ? legacy : tag["nomodule"] != null && !legacy) return;
            tag["integrity"] = tag["crossorigin"] = tag["nonce"] = tag["nomodule"] = null;
            string url = src == null ? null : Absolute(src);
            if (src != null)
            {
                if (url == null) return;
                if (url.StartsWith("data:")) { tag.Write(html); html.Append("</script>"); return; }
                if (Blocks(url, ResourceKind.Script)) return;
            }
            if (module)
            {
                if (url == null) { url = Url + "#inline" + inlineScripts.Count; lock (inlineScripts) inlineScripts.Add(content); }
                html.Append("<script>__lo.module(").Append(Json.Text(url)).Append(")</script>");
                return;
            }
            if (url != null)
            {
                tag["src"] = Map("s", url);
                tag["data-lo-src"] = url;
                tag.Write(html);
                html.Append("</script>");
                return;
            }
            tag["async"] = tag["defer"] = null;
            if (content.Length < 3000 && !Modern.IsMatch(content))
            {
                tag.Write(html);
                html.Append(ScriptFix.Globals(content)).Append("</script>");
                return;
            }
            int number;
            lock (inlineScripts) { number = inlineScripts.Count; inlineScripts.Add(content); }
            tag["src"] = "/" + Id + "/j/" + number + "/x.js";
            tag.Write(html);
            html.Append("</script>");
        }

        void Image(Tag tag, string pictureSource)
        {
            string src = tag["src"];
            bool placeholder = string.IsNullOrEmpty(src) || src.StartsWith("data:");
            string lazy = tag["data-src"] ?? tag["data-lazy-src"] ?? tag["data-original"];
            string set = pictureSource ?? tag["srcset"];
            if (Mode == PageMode.Fast && placeholder) { if (lazy != null) src = lazy; else set = set ?? tag["data-srcset"]; }
            string best = set == null ? null : BestCandidate(set);
            if (best != null) src = best;
            tag["srcset"] = tag["sizes"] = tag["crossorigin"] = null;
            if (string.IsNullOrEmpty(src) || src.StartsWith("data:")) { if (best == null) return; }
            string url = Absolute(src);
            if (url == null || !Urls.IsWeb(url)) return;
            if (Blocks(url, ResourceKind.Image)) { tag["src"] = Engine.EmptyImage; tag["style"] = "display:none"; return; }
            string mapped = Map("i", url);
            if ((tag["loading"] ?? "") == "lazy" || Mode == PageMode.Fast)
            {
                tag["data-lo-lazy"] = mapped;
                tag["src"] = Engine.EmptyImage;
            }
            else tag["src"] = mapped;
        }

        /// <summary>Picks the smallest image from a srcset that is still sharp on this screen.</summary>
        internal string BestCandidate(string set)
        {
            string best = null;
            double bestWidth = 0, want = engine.ViewportWidth * 1.6;
            foreach (Match m in Regex.Matches(set, "\\s*([^\\s,][^\\s]*[^\\s,]|[^\\s,])(?:\\s+([\\d.]+)([wx]))?\\s*(?:,|$)"))
            {
                double size = 1;
                if (m.Groups[2].Success) double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out size);
                double width = m.Groups[3].Value == "w" ? size : size * engine.ViewportWidth;
                bool better = best == null || (bestWidth < want ? width > bestWidth : width >= want && width < bestWidth);
                if (better) { best = m.Groups[1].Value; bestWidth = width; }
            }
            return best;
        }

        void Frame(Tag tag, StringBuilder html)
        {
            string src = tag["src"];
            tag["srcset"] = tag["sandbox"] = tag["allow"] = null;
            if (string.IsNullOrEmpty(src) || src.StartsWith("about:") || src.StartsWith("javascript:")) return;
            string url = Absolute(src);
            if (url == null || Blocks(url, ResourceKind.Frame)) { tag["src"] = "about:blank"; tag["style"] = "display:none"; return; }
            var video = Regex.Match(url, "youtube(?:-nocookie)?\\.com/embed/([\\w-]{6,})");
            if (video.Success)
            {
                html.Append("<a class=\"lo-video\" href=\"https://www.youtube.com/watch?v=").Append(video.Groups[1].Value).Append("\"><img src=\"")
                    .Append(Map("i", "https://i.ytimg.com/vi/" + video.Groups[1].Value + "/hqdefault.jpg")).Append("\" alt=\"\"><b>\u25B6 YouTube</b></a><iframe hidden style=\"display:none\">");
                tag.Name = "";
                return;
            }
            tag["src"] = Map("f", url);
            // All pages come from one local address. The sandbox keeps frames of other sites away from this page.
            if (Urls.Origin(url) != Urls.Origin(Url)) tag["sandbox"] = "allow-scripts allow-forms allow-popups";
        }

        // ---- styles ----

        Task<CssRewriter.Sheet> LoadSheet(string url)
        {
            lock (sheetsByUrl)
            {
                Task<CssRewriter.Sheet> task;
                if (!sheetsByUrl.TryGetValue(url, out task)) sheetsByUrl[url] = task = Background.Run(() => FetchSheet(url, 0));
                return task;
            }
        }

        CssRewriter.Sheet FetchSheet(string url, int depth)
        {
            try
            {
                if (Blocks(url, ResourceKind.Style)) return ReadSheet("", url, depth);
                var response = engine.Fetch(this, url, "text/css,*/*;q=0.1");
                return ReadSheet(response.Ok ? response.Text() : "", response.Url, depth);
            }
            catch (Exception e)
            {
                engine.Platform.Log("Stil " + url + ": " + e.Message);
                return ReadSheet("", url, depth);
            }
        }

        readonly Dictionary<CssRewriter.Sheet, List<CssRewriter.Sheet>> imports = new Dictionary<CssRewriter.Sheet, List<CssRewriter.Sheet>>();

        CssRewriter.Sheet ReadSheet(string text, string url, int depth)
        {
            CssRewriter.Sheet sheet;
            lock (css)
                try { sheet = css.Read(text, url); }
                catch (Exception e) { engine.Platform.Log("CSS " + url + ": " + e.Message); sheet = css.Read("", url); }
            if (sheet.Imports.Count > 0 && depth < 4)
            {
                var list = sheet.Imports.Select(i => Urls.Resolve(url, i)).Where(u => u != null).Take(20).Select(u => Background.Run(() => FetchSheet(u, depth + 1))).ToList();
                var done = list.Select(t => t.Result).ToList();
                lock (imports) imports[sheet] = done;
            }
            return sheet;
        }

        void WaitForSheets(int milliseconds)
        {
            Task[] all;
            lock (sheetTasks) all = sheetTasks.ToArray();
            try { Task.WaitAll(all, milliseconds); } catch (Exception) { }
        }

        string MapStyleUrl(string url, string property)
        {
            if (Blocks(url, ResourceKind.Image)) return Engine.EmptyImage;
            return Map(property == "font-face" ? "w" : "i", url);
        }

        string WriteSheet(CssRewriter.Sheet sheet)
        {
            WaitForSheets(12000);
            var text = new StringBuilder();
            List<CssRewriter.Sheet> imported;
            lock (imports) imports.TryGetValue(sheet, out imported);
            if (imported != null) foreach (var i in imported) text.Append(WriteSheet(i));
            lock (css) text.Append(css.Write(sheet, MapStyleUrl));
            return text.ToString();
        }

        internal string Style(string url) { return WriteSheet(LoadSheet(url).Result); }
        internal string InlineStyle(int number) { Task<CssRewriter.Sheet> t; lock (inlineSheets) t = inlineSheets[number]; return WriteSheet(t.Result); }

        /// <summary>Styles a script adds to the page while it runs.</summary>
        internal string DynamicStyle(string text)
        {
            lock (css) return css.Write(css.Read(text, baseUrl), MapStyleUrl);
        }

        internal string InlineScript(int number) { lock (inlineScripts) return inlineScripts[number]; }
        internal string InlineModule(string url) { int n; lock (inlineScripts) return int.TryParse(url.Substring(url.LastIndexOf("#inline", StringComparison.Ordinal) + 7), out n) && n < inlineScripts.Count ? inlineScripts[n] : ""; }
    }

    static class ScriptFix
    {
        // Scripts look at window.location to find out where they are. They must see the real site, not our local address.
        static readonly Regex Qualified = new Regex(@"(?<![\w$.\])])((?:[\w$]+\.)*?(?:window|document|self|top|parent|globalThis|[\w$]))\.location\b(?!\s*(?:=[^=]|\())", RegexOptions.CultureInvariant);
        static readonly Regex Assigned = new Regex(@"(?<![\w$.])((?:window|document|self|top|parent|globalThis)\.)?location\s*=(?!=)", RegexOptions.CultureInvariant);
        static readonly Regex Bare = new Regex(@"(?<![\w$.'""\-/])location(?=\s*\.\s*(?:href|hostname|host|pathname|search|hash|origin|protocol|port|replace|assign|reload|toString)\b)", RegexOptions.CultureInvariant);

        public static string Globals(string code)
        {
            if (code.IndexOf("location", StringComparison.Ordinal) < 0) return code;
            code = Assigned.Replace(code, m => m.Groups[1].Success || LooksGlobal(code, m.Index) ? "__lo.location.href=" : m.Value);
            code = Qualified.Replace(code, "__lo.of($1)");
            return Bare.Replace(code, "__lo.location");
        }

        // "var location =" and "{location = 1}" declare something else.
        static bool LooksGlobal(string code, int at)
        {
            int i = at - 1;
            while (i >= 0 && (code[i] == ' ' || code[i] == '\n' || code[i] == '\r' || code[i] == '\t')) i--;
            if (i < 0) return true;
            return code[i] == ';' || code[i] == '}' || code[i] == ')' || (code[i] == '{' && code.IndexOf("location", StringComparison.Ordinal) >= 0) || code[i] == ':' || code[i] == '&' || code[i] == '?';
        }
    }

    static class Json
    {
        public static string Text(string s)
        {
            if (s == null) return "null";
            var r = new StringBuilder("\"");
            foreach (char c in s)
                if (c == '"' || c == '\\') r.Append('\\').Append(c);
                else if (c < 32 || c == '<' || c == '\u2028' || c == '\u2029') r.Append("\\u").Append(((int)c).ToString("x4"));
                else r.Append(c);
            return r.Append('"').ToString();
        }
    }
}
