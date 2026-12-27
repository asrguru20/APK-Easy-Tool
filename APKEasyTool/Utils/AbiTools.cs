using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>Reads what is needed to make one APK per processor type: native libraries and the version code.</summary>
    public static class AbiTools
    {
        // Lowest version code first. Stores give a phone the highest code it can run, so 64-bit comes after 32-bit
        // (Cafe Bazaar requires arm64-v8a > armeabi-v7a).
        static readonly string[] Order = { "armeabi", "armeabi-v7a", "arm64-v8a", "x86", "x86_64" };
        static readonly Regex LibEntry = new Regex(@"^lib/([\w.\-]+)/(.+)$");

        /// <summary>processor type -> size of its libraries inside the APK, in version code order.</summary>
        public static List<KeyValuePair<string, long>> List(string apk)
        {
            var sizes = new Dictionary<string, long>();
            using (ZipArchive zip = ZipFile.OpenRead(apk))
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    Match m = LibEntry.Match(e.FullName);
                    if (!m.Success)
                        continue;
                    long n;
                    sizes.TryGetValue(m.Groups[1].Value, out n);
                    sizes[m.Groups[1].Value] = n + e.CompressedLength;
                }
            return sizes.Where(kv => Order.Contains(kv.Key)).OrderBy(kv => Array.IndexOf(Order, kv.Key)).ToList();
        }

        /// <summary>Every processor folder under lib/, also ones no store supports any more (mips ...).</summary>
        public static List<string> Folders(string apk)
        {
            using (ZipArchive zip = ZipFile.OpenRead(apk))
                return zip.Entries.Select(e => LibEntry.Match(e.FullName)).Where(m => m.Success)
                    .Select(m => m.Groups[1].Value).Distinct().ToList();
        }

        /// <summary>Libraries other processor types have but this one lacks: the app may crash there.</summary>
        public static List<string> MissingLibraries(string apk, string abi)
        {
            var mine = new HashSet<string>();
            var all = new HashSet<string>();
            using (ZipArchive zip = ZipFile.OpenRead(apk))
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    Match m = LibEntry.Match(e.FullName);
                    if (!m.Success || !Order.Contains(m.Groups[1].Value))
                        continue;
                    all.Add(m.Groups[2].Value);
                    if (m.Groups[1].Value == abi)
                        mine.Add(m.Groups[2].Value);
                }
            return all.Where(l => !mine.Contains(l)).OrderBy(l => l, StringComparer.Ordinal).ToList();
        }

        public static byte[] ReadManifest(string apk)
        {
            using (ZipArchive zip = ZipFile.OpenRead(apk))
            {
                ZipArchiveEntry e = zip.GetEntry("AndroidManifest.xml");
                if (e == null)
                    throw new InvalidDataException("AndroidManifest.xml not found in the APK.");
                using (Stream s = e.Open())
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        /// <summary>What the stores look at, read from the binary manifest.</summary>
        public class ManifestInfo
        {
            public int VersionCode, MinSdk = 1, TargetSdk;
            public int UnexportedFilters; // components with an intent filter but no android:exported (not installable from target 31)
            internal int VersionCodeAt = -1, TargetSdkAt = -1;
        }

        const uint AttrVersionCode = 0x0101021b, AttrMinSdk = 0x0101020c, AttrTargetSdk = 0x01010270, AttrExported = 0x01010010;
        static readonly string[] Components = { "activity", "activity-alias", "service", "receiver", "provider" };

        // Binary XML: chunks of [type u16][header size u16][size u32]: string pool 0x0001, resource map 0x0180
        // (attribute ids of the first strings of the pool), start tag 0x0102, end tag 0x0103.
        public static ManifestInfo Parse(byte[] b)
        {
            var info = new ManifestInfo();
            var strings = new List<string>();
            var ids = new List<uint>();
            string component = null;
            bool exported = false, filter = false;
            for (int pos = 8; pos + 8 <= b.Length;)
            {
                int type = BitConverter.ToUInt16(b, pos), header = BitConverter.ToUInt16(b, pos + 2), size = BitConverter.ToInt32(b, pos + 4);
                if (size < 8 || size > b.Length - pos)
                    break;
                if (type == 0x0001)
                    strings = ReadPool(b, pos, header);
                else if (type == 0x0180)
                    for (int i = 0; header + i * 4 + 4 <= size; i++)
                        ids.Add(BitConverter.ToUInt32(b, pos + header + i * 4));
                else if (type == 0x0102)
                {
                    int ext = pos + header, nameIndex = BitConverter.ToInt32(b, ext + 4);
                    string tag = nameIndex >= 0 && nameIndex < strings.Count ? strings[nameIndex] : "";
                    int first = ext + BitConverter.ToUInt16(b, ext + 8), step = BitConverter.ToUInt16(b, ext + 10), count = BitConverter.ToUInt16(b, ext + 12);
                    if (Components.Contains(tag))
                    {
                        component = tag;
                        exported = filter = false;
                    }
                    else if (tag == "intent-filter" && component != null)
                        filter = true;
                    for (int i = 0; i < count; i++)
                    {
                        int a = first + i * step; // namespace, name, raw value, [size u16, 0, type u8], data
                        int attr = BitConverter.ToInt32(b, a + 4), data = BitConverter.ToInt32(b, a + 16);
                        uint id = attr >= 0 && attr < ids.Count ? ids[attr] : 0;
                        bool number = b[a + 15] == 0x10 || b[a + 15] == 0x11;
                        if (id == AttrExported && tag == component)
                            exported = true;
                        else if (number && tag == "manifest" && id == AttrVersionCode)
                        {
                            info.VersionCode = data;
                            info.VersionCodeAt = a + 16;
                        }
                        else if (number && tag == "uses-sdk" && id == AttrMinSdk)
                            info.MinSdk = data;
                        else if (number && tag == "uses-sdk" && id == AttrTargetSdk)
                        {
                            info.TargetSdk = data;
                            info.TargetSdkAt = a + 16;
                        }
                    }
                }
                else if (type == 0x0103 && component != null)
                {
                    int nameIndex = BitConverter.ToInt32(b, pos + header + 4);
                    if (nameIndex >= 0 && nameIndex < strings.Count && strings[nameIndex] == component)
                    {
                        if (filter && !exported)
                            info.UnexportedFilters++;
                        component = null;
                    }
                }
                pos += size;
            }
            if (info.VersionCodeAt < 0)
                throw new InvalidDataException("The version code was not found in AndroidManifest.xml.");
            if (info.TargetSdkAt < 0)
                info.TargetSdk = info.MinSdk; // Android's own rule when it is not set
            return info;
        }

        static List<string> ReadPool(byte[] b, int pos, int header)
        {
            var list = new List<string>();
            int count = BitConverter.ToInt32(b, pos + 8), start = pos + BitConverter.ToInt32(b, pos + 20);
            bool utf8 = (BitConverter.ToInt32(b, pos + 16) & 0x100) != 0;
            for (int i = 0; i < count; i++)
            {
                int at = start + BitConverter.ToInt32(b, pos + header + i * 4);
                int length;
                if (utf8)
                {
                    at += (b[at] & 0x80) != 0 ? 2 : 1; // length in characters, not needed
                    length = b[at] & 0x7f;
                    if ((b[at++] & 0x80) != 0)
                        length = length << 8 | b[at++];
                    list.Add(Encoding.UTF8.GetString(b, at, length));
                }
                else
                {
                    length = BitConverter.ToUInt16(b, at);
                    at += 2;
                    if ((length & 0x8000) != 0)
                    {
                        length = (length & 0x7fff) << 16 | BitConverter.ToUInt16(b, at);
                        at += 2;
                    }
                    list.Add(Encoding.Unicode.GetString(b, at, length * 2));
                }
            }
            return list;
        }

        /// <summary>The manifest with other numbers in place; targetSdk 0 = leave it.</summary>
        public static byte[] Patch(byte[] manifest, int versionCode, int targetSdk)
        {
            ManifestInfo info = Parse(manifest);
            var copy = (byte[])manifest.Clone();
            BitConverter.GetBytes(versionCode).CopyTo(copy, info.VersionCodeAt);
            if (targetSdk > 0)
            {
                if (info.TargetSdkAt < 0)
                    throw new InvalidDataException("This app does not state a target SDK, so it can't be raised here.");
                BitConverter.GetBytes(targetSdk).CopyTo(copy, info.TargetSdkAt);
            }
            return copy;
        }

        /// <summary>
        /// Decompiled project: states android:exported="true" on components that have an intent filter but no such
        /// attribute. That is what older target SDKs assume for them, so nothing changes, but from target 31 on
        /// Android refuses to install the app without it. Returns how many were added.
        /// </summary>
        public static int AddMissingExported(string projectDir)
        {
            string path = Path.Combine(projectDir, "AndroidManifest.xml");
            string text = File.ReadAllText(path, Encoding.UTF8);
            int added = 0;
            string updated = Regex.Replace(text, @"<(activity-alias|activity|service|receiver|provider)\b(?:[^>]*/>|[^>]*>.*?</\1>)", m =>
            {
                string open = m.Value.Substring(0, m.Value.IndexOf('>') + 1);
                if (!m.Value.Contains("<intent-filter") || open.Contains("android:exported="))
                    return m.Value;
                added++;
                return m.Value.Insert(1 + m.Groups[1].Length, " android:exported=\"true\"");
            }, RegexOptions.Singleline);
            if (added > 0)
                File.WriteAllText(path, updated, new UTF8Encoding(false));
            return added;
        }

        /// <summary>
        /// Decompiled project: takes out <package> entries of <queries> whose name can't be a package ("my-app").
        /// No app can have such a name, so they do nothing, but the build stops on them. Returns the names.
        /// </summary>
        public static List<string> RemoveInvalidQueries(string projectDir)
        {
            var names = new List<string>();
            string path = Path.Combine(projectDir, "AndroidManifest.xml");
            if (!File.Exists(path))
                return names;
            string text = File.ReadAllText(path, Encoding.UTF8);
            string updated = Regex.Replace(text, @"[ \t]*<package\s+android:name=""([^""]*)""\s*/>[ \t]*\r?\n?", m =>
            {
                string name = m.Groups[1].Value;
                if (Regex.IsMatch(name, @"^[A-Za-z]\w*(\.[A-Za-z]\w*)*$") || name.StartsWith("@"))
                    return m.Value;
                names.Add(name);
                return "";
            });
            if (names.Count > 0)
                File.WriteAllText(path, updated, new UTF8Encoding(false));
            return names;
        }

        public static bool CanRaiseTarget(ManifestInfo info)
        {
            return info.TargetSdkAt >= 0 && info.UnexportedFilters == 0;
        }
    }
}
