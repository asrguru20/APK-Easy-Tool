using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    public class PhoneDevice
    {
        public string Serial = "", State = "", Model = "";
        public bool Ready { get { return State == "device"; } }
        public override string ToString() { return (Model == "" ? "Android device" : Model.Replace('_', ' ')) + "  (" + Serial + ")"; }
    }

    public class InstallProblem
    {
        public string Code = "", Text = "";
        public string Package = "";      // the installed app in the way, when adb names it
        public bool UninstallHelps;      // removing the installed app solves it
    }

    public class CrashReport
    {
        public string Title = "", Hint = "", Details = "";
    }

    /// <summary>Turns the output of adb into something a person can act on. No phone needed: works on text only.</summary>
    public static class PhoneTools
    {
        /// <summary>"com.x/.Main" out of what "cmd package resolve-activity --brief" prints; null when the app has no icon.</summary>
        public static string LauncherActivity(string output, string package)
        {
            Match m = Regex.Match(output ?? "", @"^\s*(" + Regex.Escape(package) + @"/[\w.$]+)\s*$", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value : null;
        }

        public static List<PhoneDevice> ParseDevices(string output)
        {
            var list = new List<PhoneDevice>();
            foreach (string line in Lines(output))
            {
                Match m = Regex.Match(line, @"^(\S+)\s+(device|unauthorized|offline|authorizing|connecting|recovery|sideload|bootloader|no permissions)\b(.*)$");
                if (!m.Success)
                    continue;
                Match model = Regex.Match(m.Groups[3].Value, @"\bmodel:(\S+)");
                list.Add(new PhoneDevice { Serial = m.Groups[1].Value, State = m.Groups[2].Value, Model = model.Success ? model.Groups[1].Value : "" });
            }
            return list;
        }

        /// <summary>Why no phone can be used, or null when at least one is ready.</summary>
        public static string NoDeviceReason(List<PhoneDevice> devices)
        {
            if (devices.Any(d => d.Ready))
                return null;
            if (devices.Any(d => d.State == "unauthorized" || d.State == "authorizing"))
                return "The phone has not allowed this computer yet.\n\nUnlock the phone and tap Allow on \"Allow USB debugging?\". No question on the screen? Unplug the cable and plug it in again.";
            if (devices.Count > 0)
                return "The phone is connected but not ready (" + devices[0].State + ").\n\nUnplug the cable, plug it in again and unlock the phone.";
            return "No phone was found.\n\n1. Connect the phone with a USB cable that also carries data.\n2. On the phone turn on Developer options > USB debugging.\n3. Unlock the phone and tap Allow.";
        }

        static readonly string[][] InstallReasons =
        {
            new[] { "INSTALL_FAILED_UPDATE_INCOMPATIBLE", "The same app is already on the phone, signed with another key (for example the original from the store). Android can't put one over the other.\n\nUninstall the app on the phone first, or give yours another package name in Edit app.", "u" },
            new[] { "INSTALL_PARSE_FAILED_INCONSISTENT_CERTIFICATES", "The app on the phone is signed with another key.\n\nUninstall it first, or give yours another package name in Edit app.", "u" },
            new[] { "INSTALL_FAILED_SHARED_USER_INCOMPATIBLE", "This app shares its data with another app of the same developer that is signed with another key. It can only be installed when that other app is removed too.", "" },
            new[] { "INSTALL_FAILED_VERSION_DOWNGRADE", "A newer version of this app is already on the phone.\n\nUninstall it first, or build with a higher version code.", "u" },
            new[] { "INSTALL_FAILED_DUPLICATE_PERMISSION", "Another app on the phone already uses a permission name of this app. Usually that is the original app.\n\nUninstall that app, or change the package name in Edit app so the permission names change too.", "" },
            new[] { "INSTALL_FAILED_CONFLICTING_PROVIDER", "Another app on the phone already uses an internal name (provider) of this app. Usually that is the original app.\n\nUninstall that app, or change the package name in Edit app.", "" },
            new[] { "INSTALL_FAILED_INSUFFICIENT_STORAGE", "The phone has not enough free space. Free some space and try again.", "" },
            new[] { "INSTALL_FAILED_NO_MATCHING_ABIS", "This APK was made for another processor type than this phone has.\n\nInstall the APK for the other type (arm64-v8a for new phones, armeabi-v7a for old ones) or the complete APK.", "" },
            new[] { "INSTALL_FAILED_OLDER_SDK", "The Android version of this phone is too old for this app.", "" },
            new[] { "INSTALL_FAILED_DEPRECATED_SDK_VERSION", "This app was made for a very old Android version (target SDK), which new phones refuse.\n\nRaise the target SDK: Split APK, stores, phone > Prepare for Cafe Bazaar / Myket.", "" },
            new[] { "INSTALL_FAILED_MISSING_SPLIT", "This is only one part of a split app.\n\nUse the complete .apks / .xapk file and merge it first (Split APK button).", "" },
            new[] { "INSTALL_FAILED_USER_RESTRICTED", "The phone refused the installation.\n\nLook at the phone: confirm the question on its screen. Xiaomi / Redmi / POCO: turn on Developer options > Install via USB.", "" },
            new[] { "INSTALL_FAILED_ABORTED", "The installation was cancelled on the phone. Try again and confirm it on the phone's screen.", "" },
            new[] { "INSTALL_FAILED_VERIFICATION_FAILURE", "Google Play Protect or the phone's own check blocked the app. Look at the phone's screen for its question.", "" },
            new[] { "INSTALL_FAILED_TEST_ONLY", "The app is marked as a test version (android:testOnly=\"true\" in AndroidManifest.xml). Remove that and compile again.", "" },
            new[] { "INSTALL_FAILED_MISSING_SHARED_LIBRARY", "The app needs a system library this phone doesn't have.", "" },
            new[] { "INSTALL_FAILED_DEXOPT", "The phone could not process the app's code. Try to compile the app again.", "" },
            new[] { "INSTALL_PARSE_FAILED_NO_CERTIFICATES", "The APK is not signed, or was changed after signing.\n\nTurn on \"Sign APK\" and compile again.", "" },
            new[] { "INSTALL_FAILED_INVALID_APK", "The APK file is damaged or incomplete. Compile it again.", "" },
            new[] { "INSTALL_PARSE_FAILED_NOT_APK", "The file is not a valid APK. Compile it again.", "" },
        };

        /// <summary>Explains a failed "adb install". Never null.</summary>
        public static InstallProblem ExplainInstall(string output)
        {
            output = output ?? "";
            var p = new InstallProblem();
            Match code = Regex.Match(output, @"\bINSTALL_[A-Z_]+[A-Z]");
            p.Code = code.Value;
            // Messages inside the failure say more than its code.
            if (Regex.IsMatch(output, @"resources\.arsc .*(uncompressed|aligned)", RegexOptions.IgnoreCase))
                p.Text = "The file resources.arsc inside the APK is compressed or not aligned, which Android 11 and up refuse.\n\nTurn on \"Zipalign\" and \"Sign APK\" and compile again.";
            else if (output.Contains("android:exported"))
                p.Text = "A part of the app lacks android:exported in AndroidManifest.xml, which is needed from target SDK 31.\n\nUse \"Split APK, stores, phone > Compile, then prepare\": it adds what is missing.";
            else if (Regex.IsMatch(output, @"no devices/emulators found|device '.*' not found"))
                p.Text = NoDeviceReason(new List<PhoneDevice>());
            else if (output.Contains("device unauthorized"))
                p.Text = NoDeviceReason(new List<PhoneDevice> { new PhoneDevice { State = "unauthorized" } });
            else if (output.Contains("device offline"))
                p.Text = NoDeviceReason(new List<PhoneDevice> { new PhoneDevice { State = "offline" } });
            else
            {
                string[] r = InstallReasons.FirstOrDefault(x => x[0] == p.Code);
                if (r != null)
                {
                    p.Text = r[1];
                    p.UninstallHelps = r[2] == "u";
                }
                else if (p.Code.StartsWith("INSTALL_PARSE_FAILED"))
                    p.Text = "Android can't read this APK. Something in AndroidManifest.xml or in the file itself is wrong.\n\nThe log has the exact message.";
                else
                    p.Text = "The phone refused the app. The log has the exact message.";
            }
            Match pkg = Regex.Match(output, @"(?:Existing package|for package|already owned by|[Pp]ackage) ([a-zA-Z][\w]*(?:\.[\w]+)+)");
            if (pkg.Success)
                p.Package = pkg.Groups[1].Value;
            return p;
        }

        // "12-26 03:19:06.123  1234  1234 E AndroidRuntime: text"
        static readonly Regex LogLine = new Regex(@"^\d\d-\d\d \d\d:\d\d:\d\d\.\d+\s+(\d+)\s+(\d+) ([VDIWEFA]) ([^:]*?)\s*: ?(.*)$");

        /// <summary>The last crash of the package in "logcat -v threadtime" output; null when there is none.</summary>
        public static CrashReport FindCrash(string log, string package)
        {
            var lines = Lines(log).Select(l => LogLine.Match(l)).Where(m => m.Success).ToList();
            CrashReport java = JavaCrash(lines, package);
            return java ?? NativeCrash(lines, package) ?? NotResponding(lines, package);
        }

        static bool IsProcess(string name, string package)
        {
            return name == package || name.StartsWith(package + ":"); // "pkg:service" is a process of the same app
        }

        static CrashReport JavaCrash(List<Match> lines, string package)
        {
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                Match owner = Regex.Match(lines[i].Groups[5].Value, @"^Process: (\S+), PID: \d+");
                if (!owner.Success || lines[i].Groups[4].Value != "AndroidRuntime" || !IsProcess(owner.Groups[1].Value, package))
                    continue;
                string pid = lines[i].Groups[1].Value;
                var stack = new List<string>();
                for (int j = i + 1; j < lines.Count; j++)
                {
                    if (lines[j].Groups[4].Value != "AndroidRuntime" || lines[j].Groups[1].Value != pid)
                        continue;
                    if (lines[j].Groups[5].Value.StartsWith("FATAL EXCEPTION"))
                        break;
                    stack.Add(lines[j].Groups[5].Value);
                }
                if (stack.Count == 0)
                    continue;
                // The innermost cause is the real one; "Unable to start activity ..." around it only says where.
                string cause = stack.LastOrDefault(s => s.TrimStart().StartsWith("Caused by: "));
                cause = cause == null ? stack[0].Trim() : cause.Trim().Substring("Caused by: ".Length);
                return new CrashReport { Title = cause, Hint = JavaHint(String.Join("\n", stack), cause), Details = String.Join("\r\n", stack) };
            }
            return null;
        }

        static readonly string[][] CrashReasons =
        {
            new[] { @"FLAG_IMMUTABLE", "The app was not made for its target SDK: from 31 on, notifications need a setting this version lacks.\n\nKeep the original target SDK, or ask the developer for a newer version." },
            new[] { @"RECEIVER_EXPORTED", "The app was not made for its target SDK: 34 needs a setting this version lacks.\n\nKeep the original target SDK, or use a newer version of the app." },
            new[] { @"ForegroundServiceType|Starting FGS", "The app was not made for its target SDK: 34 needs a declared type for its background service.\n\nKeep the original target SDK, or use a newer version of the app." },
            new[] { @"No drawer view found with gravity", "The app opens its side menu from a fixed side and can't handle a right-to-left layout.\n\nEdit app: untick \"Right-to-left layout\", save, compile and test again." },
            new[] { @"UnknownFormatConversion|MissingFormatArgument|IllegalFormat|DuplicateFormatFlags|FormatFlagsConversion", "A translated text has a broken placeholder (%s, %d, %1$s ...).\n\nOpen Edit app > Review translation: it lists those texts." },
            new[] { @"UnsatisfiedLinkError|couldn't find DSO|dlopen failed", "A native library (.so) is missing for this phone's processor.\n\nInstall the APK for the other processor type or the complete APK. With a split app, merge all its parts first." },
            new[] { @"VerifyError|LinkageError|IncompatibleClassChangeError", "Android refuses a piece of changed code.\n\nIf ads were removed: Edit app > Ads and payments > Restore original code, compile and test again." },
            new[] { @"Resources\$NotFoundException", "The app looks for a text, picture or layout that is not in the APK.\n\nWith a split app, merge all its parts before decompiling. Otherwise undo the last change (icon, fonts, layout) and test again." },
            new[] { @"ClassNotFoundException|NoClassDefFoundError", "The app looks for a piece of code that is not in the APK.\n\nWith a split app, merge all its parts first. If the package name was changed, test once with the original name." },
            new[] { @"InflateException", "A screen could not be built from its layout.\n\nUndo the last change to layouts (right-to-left, ads, fonts) and test again." },
            new[] { @"SecurityException", "Android or another service refused something the app asked for. That happens when the signing key or the package name is not the original one." },
            new[] { @"OutOfMemoryError", "The phone ran out of memory for this app." },
            new[] { @"NumberFormatException", "The app tried to read a text as a number. A translated value that the app uses in its code can cause this: look at the last lists (arrays:) you translated." },
            new[] { @"NullPointerException", "The app expected something that was not there. The log below shows where.\n\nUndo the last change (ads, layout, texts) and test again to find the one that causes it." },
        };

        static string JavaHint(string stack, string cause)
        {
            // The cause itself first: an outer exception often only repeats a general one.
            foreach (string text in new[] { cause, stack })
                foreach (string[] r in CrashReasons)
                    if (Regex.IsMatch(text, r[0]))
                        return r[1];
            return "The log below shows where it happened. Undo your last change and test again; if the original app crashes too, the cause is not in your changes.";
        }

        static CrashReport NativeCrash(List<Match> lines, string package)
        {
            int at = lines.FindLastIndex(m =>
            {
                Match p = Regex.Match(m.Groups[5].Value, @">>> (\S+) <<<");
                return p.Success && IsProcess(p.Groups[1].Value, package);
            });
            if (at < 0)
                return null;
            string pid = lines[at].Groups[1].Value;
            var dump = lines.Skip(at).Where(m => m.Groups[1].Value == pid).Select(m => m.Groups[5].Value).ToList();
            string signal = dump.FirstOrDefault(l => l.StartsWith("signal ")) ?? "native crash";
            string abort = dump.FirstOrDefault(l => l.StartsWith("Abort message"));
            string lib = dump.Select(l => Regex.Match(l, @"#\d+ pc \S+\s+(\S+\.so)")).Where(m => m.Success).Select(m => m.Groups[1].Value)
                .FirstOrDefault(l => !l.StartsWith("/apex/") && !l.StartsWith("/system/"));
            return new CrashReport
            {
                Title = abort ?? signal,
                Hint = "The crash is inside a native library" + (lib == null ? "" : " (" + lib.Substring(lib.LastIndexOfAny(new[] { '/', '!' }) + 1) + ")") +
                    ", not in the texts or layouts. Some apps also stop themselves this way when they were changed.",
                Details = String.Join("\r\n", dump)
            };
        }

        static CrashReport NotResponding(List<Match> lines, string package)
        {
            int at = lines.FindLastIndex(m => Regex.IsMatch(m.Groups[5].Value, @"^ANR in " + Regex.Escape(package) + @"(\s|:|$)"));
            if (at < 0)
                return null;
            return new CrashReport
            {
                Title = "The app stopped responding",
                Hint = "It did not crash, but hung for several seconds. Try again; if it always hangs at the same place, undo your last change and test again.",
                Details = String.Join("\r\n", lines.Skip(at).Take(40).Select(m => m.Groups[5].Value))
            };
        }

        static IEnumerable<string> Lines(string s)
        {
            return (s ?? "").Split('\n').Select(l => l.TrimEnd('\r'));
        }
    }
}
