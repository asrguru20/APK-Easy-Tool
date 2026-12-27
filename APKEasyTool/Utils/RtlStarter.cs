using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace APKEasyTool
{
    // Right-to-left on every phone for apps made with Jetpack Compose. Their screens stay empty when the direction comes
    // from the theme, but they do follow the phone's settings. So a small part of our own is added that Android starts
    // with the app, and that gives each screen the direction of a Persian phone as it opens. The app's code is not changed.
    public static partial class RtlLayout
    {
        static readonly Regex Starter = new Regex(@"[ \t]*<provider android:name=""aet\.RtlStart""[^>]*/>\r?\n?");

        static IEnumerable<string> CodeFolders(string projectDir)
        {
            return Directory.GetDirectories(projectDir, "smali*").Where(d => Regex.IsMatch(Path.GetFileName(d), @"^smali(_classes\d+)?$"));
        }

        public static bool UsesCompose(string projectDir)
        {
            return CodeFolders(projectDir).Any(d => File.Exists(Path.Combine(d, "androidx", "compose", "ui", "platform", "AndroidComposeView.smali")));
        }

        static void AddStarter(string projectDir, List<string> record)
        {
            string file = Path.Combine(projectDir, "AndroidManifest.xml"), text = File.ReadAllText(file, Encoding.UTF8);
            string package = Regex.Match(text, @"<manifest\b[^>]*\spackage=""([^""]+)""").Groups[1].Value;
            int end = text.LastIndexOf("</application>", StringComparison.Ordinal);
            if (package == "" || end < 0 || Starter.IsMatch(text))
                return;
            // A folder of its own: the app's may be full (a DEX file holds 65,536 methods).
            int last = CodeFolders(projectDir).Select(d => Regex.Match(d, @"_classes(\d+)$")).Select(m => m.Success ? int.Parse(m.Groups[1].Value) : 1).DefaultIfEmpty(1).Max();
            string rel = Path.Combine("smali_classes" + (last + 1), "aet", "RtlStart.smali"), target = Path.Combine(projectDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            record.Add(String.Join("\t", new[] { "created", rel, "", "", "" }));
            File.WriteAllText(target, StarterCode.Replace("\r\n", "\n"), new UTF8Encoding(false));
            int line = text.LastIndexOf('\n', end) + 1; // the closing tag's own line
            if (text.Substring(line, end - line).Trim() != "")
                line = end;
            string add = "        <provider android:name=\"aet.RtlStart\" android:authorities=\"" + package + ".aet_rtl\" android:exported=\"false\"/>\n";
            record.Add(String.Join("\t", new[] { "starter", "AndroidManifest.xml", "", "", "" }));
            File.WriteAllText(file, text.Insert(line, add), new UTF8Encoding(false));
        }

        const string StarterCode = @".class public final Laet/RtlStart;
.super Landroid/content/ContentProvider;
.implements Landroid/app/Application$ActivityLifecycleCallbacks;

.method public constructor <init>()V
    .locals 0

    invoke-direct {p0}, Landroid/content/ContentProvider;-><init>()V

    return-void
.end method

.method private static turn(Landroid/content/Context;)V
    .locals 4

    invoke-virtual {p0}, Landroid/content/Context;->getResources()Landroid/content/res/Resources;

    move-result-object v0

    new-instance v1, Landroid/content/res/Configuration;

    invoke-virtual {v0}, Landroid/content/res/Resources;->getConfiguration()Landroid/content/res/Configuration;

    move-result-object v2

    invoke-direct {v1, v2}, Landroid/content/res/Configuration;-><init>(Landroid/content/res/Configuration;)V

    invoke-virtual {v1}, Landroid/content/res/Configuration;->getLayoutDirection()I

    move-result v2

    if-nez v2, :done

    new-instance v2, Ljava/util/Locale;

    const-string v3, ""fa""

    invoke-direct {v2, v3}, Ljava/util/Locale;-><init>(Ljava/lang/String;)V

    invoke-virtual {v1, v2}, Landroid/content/res/Configuration;->setLayoutDirection(Ljava/util/Locale;)V

    invoke-virtual {v0}, Landroid/content/res/Resources;->getDisplayMetrics()Landroid/util/DisplayMetrics;

    move-result-object v2

    invoke-virtual {v0, v1, v2}, Landroid/content/res/Resources;->updateConfiguration(Landroid/content/res/Configuration;Landroid/util/DisplayMetrics;)V

    :done
    return-void
.end method

.method public onCreate()Z
    .locals 2

    invoke-virtual {p0}, Landroid/content/ContentProvider;->getContext()Landroid/content/Context;

    move-result-object v0

    invoke-virtual {v0}, Landroid/content/Context;->getApplicationContext()Landroid/content/Context;

    move-result-object v0

    instance-of v1, v0, Landroid/app/Application;

    if-eqz v1, :done

    invoke-static {v0}, Laet/RtlStart;->turn(Landroid/content/Context;)V

    check-cast v0, Landroid/app/Application;

    invoke-virtual {v0, p0}, Landroid/app/Application;->registerActivityLifecycleCallbacks(Landroid/app/Application$ActivityLifecycleCallbacks;)V

    :done
    const/4 v0, 0x1

    return v0
.end method

.method public onActivityPreCreated(Landroid/app/Activity;Landroid/os/Bundle;)V
    .locals 0

    invoke-static {p1}, Laet/RtlStart;->turn(Landroid/content/Context;)V

    return-void
.end method

.method public onActivityCreated(Landroid/app/Activity;Landroid/os/Bundle;)V
    .locals 0

    invoke-static {p1}, Laet/RtlStart;->turn(Landroid/content/Context;)V

    return-void
.end method

.method public onActivityStarted(Landroid/app/Activity;)V
    .locals 0

    return-void
.end method

.method public onActivityResumed(Landroid/app/Activity;)V
    .locals 0

    return-void
.end method

.method public onActivityPaused(Landroid/app/Activity;)V
    .locals 0

    return-void
.end method

.method public onActivityStopped(Landroid/app/Activity;)V
    .locals 0

    return-void
.end method

.method public onActivitySaveInstanceState(Landroid/app/Activity;Landroid/os/Bundle;)V
    .locals 0

    return-void
.end method

.method public onActivityDestroyed(Landroid/app/Activity;)V
    .locals 0

    return-void
.end method

.method public query(Landroid/net/Uri;[Ljava/lang/String;Ljava/lang/String;[Ljava/lang/String;Ljava/lang/String;)Landroid/database/Cursor;
    .locals 1

    const/4 v0, 0x0

    return-object v0
.end method

.method public getType(Landroid/net/Uri;)Ljava/lang/String;
    .locals 1

    const/4 v0, 0x0

    return-object v0
.end method

.method public insert(Landroid/net/Uri;Landroid/content/ContentValues;)Landroid/net/Uri;
    .locals 1

    const/4 v0, 0x0

    return-object v0
.end method

.method public delete(Landroid/net/Uri;Ljava/lang/String;[Ljava/lang/String;)I
    .locals 1

    const/4 v0, 0x0

    return v0
.end method

.method public update(Landroid/net/Uri;Landroid/content/ContentValues;Ljava/lang/String;[Ljava/lang/String;)I
    .locals 1

    const/4 v0, 0x0

    return v0
.end method
";
    }
}
