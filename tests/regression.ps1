# Regression tests for the parts that rewrite app files. Run on CI before the build:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\regression.ps1
# Compiles the standalone helper classes with Add-Type (C# 5) and checks them on temporary fixtures.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'APKEasyTool\Utils'
Add-Type -Path "$src\ExternalTexts.cs", "$src\FontTools.cs", "$src\KeystorePassword.cs", "$src\KeyVault.cs" `
    -ReferencedAssemblies System.Core, System.Web.Extensions, System.Security, System.Drawing, System.Xml, System.Xml.Linq, System.IO.Compression, System.IO.Compression.FileSystem
Add-Type -Path "$src\StringShape.cs", "$src\TranslateTargets.cs", "$src\AiTranslator.cs", "$src\TranslationReview.cs" `
    -ReferencedAssemblies System.Core, System.Xml, System.Web.Extensions, System.Security, System.Net.Http

$script:failures = 0
function Check($name, $condition) {
    if ($condition) { Write-Host "PASS  $name" }
    else { Write-Host "FAIL  $name" -ForegroundColor Red; $script:failures++ }
}
function Dict { return (New-Object 'System.Collections.Generic.Dictionary[string,string]') }
function NewProject {
    $d = Join-Path ([IO.Path]::GetTempPath()) ("aet_test_" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $d | Out-Null
    return $d
}
$utf8 = New-Object System.Text.UTF8Encoding($false)

# ---------- JSON language files (AET-05) ----------
$p = NewProject
$lang = Join-Path $p 'assets\lang'
New-Item -ItemType Directory -Path $lang | Out-Null
[IO.File]::WriteAllText("$lang\en.json", '{"hello":"Hello there","menu":{"start":"Start game"}}', $utf8)
[IO.File]::WriteAllText("$lang\de.json", '{"hello":"Hallo"}', $utf8)
$texts = [APKEasyTool.ExternalTexts]::LoadJson($p)
Check 'json: texts found' ($texts.Count -eq 2)

$threw = $false
try { [APKEasyTool.ExternalTexts]::NewLanguageFileName('en.json', 'en') | Out-Null } catch { $threw = $true }
Check 'json: new language "en" refuses to overwrite en.json' $threw
Check 'json: pt-rBR keeps its region' ([APKEasyTool.ExternalTexts]::NewLanguageFileName('en.json', 'pt-rBR') -eq 'pt-BR.json')
Check 'json: pt-rBR and pt-rPT differ' (([APKEasyTool.ExternalTexts]::NewLanguageFileName('en.json', 'pt-rBR')) -ne ([APKEasyTool.ExternalTexts]::NewLanguageFileName('en.json', 'pt-rPT')))
Check 'json: prefixed name' ([APKEasyTool.ExternalTexts]::NewLanguageFileName('com.en.json', 'fa') -eq 'com.fa.json')

$enBefore = [IO.File]::ReadAllText("$lang\en.json")
$tr = Dict
$tr[$texts[0].Key] = 'سلام'
[APKEasyTool.ExternalTexts]::SaveJson($p, $tr, $false, 'fa') | Out-Null
Check 'json: new-language mode leaves en.json unchanged' ([IO.File]::ReadAllText("$lang\en.json") -eq $enBefore)
Check 'json: fa.json written' ((Test-Path "$lang\fa.json") -and ([IO.File]::ReadAllText("$lang\fa.json", [Text.Encoding]::UTF8) -match 'سلام'))
$trDe = Dict
$trDe[$texts[0].Key] = 'Hallo Welt'
[APKEasyTool.ExternalTexts]::SaveJson($p, $trDe, $false, 'de') | Out-Null
$fa = [APKEasyTool.ExternalTexts]::LoadSidecar($p, $false, 'fa')
$de = [APKEasyTool.ExternalTexts]::LoadSidecar($p, $false, 'de')
Check 'json: translation memory kept per language' (($fa[$texts[0].Key] -eq 'سلام') -and ($de[$texts[0].Key] -eq 'Hallo Welt'))

# ---------- Web apps: keys and comparisons stay (AET-06) ----------
$p = NewProject
$web = Join-Path $p 'assets\public'
New-Item -ItemType Directory -Path $web | Out-Null
$js = 'const m={"Send message":1};' +
      'if(a==="Send message"){x()}' +
      'switch(t){case "Send message":y()}' +
      'localStorage.getItem("Send message");' +
      'o["Send message"]=2;' +
      'if("Send message" in m){}' +
      'h("button",null,"Send message");' +
      'const label=ok?"Send message":"Try again later";'
[IO.File]::WriteAllText("$web\index-abc.js", $js, $utf8)
$items = [APKEasyTool.ExternalTexts]::LoadWeb($p, $false)
Check 'web: UI texts found' (($items | Where-Object { $_.Original -eq 'Send message' }).Count -eq 1 -and ($items | Where-Object { $_.Original -eq 'Try again later' }).Count -eq 1)
$wt = Dict
$wt['Send message'] = 'ارسال "پیام" و ''متن'' `${x}'
$wt['Try again later'] = 'بعداً دوباره امتحان کنید'
[APKEasyTool.ExternalTexts]::SaveWeb($p, $wt, $false, 'fa', $false) | Out-Null
$out = [IO.File]::ReadAllText("$web\index-abc.js", [Text.Encoding]::UTF8)
Check 'web: object key unchanged'      ($out.Contains('{"Send message":1}'))
Check 'web: comparison unchanged'      ($out.Contains('a==="Send message"'))
Check 'web: case label unchanged'      ($out.Contains('case "Send message":'))
Check 'web: API argument unchanged'    ($out.Contains('getItem("Send message")'))
Check 'web: property name unchanged'   ($out.Contains('o["Send message"]'))
Check 'web: "in" operand unchanged'    ($out.Contains('if("Send message" in m)'))
Check 'web: shown text translated'     ($out.Contains('h("button",null,"ارسال'))
Check 'web: ternary texts translated'  ($out.Contains('بعداً دوباره امتحان کنید') -and -not $out.Contains('ok?"Send message"'))
$again = [APKEasyTool.ExternalTexts]::SaveWeb($p, $wt, $false, 'fa', $false)
Check 'web: second save changes nothing' ($again -eq 0)
$node = Get-Command node -ErrorAction SilentlyContinue
if ($node) {
    & node --check "$web\index-abc.js" 2>$null
    Check 'web: translated JS is still valid (node --check)' ($LASTEXITCODE -eq 0)
}
$empty = Dict
[APKEasyTool.ExternalTexts]::SaveWeb($p, $empty, $false, 'fa', $false) | Out-Null
Check 'web: empty translations restore the original' ([IO.File]::ReadAllText("$web\index-abc.js") -eq $js)

# ---------- Fonts (AET-10) ----------
$p = NewProject
$fontDir = Join-Path $p 'res\font'
New-Item -ItemType Directory -Path $fontDir | Out-Null
[IO.File]::WriteAllBytes("$fontDir\aet_font.ttf", [byte[]](0, 1, 0, 0, 9, 9))
$notFont = Join-Path $p 'not-a-font.ttf'
[IO.File]::WriteAllText($notFont, 'hello')
$threw = $false
try { [APKEasyTool.FontTools]::SetDefaultFont($p, $notFont) | Out-Null } catch { $threw = $true }
Check 'font: non-font file is refused' $threw
Check 'font: previous app font kept after a failed change' (Test-Path "$fontDir\aet_font.ttf")
$threw = $false
try { [APKEasyTool.FontTools]::SetDefaultFont($p, (Join-Path $p 'missing.ttf')) | Out-Null } catch { $threw = $true }
Check 'font: missing source file is refused, old font kept' ($threw -and (Test-Path "$fontDir\aet_font.ttf"))

# ---------- Keystore password at rest (AET-01) ----------
$protected = [APKEasyTool.KeystorePassword]::Protect('s3cret!')
Check 'password: not stored readable'      (-not $protected.Contains('s3cret') -and -not ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($protected)).Contains('s3cret')))
Check 'password: round trip'               ([APKEasyTool.KeystorePassword]::Unprotect($protected) -eq 's3cret!')

