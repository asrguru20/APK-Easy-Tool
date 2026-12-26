using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace APKEasyTool
{
    /// <summary>The newest release of this program on GitHub.</summary>
    public class ReleaseInfo
    {
        public string Version = "", Notes = "", PageUrl = "", FileName = "", FileUrl = "", Sha256 = "";
        public long Size;
    }

    public static class Updates
    {
        const string Repo = "asrguru20/APK-Easy-Tool";
        public const string ReleasesPage = "https://github.com/" + Repo + "/releases";

        public static WebClient Client()
        {
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "APK-Easy-Tool"; // GitHub refuses requests without one
            return wc;
        }

        /// <summary>Asks GitHub for the newest release. Blocks: call it on a background thread. Throws when offline.</summary>
        public static ReleaseInfo Latest()
        {
            ReleaseInfo info;
            using (WebClient wc = Client())
                info = Parse(wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest"));
            try
            {
                // The release text on GitHub is generated; the changelog says what is new.
                using (WebClient wc = Client())
                    info.Notes = wc.DownloadString("https://raw.githubusercontent.com/" + Repo + "/v" + info.Version + "/Changelog.txt");
            }
            catch (WebException)
            {
            }
            return info;
        }

        public static ReleaseInfo Parse(string json)
        {
            var d = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
            var info = new ReleaseInfo { Version = Text(d, "tag_name").TrimStart('v', 'V'), Notes = Text(d, "body"), PageUrl = Text(d, "html_url") };
            object assets;
            if (d.TryGetValue("assets", out assets) && assets is object[])
                foreach (object o in (object[])assets)
                {
                    var a = (Dictionary<string, object>)o;
                    string url = Text(a, "browser_download_url");
                    if (!Text(a, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !url.StartsWith("https://github.com/" + Repo + "/"))
                        continue;
                    info.FileName = Path.GetFileName(Text(a, "name"));
                    info.FileUrl = url;
                    info.Size = Convert.ToInt64(a["size"]);
                    string digest = Text(a, "digest");
                    info.Sha256 = digest.StartsWith("sha256:") ? digest.Substring(7) : "";
                    break;
                }
            return info;
        }

        static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }

        /// <summary>1.80 is newer than 1.79 and 1.100 newer than 1.99.</summary>
        public static bool IsNewer(string remote, string mine)
        {
            Version r, m;
            return Version.TryParse(remote, out r) && Version.TryParse(mine, out m) && r > m;
        }

        /// <summary>The file arrived complete and unchanged.</summary>
        public static bool IsIntact(string file, ReleaseInfo info)
        {
            if (new FileInfo(file).Length != info.Size)
                return false;
            if (info.Sha256 == "")
                return true;
            using (var sha = SHA256.Create())
            using (FileStream s = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").Equals(info.Sha256, StringComparison.OrdinalIgnoreCase);
        }
    }
}
