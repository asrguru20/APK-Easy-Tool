using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace APKEasyTool
{
    /// <summary>Lists the ways a decompiled app takes payments. Only reads the project; changes nothing.</summary>
    public static class PaymentInfo
    {
        // name, code packages, permission it needs ("" = none)
        static readonly string[][] Systems =
        {
            new[] { "Google Play", "com/android/billingclient|com/android/vending/billing", StoreCheck.GooglePay },
            new[] { "Cafe Bazaar", "ir/cafebazaar/poolakey|com/farsitel/bazaar", StoreCheck.BazaarPay },
            new[] { "Myket", "ir/myket/billingclient|ir/mservices/market", StoreCheck.MyketPay },
            new[] { "Amazon Appstore", "com/amazon/device/iap", "" },
            new[] { "Samsung Galaxy Store", "com/samsung/android/sdk/iap", "" },
            new[] { "RevenueCat (subscriptions)", "com/revenuecat", "" },
            new[] { "Adapty (subscriptions)", "com/adapty", "" },
            new[] { "Qonversion (subscriptions)", "com/qonversion", "" },
            new[] { "Stripe", "com/stripe/android", "" },
            new[] { "PayPal", "com/paypal", "" },
        };

        static List<string> Roots(string projectDir)
        {
            return Directory.GetDirectories(projectDir).Where(d => Path.GetFileName(d) == "smali" || Path.GetFileName(d).StartsWith("smali_")).ToList();
        }

        static string Manifest(string projectDir)
        {
            string f = Path.Combine(projectDir, "AndroidManifest.xml");
            return File.Exists(f) ? File.ReadAllText(f, Encoding.UTF8) : "";
        }

        /// <summary>Payment systems built into the app, and whether they may work.</summary>
        public static List<string> FindSystems(string projectDir)
        {
            var lines = new List<string>();
            string manifest = Manifest(projectDir);
            List<string> roots = Roots(projectDir);
            foreach (string[] s in Systems)
            {
                bool code = s[1].Split('|').Any(p => roots.Any(r => Directory.Exists(Path.Combine(r, p.Replace('/', Path.DirectorySeparatorChar)))));
                bool permission = s[2] != "" && manifest.Contains("android:name=\"" + s[2] + "\"");
                if (code && s[2] != "" && !permission)
                    lines.Add(s[0] + " - only its code is left; the permission it needs is not in the manifest");
                else if (code)
                    lines.Add(s[0]);
                else if (permission)
                    lines.Add(s[0] + " - permission found, its code is renamed or missing");
            }
            return lines;
        }

        /// <summary>Screens whose name says they sell something.</summary>
        public static List<string> FindScreens(string projectDir)
        {
            return Regex.Matches(Manifest(projectDir), @"<activity\b[^>]*?\sandroid:name=""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value)
                .Where(n => Regex.IsMatch(n.Substring(n.LastIndexOf('.') + 1), "purchase|billing|paywall|subscri|payment|checkout", RegexOptions.IgnoreCase) && !n.StartsWith("com.android.billingclient."))
                .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        }

        /// <summary>Payment websites whose address is in the code or the web files. Reads the whole project: slow for big apps.</summary>
        public static List<string> FindGateways(string projectDir)
        {
            var found = new HashSet<string>();
            var files = Roots(projectDir).SelectMany(r => Directory.EnumerateFiles(r, "*.smali", SearchOption.AllDirectories).Where(f =>
            {
                string rel = f.Substring(r.Length + 1).Replace('\\', '/');
                return !rel.StartsWith("com/google/") && !rel.StartsWith("androidx/") && !rel.StartsWith("kotlin"); // libraries that never sell anything
            }));
            string assets = Path.Combine(projectDir, "assets");
            if (Directory.Exists(assets))
                files = files.Concat(Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories).Where(f => Regex.IsMatch(f, @"\.(js|json|html|bundle)$")));
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)) }, f =>
            {
                List<string> names;
                try
                {
                    names = StoreCheck.GatewaysIn(File.ReadAllText(f, Encoding.UTF8));
                }
                catch (IOException)
                {
                    return; // a path Windows can't open: the rest still counts
                }
                if (names.Count > 0)
                    lock (found)
                        found.UnionWith(names);
            });
            return found.OrderBy(n => n, StringComparer.Ordinal).ToList();
        }
    }
}
