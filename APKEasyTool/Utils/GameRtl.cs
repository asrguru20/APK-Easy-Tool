using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    /// <summary>
    /// Persian and Arabic texts in Cocos2d games. The game gives each text a fixed box and asks for "start of the line" or
    /// "end of the line"; Android turns these round for right-to-left texts, so a title jumps to the right and its value to
    /// the left, over each other. Here a line keeps the side the game meant; only texts of several lines stay right-aligned.
    /// The places of the boxes themselves are inside the game's program and can't be mirrored.
    /// </summary>
    public static class GameRtl
    {
        const string Mark = "    # aet_rtl";
        const string HelperClass = "Laet/RtlText;";
        const string Drawing = @"org\cocos2dx\lib\Cocos2dxBitmap.smali";

        static readonly Regex Layout = new Regex(@"^    invoke-direct(?<range>/range)? \{(?<regs>[^}]*)\}, Landroid/text/StaticLayout;-><init>\(Ljava/lang/CharSequence;Landroid/text/TextPaint;ILandroid/text/Layout\$Alignment;FFZ\)V\r?\n", RegexOptions.Multiline);

        static string DrawingFile(string projectDir)
        {
            return Directory.Exists(projectDir)
                ? Directory.GetDirectories(projectDir, "smali*").Select(d => Path.Combine(d, Drawing)).FirstOrDefault(File.Exists)
                : null;
        }

        /// <summary>A Cocos2d game that draws its texts with Android and so has this problem.</summary>
        public static bool CanApply(string projectDir)
        {
            string file = DrawingFile(projectDir);
            return file != null && Layout.IsMatch(File.ReadAllText(file, Encoding.UTF8));
        }

        public static bool IsApplied(string projectDir)
        {
            string file = DrawingFile(projectDir);
            return file != null && File.ReadAllText(file, Encoding.UTF8).Contains(Mark);
        }

        public static void Apply(string projectDir)
        {
            string file = DrawingFile(projectDir);
            if (file == null || IsApplied(projectDir))
                return;
            string text = File.ReadAllText(file, Encoding.UTF8);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            string updated = Layout.Replace(text, m =>
            {
                List<string> r = Registers(m.Groups["regs"].Value);
                if (r.Count != 8) // the layout, text, paint, width, alignment, spacing x2, padding
                    return m.Value;
                bool range = m.Groups["range"].Success;
                string regs = range ? r[1] + " .. " + r[4] : String.Join(", ", r.Skip(1).Take(4));
                return Mark + nl + "    invoke-static" + (range ? "/range" : "") + " {" + regs + "}, " + HelperClass +
                    "->align(Ljava/lang/CharSequence;Landroid/text/TextPaint;ILandroid/text/Layout$Alignment;)Landroid/text/Layout$Alignment;" + nl +
                    "    move-result-object " + r[4] + nl + m.Value;
            });
            if (updated == text)
                return;
            string helper = HelperFile(file);
            Directory.CreateDirectory(Path.GetDirectoryName(helper));
            File.WriteAllText(helper, Helper.Replace("\r\n", "\n"), new UTF8Encoding(false));
            File.WriteAllText(file, updated, new UTF8Encoding(false));
        }

        public static void Undo(string projectDir)
        {
            string file = DrawingFile(projectDir);
            if (file == null || !IsApplied(projectDir))
                return;
            string text = File.ReadAllText(file, Encoding.UTF8);
            File.WriteAllText(file, Regex.Replace(text, "^" + Mark + @"\r?\n[^\n]*\n[^\n]*\n", "", RegexOptions.Multiline), new UTF8Encoding(false));
            string helper = HelperFile(file), dir = Path.GetDirectoryName(helper);
            if (File.Exists(helper))
                File.Delete(helper);
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }

        static string HelperFile(string drawingFile)
        {
            return Path.Combine(drawingFile.Substring(0, drawingFile.Length - Drawing.Length), "aet", "RtlText.smali");
        }

        static List<string> Registers(string text)
        {
            Match range = Regex.Match(text, @"^\s*([vp])(\d+)\s*\.\.\s*\1(\d+)\s*$");
            if (!range.Success)
                return text.Split(',').Select(s => s.Trim()).ToList();
            int from = int.Parse(range.Groups[2].Value), to = int.Parse(range.Groups[3].Value);
            return Enumerable.Range(from, Math.Max(0, to - from + 1)).Select(i => range.Groups[1].Value + i).ToList();
        }

        // ALIGN_LEFT and ALIGN_RIGHT are real sides, but not in Android's public list: asked for by name, and without them nothing changes.
        const string Helper = @".class public final Laet/RtlText;
.super Ljava/lang/Object;

.method public static align(Ljava/lang/CharSequence;Landroid/text/TextPaint;ILandroid/text/Layout$Alignment;)Landroid/text/Layout$Alignment;
    .locals 2

    sget-object v0, Landroid/text/Layout$Alignment;->ALIGN_NORMAL:Landroid/text/Layout$Alignment;

    if-ne p3, v0, :not_start

    if-lez p2, :one_line

    invoke-static {p0, p1}, Landroid/text/Layout;->getDesiredWidth(Ljava/lang/CharSequence;Landroid/text/TextPaint;)F

    move-result v0

    int-to-float v1, p2

    cmpl-float v0, v0, v1

    if-lez v0, :one_line

    return-object p3

    :one_line
    const-string v0, ""ALIGN_LEFT""

    goto :find

    :not_start
    sget-object v0, Landroid/text/Layout$Alignment;->ALIGN_OPPOSITE:Landroid/text/Layout$Alignment;

    if-ne p3, v0, :keep

    const-string v0, ""ALIGN_RIGHT""

    :find
    :try_start_0
    invoke-static {v0}, Landroid/text/Layout$Alignment;->valueOf(Ljava/lang/String;)Landroid/text/Layout$Alignment;

    move-result-object v0
    :try_end_0
    .catch Ljava/lang/IllegalArgumentException; {:try_start_0 .. :try_end_0} :catch_0

    return-object v0

    :catch_0
    move-exception v0

    :keep
    return-object p3
.end method
";
    }
}
