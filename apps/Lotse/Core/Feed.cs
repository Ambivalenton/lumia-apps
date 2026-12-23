using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Lotse.Core
{
    /// <summary>Shows RSS and Atom news feeds as a light page of headlines.</summary>
    static class Feed
    {
        static string Child(XElement e, params string[] names)
        {
            foreach (var n in names) { var c = e.Elements().FirstOrDefault(x => x.Name.LocalName == n && x.Value.Trim() != ""); if (c != null) return c.Value.Trim(); }
            return "";
        }

        static string Link(XElement e)
        {
            var atom = e.Elements().Where(x => x.Name.LocalName == "link" && x.Attribute("href") != null).ToList();
            var best = atom.FirstOrDefault(x => x.Attribute("rel") == null || x.Attribute("rel").Value == "alternate") ?? atom.FirstOrDefault();
            return best != null ? best.Attribute("href").Value : Child(e, "link", "guid");
        }

        /// <summary>Text without markup, shortened.</summary>
        static string Plain(string html, int length)
        {
            string t = Regex.Replace(Html.Unescape(Regex.Replace(html, "<[^>]*>", " ")), "\\s+", " ").Trim();
            return t.Length <= length ? t : t.Substring(0, length).TrimEnd() + " …";
        }

        static string Picture(XElement e, string text)
        {
            foreach (var x in e.Descendants())
                if ((x.Name.LocalName == "enclosure" || x.Name.LocalName == "content" || x.Name.LocalName == "thumbnail") && x.Attribute("url") != null)
                {
                    string type = x.Attribute("type") == null ? "" : x.Attribute("type").Value, medium = x.Attribute("medium") == null ? "" : x.Attribute("medium").Value;
                    if (type.StartsWith("image") || medium == "image" || x.Name.LocalName == "thumbnail") return x.Attribute("url").Value;
                }
            var m = Regex.Match(text, "<img[^>]+src=[\"']([^\"']+)");
            return m.Success ? Html.Unescape(m.Groups[1].Value) : null;
        }

        static string Time(string text)
        {
            DateTimeOffset t;
            text = Regex.Replace(text, " (UTC|GMT|Z)$", " +0000");
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ? t.ToLocalTime().ToString("dd.MM. HH:mm") : "";
        }

        /// <summary>False when the text is no feed.</summary>
        public static bool Show(Page page, string text)
        {
            string start = text.Substring(0, Math.Min(text.Length, 2000));
            if (!start.Contains("<rss") && !start.Contains("<feed") && !start.Contains("<rdf:RDF")) return false;
            XElement root;
            try { using (var reader = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF', ' ', '\r', '\n')), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore })) root = XElement.Load(reader); }
            catch (XmlException) { return false; }
            var items = root.Descendants().Where(e => e.Name.LocalName == "item" || e.Name.LocalName == "entry").Take(80).ToList();
            var head = root.Elements().FirstOrDefault(e => e.Name.LocalName == "channel") ?? root;
            page.Title = Plain(Child(head, "title"), 100);
            var b = new StringBuilder("<!DOCTYPE html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><style>body{margin:0;padding:12px;font:16px 'Segoe UI WP','Segoe UI',sans-serif;color:#222;background:#fff}h1{font-weight:300;margin:0 0 8px}" +
                "a{display:block;overflow:hidden;color:inherit;text-decoration:none;padding:12px 0;border-top:1px solid #ddd}b{font-size:18px;font-weight:600;line-height:1.25;display:block}small{color:#777}p{margin:4px 0 0;color:#444;line-height:1.35}img{float:right;width:96px;height:72px;margin:0 0 4px 10px;object-fit:cover}</style><h1>");
            b.Append(Html.Escape(page.Title)).Append("</h1>");
            foreach (var item in items)
            {
                string link = Urls.Resolve(page.Url, Link(item)), body = Child(item, "description", "summary", "encoded", "content"), picture = Picture(item, body);
                if (!Urls.IsWeb(link)) continue;
                b.Append("<a href=\"").Append(Html.Escape(link)).Append("\">");
                picture = picture == null ? null : Urls.Resolve(page.Url, picture);
                if (Urls.IsWeb(picture) && page.Mode != PageMode.Fast) b.Append("<img src=\"").Append(page.Map("i", picture)).Append("\">");
                b.Append("<small>").Append(Time(Child(item, "pubDate", "published", "updated", "date"))).Append("</small><b>").Append(Html.Escape(Plain(Child(item, "title"), 300))).Append("</b><p>").Append(Html.Escape(Plain(body, 220))).Append("</p></a>");
            }
            page.Html = b.ToString();
            return true;
        }
    }
}