# ---------- Remove ads: code + layouts, repeatable, restorable ----------
Add-Type -Path "$src\AdRemover.cs" -ReferencedAssemblies System.Core
$p = NewProject
$sm = Join-Path $p 'smali\com\google\android\gms\ads'
New-Item -ItemType Directory -Path $sm | Out-Null
$smali = ".class public Lcom/google/android/gms/ads/BaseAdView;`n.super Landroid/view/ViewGroup;`n`n" +
         ".method public loadAd(Lcom/google/android/gms/ads/AdRequest;)V`n    .locals 2`n    invoke-virtual {p0}, Lx;->y()V`n    return-void`n.end method`n`n" +
         ".method public isLoading()Z`n    .locals 1`n    const/4 v0, 0x1`n    return v0`n.end method`n"
[IO.File]::WriteAllText("$sm\BaseAdView.smali", $smali, $utf8)
$lay = Join-Path $p 'res\layout'
New-Item -ItemType Directory -Path $lay | Out-Null
$card = '<?xml version="1.0" encoding="utf-8"?>' + "`n" +
        '<com.google.android.gms.ads.nativead.NativeAdView android:layout_width="match_parent" android:layout_height="match_parent" xmlns:android="http://schemas.android.com/apk/res/android">' +
        '<LinearLayout android:layout_width="match_parent" android:layout_height="100dp"><TextView android:text="Ad" android:layout_width="wrap_content" android:layout_height="wrap_content" /></LinearLayout>' +
        '</com.google.android.gms.ads.nativead.NativeAdView>'
[IO.File]::WriteAllText("$lay\ad_card.xml", $card, $utf8)
$page = '<LinearLayout xmlns:android="http://schemas.android.com/apk/res/android"><TextView android:id="@id/title" /><com.google.android.gms.ads.AdView android:id="@id/adView" android:layout_width="match_parent" android:layout_height="wrap_content" /></LinearLayout>'
[IO.File]::WriteAllText("$lay\page.xml", $page, $utf8)

$sdks = [APKEasyTool.AdRemover]::Detect($p)
Check 'ads: AdMob detected, not yet disabled' ($sdks.Count -eq 1 -and -not $sdks[0].Disabled)
$r1 = [APKEasyTool.AdRemover]::Remove($p, $sdks, $null)
$patched = [IO.File]::ReadAllText("$sm\BaseAdView.smali")
Check 'ads: loadAd made a no-op' ($r1.Methods -ge 1 -and $patched -notmatch 'invoke-virtual \{p0\}, Lx;')
Check 'ads: ad card and banner hidden' ($r1.Layouts -ge 2)
$cardOut = [IO.File]::ReadAllText("$lay\ad_card.xml")
Check 'ads: everything inside the ad card hidden' (([regex]::Matches($cardOut, 'visibility="gone"')).Count -eq 3)
$pageOut = [IO.File]::ReadAllText("$lay\page.xml")
Check 'ads: other views of the page untouched' ($pageOut.Contains('<TextView android:id="@id/title" />'))
Check 'ads: SDK shown as disabled after removal' ([APKEasyTool.AdRemover]::Detect($p)[0].Disabled)
$r2 = [APKEasyTool.AdRemover]::Remove($p, $sdks, $null)
Check 'ads: second run changes nothing' ($r2.Methods -eq 0 -and $r2.Layouts -eq 0 -and $r2.AlreadyDone -ge 1)
[APKEasyTool.AdRemover]::Restore($p) | Out-Null
Check 'ads: restore brings code and layouts back' (([IO.File]::ReadAllText("$sm\BaseAdView.smali") -eq $smali) -and ([IO.File]::ReadAllText("$lay\ad_card.xml") -eq $card) -and ([IO.File]::ReadAllText("$lay\page.xml") -eq $page))
Check 'ads: SDK active again after restore' (-not [APKEasyTool.AdRemover]::Detect($p)[0].Disabled)

# ---------- App's own ads from Firebase Remote Config ----------
$p = NewProject
$app = Join-Path $p 'smali_classes2\com\example\app'
New-Item -ItemType Directory -Path $app | Out-Null
$act = ".class public Lcom/example/app/Main;`n.super Ljava/lang/Object;`n`n.method public load()V`n    .locals 3`n" +
       "    const-string v0, `"home_screen_ads`"`n`n    invoke-virtual {v1, v0}, Lcom/example/app/RemoteConfigClass;->getString(Ljava/lang/String;)Ljava/lang/String;`n" +
       "    const-string v2, `"welcome_title`"`n    invoke-virtual {v1, v2}, Lcom/google/firebase/remoteconfig/FirebaseRemoteConfig;->getString(Ljava/lang/String;)Ljava/lang/String;`n" +
       "    return-void`n.end method`n"
[IO.File]::WriteAllText("$app\Main.smali", $act, $utf8)
$found = [APKEasyTool.AdRemover]::Detect($p)
$own = New-Object 'System.Collections.Generic.List[APKEasyTool.AdRemover+AdSdk]'
foreach ($x in $found) { if ($x.RemoteKeys -ne $null) { $own.Add($x) } }
Check 'own ads: remote-config ad key found (also through an app wrapper)' ($own.Count -eq 1 -and $own[0].RemoteKeys.Contains('home_screen_ads') -and -not $own[0].RemoteKeys.Contains('welcome_title'))
$r = [APKEasyTool.AdRemover]::Remove($p, $own, $null)
$out = [IO.File]::ReadAllText("$app\Main.smali")
Check 'own ads: key switched off, other keys untouched' ($r.RemoteKeys -eq 1 -and $out.Contains('"aet_off_home_screen_ads"') -and $out.Contains('"welcome_title"'))
$again = [APKEasyTool.AdRemover]::Detect($p) | Where-Object { $_.RemoteKeys -ne $null }
Check 'own ads: still listed and shown as disabled' ($again -and $again.Disabled -and $again.RemoteKeys.Contains('home_screen_ads'))
[APKEasyTool.AdRemover]::Restore($p) | Out-Null
Check 'own ads: restore brings the key back' ([IO.File]::ReadAllText("$app\Main.smali") -eq $act)

# ---------- Tags and placeholders are protected from the translator (Rosetta Stone 8.3.0 samples) ----------
# The gate the auto-translator uses, so a model that drops a tag or %s cannot write a broken string.
$goal = 'Choose <annotation font="dynamic">Your Goal</annotation>'
$goalP = [APKEasyTool.StringShape]::Protect($goal)
Check 'shape: tag becomes one marker, attributes stay out of the text' ($goalP.Masked -eq 'Choose [[0]]Your Goal[[1]]')
Check 'shape: two tokens for the two halves of the tag' ($goalP.Tokens.Count -eq 2 -and $goalP.Tokens[0] -eq '<annotation font="dynamic">')

$restored = ''
$why = ''
$ok = [APKEasyTool.StringShape]::TryRestore('هدف [[0]]خود را انتخاب کنید[[1]]', $goalP.Tokens, [ref]$restored, [ref]$why)
Check 'shape: markers are put back as the original tags' ($ok -and $restored -eq 'هدف <annotation font="dynamic">خود را انتخاب کنید</annotation>')
Check 'shape: a kept tag is accepted' ([APKEasyTool.StringShape]::Validate($goal, $restored, [ref]$why))

$ok = [APKEasyTool.StringShape]::TryRestore('هدف [[0]]خود را انتخاب کنید', $goalP.Tokens, [ref]$restored, [ref]$why)
Check 'shape: a dropped </annotation> marker is refused' ((-not $ok) -and $why.Contains('lost tag'))
$ok = [APKEasyTool.StringShape]::TryRestore('هدف [[0]]خود[[0]] را انتخاب کنید[[1]]', $goalP.Tokens, [ref]$restored, [ref]$why)
Check 'shape: a doubled marker is refused' ((-not $ok) -and $why.Contains('doubled'))
Check 'shape: translation with the tag removed is refused' (-not [APKEasyTool.StringShape]::Validate($goal, 'انتخاب هدف', [ref]$why))
Check 'shape: tag with a changed attribute is refused' (-not [APKEasyTool.StringShape]::Validate($goal, '<annotation>انتخاب هدف</annotation>', [ref]$why))

# _choose_your_goal / _launch_learn_languages_heading must keep their annotation.
$accepted = ''
$why = ''
$heading = 'Learn <annotation font="dynamic">Languages</annotation>'
$headingP = [APKEasyTool.StringShape]::Protect($heading)
Check 'rosetta: _launch_learn_languages_heading keeps its annotation' (`
    [APKEasyTool.AiTranslator]::Accept($heading, 'یادگیری [[0]]زبان‌ها[[1]]', $headingP.Tokens, [ref]$accepted, [ref]$why) -and $accepted.Contains('<annotation'))
