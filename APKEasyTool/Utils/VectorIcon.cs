using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace APKEasyTool
{
    /// <summary>
    /// Draws an app icon that exists only as XML: an adaptive icon whose layers are
    /// VectorDrawables (paths), colors or gradients. The binary XML is read with
    /// "aapt2 dump xmltree" and resource ids are resolved with "aapt2 dump resources".
    /// Good enough for a preview; unsupported details (clip paths, trim) are ignored.
    /// </summary>
    public static class VectorIcon
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        class Node
        {
            public string Name;
            public Dictionary<string, string> Attrs = new Dictionary<string, string>();
            public List<Node> Children = new List<Node>();
            public Dictionary<string, Node> Inline = new Dictionary<string, Node>(); // <aapt:attr name="android:fillColor"><gradient/>
            public string Attr(string n) { string v; return Attrs.TryGetValue(n, out v) ? v : null; }
            public float Num(string n, float def) { float f; string v = Attr(n); return v != null && float.TryParse(v, NumberStyles.Float, Inv, out f) ? f : def; }
        }

        /// <summary>Where layers, vectors and colors come from.</summary>
        class Source
        {
            public Func<string, Node> Load;     // "@0x7f08..." or "@drawable/x" -> parsed XML, or null
            public Func<string, string> Value;  // color reference -> "#aarrggbb", or null
        }

        class Resources
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>();   // 0x7f08... -> res/drawable/x.xml
            public Dictionary<string, string> Values = new Dictionary<string, string>();  // 0x7f06... -> #ffrrggbb
        }

        static string Run(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                Task<string> o = p.StandardOutput.ReadToEndAsync();
                Task<string> e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } }
                Task.WaitAll(new Task[] { o, e }, 5000);
                return o.IsCompleted ? o.Result : "";
            }
        }

        static Resources ReadResources(string aapt2, string apk)
        {
            var r = new Resources();
            string current = null;
            foreach (string raw in Run(aapt2, "dump resources \"" + apk + "\"").Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                Match m = Regex.Match(line, @"^\s*resource (0x[0-9a-f]{8}) ");
                if (m.Success) { current = m.Groups[1].Value; continue; }
                if (current == null)
                    continue;
                m = Regex.Match(line, @"^\s+\(([^)]*)\) (.*)$");
                if (!m.Success)
                    continue;
                string value = m.Groups[2].Value.Trim();
                bool defaultConfig = m.Groups[1].Value == "";
                Match f = Regex.Match(value, @"^\(file\) (\S+)");
                if (f.Success)
                {
                    // prefer the default configuration, else the first one listed
                    if (defaultConfig || !r.Files.ContainsKey(current))
                        r.Files[current] = f.Groups[1].Value;
                }
                else if (Regex.IsMatch(value, "^#[0-9a-fA-F]{6,8}$") && (defaultConfig || !r.Values.ContainsKey(current)))
                    r.Values[current] = value;
            }
            return r;
        }

        static Node ReadXml(string aapt2, string apk, string file)
        {
            List<Node> one = ReadXmlMany(aapt2, apk, new List<string> { file });
            return one.Count == 1 ? one[0] : null;
        }

        /// <summary>
        /// Parses several binary XML files with a single aapt2 run (each aapt2 start reads the whole
        /// APK, ~1 s for a big one, so one call per file made Duolingo's icon take 26 s). Every file's
        /// dump starts at column 0. Returns one root per file in order, or an empty list when the
        /// count doesn't match (a file failed), so the caller falls back to one call per file.
        /// </summary>
        static List<Node> ReadXmlMany(string aapt2, string apk, List<string> files)
        {
            var roots = new List<Node>();
            List<KeyValuePair<int, Node>> stack = null;
            string args = "dump xmltree \"" + apk + "\"" + String.Concat(files.Select(f => " --file \"" + f + "\""));
            foreach (string raw in Run(aapt2, args).Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Trim() == "")
                    continue;
                int indent = line.Length - line.TrimStart().Length;
                string t = line.Trim();
                if (indent == 0)
                {
                    // first line of the next file
                    var root = new Node { Name = "#root" };
                    roots.Add(root);
                    stack = new List<KeyValuePair<int, Node>> { new KeyValuePair<int, Node>(-1, root) };
                }
                if (stack == null)
                    continue;
                if (t.StartsWith("E: "))
                {
                    var node = new Node { Name = Regex.Match(t, @"^E: (\S+)").Groups[1].Value };
                    while (stack.Count > 1 && stack[stack.Count - 1].Key >= indent)
                        stack.RemoveAt(stack.Count - 1);
                    stack[stack.Count - 1].Value.Children.Add(node);
                    stack.Add(new KeyValuePair<int, Node>(indent, node));
                }
                else if (t.StartsWith("A: "))
                {
                    Match m = Regex.Match(t, @"^A: (?:[^:]*:)*?(?:http://schemas\.android\.com/[^:]+:)?([A-Za-z]+)(?:\(0x[0-9a-f]+\))?=(.*)$");
                    if (!m.Success)
                        continue;
                    string v = m.Groups[2].Value;
                    Match q = Regex.Match(v, "^\"(.*)\" \\(Raw:");
                    if (q.Success) v = q.Groups[1].Value;
                    else if (v.StartsWith("\"") && v.EndsWith("\"")) v = v.Substring(1, v.Length - 2);
                    v = Regex.Replace(v, "(dp|dip|px)$", "");
                    // attributes belong to the deepest open element
                    stack[stack.Count - 1].Value.Attrs[m.Groups[1].Value] = v;
                }
            }
            if (roots.Count != files.Count)
                return new List<Node>();
            return roots.Select(r => r.Children.FirstOrDefault()).ToList();
        }

        // All "@0x..." references in a parsed file (layers, fills, gradients).
        static IEnumerable<string> References(Node n)
        {
            if (n == null)
                yield break;
            foreach (string v in n.Attrs.Values)
                if (v.StartsWith("@0x"))
                    yield return v.Substring(1);
            foreach (Node c in n.Children)
                foreach (string r in References(c))
                    yield return r;
        }

        /// <summary>Renders the icon at size x size pixels, or returns null.</summary>
        public static Image Render(string aapt2, string apk, string iconXml, int size)
        {
            Resources res = ReadResources(aapt2, apk);
            // Load the icon and everything it references level by level: one aapt2 call per level.
            var cache = new Dictionary<string, Node>();
            var level = new List<string> { iconXml };
            for (int depth = 0; depth < 6 && level.Count > 0; depth++)
            {
                List<Node> nodes = ReadXmlMany(aapt2, apk, level);
                if (nodes.Count != level.Count)
                    nodes = level.Select(f => ReadXml(aapt2, apk, f)).ToList(); // a file failed: one by one
                for (int i = 0; i < level.Count; i++)
                    cache[level[i]] = nodes[i];
                level = nodes.SelectMany(References).Distinct()
                    .Select(id => { string f; return res.Files.TryGetValue(id, out f) ? f : null; })
                    .Where(f => f != null && f.EndsWith(".xml") && !cache.ContainsKey(f)).Distinct().ToList();
            }
            var src = new Source
            {
                Load = r =>
                {
                    string file;
                    if (r == null || !res.Files.TryGetValue(r.TrimStart('@'), out file) || !file.EndsWith(".xml"))
                        return null;
                    Node n;
                    if (!cache.TryGetValue(file, out n))
                        cache[file] = n = ReadXml(aapt2, apk, file);
                    return n;
                },
                Value = r =>
                {
                    string v;
                    return r != null && res.Values.TryGetValue(r.TrimStart('@'), out v) ? v : null;
                }
            };
            Node icon;
            cache.TryGetValue(iconXml, out icon);
            return Draw(src, icon, size);
        }

        /// <summary>
        /// Same, from a decompiled (apktool) project: iconRef is the manifest value, e.g. "@mipmap/app_icon".
        /// Returns null when the icon is not XML-only.
        /// </summary>
        public static Image RenderProject(string projectDir, string iconRef, int size)
        {
            string res = System.IO.Path.Combine(projectDir, "res");
            var colors = new Dictionary<string, string>();
            foreach (string dir in new[] { "values" })
            {
                string f = System.IO.Path.Combine(res, dir, "colors.xml");
                if (System.IO.File.Exists(f))
                    foreach (Match m in Regex.Matches(System.IO.File.ReadAllText(f), @"<color name=""([^""]+)"">([^<]+)</color>"))
                        colors[m.Groups[1].Value] = m.Groups[2].Value.Trim();
            }
            var src = new Source
            {
                Load = r => LoadProjectXml(res, r),
                Value = r =>
                {
                    if (r == null) return null;
                    if (r == "@android:color/white") return "#ffffffff";
                    if (r == "@android:color/black") return "#ff000000";
                    if (r == "@android:color/transparent") return "#00000000";
                    string v;
                    return r.StartsWith("@color/") && colors.TryGetValue(r.Substring(7), out v) ? v : null;
                }
            };
            Node icon = LoadProjectXml(res, iconRef);
            return icon == null ? null : Draw(src, icon, size);
        }

        // "@drawable/x" / "@mipmap/x" -> res/<type>[-qualifiers]/x.xml (plain qualifier first)
        static Node LoadProjectXml(string res, string reference)
        {
            if (reference == null)
                return null;
            Match m = Regex.Match(reference, @"^@(drawable|mipmap|color)/(.+)$");
            if (!m.Success || !System.IO.Directory.Exists(res))
                return null;
            var dirs = System.IO.Directory.GetDirectories(res, m.Groups[1].Value + "*")
                .OrderBy(d => System.IO.Path.GetFileName(d) == m.Groups[1].Value ? 0 : System.IO.Path.GetFileName(d).Contains("anydpi") ? 1 : 2);
            foreach (string d in dirs)
            {
                string f = System.IO.Path.Combine(d, m.Groups[2].Value + ".xml");
                if (System.IO.File.Exists(f))
                {
                    var doc = new System.Xml.XmlDocument();
                    doc.Load(f);
                    return FromXml(doc.DocumentElement);
                }
            }
            return null;
        }

        static Node FromXml(System.Xml.XmlElement e)
        {
            var n = new Node { Name = e.LocalName };
            foreach (System.Xml.XmlAttribute a in e.Attributes)
                if (a.Prefix != "xmlns" && a.Name != "xmlns")
                    n.Attrs[a.LocalName] = Regex.Replace(a.Value, "(dp|dip|px)$", "");
            foreach (System.Xml.XmlNode c in e.ChildNodes)
            {
                var ce = c as System.Xml.XmlElement;
                if (ce == null)
                    continue;
                if (ce.LocalName == "attr" && ce.Prefix == "aapt")
                {
                    var inner = ce.ChildNodes.OfType<System.Xml.XmlElement>().FirstOrDefault();
                    if (inner != null)
                        n.Inline[ce.GetAttribute("name").Split(':').Last()] = FromXml(inner);
                    continue;
                }
                n.Children.Add(FromXml(ce));
            }
            return n;
        }

        static Image Draw(Source src, Node icon, int size)
        {
            if (icon == null)
                return null;

            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                if (icon.Name == "adaptive-icon")
                {
                    // Layers are 108x108dp; the launcher shows the middle 72x72dp in a mask.
                    using (var mask = RoundRect(new RectangleF(0, 0, size, size), size * 0.22f))
                    {
                        g.SetClip(mask);
                        float scale = size / 72f;
                        var state = g.Save();
                        g.TranslateTransform(-18 * scale, -18 * scale);
                        foreach (string layer in new[] { "background", "foreground" })
                        {
                            Node l = icon.Children.FirstOrDefault(c => c.Name == layer);
                            if (l != null)
                                DrawDrawable(g, src, l.Attr("drawable"), new RectangleF(0, 0, 108 * scale, 108 * scale), 0);
                        }
                        g.Restore(state);
                    }
                }
                else
                {
                    DrawNode(g, src, icon, new RectangleF(0, 0, size, size), 0);
                }
            }
            return bmp;
        }

        static void DrawDrawable(Graphics g, Source src, string reference, RectangleF box, int depth)
        {
            if (reference == null || depth > 4)
                return;
            Color c;
            if (TryColor(src, reference, out c))
            {
                using (var b = new SolidBrush(c)) g.FillRectangle(b, box);
                return;
            }
            Node n = src.Load(reference);
            if (n != null)
                DrawNode(g, src, n, box, depth + 1);
        }

        static void DrawNode(Graphics g, Source src, Node n, RectangleF box, int depth)
        {
            if (n == null)
                return;
            if (n.Name == "vector")
            {
                float vw = n.Num("viewportWidth", 24), vh = n.Num("viewportHeight", 24);
                var state = g.Save();
                g.TranslateTransform(box.X, box.Y);
                g.ScaleTransform(box.Width / vw, box.Height / vh);
                foreach (Node c in n.Children)
                    DrawVectorChild(g, src, c);
                g.Restore(state);
            }
            else if (n.Name == "inset" || n.Name == "layer-list" || n.Name == "item")
            {
                string d = n.Attr("drawable");
                if (d != null)
                    DrawDrawable(g, src, d, box, depth);
                foreach (Node c in n.Children)
                    DrawNode(g, src, c, box, depth);
            }
            else if (n.Name == "shape")
            {
                Node solid = n.Children.FirstOrDefault(c => c.Name == "solid");
                Color c2;
                if (solid != null && TryColor(src, solid.Attr("color"), out c2))
                    using (var b = new SolidBrush(c2)) g.FillRectangle(b, box);
            }
            else if (n.Name == "color")
            {
                Color c3;
                if (TryColor(src, n.Attr("color"), out c3))
                    using (var b = new SolidBrush(c3)) g.FillRectangle(b, box);
            }
            else if (n.Name == "bitmap")
            {
                // bitmap drawables wrap a png/webp: handled by ApkIcon's file lookup; skip here
            }
        }

        static void DrawVectorChild(Graphics g, Source src, Node n)
        {
            if (n.Name == "group")
            {
                var state = g.Save();
                float px = n.Num("pivotX", 0), py = n.Num("pivotY", 0);
                g.TranslateTransform(n.Num("translateX", 0) + px, n.Num("translateY", 0) + py);
                g.RotateTransform(n.Num("rotation", 0));
                g.ScaleTransform(n.Num("scaleX", 1), n.Num("scaleY", 1));
                g.TranslateTransform(-px, -py);
                foreach (Node c in n.Children)
                    DrawVectorChild(g, src, c);
                g.Restore(state);
            }
            else if (n.Name == "path")
            {
                string data = n.Attr("pathData");
                if (String.IsNullOrEmpty(data))
                    return;
                GraphicsPath path;
                try { path = PathParser.Parse(data); }
                catch { return; }
                using (path)
                {
                    path.FillMode = n.Attr("fillType") == "1" || n.Attr("fillType") == "evenOdd" ? FillMode.Alternate : FillMode.Winding;
                    float fillAlpha = n.Num("fillAlpha", 1);
                    using (Brush fill = MakeBrush(src, n.Attr("fillColor"), fillAlpha, n.Inline.ContainsKey("fillColor") ? n.Inline["fillColor"] : null))
                        if (fill != null)
                            g.FillPath(fill, path);
                    float sw = n.Num("strokeWidth", 0);
                    Color sc;
                    if (sw > 0 && TryColor(src, n.Attr("strokeColor"), out sc))
                        using (var pen = new Pen(Color.FromArgb((int)(sc.A * n.Num("strokeAlpha", 1)), sc), sw))
                            g.DrawPath(pen, path);
                }
            }
        }

        static Brush MakeBrush(Source src, string value, float alpha, Node inline)
        {
            if (value == null && inline == null)
                return null;
            Color c;
            if (value != null && TryColor(src, value, out c))
                return new SolidBrush(Color.FromArgb((int)(c.A * alpha), c));
            {
                Node gr = inline ?? (value != null && value.StartsWith("@") ? src.Load(value) : null);
                if (gr != null && gr.Name == "gradient")
                {
                    var stops = gr.Children.Where(i => i.Name == "item").Select(i =>
                    {
                        Color ic; TryColor(src, i.Attr("color"), out ic);
                        return new KeyValuePair<float, Color>(i.Num("offset", 0), ic);
                    }).OrderBy(s => s.Key).ToList();
                    if (stops.Count == 0)
                    {
                        Color sc2, ec;
                        if (TryColor(src, gr.Attr("startColor"), out sc2) && TryColor(src, gr.Attr("endColor"), out ec))
                            stops = new List<KeyValuePair<float, Color>> { new KeyValuePair<float, Color>(0, sc2), new KeyValuePair<float, Color>(1, ec) };
                    }
                    if (stops.Count == 0)
                        return null;
                    if (gr.Attr("type") == "0" || gr.Attr("type") == null || gr.Attr("type") == "linear")
                    {
                        var p1 = new PointF(gr.Num("startX", 0), gr.Num("startY", 0));
                        var p2 = new PointF(gr.Num("endX", 1), gr.Num("endY", 1));
                        if (p1 == p2) p2 = new PointF(p1.X + 1, p1.Y);
                        var lg = new LinearGradientBrush(p1, p2, stops[0].Value, stops[stops.Count - 1].Value) { WrapMode = WrapMode.TileFlipXY };
                        if (stops.Count > 2)
                            lg.InterpolationColors = new ColorBlend
                            {
                                Colors = stops.Select(s => s.Value).ToArray(),
                                Positions = Normalize(stops.Select(s => s.Key).ToArray())
                            };
                        return lg;
                    }
                    return new SolidBrush(stops[0].Value); // radial/sweep: first color
                }
            }
            return null;
        }

        static float[] Normalize(float[] p)
        {
            p[0] = 0;
            p[p.Length - 1] = 1;
            return p;
        }

        static bool TryColor(Source src, string value, out Color c)
        {
            c = Color.Empty;
            if (value == null)
                return false;
            string v = value;
            for (int i = 0; i < 4 && v.StartsWith("@"); i++)
            {
                string resolved = src.Value(v);
                if (resolved == null)
                    return false;
                v = resolved;
            }
            Match m = Regex.Match(v, "^#([0-9a-fA-F]{8}|[0-9a-fA-F]{6})$");
            if (!m.Success)
                return false;
            string h = m.Groups[1].Value;
            if (h.Length == 6) h = "ff" + h;
            c = Color.FromArgb(int.Parse(h.Substring(0, 2), NumberStyles.HexNumber), int.Parse(h.Substring(2, 2), NumberStyles.HexNumber),
                int.Parse(h.Substring(4, 2), NumberStyles.HexNumber), int.Parse(h.Substring(6, 2), NumberStyles.HexNumber));
            return true;
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>SVG/VectorDrawable path data (M L H V C S Q T A Z, absolute and relative) to a GraphicsPath.</summary>
    public static class PathParser
    {
        public static GraphicsPath Parse(string d)
        {
            var path = new GraphicsPath();
            var tokens = Regex.Matches(d, @"[A-Za-z]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?").Cast<Match>().Select(m => m.Value).ToList();
            int i = 0;
            char cmd = ' ';
            PointF cur = new PointF(0, 0), start = cur, lastCtrl = cur;
            char prevCmd = ' ';
            Func<float> num = () => float.Parse(tokens[i++], NumberStyles.Float, CultureInfo.InvariantCulture);
            while (i < tokens.Count)
            {
                if (char.IsLetter(tokens[i][0]))
                    cmd = tokens[i++][0];
                else if (cmd == ' ')
                    throw new FormatException("path data");
                bool rel = char.IsLower(cmd);
                float ox = rel ? cur.X : 0, oy = rel ? cur.Y : 0;
                switch (char.ToUpper(cmd))
                {
                    case 'M':
                        cur = new PointF(num() + ox, num() + oy);
                        path.StartFigure();
                        start = cur;
                        cmd = rel ? 'l' : 'L'; // following pairs are lines
                        break;
                    case 'L':
                        { var p = new PointF(num() + ox, num() + oy); path.AddLine(cur, p); cur = p; }
                        break;
                    case 'H':
                        { var p = new PointF(num() + ox, cur.Y); path.AddLine(cur, p); cur = p; }
                        break;
                    case 'V':
                        { var p = new PointF(cur.X, num() + oy); path.AddLine(cur, p); cur = p; }
                        break;
                    case 'C':
                        {
                            var c1 = new PointF(num() + ox, num() + oy); var c2 = new PointF(num() + ox, num() + oy); var p = new PointF(num() + ox, num() + oy);
                            path.AddBezier(cur, c1, c2, p); lastCtrl = c2; cur = p;
                        }
                        break;
                    case 'S':
                        {
                            PointF c1 = "CcSs".IndexOf(prevCmd) >= 0 ? new PointF(2 * cur.X - lastCtrl.X, 2 * cur.Y - lastCtrl.Y) : cur;
                            var c2 = new PointF(num() + ox, num() + oy); var p = new PointF(num() + ox, num() + oy);
                            path.AddBezier(cur, c1, c2, p); lastCtrl = c2; cur = p;
                        }
                        break;
                    case 'Q':
                        {
                            var q = new PointF(num() + ox, num() + oy); var p = new PointF(num() + ox, num() + oy);
                            AddQuad(path, cur, q, p); lastCtrl = q; cur = p;
                        }
                        break;
                    case 'T':
                        {
                            PointF q = "QqTt".IndexOf(prevCmd) >= 0 ? new PointF(2 * cur.X - lastCtrl.X, 2 * cur.Y - lastCtrl.Y) : cur;
                            var p = new PointF(num() + ox, num() + oy);
                            AddQuad(path, cur, q, p); lastCtrl = q; cur = p;
                        }
                        break;
                    case 'A':
                        {
                            float rx = num(), ry = num(), rot = num(), large = num(), sweep = num();
                            var p = new PointF(num() + ox, num() + oy);
                            AddArc(path, cur, p, rx, ry, rot, large != 0, sweep != 0);
                            cur = p;
                        }
                        break;
                    case 'Z':
                        path.CloseFigure();
                        cur = start;
                        break;
                    default:
                        throw new FormatException("path command " + cmd);
                }
                prevCmd = cmd;
            }
            return path;
        }

        static void AddQuad(GraphicsPath path, PointF p0, PointF q, PointF p)
        {
            var c1 = new PointF(p0.X + 2f / 3 * (q.X - p0.X), p0.Y + 2f / 3 * (q.Y - p0.Y));
            var c2 = new PointF(p.X + 2f / 3 * (q.X - p.X), p.Y + 2f / 3 * (q.Y - p.Y));
            path.AddBezier(p0, c1, c2, p);
        }

        // Endpoint arc (SVG) -> center form -> cubic Bezier segments.
        static void AddArc(GraphicsPath path, PointF p0, PointF p1, float rx, float ry, float angleDeg, bool large, bool sweep)
        {
            if (rx == 0 || ry == 0) { path.AddLine(p0, p1); return; }
            double phi = angleDeg * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
            double dx = (p0.X - p1.X) / 2.0, dy = (p0.Y - p1.Y) / 2.0;
            double x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
            double rxs = Math.Abs(rx), rys = Math.Abs(ry);
            double lambda = x1 * x1 / (rxs * rxs) + y1 * y1 / (rys * rys);
            if (lambda > 1) { rxs *= Math.Sqrt(lambda); rys *= Math.Sqrt(lambda); }
            double num = rxs * rxs * rys * rys - rxs * rxs * y1 * y1 - rys * rys * x1 * x1;
            double den = rxs * rxs * y1 * y1 + rys * rys * x1 * x1;
            double coef = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, num / den));
            double cx1 = coef * rxs * y1 / rys, cy1 = -coef * rys * x1 / rxs;
            double cx = cos * cx1 - sin * cy1 + (p0.X + p1.X) / 2.0, cy = sin * cx1 + cos * cy1 + (p0.Y + p1.Y) / 2.0;
            Func<double, double, double, double, double> ang = (ux, uy, vx, vy) =>
            {
                double a = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
                return a;
            };
            double t1 = ang(1, 0, (x1 - cx1) / rxs, (y1 - cy1) / rys);
            double dt = ang((x1 - cx1) / rxs, (y1 - cy1) / rys, (-x1 - cx1) / rxs, (-y1 - cy1) / rys);
            if (!sweep && dt > 0) dt -= 2 * Math.PI;
            else if (sweep && dt < 0) dt += 2 * Math.PI;
            int segs = (int)Math.Ceiling(Math.Abs(dt) / (Math.PI / 2));
            double step = dt / segs;
            PointF prev = p0;
            for (int s = 0; s < segs; s++)
            {
                double a1 = t1 + s * step, a2 = a1 + step;
                double k = 4.0 / 3 * Math.Tan((a2 - a1) / 4);
                Func<double, double, PointF> pt = (ex, ey) => new PointF((float)(cos * ex - sin * ey + cx), (float)(sin * ex + cos * ey + cy));
                double e1x = rxs * Math.Cos(a1), e1y = rys * Math.Sin(a1), e2x = rxs * Math.Cos(a2), e2y = rys * Math.Sin(a2);
                PointF c1 = pt(e1x - k * rxs * Math.Sin(a1), e1y + k * rys * Math.Cos(a1));
                PointF c2 = pt(e2x + k * rxs * Math.Sin(a2), e2y - k * rys * Math.Cos(a2));
                PointF end = s == segs - 1 ? p1 : pt(e2x, e2y);
                path.AddBezier(prev, c1, c2, end);
                prev = end;
            }
        }
    }
}
