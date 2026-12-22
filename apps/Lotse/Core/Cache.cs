using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Org.BouncyCastle.Crypto.Digests;

namespace Lotse.Core
{
    /// <summary>Files on the phone with a size limit; the longest unused go first.</summary>
    public class DiskStore
    {
        readonly IPlatform platform;
        readonly string prefix;
        readonly long limit;
        readonly Dictionary<string, long[]> entries = new Dictionary<string, long[]>(); // size, last use
        long total, clock;
        bool dirty;

        public DiskStore(IPlatform platform, string prefix, long limit)
        {
            this.platform = platform;
            this.prefix = prefix;
            this.limit = limit;
            var index = platform.ReadFile(prefix + "index.txt");
            if (index == null) return;
            foreach (var line in Encoding.UTF8.GetString(index, 0, index.Length).Split('\n'))
            {
                var p = line.Split(' ');
                long size, use;
                if (p.Length != 3 || !long.TryParse(p[1], out size) || !long.TryParse(p[2], out use)) continue;
                entries[p[0]] = new[] { size, use };
                total += size;
                clock = Math.Max(clock, use);
            }
        }

        public static string Hash(string text)
        {
            var digest = new Sha1Digest();
            var data = Encoding.UTF8.GetBytes(text);
            digest.BlockUpdate(data, 0, data.Length);
            var result = new byte[20];
            digest.DoFinal(result, 0);
            return BitConverter.ToString(result).Replace("-", "");
        }

        public byte[] Get(string key)
        {
            lock (entries)
            {
                long[] entry;
                if (!entries.TryGetValue(key, out entry)) return null;
                entry[1] = ++clock;
            }
            var data = platform.ReadFile(prefix + key);
            if (data == null) Remove(key);
            return data;
        }

        public void Put(string key, byte[] data)
        {
            if (data.Length > limit / 8) return;
            platform.WriteFile(prefix + key, data);
            var old = new List<string>();
            lock (entries)
            {
                long[] entry;
                if (entries.TryGetValue(key, out entry)) total -= entry[0];
                entries[key] = new long[] { data.Length, ++clock };
                total += data.Length;
                dirty = true;
                if (total > limit)
                    foreach (var e in entries.OrderBy(e => e.Value[1]).ToList())
                    {
                        if (total <= limit * 3 / 4) break;
                        entries.Remove(e.Key);
                        total -= e.Value[0];
                        old.Add(e.Key);
                    }
            }
            foreach (var k in old) platform.DeleteFile(prefix + k);
        }

        public void Remove(string key)
        {
            lock (entries)
            {
                long[] entry;
                if (!entries.TryGetValue(key, out entry)) return;
                total -= entry[0];
                entries.Remove(key);
                dirty = true;
            }
            platform.DeleteFile(prefix + key);
        }

        public void Clear()
        {
            List<string> keys;
            lock (entries) { keys = entries.Keys.ToList(); entries.Clear(); total = 0; dirty = true; }
            foreach (var key in keys) platform.DeleteFile(prefix + key);
            Save();
        }

        public void Save()
        {
            string text;
            lock (entries)
            {
                if (!dirty) return;
                dirty = false;
                text = string.Join("\n", entries.Select(e => e.Key + " " + e.Value[0] + " " + e.Value[1]));
            }
            platform.WriteFile(prefix + "index.txt", Encoding.UTF8.GetBytes(text));
        }
    }

    public class HttpCache
    {
        readonly DiskStore disk;
        public HttpCache(IPlatform platform) { disk = new DiskStore(platform, "h_", 96L * 1024 * 1024); }

        public HttpResponse Get(string url, out bool fresh)
        {
            fresh = false;
            var data = disk.Get(DiskStore.Hash(url));
            if (data == null) return null;
            try
            {
                int headLength = BitConverter.ToInt32(data, 0);
                var lines = Encoding.UTF8.GetString(data, 4, headLength).Split('\n');
                var response = new HttpResponse { FromCache = true, Status = int.Parse(lines[0]), Url = lines[1] };
                fresh = DateTime.UtcNow.Ticks < long.Parse(lines[2]);
                for (int i = 3; i < lines.Length; i++)
                {
                    int tab = lines[i].IndexOf('\t');
                    if (tab > 0) response.Headers.Add(new KeyValuePair<string, string>(lines[i].Substring(0, tab), lines[i].Substring(tab + 1)));
                }
                response.Body = new byte[data.Length - 4 - headLength];
                Array.Copy(data, 4 + headLength, response.Body, 0, response.Body.Length);
                return response;
            }
            catch (Exception) { return null; }
        }

        static long Lifetime(HttpResponse response)
        {
            string control = (response["Cache-Control"] ?? "").ToLowerInvariant();
            if (control.Contains("no-store") || (response["Vary"] ?? "") == "*") return -1;
            if (control.Contains("no-cache")) return 0;
            foreach (var part in control.Split(','))
            {
                long seconds;
                if (part.Trim().StartsWith("max-age=") && long.TryParse(part.Trim().Substring(8), out seconds)) return seconds;
            }
            DateTime expires, modified;
            if (response["Expires"] != null)
                return DateTime.TryParse(response["Expires"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out expires)
                    ? Math.Max(0, (long)(expires - DateTime.UtcNow).TotalSeconds) : 0;
            if (response["Last-Modified"] != null && DateTime.TryParse(response["Last-Modified"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out modified))
                return Math.Min(86400, Math.Max(0, (long)(DateTime.UtcNow - modified).TotalSeconds / 10));
            return 0;
        }

        public void Put(string url, HttpResponse response)
        {
            if (response.Status != 200) return;
            long life = Lifetime(response);
            if (life < 0 || (life == 0 && response["ETag"] == null && response["Last-Modified"] == null)) return;
            Write(url, response, life);
        }

        void Write(string url, HttpResponse response, long life)
        {
            var head = new StringBuilder();
            head.Append(response.Status).Append('\n').Append(response.Url).Append('\n').Append(DateTime.UtcNow.AddSeconds(Math.Min(life, 31536000)).Ticks);
            foreach (var h in response.Headers)
                if (!string.Equals(h.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase)) head.Append('\n').Append(h.Key).Append('\t').Append(h.Value);
            var headBytes = Encoding.UTF8.GetBytes(head.ToString());
            var data = new byte[4 + headBytes.Length + response.Body.Length];
            Array.Copy(BitConverter.GetBytes(headBytes.Length), data, 4);
            Array.Copy(headBytes, 0, data, 4, headBytes.Length);
            Array.Copy(response.Body, 0, data, 4 + headBytes.Length, response.Body.Length);
            try { disk.Put(DiskStore.Hash(url), data); } catch (Exception) { }
        }

        public void Refresh(string url, HttpResponse notModified)
        {
            bool fresh;
            var stored = Get(url, out fresh);
            if (stored != null) Write(url, stored, Math.Max(0, Lifetime(notModified["Cache-Control"] != null ? notModified : stored)));
        }

        public void Save() { disk.Save(); }
        public void Clear() { disk.Clear(); }
    }
}
