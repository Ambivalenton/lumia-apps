using System;
using System.Collections.Generic;
using System.Linq;

namespace Lotse.Core
{
    /// <summary>Completes what is being typed into the search field.</summary>
    public static class Suggest
    {
        /// <summary>Asked in this order. Both answer in the format that browsers use for this.</summary>
        static readonly string[] services =
        {
            "https://duckduckgo.com/ac/?type=list&kl=de-de&q=",
            "https://www.google.com/complete/search?client=firefox&hl=de&ie=utf-8&oe=utf-8&q="
        };

        /// <summary>Empty when nobody answers, because the search works without suggestions too.</summary>
        public static List<string> For(HttpClient http, string text, Func<bool> cancelled) { return For(http, text, cancelled, services); }

        public static List<string> For(HttpClient http, string text, Func<bool> cancelled, string[] services)
        {
            foreach (var service in services)
            {
                if (cancelled()) break;
                try
                {
                    var response = http.Send(new HttpRequest { Url = service + Uri.EscapeDataString(text), UseCache = false, Credentials = false, Cancelled = cancelled });
                    if (response.Ok) return Read(response.Text(), text);
                }
                catch (Exception) { } // the next one may work
            }
            return new List<string>();
        }

        /// <summary>The format is ["typed",["first","second"]], sometimes with more behind it.</summary>
        public static List<string> Read(string json, string typed)
        {
            return JsonValue.Parse(json)[1].Items.Select(i => i.Text).Where(t => !string.IsNullOrWhiteSpace(t) && !string.Equals(t, typed, StringComparison.OrdinalIgnoreCase)).Distinct().Take(6).ToList();
        }
    }
}