Check 'rosetta: _launch_learn_languages_heading with the tag dropped is refused' (`
    -not [APKEasyTool.AiTranslator]::Accept($heading, 'یادگیری زبان‌ها', $headingP.Tokens, [ref]$accepted, [ref]$why))

# purchase_terms_privacy has two annotations; both must stay.
$terms = 'Read our <annotation color="dynamic" font="dynamic">terms of use</annotation> and <annotation color="dynamic" font="dynamic">privacy policy</annotation> for more information.'
$termsP = [APKEasyTool.StringShape]::Protect($terms)
$termsFa = 'برای اطلاعات بیشتر [[0]]شرایط استفاده[[1]] و [[2]]سیاست حریم خصوصی[[3]] را بخوانید.'
Check 'rosetta: purchase_terms_privacy keeps both annotations' (`
    [APKEasyTool.AiTranslator]::Accept($terms, $termsFa, $termsP.Tokens, [ref]$accepted, [ref]$why) -and ([regex]::Matches($accepted, '<annotation')).Count -eq 2)
Check 'rosetta: purchase_terms_privacy with one annotation lost is refused' (`
    -not [APKEasyTool.AiTranslator]::Accept($terms, 'برای اطلاعات بیشتر [[0]]شرایط استفاده[[1]] و سیاست حریم خصوصی را بخوانید.', $termsP.Tokens, [ref]$accepted, [ref]$why))

# _training_plan_day_num_of_total has nested annotations and %s (progress bar "Day 3/5").
$day = '<annotation font="dynamic">Day <annotation param="string">%s</annotation></annotation>/5'
$dayP = [APKEasyTool.StringShape]::Protect($day)
Check 'rosetta: _training_plan_day_num_of_total protects 4 tags and %s' ($dayP.Tokens.Count -eq 5 -and $dayP.Masked -eq '[[0]]Day [[1]][[2]][[3]][[4]]/5')
Check 'rosetta: nested annotation and %s kept is accepted' (`
    [APKEasyTool.AiTranslator]::Accept($day, '[[0]]روز [[1]][[2]][[3]][[4]]/5', $dayP.Tokens, [ref]$accepted, [ref]$why) -and $accepted.Contains('%s'))
Check 'rosetta: dropping %s is refused' (`
    -not [APKEasyTool.AiTranslator]::Accept($day, '[[0]]روز [[1]][[3]][[4]]/5', $dayP.Tokens, [ref]$accepted, [ref]$why))
Check 'rosetta: an invented marker is refused' (`
    -not [APKEasyTool.AiTranslator]::Accept($day, '[[0]]روز [[1]][[2]][[3]][[4]]/5 [[9]]', $dayP.Tokens, [ref]$accepted, [ref]$why))
Check 'rosetta: %s changed to %d is refused' (`
    -not [APKEasyTool.AiTranslator]::Accept($day, '[[0]]روز [[1]]%d[[3]][[4]]/5', $dayP.Tokens, [ref]$accepted, [ref]$why))

# Text that worked before must keep working: plain text, plain placeholders, escaped literal markup.
$plainP = [APKEasyTool.StringShape]::Protect('Start learning')
Check 'simple: plain text is accepted' ([APKEasyTool.AiTranslator]::Accept('Start learning', 'شروع یادگیری', $plainP.Tokens, [ref]$accepted, [ref]$why))
$phSrc = 'Hello %s, you have %d lessons'
$phP = [APKEasyTool.StringShape]::Protect($phSrc)
Check 'simple: %s and %d become markers' ($phP.Masked -eq 'Hello [[0]], you have [[1]] lessons')
Check 'simple: %s and %d kept is accepted' ([APKEasyTool.AiTranslator]::Accept($phSrc, 'سلام [[0]]، شما [[1]] درس دارید', $phP.Tokens, [ref]$accepted, [ref]$why))
Check 'simple: a placeholder dropped is refused' (-not [APKEasyTool.AiTranslator]::Accept($phSrc, 'سلام، شما درس دارید', $phP.Tokens, [ref]$accepted, [ref]$why))
Check 'simple: a reordered placeholder is refused' (-not [APKEasyTool.AiTranslator]::Accept($phSrc, 'سلام [[1]]، شما [[0]] درس دارید', $phP.Tokens, [ref]$accepted, [ref]$why))
$litP = [APKEasyTool.StringShape]::Protect('<b>Hello</b> friend')
Check 'simple: escaped literal markup stays literal' (`
    [APKEasyTool.AiTranslator]::Accept('<b>Hello</b> friend', '[[0]]سلام[[1]] دوست', $litP.Tokens, [ref]$accepted, [ref]$why) -and $accepted -eq '<b>سلام</b> دوست')
$escSrc = "Don\'t\nstop"
$escP = [APKEasyTool.StringShape]::Protect($escSrc)
Check 'simple: apostrophe and \n are protected as markers' ($escP.Masked -eq 'Don[[0]]t[[1]]stop')
Check 'simple: escape sequences survive translation' (`
    [APKEasyTool.AiTranslator]::Accept($escSrc, 'نگران[[0]]نباش[[1]]', $escP.Tokens, [ref]$accepted, [ref]$why) -and $accepted -eq 'نگران\''نباش\n')

# ---------- Where the translation is written (both language modes) ----------
Check 'mode: add a language writes res/values-fa/strings.xml' (`
    ([APKEasyTool.TranslateTargets]::StringsFile('C:\apk', 'fa') -eq 'C:\apk\res\values-fa\strings.xml'))
Check 'mode: add a language does not write res/values' (-not [APKEasyTool.TranslateTargets]::WritesDefault($false, $false, $false))
Check 'mode: Persian only writes res/values too' ([APKEasyTool.TranslateTargets]::WritesDefault($true, $false, $false))
Check 'mode: original kept in res/values under a backup is restored on the next save' ([APKEasyTool.TranslateTargets]::WritesDefault($false, $false, $true))

