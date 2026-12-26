using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace APKEasyTool
{
    /// <summary>Java's keytool: checks and creates keystores. Passwords go through an environment variable, never the command line.</summary>
    public static class KeyTool
    {
        public class Info
        {
            public string Sha256 = "", Error = "";
        }

        static string Run(string program, string arguments, string password, out int exitCode)
        {
            var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            if (password != null)
                start.EnvironmentVariables["AET_KS_PASS"] = password;
            using (Process p = Process.Start(start))
            {
                Task<string> a = p.StandardOutput.ReadToEndAsync(), b = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000))
                {
                    p.Kill();
                    throw new TimeoutException("Java did not answer.");
                }
                Task.WaitAll(a, b);
                exitCode = p.ExitCode;
                return a.Result + "\n" + b.Result;
            }
        }

        /// <param name="java">the java program the tool uses, maybe just "java.exe"</param>
        static string Find(string java)
        {
            int code;
            Match home = Regex.Match(Run(java.Trim('"'), "-XshowSettings:properties -version", null, out code), @"java\.home = (.+)");
            string tool = home.Success ? Path.Combine(home.Groups[1].Value.Trim(), "bin", "keytool.exe") : "";
            if (!File.Exists(tool))
                throw new FileNotFoundException("keytool.exe was not found next to Java.");
            return tool;
        }

        const string English = "-J-Duser.language=en ";

        public static Info Inspect(string java, string keystore, string password)
        {
            int code;
            string text = Run(Find(java), English + "-list -v -keystore \"" + keystore + "\" -storepass:env AET_KS_PASS", password, out code);
            return Read(text, code);
        }

        public static Info Read(string text, int exitCode)
        {
            if (exitCode != 0)
                return new Info { Error = Regex.IsMatch(text, "password was incorrect|tampered", RegexOptions.IgnoreCase) ? "The password is wrong."
                    : text.Contains("Invalid keystore format") || text.Contains("Unrecognized keystore format") ? "This is not a keystore file." : "Java could not open this keystore:\n" + text.Trim() };
            int keys = Regex.Matches(text, @"Entry type: PrivateKeyEntry").Count;
            if (keys != 1)
                return new Info { Error = keys == 0 ? "There is no signing key in this file." : "This file holds " + keys + " keys. Only keystores with one key can be used here." };
            // The certificate right after the key is its own one; others in the chain follow.
            Match sha = Regex.Match(text.Substring(text.IndexOf("Entry type: PrivateKeyEntry")), @"SHA256: ([0-9A-F:]{95})");
            return sha.Success ? new Info { Sha256 = Normalize(sha.Groups[1].Value) } : new Info { Error = "The fingerprint of the key could not be read." };
        }

        public static string Normalize(string sha256)
        {
            return sha256.Replace(":", "").ToLowerInvariant();
        }

        public static void Create(string java, string keystore, string password, string owner)
        {
            int code;
            // Only plain characters: the name is a label inside the certificate.
            string name = Regex.Replace(owner, @"[^\w \-.]", "").Trim();
            string text = Run(Find(java), English + "-genkeypair -keystore \"" + keystore + "\" -storetype PKCS12 -storepass:env AET_KS_PASS -alias key0 -keyalg RSA -keysize 2048 -validity 14600 -dname \"CN=" +
                (name == "" ? "Android" : name) + "\"", password, out code);
            if (code != 0 || !File.Exists(keystore))
                throw new InvalidOperationException("The key could not be created:\n" + text.Trim());
        }
    }
}
