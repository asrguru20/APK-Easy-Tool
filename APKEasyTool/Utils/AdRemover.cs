using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>
    /// Disables known ad SDKs inside a decompiled app by patching their smali:
    /// void load/show/init-style methods return immediately and isLoaded/isReady-style
    /// checks return false, so the app never gets an ad to display. Every touched file is
    /// backed up first, so Restore puts the original code back.
    /// </summary>
    public static class AdRemover
    {
        public const string BackupDirName = "aet_backup_ads";

        public class AdSdk
        {
            public string Name;
            public string[] Packages;          // smali package paths, e.g. "com/applovin"
            public string[] Exclude = new string[0];
            public int Files;                  // filled by Detect
            public bool Disabled;              // filled by Detect: ads of this SDK were already removed
            public List<string> RemoteKeys;    // app's own ads: Firebase Remote Config keys (no SDK packages)
            public override string ToString()
            {
                return Name + "  (" + Files + (RemoteKeys != null ? " places in the code)" : " classes)") + (Disabled ? "   \u2714 ads disabled" : "");
            }
        }

        public class Result
        {
            public int Files, Methods, Layouts, RemoteKeys;
            public int AlreadyDone; // SDK files patched by an earlier run
        }

        const string MarkerFile = "removed.txt"; // inside the backup folder: names of disabled SDKs

        static HashSet<string> DisabledSdks(string projectDir)
        {
            string f = Path.Combine(projectDir, BackupDirName, MarkerFile);
            return new HashSet<string>(File.Exists(f) ? File.ReadAllLines(f, Encoding.UTF8).Where(l => l.Trim() != "") : new string[0]);
        }

        static AdSdk Sdk(string name, string[] packages, params string[] exclude)
        {
            return new AdSdk { Name = name, Packages = packages, Exclude = exclude };
        }

        public static List<AdSdk> KnownSdks()
        {
            return new List<AdSdk>
            {
                // Advertising ID (gms/ads/identifier) is shared with analytics/Firebase: keep it.
                Sdk("Google AdMob / Ad Manager", new[] { "com/google/android/gms/ads", "com/google/android/gms/internal/ads" }, "com/google/android/gms/ads/identifier"),
                Sdk("AppLovin / MAX", new[] { "com/applovin" }),
                Sdk("Unity Ads", new[] { "com/unity3d/ads", "com/unity3d/services" }),
                Sdk("Meta Audience Network", new[] { "com/facebook/ads" }),
                Sdk("ironSource / LevelPlay", new[] { "com/ironsource", "com/unity3d/mediation" }),
                Sdk("Vungle / Liftoff", new[] { "com/vungle" }),
                Sdk("Chartboost", new[] { "com/chartboost" }),
                Sdk("Mintegral", new[] { "com/mbridge" }),
                Sdk("InMobi", new[] { "com/inmobi" }),
                Sdk("Pangle (TikTok)", new[] { "com/bytedance/sdk/openadsdk" }),
                Sdk("Yandex Ads", new[] { "com/yandex/mobile/ads" }),
                Sdk("Start.io", new[] { "com/startapp" }),
                Sdk("AdColony", new[] { "com/adcolony" }),
                Sdk("Fyber / DT Exchange", new[] { "com/fyber" }),
                Sdk("Tapsell", new[] { "ir/tapsell" }),
                Sdk("Adivery", new[] { "com/adivery" }),
                Sdk("Yektanet", new[] { "co/yektanet", "ir/yektanet" }),
                Sdk("Appodeal", new[] { "com/appodeal", "com/explorestack" }),
                Sdk("MoPub", new[] { "com/mopub" }),
                Sdk("Tapjoy", new[] { "com/tapjoy" }),
                Sdk("myTarget", new[] { "com/my/target" }),
                Sdk("Amazon Ads", new[] { "com/amazon/device/ads", "com/amazon/aps/ads" }),
                Sdk("Flurry Ads", new[] { "com/flurry/android/ads" }), // the rest of Flurry is statistics
                Sdk("Appnext", new[] { "com/appnext" }),
                Sdk("Moloco", new[] { "com/moloco" }),
                Sdk("BidMachine", new[] { "io/bidmachine" }),
                Sdk("Ogury", new[] { "com/ogury" }),
                Sdk("Smaato", new[] { "com/smaato" }),
                Sdk("PubMatic", new[] { "com/pubmatic" }),
                Sdk("Bigo Ads", new[] { "sg/bigo/ads" }),
                Sdk("Criteo", new[] { "com/criteo" }),
                Sdk("Verve / PubNative", new[] { "net/pubnative", "com/verve" }),
                Sdk("Huawei Ads", new[] { "com/huawei/hms/ads" }),
            };
        }

        static string Read(string file)
        {
            return File.ReadAllText(FontTools.LongPath(file), Encoding.UTF8);
        }

        static IEnumerable<string> SmaliRoots(string projectDir)
        {
            return Directory.GetDirectories(projectDir).Where(d =>
            {
                string n = Path.GetFileName(d);
                return n == "smali" || n.StartsWith("smali_");
            });
        }

        static IEnumerable<string> SdkFiles(string projectDir, AdSdk sdk)
        {
            foreach (string root in SmaliRoots(projectDir))
                foreach (string pkg in sdk.Packages)
                {
                    string dir = Path.Combine(root, pkg.Replace('/', Path.DirectorySeparatorChar));
                    if (!Directory.Exists(dir))
                        continue;
                    foreach (string f in Directory.EnumerateFiles(dir, "*.smali", SearchOption.AllDirectories))
                    {
                        string rel = f.Substring(root.Length + 1).Replace(Path.DirectorySeparatorChar, '/');
                        if (!sdk.Exclude.Any(x => rel.StartsWith(x + "/")))
                            yield return f;
                    }
                }
        }

        /// <summary>Ad SDKs present in the project, with their class counts.</summary>
        public static List<AdSdk> Detect(string projectDir)
        {
            var found = new List<AdSdk>();
            foreach (AdSdk sdk in KnownSdks())
            {
                sdk.Files = SdkFiles(projectDir, sdk).Count();
                if (sdk.Files > 0)
                {
                    sdk.Disabled = DisabledSdks(projectDir).Contains(sdk.Name);
                    found.Add(sdk);
                }
            }
            AdSdk own = FindRemoteConfigAds(projectDir);
            if (own != null)
                found.Add(own);
            return found;
        }

        #region App's own ads (Firebase Remote Config)
        public const string OwnAdsName = "App's own ads (Firebase Remote Config)";
        const string OffPrefix = "aet_off_";

        // Remote Config keys that switch or describe ads: home_screen_ads, show_ads, ads_enabled,
        // banner_url, promo_items, interstitial_interval ...
        static readonly Regex AdKey = new Regex(@"(^|[_\-.])(ads?|adverts?|advertis\w*|banners?|promos?|promotions?|interstitials?|admob)([_\-.]|$)|^(show|enable|has)_?ads?", RegexOptions.IgnoreCase);
        // const-string vX, "key"  ...  invoke-virtual {.., vX}, L...Config;->getXxx(Ljava/lang/String;)
        // (FirebaseRemoteConfig itself or the app's own wrapper around it)
        static readonly Regex RemoteGet = new Regex(
            @"const-string(?:/jumbo)? ([vp]\d+), ""([^""]+)""((?:\r?\n[^\n]*){0,6}?)\r?\n\s*invoke-virtual(?:/range)? \{[^}]*\b\1\}, L[\w/$]*Config[\w$]*;->get\w*\(Ljava/lang/String;\)");

        static IEnumerable<string> AppSmaliFiles(string projectDir)
        {
            foreach (string root in SmaliRoots(projectDir))
                foreach (string f in Directory.EnumerateFiles(root, "*.smali", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(root.Length + 1).Replace('\\', '/');
                    if (rel.StartsWith("com/google/") || rel.StartsWith("androidx/") || rel.StartsWith("kotlin"))
                        continue; // libraries never read the app's keys
                    yield return f;
                }
        }

        /// <summary>
        /// Banners and promos the app loads itself, configured through Firebase Remote Config
        /// (no ad SDK involved, so disabling SDKs doesn't touch them). Found by looking for
        /// FirebaseRemoteConfig.getString/getBoolean/... calls with an ad-like key.
        /// </summary>
        static AdSdk FindRemoteConfigAds(string projectDir)
        {
            var keys = new SortedSet<string>();
            int places = 0;
            foreach (string f in AppSmaliFiles(projectDir))
            {
                string text = Read(f);
                if (!text.Contains("Config;->get"))
                    continue;
                foreach (Match m in RemoteGet.Matches(text))
                {
                    string key = m.Groups[2].Value;
                    if (key.StartsWith(OffPrefix))
                        key = key.Substring(OffPrefix.Length);
                    else if (!AdKey.IsMatch(key))
                        continue;
                    keys.Add(key);
                    places++;
                }
            }
            if (keys.Count == 0)
                return null;
            return new AdSdk
            {
                Name = OwnAdsName + ": " + String.Join(", ", keys),
                Packages = new string[0],
                RemoteKeys = keys.ToList(),
                Files = places,
                Disabled = DisabledSdks(projectDir).Any(n => n.StartsWith(OwnAdsName))
            };
        }

        // Reads the key under another name ("aet_off_<key>"), which Remote Config doesn't have:
        // getString returns "", getBoolean false, getLong 0 - the app's usual "no ads" case.
        static void DisableRemoteKeys(string projectDir, AdSdk own, string backupRoot, Result result)
        {
            var keys = new HashSet<string>(own.RemoteKeys);
            foreach (string f in AppSmaliFiles(projectDir))
            {
                string text = Read(f);
                if (!text.Contains("Config;->get"))
                    continue;
                int n = 0;
                string updated = RemoteGet.Replace(text, m =>
                {
                    string key = m.Groups[2].Value;
                    if (!keys.Contains(key))
                        return m.Value;
                    n++;
                    return m.Value.Replace("\"" + key + "\"", "\"" + OffPrefix + key + "\"");
                });
                if (n == 0)
                    continue;
                string root = SmaliRoots(projectDir).First(r => f.StartsWith(r + Path.DirectorySeparatorChar));
                string backup = Path.Combine(backupRoot, Path.GetFileName(root), f.Substring(root.Length + 1));
                if (!File.Exists(FontTools.LongPath(backup)))
                {
                    Directory.CreateDirectory(FontTools.LongPath(Path.GetDirectoryName(backup)));
                    File.Copy(FontTools.LongPath(f), FontTools.LongPath(backup));
                }
                File.WriteAllText(FontTools.LongPath(f), updated, new UTF8Encoding(false));
                result.RemoteKeys += n;
            }
        }
        #endregion

        public static bool HasBackup(string projectDir)
        {
            return Directory.Exists(Path.Combine(projectDir, BackupDirName));
        }

        // void methods that fetch/show/start ads
        static readonly Regex VoidName = new Regex(@"^(load|show|init|initialize|fetch|request|preload|start|display|present|play|cache)", RegexOptions.IgnoreCase);
        // boolean "is there an ad?" checks
        static readonly Regex BoolName = new Regex(@"^(is|has|can)(Ad)?(Loaded|Ready|Available|Cached|Valid|Initialized)", RegexOptions.IgnoreCase);
        // "show it, and tell whether that worked": Appodeal.show(activity, type)
        static readonly Regex ShowName = new Regex(@"^(show|showAds?|showInterstitial|showVideo|showRewarded\w*|showBanner)$");
        // The inside of an SDK sets itself up as soon as an ad view is made; without that the app crashes
        // ("Flags.initialize() was not called!"). There only loading and showing is switched off.
        static readonly Regex SetupName = new Regex(@"^(init|start|request|cache|is\w*Initialized)", RegexOptions.IgnoreCase);
        static readonly Regex MethodRe = new Regex(@"^\.method ([^\r\n]*?)([\w$<>]+)\(([^)\r\n]*)\)([^\r\n]+)\r?\n.*?^\.end method", RegexOptions.Singleline | RegexOptions.Multiline);

        public static Result Remove(string projectDir, IEnumerable<AdSdk> sdks, Action<string> status)
        {
            var result = new Result();
            string backupRoot = Path.Combine(projectDir, BackupDirName);
            foreach (AdSdk sdk in sdks)
            {
                if (status != null)
                    status("Patching " + sdk.Name + "...");
                if (sdk.RemoteKeys != null)
                {
                    DisableRemoteKeys(projectDir, sdk, backupRoot, result);
                    continue;
                }
                foreach (string file in SdkFiles(projectDir, sdk).ToList())
                {
                    string rootDir = SmaliRoots(projectDir).First(r => file.StartsWith(r + Path.DirectorySeparatorChar));
                    if (File.Exists(FontTools.LongPath(Path.Combine(backupRoot, Path.GetFileName(rootDir), file.Substring(rootDir.Length + 1)))))
                    {
                        result.AlreadyDone++; // patched by an earlier run
                        continue;
                    }
                    string text = Read(file);
                    int count = 0;
                    bool inside = file.Contains(Path.DirectorySeparatorChar + "internal" + Path.DirectorySeparatorChar);
                    string patched = MethodRe.Replace(text, m =>
                    {
                        string mods = m.Groups[1].Value, name = m.Groups[2].Value, ret = m.Groups[4].Value.Trim();
                        if (mods.Contains("abstract") || mods.Contains("native") || name.StartsWith("<") || inside && SetupName.IsMatch(name))
                            return m.Value;
                        string header = ".method " + mods + name + "(" + m.Groups[3].Value + ")" + ret;
                        if (ret == "V" && VoidName.IsMatch(name))
                        {
                            count++;
                            return header + "\n    .locals 0\n\n    return-void\n.end method";
                        }
                        if (ret == "Z" && (BoolName.IsMatch(name) || ShowName.IsMatch(name)))
                        {
                            count++;
                            return header + "\n    .locals 1\n\n    const/4 v0, 0x0\n\n    return v0\n.end method";
                        }
                        return m.Value;
                    });
                    if (count == 0)
                        continue;

                    string root = SmaliRoots(projectDir).First(r => file.StartsWith(r + Path.DirectorySeparatorChar));
                    string backup = Path.Combine(backupRoot, Path.GetFileName(root), file.Substring(root.Length + 1));
                    if (!File.Exists(FontTools.LongPath(backup))) // keep the very first original
                    {
                        Directory.CreateDirectory(FontTools.LongPath(Path.GetDirectoryName(backup)));
                        File.Copy(FontTools.LongPath(file), FontTools.LongPath(backup));
                    }
                    File.WriteAllText(FontTools.LongPath(file), patched, new UTF8Encoding(false));
                    result.Files++;
                    result.Methods += count;
                }
            }
            result.Layouts = HideAdLayouts(projectDir, sdks, backupRoot);

            var marker = DisabledSdks(projectDir);
            foreach (AdSdk sdk in sdks)
                marker.Add(sdk.Name);
            Directory.CreateDirectory(backupRoot);
            File.WriteAllLines(Path.Combine(backupRoot, MarkerFile), marker.ToArray(), Encoding.UTF8);
            return result;
        }

        // Ad views in layouts (banner AdView, native ad cards). With no ad they still take their
        // space and show an empty box with an "Ad" badge, so they are made gone with zero height.
        static int HideAdLayouts(string projectDir, IEnumerable<AdSdk> sdks, string backupRoot)
        {
            string res = Path.Combine(projectDir, "res");
            if (!Directory.Exists(res))
                return 0;
            var prefixes = sdks.SelectMany(x => x.Packages).Select(pk => pk.Replace('/', '.') + ".").ToList();
            var tagRe = new Regex(@"<([A-Za-z_][\w.$]*)(\s[^>]*?)?(/?)>", RegexOptions.Singleline);
            int count = 0;
            foreach (string dir in Directory.GetDirectories(res, "layout*"))
                foreach (string file in Directory.GetFiles(dir, "*.xml"))
                {
                    string text = Read(file);
                    int n = 0;
                    Func<string, bool> isAdClass = cls =>
                    {
                        string simple = cls.Substring(cls.LastIndexOf('.') + 1);
                        return prefixes.Any(pr => cls.StartsWith(pr)) && Regex.IsMatch(simple, "(Ad|Banner|Native)\\w*(View|Layout)$|^Banner");
                    };
                    // A layout whose root is an ad view is a whole ad card (e.g. a list row inflated
                    // without a parent, so its own height is ignored): hide everything inside it too,
                    // then the row measures 0 high in any list.
                    Match first = tagRe.Match(text);
                    bool wholeAdLayout = first.Success && isAdClass(first.Groups[1].Value);
                    string updated = tagRe.Replace(text, m =>
                    {
                        string cls = m.Groups[1].Value;
                        bool ad = isAdClass(cls);
                        if (!ad && !wholeAdLayout)
                            return m.Value;
                        string attrs = m.Groups[2].Value;
                        if (!ad)
                        {
                            string hidden = SetAttr(attrs, "android:visibility", "gone");
                            return hidden == attrs ? m.Value : "<" + cls + hidden + m.Groups[3].Value + ">";
                        }
                        string before = attrs;
                        attrs = SetAttr(attrs, "android:visibility", "gone");
                        attrs = SetAttr(attrs, "android:layout_height", "0.0dp");
                        if (attrs == before)
                            return m.Value;
                        n++;
                        return "<" + cls + attrs + m.Groups[3].Value + ">";
                    });
                    if (n == 0)
                        continue;
                    string backup = Path.Combine(backupRoot, file.Substring(projectDir.Length + 1));
                    if (!File.Exists(FontTools.LongPath(backup)))
                    {
                        Directory.CreateDirectory(FontTools.LongPath(Path.GetDirectoryName(backup)));
                        File.Copy(FontTools.LongPath(file), FontTools.LongPath(backup));
                    }
                    File.WriteAllText(FontTools.LongPath(file), updated, new UTF8Encoding(false));
                    count += n;
                }
            return count;
        }

        static string SetAttr(string attrs, string name, string value)
        {
            var re = new Regex("\\s" + Regex.Escape(name) + "=\"[^\"]*\"");
            if (re.IsMatch(attrs))
                return re.Replace(attrs, " " + name + "=\"" + value + "\"", 1);
            return " " + name + "=\"" + value + "\"" + attrs;
        }

        /// <summary>Puts every backed-up smali file back and removes the backup.</summary>
        public static int Restore(string projectDir)
        {
            string backupRoot = Path.Combine(projectDir, BackupDirName);
            if (!Directory.Exists(backupRoot))
                return 0;
            int n = 0;
            foreach (string f in Directory.EnumerateFiles(backupRoot, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(f) == MarkerFile && Path.GetDirectoryName(f) == backupRoot)
                    continue;
                string dest = Path.Combine(projectDir, f.Substring(backupRoot.Length + 1));
                Directory.CreateDirectory(FontTools.LongPath(Path.GetDirectoryName(dest)));
                File.Copy(FontTools.LongPath(f), FontTools.LongPath(dest), true);
                n++;
            }
            Directory.Delete(backupRoot, true);
            return n;
        }
    }
}