# ---------- Bring the translation of an old version over to a new one ----------
Add-Type -Path "$src\ProjectTransfer.cs" -ReferencedAssemblies System.Core
function Map($h) { $d = Dict; foreach ($k in $h.Keys) { $d[$k] = $h[$k] }; return ,$d }
$same = [Func[string, string, bool]] { param($a, $b) ($a -match '%s') -eq ($b -match '%s') }
$oldO = Map @{ hello = 'Hello'; bye = 'Good bye'; old_name = 'Start lesson'; edited = 'Pay now'; o1 = 'Open'; o2 = 'Open'; 'plurals:d:one' = 'day'; 'plurals:d:other' = 'days' }
$oldT = Map @{ hello = 'سلام'; bye = 'خداحافظ'; old_name = 'شروع درس'; edited = 'پرداخت'; o1 = 'باز کردن'; o2 = 'باز'; 'plurals:d:one' = 'روز' }
$newO = Map @{ hello = 'Hello'; bye = 'Good  bye '; new_name = 'Start lesson'; edited = 'Subscribe now'; o3 = 'Open'; fresh = 'Brand new'; day = 'day'; own = 'Own text' }
$newT = Map @{ bye = 'بدرود'; own = 'متن خود برنامه' }
$m = [APKEasyTool.ProjectTransfer]::Match($oldO, $oldT, $newO, $newT, $false, $same)
Check 'transfer: same name and text' ($m.Values['hello'] -eq 'سلام')
Check 'transfer: renamed text found by its original' ($m.Values['new_name'] -eq 'شروع درس' -and $m.SameText -eq 1)
Check 'transfer: text the app changed is left for translation' (-not $m.Values.ContainsKey('edited') -and $m.Changed -eq 1)
Check 'transfer: ambiguous text is not guessed' (-not $m.Values.ContainsKey('o3'))
Check 'transfer: plural item is not used for a plain text' (-not $m.Values.ContainsKey('day'))
Check 'transfer: different translation in the new version is reported' ($m.Replaces.Count -eq 1 -and $m.Replaces.Contains('bye'))
Check 'transfer: the app''s own translation of other texts stays' (-not $m.Values.ContainsKey('own'))
# Default texts replaced by the translation, original texts lost (no backup file).
$repO = Map @{ a = 'سلام'; b = 'خداحافظ'; c = 'سلام %s'; d = 'OK' }
$repT = Map @{ a = 'سلام'; c = 'سلام %s' }
Check 'transfer: replaced originals are recognised' ([APKEasyTool.ProjectTransfer]::OriginalsWereReplaced($repO, $repT, $true))
Check 'transfer: normal originals are not' (-not [APKEasyTool.ProjectTransfer]::OriginalsWereReplaced($oldO, $oldT, $true))
[APKEasyTool.ProjectTransfer]::AddTranslatedDefaults($repO, $repT)
$m = [APKEasyTool.ProjectTransfer]::Match($repO, $repT, (Map @{ a = 'Hello'; b = 'Bye'; c = 'Hello'; d = 'OK' }), (Dict), $true, $same)
Check 'transfer: then matched by name, also texts only in res/values' ($m.Values['a'] -eq 'سلام' -and $m.Values['b'] -eq 'خداحافظ')
Check 'transfer: but not when the placeholders differ' (-not $m.Values.ContainsKey('c'))
Check 'shape: quotes may differ, they are escaped on every save' ([APKEasyTool.StringShape]::Validate("Don't stop", "Don\'t stop", [ref]$why) -and [APKEasyTool.StringShape]::Validate("Don\'t stop", 'نایست', [ref]$why))

# ---------- Store APKs: binary manifest and android:exported ----------
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -Path "$src\AbiTools.cs" -ReferencedAssemblies System.Core, System.IO.Compression, System.IO.Compression.FileSystem
$p = NewProject
[IO.File]::WriteAllText("$p\AndroidManifest.xml", '<?xml version="1.0" encoding="utf-8"?><manifest xmlns:android="http://schemas.android.com/apk/res/android" package="com.example.app" android:versionCode="41" android:versionName="1.0"><uses-sdk android:minSdkVersion="21" android:targetSdkVersion="30"/><application>' +
    '<activity android:name="a.Plain"/><activity android:name="a.Main"><intent-filter><action android:name="android.intent.action.MAIN"/></intent-filter></activity>' +
    '<service android:name="a.Closed" android:exported="false"><intent-filter><action android:name="x"/></intent-filter></service></application></manifest>', $utf8)
# aapt2 needs the Android framework to know the attributes; Apktool ships one.
$jar = [IO.Compression.ZipFile]::OpenRead((Get-ChildItem $root -Recurse -Filter 'apktool_3*.jar' | Select-Object -First 1).FullName)
[IO.Compression.ZipFileExtensions]::ExtractToFile(($jar.Entries | Where-Object { $_.FullName -like '*android-framework.jar' } | Select-Object -First 1), "$p\framework.jar")
$jar.Dispose()
function BinaryManifest {
    $apk = Join-Path $p ([Guid]::NewGuid().ToString('N') + '.apk')
    & (Join-Path $root 'Resources\Resources\aapt2.exe') link -I "$p\framework.jar" --manifest "$p\AndroidManifest.xml" -o $apk | Out-Null
    return ,[APKEasyTool.AbiTools]::ReadManifest($apk)
}
$bin = BinaryManifest
$info = [APKEasyTool.AbiTools]::Parse($bin)
Check 'store: version code and SDKs read' ($info.VersionCode -eq 41 -and $info.MinSdk -eq 21 -and $info.TargetSdk -eq 30)
Check 'store: missing android:exported blocks a higher target' ($info.UnexportedFilters -eq 1 -and -not [APKEasyTool.AbiTools]::CanRaiseTarget($info))
$patched = [APKEasyTool.AbiTools]::Parse([APKEasyTool.AbiTools]::Patch($bin, 42, 34))
Check 'store: version code and target written, rest unchanged' ($patched.VersionCode -eq 42 -and $patched.TargetSdk -eq 34 -and $patched.MinSdk -eq 21)
Check 'store: android:exported added only where it is missing' ([APKEasyTool.AbiTools]::AddMissingExported($p) -eq 1 -and [APKEasyTool.AbiTools]::AddMissingExported($p) -eq 0)
$info = [APKEasyTool.AbiTools]::Parse((BinaryManifest))
Check 'store: then the target can be raised' ([APKEasyTool.AbiTools]::CanRaiseTarget($info))

