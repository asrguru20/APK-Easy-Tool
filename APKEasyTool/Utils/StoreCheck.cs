using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace APKEasyTool
{
    public class StoreIssue
    {
        public bool Serious; // a usual reason to be rejected; otherwise worth a look
        public string Text = "";
    }

    /// <summary>Looks for what Cafe Bazaar and Myket usually reject. Only reports, changes nothing.</summary>
    public static class StoreCheck
    {
        // Sources (read 2026-12-26):
        // https://developers.cafebazaar.ir/fa/app-publish-guidelines/unpublishingreasons-forapps (unneeded permissions, crashes, privacy)
        // https://myket.ir/kb/pages/app-performance-fa/ (Play Protect, force close)
        // https://myket.ir/kb/pages/in-app-purchase-and-sale-rules-fa/ (digital goods only through the store's own payment)
        static readonly string[][] Permissions =
        {
            new[] { "REQUEST_INSTALL_PACKAGES", "install other apps", "!" },
            new[] { "SEND_SMS|RECEIVE_SMS|READ_SMS|RECEIVE_MMS|RECEIVE_WAP_PUSH", "read or send SMS", "!" },
            new[] { "READ_CALL_LOG|WRITE_CALL_LOG|PROCESS_OUTGOING_CALLS", "see the call history", "!" },
            new[] { "READ_CONTACTS|WRITE_CONTACTS", "contacts", "!" },
            new[] { "MANAGE_EXTERNAL_STORAGE", "all files on the phone", "!" },
            new[] { "QUERY_ALL_PACKAGES", "see all installed apps", "!" },
            new[] { "SYSTEM_ALERT_WINDOW", "draw over other apps", "!" },
            new[] { "PACKAGE_USAGE_STATS", "see which apps are used", "!" },
            new[] { "ACCESS_BACKGROUND_LOCATION", "location while the app is closed", "!" },
            new[] { "CALL_PHONE", "make phone calls", "!" },
            new[] { "ACCESS_FINE_LOCATION|ACCESS_COARSE_LOCATION", "location", "" },
            new[] { "CAMERA", "camera", "" },
            new[] { "RECORD_AUDIO", "microphone", "" },
            new[] { "READ_PHONE_STATE|READ_PHONE_NUMBERS", "phone number and state", "" },
            new[] { "GET_ACCOUNTS", "accounts on the phone", "" },
            new[] { "READ_CALENDAR|WRITE_CALENDAR", "calendar", "" },
        };

        static readonly string[][] Gateways =
        {
            new[] { "zarinpal.com", "Zarinpal" }, new[] { "zibal.ir", "Zibal" }, new[] { "idpay.ir", "IDPay" }, new[] { "nextpay.org", "NextPay" }, new[] { "nextpay.ir", "NextPay" },
            new[] { "payping.ir", "PayPing" }, new[] { "shaparak.ir", "a bank gateway (shaparak.ir)" }, new[] { "vandar.io", "Vandar" }, new[] { "api.stripe.com", "Stripe" }, new[] { "paypal.com/", "PayPal" },
        };

        public const string BazaarPay = "com.farsitel.bazaar.permission.PAY_THROUGH_BAZAAR", MyketPay = "ir.mservices.market.BILLING", GooglePay = "com.android.vending.BILLING";

        /// <param name="badging">output of "aapt2 dump badging"</param>
        /// <param name="gateways">names found by FindGateways</param>
        public static List<StoreIssue> Analyze(string badging, IEnumerable<string> gateways)
        {
            var issues = new List<StoreIssue>();
            var permissions = new HashSet<string>(Regex.Matches(badging, @"^uses-permission(?:-sdk-23)?: name='([^']+)'", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value));
            foreach (bool serious in new[] { true, false })
            {
                var asked = new List<string>();
                foreach (string[] p in Permissions.Where(p => (p[2] == "!") == serious))
                {
                    string[] have = p[0].Split('|').Where(n => permissions.Contains("android.permission." + n)).ToArray();
                    if (have.Length > 0)
                        asked.Add("    " + p[1] + "  (" + String.Join(", ", have) + ")");
                }
                if (asked.Count > 0)
                    Add(issues, serious, (serious ? "Permissions the stores look at closely:\n" : "Permissions that need a visible reason in the app:\n") + String.Join("\n", asked) +
                        "\nDoes the app work without one? Remove its <uses-permission> line from AndroidManifest.xml, compile and test. Otherwise explain it in the store's description.");
            }

            bool bazaar = permissions.Contains(BazaarPay), myket = permissions.Contains(MyketPay);
            if (permissions.Contains(GooglePay) && !bazaar && !myket)
                Add(issues, true, "The app sells through Google Play, which does not work for apps from Cafe Bazaar or Myket. A buy button that shows an error gets the app rejected.");
            if (bazaar && !myket)
                Add(issues, false, "The app has Cafe Bazaar's payment. Myket accepts only its own: don't upload this one there.");
            if (myket && !bazaar)
                Add(issues, false, "The app has Myket's payment. Cafe Bazaar wants its own: don't upload this one there.");
            string[] other = gateways.Distinct().ToArray();
            if (other.Length > 0)
                Add(issues, false, "Found in the app: " + String.Join(", ", other) + ". Digital goods (subscriptions, coins, courses) may only be sold through the store's own payment; physical goods are fine. " +
                    "It may also be an unused part of a library.");

            if (Regex.IsMatch(badging, @"^application-debuggable", RegexOptions.Multiline))
                Add(issues, true, "The app is marked as a test build (android:debuggable). Remove that from AndroidManifest.xml and compile again.");
            if (Regex.IsMatch(badging, @"^testOnly", RegexOptions.Multiline))
                Add(issues, true, "The app is marked android:testOnly: it can't be installed from a store. Remove that from AndroidManifest.xml and compile again.");
            return issues.OrderByDescending(i => i.Serious).ToList();
        }

        static void Add(List<StoreIssue> issues, bool serious, string text)
        {
            issues.Add(new StoreIssue { Serious = serious, Text = text });
        }

        public static List<string> GatewaysIn(string text)
        {
            return Gateways.Where(g => text.IndexOf(g[0], StringComparison.Ordinal) >= 0).Select(g => g[1]).Distinct().ToList();
        }

        /// <summary>Payment gateways whose address is in the app's code or web files.</summary>
        public static List<string> FindGateways(string apk)
        {
            var found = new List<string>();
            var latin = Encoding.GetEncoding(28591); // one byte = one character
            using (ZipArchive zip = ZipFile.OpenRead(apk))
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    if (!Regex.IsMatch(e.FullName, @"^classes\d*\.dex$|^assets/.*\.(js|json|html|bundle)$|^lib/[^/]+/libapp\.so$") || e.Length > 200000000)
                        continue;
                    string text;
                    using (var r = new StreamReader(e.Open(), latin, false))
                        text = r.ReadToEnd();
                    found.AddRange(GatewaysIn(text).Where(n => !found.Contains(n)));
                }
            return found;
        }

        /// <summary>What the size is made of, e.g. "libraries 60 MB, code 20 MB".</summary>
        public static string SizeParts(string apk)
        {
            var sizes = new Dictionary<string, long>();
            KeyValuePair<string, long> biggest = new KeyValuePair<string, long>("", 0);
            using (ZipArchive zip = ZipFile.OpenRead(apk))
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    string part = e.FullName.StartsWith("lib/") ? "processor libraries" : e.FullName.EndsWith(".dex") ? "code" : e.FullName.StartsWith("assets/") ? "assets"
                        : e.FullName.StartsWith("res/") || e.FullName == "resources.arsc" ? "pictures and texts" : "other files";
                    long n;
                    sizes.TryGetValue(part, out n);
                    sizes[part] = n + e.CompressedLength;
                    if (!e.FullName.StartsWith("lib/") && e.CompressedLength > biggest.Value)
                        biggest = new KeyValuePair<string, long>(e.FullName, e.CompressedLength);
                }
            Func<long, string> mb = n => (n / 1048576.0).ToString("0.0") + " MB";
            string parts = String.Join(", ", sizes.Where(s => s.Value > 104857).OrderByDescending(s => s.Value).Select(s => s.Key + " " + mb(s.Value)));
            return parts + (biggest.Value > 3000000 ? ". Biggest single file: " + biggest.Key + " (" + mb(biggest.Value) + ")" : "");
        }

        #region What was made for the stores before
        public class Made
        {
            public int VersionCode;
            public string Sha256 = "", Date = "";
        }

        public static Made Last(string historyFile, string package)
        {
            if (package == "" || !File.Exists(historyFile))
                return null;
            XElement a = XDocument.Load(historyFile).Root.Elements("app").FirstOrDefault(x => (string)x.Attribute("package") == package);
            return a == null ? null : new Made { VersionCode = (int)a.Attribute("versionCode"), Sha256 = (string)a.Attribute("sha256") ?? "", Date = (string)a.Attribute("date") ?? "" };
        }

        public static void Remember(string historyFile, string package, int versionCode, string sha256)
        {
            if (package == "")
                return;
            XDocument doc = File.Exists(historyFile) ? XDocument.Load(historyFile) : new XDocument(new XElement("apps"));
            doc.Root.Elements("app").Where(x => (string)x.Attribute("package") == package).Remove();
            doc.Root.Add(new XElement("app", new XAttribute("package", package), new XAttribute("versionCode", versionCode), new XAttribute("sha256", sha256), new XAttribute("date", DateTime.Now.ToString("yyyy-MM-dd"))));
            Directory.CreateDirectory(Path.GetDirectoryName(historyFile));
            doc.Save(historyFile);
        }

        /// <summary>Fingerprint in the output of "apksigner verify --print-certs".</summary>
        public static string SignerOf(string output)
        {
            return Regex.Match(output ?? "", @"certificate SHA-256 digest: ([0-9a-f]{64})").Groups[1].Value;
        }
        #endregion
    }
}