# ---------- Lists of texts (res/values/arrays.xml) ----------
Add-Type -Path "$src\StringArrays.cs" -ReferencedAssemblies System.Core, System.Xml
$p = NewProject
New-Item -ItemType Directory -Path "$p\res\values", "$p\res\values-fa", "$p\res\xml" | Out-Null
$arr = "$p\res\values\arrays.xml"; $arrFa = "$p\res\values-fa\arrays.xml"
[IO.File]::WriteAllText("$p\res\xml\prefs.xml", '<PreferenceScreen xmlns:android="http://schemas.android.com/apk/res/android"><ListPreference android:entries="@array/quality" android:entryValues="@array/quality_stored"/></PreferenceScreen>', $utf8)
[IO.File]::WriteAllText($arr, '<?xml version="1.0" encoding="utf-8"?>
<resources>
    <string-array name="quality"><item>Low</item><item>High quality</item><item>1.5x</item></string-array>
    <string-array name="quality_stored"><item>Low</item><item>High</item></string-array>
    <string-array name="category_ids"><item>Art</item></string-array>
    <string-array name="modes"><item>dark_mode</item><item>light</item></string-array>
    <string-array name="refs"><item>@string/a</item></string-array>
    <array name="colors"><item>#ffffbb00</item></array>
    <array name="days"><item>Monday</item><item>Tuesday</item></array>
    <string-array name="own"><item>One day</item><item>Two days</item></string-array>
</resources>', $utf8)
[IO.File]::WriteAllText($arrFa, '<resources><string-array name="own"><item>یک</item><item>دو</item><item>سه</item></string-array></resources>', $utf8)
$technical = [Func[string, bool]] { param($v) $v -notmatch '\p{L}' }
$setText = [Action[System.Xml.XmlElement, string, string]] { param($el, $text, $key) $el.InnerText = $text }
$o = [APKEasyTool.StringArrays]::ReadOriginals($arr, [APKEasyTool.StringArrays]::SettingValues($p), $technical)
Check 'lists: shown texts found' ($o['arrays:quality:1'] -eq 'High quality' -and $o['arrays:days:0'] -eq 'Monday')
Check 'lists: ids, setting values, codes, references, colours and speeds are left alone' ($o.Count -eq 6)
Check 'lists: a list of another length is not matched by position' ([APKEasyTool.StringArrays]::ReadTranslations($arrFa, $arr).Count -eq 0)
function XmlDoc($f) { $d = New-Object System.Xml.XmlDocument; $d.PreserveWhitespace = $true; $d.Load($f); return ,$d }
$fa = XmlDoc $arrFa; $en = XmlDoc $arr
$tr = Dict; foreach ($k in $o.Keys) { $tr[$k] = '' }; $tr['arrays:quality:1'] = 'کیفیت بالا'
[APKEasyTool.StringArrays]::WriteTarget($fa, $en, $tr, $setText) | Out-Null
$q = [APKEasyTool.StringArrays]::Items([APKEasyTool.StringArrays]::Find($fa, 'quality'))
Check 'lists: whole list written, untranslated items keep the original' ($q.Count -eq 3 -and $q[0].InnerText -eq 'Low' -and $q[1].InnerText -eq 'کیفیت بالا' -and $q[2].InnerText -eq '1.5x')
Check 'lists: the app''s own list of another length stays' ([APKEasyTool.StringArrays]::Items([APKEasyTool.StringArrays]::Find($fa, 'own')).Count -eq 3)
Check 'lists: untranslated and technical lists are not written' ([APKEasyTool.StringArrays]::Find($fa, 'days') -eq $null -and [APKEasyTool.StringArrays]::Find($fa, 'quality_stored') -eq $null)
$fa.Save($arrFa)
$back = [APKEasyTool.StringArrays]::ReadTranslations($arrFa, $arr)
Check 'lists: read back, original text does not count as translated' ($back.Count -eq 1 -and $back['arrays:quality:1'] -eq 'کیفیت بالا')
$tr.Remove('arrays:quality:1') | Out-Null
[APKEasyTool.StringArrays]::WriteTarget($fa, $en, $tr, $setText) | Out-Null
$tr['arrays:quality:0'] = 'کم'
[APKEasyTool.StringArrays]::Fill([APKEasyTool.StringArrays]::Find($en, 'days'), [APKEasyTool.StringArrays]::Find((XmlDoc $arr), 'days'), $null, $setText)
Check 'lists: default list restored' ([APKEasyTool.StringArrays]::Items([APKEasyTool.StringArrays]::Find($en, 'days'))[0].InnerText -eq 'Monday')

# ---------- Update from GitHub ----------
Add-Type -Path "$src\Update.cs" -ReferencedAssemblies System.Core, System.Web.Extensions
$rel = [APKEasyTool.Updates]::Parse('{"tag_name":"v1.80","body":"notes","html_url":"https://github.com/asrguru20/APK-Easy-Tool/releases/tag/v1.80","assets":[{"name":"a.zip","size":1,"browser_download_url":"https://example.com/a.zip"},{"name":"APK-Easy-Tool-v1.80.zip","size":3,"digest":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad","browser_download_url":"https://github.com/asrguru20/APK-Easy-Tool/releases/download/v1.80/APK-Easy-Tool-v1.80.zip"}]}')
Check 'update: version and zip read, files from elsewhere ignored' ($rel.Version -eq '1.80' -and $rel.FileName -eq 'APK-Easy-Tool-v1.80.zip' -and $rel.Size -eq 3)
Check 'update: versions compared as numbers' ([APKEasyTool.Updates]::IsNewer('1.100', '1.99') -and -not [APKEasyTool.Updates]::IsNewer('1.77', '1.77') -and -not [APKEasyTool.Updates]::IsNewer('1.76', '1.77') -and -not [APKEasyTool.Updates]::IsNewer('', '1.77'))
[IO.File]::WriteAllText("$p\u.zip", 'abc'); $ok = [APKEasyTool.Updates]::IsIntact("$p\u.zip", $rel)
[IO.File]::WriteAllText("$p\u.zip", 'abd')
Check 'update: damaged download refused' ($ok -and -not [APKEasyTool.Updates]::IsIntact("$p\u.zip", $rel))

# ---------- Phone: install errors and crash cause ----------
Add-Type -Path "$src\PhoneTools.cs" -ReferencedAssemblies System.Core
$devices = [APKEasyTool.PhoneTools]::ParseDevices("List of devices attached`r`nR58M12 device product:a model:SM_A515F device:a51 transport_id:1`r`nemulator-5554 offline transport_id:2`r`nabc unauthorized usb:1`r`n")
Check 'phone: list read' ($devices.Count -eq 3 -and $devices[0].Ready -and $devices[0].Model -eq 'SM_A515F' -and -not $devices[1].Ready -and -not $devices[2].Ready)
Check 'phone: one ready phone is enough' ([APKEasyTool.PhoneTools]::NoDeviceReason($devices) -eq $null)
$devices.RemoveAt(0)
Check 'phone: not allowed yet is explained' ([APKEasyTool.PhoneTools]::NoDeviceReason($devices) -match 'tap Allow')
Check 'phone: none connected is explained' ([APKEasyTool.PhoneTools]::NoDeviceReason([APKEasyTool.PhoneTools]::ParseDevices("List of devices attached`n")) -match 'USB debugging')
$e = [APKEasyTool.PhoneTools]::ExplainInstall('adb: failed to install a.apk: Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: Existing package com.example.app signatures do not match newer version; ignoring!]')
Check 'install: other key explained, package found' ($e.UninstallHelps -and $e.Package -eq 'com.example.app' -and $e.Text -match 'another key')
$e = [APKEasyTool.PhoneTools]::ExplainInstall('Failure [INSTALL_FAILED_NO_MATCHING_ABIS: Failed to extract native libraries, res=-113]')
Check 'install: other processor explained, no uninstall offered' (-not $e.UninstallHelps -and $e.Text -match 'processor')
$e = [APKEasyTool.PhoneTools]::ExplainInstall('Failure [-124: Failed parse during installPackageLI: Targeting R+ (version 30 and above) requires the resources.arsc of installed APKs to be stored uncompressed and aligned on a 4-byte boundary]')
Check 'install: resources.arsc explained' ($e.Text -match 'Zipalign')
Check 'install: unknown error still says something' ([APKEasyTool.PhoneTools]::ExplainInstall('Failure [SOMETHING]').Text -ne '')

$log = @'
--------- beginning of crash
12-26 03:19:01.000  9000  9000 E AndroidRuntime: FATAL EXCEPTION: main
12-26 03:19:01.000  9000  9000 E AndroidRuntime: Process: com.other.app, PID: 9000
12-26 03:19:01.000  9000  9000 E AndroidRuntime: java.lang.OutOfMemoryError: other
12-26 03:19:06.123  1234  1234 E AndroidRuntime: FATAL EXCEPTION: main
12-26 03:19:06.123  1234  1234 E AndroidRuntime: Process: com.example.app, PID: 1234
12-26 03:19:06.123  1234  1234 E AndroidRuntime: java.lang.RuntimeException: Unable to start activity ComponentInfo{com.example.app/.Main}
12-26 03:19:06.123  1234  1234 E AndroidRuntime: 	at android.app.ActivityThread.performLaunchActivity(ActivityThread.java:3449)
12-26 03:19:06.123  1234  1234 E AndroidRuntime: Caused by: java.util.UnknownFormatConversionException: Conversion = ' '
12-26 03:19:06.123  1234  1234 E AndroidRuntime: 	at java.util.Formatter.format(Formatter.java:1)
'@
$c = [APKEasyTool.PhoneTools]::FindCrash($log, 'com.example.app')
Check 'crash: innermost cause of the right app' ($c.Title -match '^java.util.UnknownFormatConversionException' -and $c.Hint -match 'placeholder' -and $c.Details -notmatch 'OutOfMemory')
Check 'crash: other apps are not blamed' ([APKEasyTool.PhoneTools]::FindCrash($log, 'com.example') -eq $null)
$c = [APKEasyTool.PhoneTools]::FindCrash(@'
12-26 03:19:06.123  77  77 F DEBUG   : pid: 1234, tid: 1234, name: main  >>> com.example.app <<<
12-26 03:19:06.123  77  77 F DEBUG   : signal 6 (SIGABRT), code -1 (SI_QUEUE), fault addr --------
12-26 03:19:06.123  77  77 F DEBUG   :       #00 pc 0004e  /apex/com.android.runtime/lib64/bionic/libc.so (abort+164)
12-26 03:19:06.123  77  77 F DEBUG   :       #01 pc 01234  /data/app/x/lib/arm64/libgame.so (Java_x+4)
'@, 'com.example.app')
Check 'crash: native library named' ($c.Title -match '^signal 6' -and $c.Hint -match 'libgame.so')
Check 'crash: hang recognised' ([APKEasyTool.PhoneTools]::FindCrash('12-26 03:19:06.123  77  77 E ActivityManager: ANR in com.example.app (com.example.app/.Main)', 'com.example.app').Title -match 'stopped responding')

# ---------- Translation review ----------
$rows = New-Object 'System.Collections.Generic.List[string[]]'
@(@('ok','Save changes','ذخیرهٔ تغییرات'), @('ph','You have %d days','شما روز دارید'), @('same','Learn more here','Learn more here'), @('long','Settings','تنظیمات مربوط به این برنامه'),
  @('c1','Cancel','لغو'), @('c2','Cancel','لغو'), @('c3','Cancel','انصراف'), @('ar','Book','كتاب'), @('num','Free for 30 days','۲۰ روز رایگان'), @('numok','Free for 30 days','۳۰ روز رایگان'),
  @('brand','Duolingo','Duolingo'), @('font','sans-serif-medium','sans-serif-medium'), @('br','Equal to<br>%d a month','معادل<br>%d در ماه'), @('empty','Next','')) | ForEach-Object { $rows.Add([string[]]$_) }
$found = @{}; [APKEasyTool.TranslationReview]::Check($rows, 'fa') | ForEach-Object { $found[$_.Name] = $_.Problem }
Check 'review: broken, untranslated, long, inconsistent, letters, numbers' ($found['ph'] -match '^Broken' -and $found['same'] -match 'Not translated' -and $found['long'] -match 'longer' -and $found['c3'] -match 'لغو' -and $found['ar'] -match 'Arabic' -and $found.ContainsKey('num'))
Check 'review: good, brand and empty ones are not listed' (-not ($found.ContainsKey('ok') -or $found.ContainsKey('c1') -or $found.ContainsKey('brand') -or $found.ContainsKey('font') -or $found.ContainsKey('br') -or $found.ContainsKey('empty')))
Check 'review: Persian letters corrected' ([APKEasyTool.TranslationReview]::FixPersianLetters('كتابي') -eq 'کتابی')

$why = ''
Check 'shape: numbered placeholders may change places, others not' ([APKEasyTool.StringShape]::Validate('%1$s of %2$s', '%2$s / %1$s', [ref]$why) -and -not [APKEasyTool.StringShape]::Validate('%s of %d', '%d / %s', [ref]$why) -and -not [APKEasyTool.StringShape]::Validate('%1$s of %2$s', '%1$s / %1$s', [ref]$why))

# ---------- Right-to-left layout ----------
Add-Type -Path "$src\RtlLayout.cs", "$src\SplashScreen.cs", "$src\AppColors.cs" -ReferencedAssemblies System.Core, System.Drawing
$p = NewProject
foreach ($d in 'layout', 'values', 'drawable') { New-Item -ItemType Directory -Path "$p\res\$d" | Out-Null }
$files = @{
  'AndroidManifest.xml' = '<manifest package="a.b"><application android:label="x" android:supportsRtl="false" android:theme="@style/App"><activity android:name=".A" android:theme="@style/Empty"/></application></manifest>'
  'res\layout\a.xml' = '<?xml version="1.0" encoding="utf-8"?>
<LinearLayout android:gravity="left|center_vertical" xmlns:android="http://schemas.android.com/apk/res/android" xmlns:app="http://schemas.android.com/apk/res-auto">
    <TextView android:text="a > b" android:paddingLeft="4.0dp" android:layout_marginRight="2.0dp" app:layout_constraintLeft_toLeftOf="parent" />
    <TextView android:paddingLeft="4.0dp" android:paddingStart="5.0dp" />
    <View android:layout_gravity="left|right" />
</LinearLayout>'
  'res\layout\drawer.xml' = '<androidx.drawerlayout.widget.DrawerLayout><FrameLayout /><ListView android:layout_gravity="left"><View android:layout_gravity="right" /></ListView></androidx.drawerlayout.widget.DrawerLayout>'
  'res\values\styles.xml' = '<resources>
    <style name="App" parent="@style/Base">
        <item name="android:paddingLeft">1.0dp</item>
    </style>
    <style name="Empty" parent="@style/App" />
    <style name="Other"><item name="android:gravity">left</item></style>
</resources>'
  'res\values\attrs.xml' = '<resources><attr name="layout_constraintLeft_toLeftOf" format="reference" /><attr name="layout_constraintStart_toStartOf" format="reference" /></resources>'
  'res\drawable\ic_arrow_back.xml' = '<vector android:height="24.0dp"><path android:pathData="M1,1" /></vector>'
  'res\drawable\ic_skip_next.xml' = '<vector android:height="24.0dp"><path android:pathData="M1,1" /></vector>'
}
foreach ($f in $files.Keys) { [IO.File]::WriteAllText("$p\$f", $files[$f], $utf8) }
function Now($f) { return [IO.File]::ReadAllText("$p\$f") }
New-Item -ItemType Directory -Path "$p\res\drawable-hdpi" | Out-Null
$png = New-Object System.Drawing.Bitmap 2, 1; $png.SetPixel(0, 0, [System.Drawing.Color]::Red); $png.SetPixel(1, 0, [System.Drawing.Color]::Blue); $png.Save("$p\res\drawable-hdpi\btn_back.png"); $png.Save("$p\res\drawable-hdpi\ic_forward_30_white_24.png"); $png.Dispose()
[APKEasyTool.RtlLayout]::Apply($p, $false) | Out-Null
$png = New-Object System.Drawing.Bitmap "$p\res\drawable-ldrtl-hdpi\btn_back.png"
Check 'rtl: picture arrow mirrored, player button not' ($png.GetPixel(0, 0).B -eq 255 -and $png.GetPixel(1, 0).R -eq 255 -and -not (Test-Path "$p\res\drawable-ldrtl-hdpi\ic_forward_30_white_24.png")); $png.Dispose()
$a = Now 'res\layout\a.xml'
Check 'rtl: sides follow the direction' ($a.Contains('android:gravity="start|center_vertical"') -and $a.Contains('android:text="a > b" android:paddingStart="4.0dp" android:layout_marginEnd="2.0dp" app:layout_constraintStart_toStartOf="parent"'))
Check 'rtl: own start value and full width kept' ($a.Contains('android:paddingLeft="4.0dp" android:paddingStart="5.0dp"') -and $a.Contains('"left|right"'))
Check 'rtl: side menu keeps its side, its content does not' ((Now 'res\layout\drawer.xml').Contains('<ListView android:layout_gravity="left"><View android:layout_gravity="end"'))
Check 'rtl: manifest, styles and arrows' ((Now 'AndroidManifest.xml').Contains('supportsRtl="true"') -and (Now 'res\values\styles.xml').Contains('"android:paddingStart">1.0dp') -and (Now 'res\drawable\ic_arrow_back.xml').Contains('autoMirrored="true"') -and (Now 'res\drawable\ic_skip_next.xml') -eq $files['res\drawable\ic_skip_next.xml'])
Check 'rtl: not forced on other languages' (-not (Now 'res\values\styles.xml').Contains('layoutDirection'))
[APKEasyTool.RtlLayout]::Apply($p, $true) | Out-Null
Check 'rtl: forced for every phone only in the app''s themes' (([regex]::Matches((Now 'res\values\styles.xml'), 'layoutDirection')).Count -eq 2 -and (Now 'res\values\styles.xml') -match 'name="App"[^>]*>\s*<item name="android:layoutDirection">rtl')
$text = (Now 'res\layout\a.xml').Replace('a > b', 'edited later'); [IO.File]::WriteAllText("$p\res\layout\a.xml", $text, $utf8)
[APKEasyTool.RtlLayout]::Undo($p)
$same = $true; foreach ($f in $files.Keys) { if ((Now $f) -ne $files[$f].Replace('a > b', 'edited later')) { $same = $false; Write-Host "  differs: $f" } }
Check 'rtl: undone exactly, later edits stay' ($same -and -not (Test-Path "$p\res\drawable-ldrtl-hdpi") -and -not [APKEasyTool.RtlLayout]::IsApplied($p))

# ---------- Signing keys and their backup ----------
$p = NewProject
[IO.File]::WriteAllBytes("$p\mine.jks", [byte[]](1, 2, 3)); [IO.File]::WriteAllBytes("$p\other.jks", [byte[]](4, 5))
$v = New-Object APKEasyTool.KeyVault "$p\Keys"
Check 'keys: nothing to back up at first' (-not $v.NeedsBackup)
$v.Add("$p\mine.jks", 'secret-1', 'My: key', 'aa') | Out-Null
$v.Add("$p\other.jks", 'secret-2', 'My: key', 'bb') | Out-Null
$v.Add("$p\mine.jks", 'secret-1', 'again', 'aa') | Out-Null
Check 'keys: stored once, own file each' ($v.Keys.Count -eq 2 -and $v.Keys[0].File -ne $v.Keys[1].File -and $v.NeedsBackup)
$listText = [IO.File]::ReadAllText("$p\Keys\keys.xml")
$v = New-Object APKEasyTool.KeyVault "$p\Keys"
Check 'keys: read back, password not readable in the file' ($v.Keys[0].Password -eq 'secret-1' -and $listText -notmatch 'secret')
$v.Backup("$p\b.aetkeys", 'long password')
$raw = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes("$p\b.aetkeys"))
Check 'keys: backup is encrypted and noted' ($raw -notmatch 'secret|keys\.xml' -and -not $v.NeedsBackup)
$w = New-Object APKEasyTool.KeyVault "$p\New"
$wrong = $false; try { $w.Restore("$p\b.aetkeys", 'wrong') | Out-Null } catch { $wrong = $true }
Check 'keys: wrong password refused, nothing written' ($wrong -and $w.Keys.Count -eq 0 -and -not (Test-Path "$p\New"))
$n = $w.Restore("$p\b.aetkeys", 'long password'); $again = $w.Restore("$p\b.aetkeys", 'long password')
Check 'keys: all restored once' ($n -eq 2 -and $again -eq 0 -and $w.Keys[1].Password -eq 'secret-2' -and [IO.File]::ReadAllBytes($w.PathOf($w.Keys[1])).Length -eq 2)
$b = [IO.File]::ReadAllBytes("$p\b.aetkeys"); $b[60] = $b[60] -bxor 1; [IO.File]::WriteAllBytes("$p\b.aetkeys", $b)
$bad = $false; try { $w.Restore("$p\b.aetkeys", 'long password') | Out-Null } catch { $bad = $true }
Check 'keys: changed backup refused' $bad
Add-Type -Path "$src\KeyTool.cs" -ReferencedAssemblies System.Core
$fp = (1..32 | ForEach-Object { 'AB' }) -join ':'
Check 'keys: keytool output read' ([APKEasyTool.KeyTool]::Read("Entry type: PrivateKeyEntry`n SHA1: x`n`t SHA256: $fp", 0).Sha256 -eq ('ab' * 32) -and [APKEasyTool.KeyTool]::Read('Entry type: trustedCertEntry', 0).Error -ne '' -and [APKEasyTool.KeyTool]::Read('keystore password was incorrect', 1).Error -match 'wrong')

# ---------- Store check ----------
Add-Type -Path "$src\StoreCheck.cs", "$src\PaymentInfo.cs" -ReferencedAssemblies System.Core, System.Xml, System.Xml.Linq, System.IO.Compression, System.IO.Compression.FileSystem
$none = [string[]]@()
$i = [APKEasyTool.StoreCheck]::Analyze("package: name='a.b'`nuses-permission: name='android.permission.READ_SMS'`nuses-permission: name='android.permission.CAMERA'`nuses-permission: name='com.android.vending.BILLING'`napplication-debuggable`n", $none)
Check 'store: permissions, Google payment and test build found' (@($i | Where-Object { $_.Serious }).Count -eq 3 -and $i[0].Text -match 'READ_SMS' -and @($i | Where-Object { $_.Text -match 'CAMERA' -and -not $_.Serious }).Count -eq 1)
Check 'store: plain app has no remarks' ([APKEasyTool.StoreCheck]::Analyze("uses-permission: name='android.permission.INTERNET'`n", $none).Count -eq 0)
$z = [IO.Compression.ZipFile]::Open("$p\a.apk", 'Create'); $sw = New-Object IO.StreamWriter $z.CreateEntry('classes2.dex').Open(); $sw.Write('xx https://api.zarinpal.com/pg xx'); $sw.Dispose(); $z.Dispose()
Check 'store: gateway found in the code' (([APKEasyTool.StoreCheck]::FindGateways("$p\a.apk") -join ',') -eq 'Zarinpal')
[APKEasyTool.StoreCheck]::Remember("$p\h\s.xml", 'a.b', 7, 'cc'); [APKEasyTool.StoreCheck]::Remember("$p\h\s.xml", 'a.b', 9, 'dd')
$l = [APKEasyTool.StoreCheck]::Last("$p\h\s.xml", 'a.b')
Check 'store: last version remembered' ($l.VersionCode -eq 9 -and $l.Sha256 -eq 'dd' -and [APKEasyTool.StoreCheck]::Last("$p\h\s.xml", 'c.d') -eq $null)

# ---------- In-app payments (shown only) ----------
$p = NewProject
foreach ($d in 'smali\com\android\billingclient', 'smali_classes2\ir\myket\billingclient', 'smali_classes2\a') { New-Item -ItemType Directory -Path "$p\$d" | Out-Null }
[IO.File]::WriteAllText("$p\AndroidManifest.xml", '<manifest><uses-permission android:name="ir.mservices.market.BILLING"/><application><activity android:exported="true" android:name="a.b.PaywallActivity"/><activity android:name="a.purchase.MainActivity"/></application></manifest>', $utf8)
[IO.File]::WriteAllText("$p\smali_classes2\a\b.smali", 'const-string v0, "https://api.zarinpal.com/pg"', $utf8)
$s = [APKEasyTool.PaymentInfo]::FindSystems($p)
Check 'payments: working and left-over systems told apart' ($s.Count -eq 2 -and $s[0] -match '^Google Play - only its code' -and $s[1] -eq 'Myket')
Check 'payments: screens and websites found' (([APKEasyTool.PaymentInfo]::FindScreens($p) -join ',') -eq 'a.b.PaywallActivity' -and ([APKEasyTool.PaymentInfo]::FindGateways($p) -join ',') -eq 'Zarinpal')

# ---------- Splash screen ----------
function SplashProject($activities, $appTheme) {
    $d = NewProject
    foreach ($x in 'res\values', 'res\drawable', 'smali\a') { New-Item -ItemType Directory -Path "$d\$x" | Out-Null }
    $l = '<intent-filter><category android:name="android.intent.category.LAUNCHER"/></intent-filter>'
    [IO.File]::WriteAllText("$d\AndroidManifest.xml", "<manifest package=`"a`"><application$appTheme>" + $activities.Replace('LAUNCH', $l) + '</application></manifest>', $utf8)
    [IO.File]::WriteAllText("$d\res\values\styles.xml", '<resources><style name="AppTheme" parent="@style/Theme.X"><item name="android:windowBackground">@color/page</item></style><style name="SplashTheme" parent="@style/AppTheme"><item name="android:windowBackground">@drawable/splash_bg</item></style></resources>', $utf8)
    [IO.File]::WriteAllText("$d\res\values\colors.xml", '<resources><color name="page">#ffeeeeee</color><color name="brand">#ff112233</color></resources>', $utf8)
    [IO.File]::WriteAllText("$d\res\drawable\splash_bg.xml", '<layer-list xmlns:android="x"><item android:drawable="@color/brand"/></layer-list>', $utf8)
    return $d
}
function Snapshot($d) { (Get-ChildItem $d -Recurse -File | Sort-Object FullName | ForEach-Object { $_.FullName.Substring($d.Length) + [IO.File]::ReadAllText($_.FullName) }) -join '|' }
$logo = New-Object System.Drawing.Bitmap 50, 50
$red = [System.Drawing.Color]::FromArgb(200, 0, 0)

$p = SplashProject '<activity android:name="a.Main" android:theme="@style/SplashTheme">LAUNCH</activity><activity android:name="a.Other" android:theme="@style/SplashTheme"/>' ' android:theme="@style/AppTheme"'
$before = Snapshot $p
$i = [APKEasyTool.SplashScreen]::Read($p)
Check 'splash: own theme and its color found' ($i.Found -and $i.OldAndroidToo -and $i.Color -eq '#112233')
[APKEasyTool.SplashScreen]::Apply($p, $red, $logo)
[APKEasyTool.SplashScreen]::Apply($p, $red, $null)
$m = [IO.File]::ReadAllText("$p\AndroidManifest.xml"); $v = [IO.File]::ReadAllText("$p\res\values\aet_splash.xml"); $v31 = [IO.File]::ReadAllText("$p\res\values-v31\aet_splash.xml")
Check 'splash: only the start screen gets the new theme' ($m.Contains('"a.Main" android:theme="@style/aet_splash_theme1"') -and $m.Contains('"a.Other" android:theme="@style/SplashTheme"'))
Check 'splash: repeated and plain' ($v.Contains('parent="@style/SplashTheme"') -and $v.Contains('#C80000') -and $v.Contains('android:windowBackground') -and $v31.Contains('windowSplashScreenAnimatedIcon">@android:color/transparent') -and -not (Test-Path "$p\res\drawable-xhdpi"))
Check 'splash: new color read back' ([APKEasyTool.SplashScreen]::Read($p).Color -eq '#C80000')
[APKEasyTool.RtlLayout]::Apply($p, $true) | Out-Null
Check 'splash: right-to-left still reaches the original theme' ([IO.File]::ReadAllText("$p\res\values\styles.xml") -match 'SplashTheme" parent="@style/AppTheme">\s*<item name="android:layoutDirection"')
[APKEasyTool.RtlLayout]::Undo($p)
[APKEasyTool.SplashScreen]::Restore($p)
Check 'splash: restored exactly' ((Snapshot $p) -eq $before -and -not (Test-Path "$p\res\values-v31"))

$p = SplashProject '<activity android:name="a.Main"/><activity-alias android:name="a.Alias" android:targetActivity="a.Main">LAUNCH</activity-alias>' ' android:theme="@style/AppTheme"'
$before = Snapshot $p
[APKEasyTool.SplashScreen]::Apply($p, $red, $logo)
$m = [IO.File]::ReadAllText("$p\AndroidManifest.xml"); $v = [IO.File]::ReadAllText("$p\res\values\aet_splash.xml")
Check 'splash: normal app theme keeps its page background' ($m.Contains('<activity android:theme="@style/aet_splash_theme1" android:name="a.Main"/>') -and -not $v.Contains('windowBackground') -and -not [APKEasyTool.SplashScreen]::Read($p).OldAndroidToo)
[APKEasyTool.SplashScreen]::Restore($p)
Check 'splash: start screen without a theme restored' ((Snapshot $p) -eq $before)

# ---------- App colors ----------
$p = NewProject
foreach ($x in 'values', 'values-night', 'layout', 'drawable') { New-Item -ItemType Directory -Path "$p\res\$x" | Out-Null }
[IO.File]::WriteAllText("$p\AndroidManifest.xml", '<manifest><application android:theme="@style/AppTheme"/></manifest>', $utf8)
[IO.File]::WriteAllText("$p\res\values\styles.xml", '<resources><style name="AppTheme" parent="@style/Theme.X"><item name="colorPrimary">@color/brand</item><item name="colorAccent">#0f0</item></style></resources>', $utf8)
[IO.File]::WriteAllText("$p\res\values\colors.xml", '<resources><color name="brand">#ff4195D3</color><color name="same">#4195d3</color><color name="half">#804195d3</color><color name="none">#004195d3</color><color name="other">#ff112233</color></resources>', $utf8)
[IO.File]::WriteAllText("$p\res\values-night\colors.xml", '<resources><color name="brand">#ff4195d3</color></resources>', $utf8)
[IO.File]::WriteAllText("$p\res\layout\a.xml", '<View android:text="#4195d3" android:background="#4195d3" android:tint="@color/brand"/>', $utf8)
[IO.File]::WriteAllText("$p\res\drawable\ic_launcher_x.xml", '<path android:fillColor="#4195d3"/>', $utf8)
$before = Snapshot $p
$g = [APKEasyTool.AppColors]::Read($p)
$blue = $g | Where-Object { $_.Key -eq 'd#4195D3' }
Check 'colors: same colors grouped, main ones named' ($blue.Names.Count -eq 3 -and $blue.Roles -contains 'Primary' -and ($g | Where-Object { $_.Roles -contains 'Accent' }).Original -eq '#00FF00' -and $g[0].Roles.Count -gt 0)
$w = New-Object 'System.Collections.Generic.Dictionary[string,System.Drawing.Color]'
$w['d#4195D3'] = $red
$n = [APKEasyTool.AppColors]::Apply($p, $w)
$c = [IO.File]::ReadAllText("$p\res\values\colors.xml")
Check 'colors: all places changed, transparency kept' ($n -eq 4 -and $c.Contains('"brand">#ffc80000') -and $c.Contains('"same">#c80000') -and $c.Contains('"half">#80c80000') -and $c.Contains('"none">#004195d3'))
Check 'colors: texts, app icon and dark mode stay' ([IO.File]::ReadAllText("$p\res\layout\a.xml").StartsWith('<View android:text="#4195d3" android:background="#c80000"') -and [IO.File]::ReadAllText("$p\res\drawable\ic_launcher_x.xml").Contains('#4195d3') -and [IO.File]::ReadAllText("$p\res\values-night\colors.xml").Contains('#ff4195d3'))
$w['d#4195D3'] = [System.Drawing.Color]::FromArgb(17, 34, 51)
[APKEasyTool.AppColors]::Apply($p, $w) | Out-Null
$blue = [APKEasyTool.AppColors]::Read($p) | Where-Object { $_.Key -eq 'd#4195D3' }
Check 'colors: changed again, not mixed with a color of the same value' ($blue.Now -eq '#112233' -and $blue.Names.Count -eq 3 -and $blue.Roles -contains 'Primary')
[APKEasyTool.AppColors]::Restore($p)
Check 'colors: restored exactly' ((Snapshot $p) -eq $before)

if ($script:failures -gt 0) { Write-Host "$script:failures test(s) failed" -ForegroundColor Red; exit 1 }
Write-Host 'All regression tests passed'
