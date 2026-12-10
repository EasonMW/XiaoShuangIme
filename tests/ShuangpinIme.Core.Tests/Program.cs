using System.Net;
using System.Security.Cryptography;
using System.Text;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Schemes;
using ShuangpinIme.Core.Updater;

int passed = 0, failed = 0;

void Assert(bool cond, string name, string detail = "")
{
    if (cond)
    {
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    else
    {
        Console.WriteLine($"[FAIL] {name} :: {detail}");
        failed++;
    }
}

void TypeAndCheck(ImeEngine eng, string keys, string expectedTop, string testName)
{
    eng.Clear();
    foreach (char c in keys) eng.ProcessChar(c);
    var state = eng.GetViewState();
    string top = state.Candidates.Count > 0 ? state.Candidates[0].Text : "<empty>";
    Assert(top == expectedTop, testName, $"input='{keys}', expected='{expectedTop}', got='{top}' (preedit='{state.PreeditDisplay}')");
}

var lexicon = new LexiconStore();
var xiaohe = SchemeCatalog.CreateXiaohe();
var ms = SchemeCatalog.CreateMicrosoft();
var zrm = SchemeCatalog.CreateZiranma();
var yx = SchemeCatalog.CreateXiaoheYinXing();

// 1. Hybrid Shuangpin + Full Pinyin (Xiaohe)
var engine = new ImeEngine(lexicon, xiaohe) { InputMode = InputMode.HybridShuangpinAndQuanpin };
TypeAndCheck(engine, "vsgo", "中国", "小鹤双拼：vsgo -> 中国");
TypeAndCheck(engine, "zhongguo", "中国", "双全混输(全拼)：zhongguo -> 中国");
TypeAndCheck(engine, "ulpb", "双拼", "小鹤双拼：ulpb -> 双拼");
TypeAndCheck(engine, "shuangpin", "双拼", "双全混输(全拼)：shuangpin -> 双拼");
TypeAndCheck(engine, "womfjbtmtmqibuco", "我们今天天气不错", "小鹤双拼整句：womfjbtmtmqibuco -> 我们今天天气不错");
TypeAndCheck(engine, "womenjintiantianqibucuo", "我们今天天气不错", "双全混输(全拼整句)：womenjintiantianqibucuo -> 我们今天天气不错");

// 2. Xiaohe YinXing (Shape Assist)
engine.ActiveScheme = yx;
engine.InputMode = InputMode.XiaoheYinXing;
TypeAndCheck(engine, "mkry", "明", "小鹤音形：mkry -> 明");
TypeAndCheck(engine, "hcnz", "好", "小鹤音形：hcnz -> 好");

// 3. Microsoft Shuangpin (with semicolon ; = ing)
engine.ActiveScheme = ms;
engine.InputMode = InputMode.HybridShuangpinAndQuanpin;
TypeAndCheck(engine, "m;", "明", "微软双拼分号键：m; -> 明");
TypeAndCheck(engine, "vsgo", "中国", "微软双拼：vsgo -> 中国");

// 4. Ziranma
engine.ActiveScheme = zrm;
TypeAndCheck(engine, "vsgo", "中国", "自然码：vsgo -> 中国");

// 5. Smart Next-Word Association
engine.ActiveScheme = xiaohe;
engine.Clear();
foreach (char c in "womf") engine.ProcessChar(c);
string? committed = engine.SelectCandidate(0);
var assocState = engine.GetViewState();
Assert(committed == "我们" && assocState.IsAssociationMode && assocState.Candidates.Count > 0,
    "提交后触发智能联想", $"committed='{committed}', assocCount={assocState.Candidates.Count}");
engine.ResetInputContext();
Assert(!engine.HasActiveComposition && !engine.HasCandidates && !engine.GetViewState().IsAssociationMode,
    "切换输入焦点清除组词和联想");

// 6. Dynamic User Frequency Learning
lexicon.RecordCommit("自造测试词", "zi zao ce shi ci", null);
lexicon.RecordCommit("自造测试词", "zi zao ce shi ci", null);
TypeAndCheck(engine, "zizaoceshici", "自造测试词", "动态自学习词库调频");

// 7. Rime .dict.yaml Loader
string tmpYaml = Path.Combine(Path.GetTempPath(), "spime_test.dict.yaml");
File.WriteAllText(tmpYaml, "---\nname: test\n...\n量子计算\tliang zi ji suan\t99999\n", Encoding.UTF8);
int yamlAdded = lexicon.LoadRimeYaml(tmpYaml);
File.Delete(tmpYaml);
Assert(yamlAdded >= 1, "Rime/雾凇 .dict.yaml 导入", $"added={yamlAdded}");
TypeAndCheck(engine, "liangzijisuan", "量子计算", "导入词库立即生效(全拼)");
TypeAndCheck(engine, "llzijisr", "量子计算", "导入词库立即生效(小鹤双拼)");

var regressionDir = Directory.CreateTempSubdirectory("spime-lexicon-test-");
try
{
    string customDict = Path.Combine(regressionDir.FullName, "custom.tsv");
    string invalidDict = Path.Combine(regressionDir.FullName, "invalid.tsv");
    File.WriteAllText(customDict, "龘\tda\t99999\tzz\n");
    File.WriteAllText(invalidDict, "this file has no dictionary entries\n");

    using (var newLexicon = new LexiconStore())
    {
        Assert(newLexicon.CountDictionaryEntries(customDict) == 1 &&
            newLexicon.CountDictionaryEntries(invalidDict) == 0 &&
            newLexicon.GetShapeCode("龘") is null, "验证词库内容时拒绝空词库且不改动当前词库");
        newLexicon.LoadDirectory(regressionDir.FullName);
        Assert(newLexicon.GetShapeCode("龘") == "zz", "首次建立词库缓存保留自定义鹤形码");
    }

    using var cachedLexicon = new LexiconStore();
    cachedLexicon.LoadDirectory(regressionDir.FullName);
    Assert(cachedLexicon.GetShapeCode("龘") == "zz" &&
        cachedLexicon.LookupExact("da").Any(e => e.Text == "龘" && e.ShapeCode == "zz") &&
        cachedLexicon.LookupPrefix("da").Any(e => e.Entry.Text == "龘" && e.Entry.ShapeCode == "zz"),
        "重新打开词库缓存时恢复自定义鹤形码");
    var cachedEngine = new ImeEngine(cachedLexicon, yx) { InputMode = InputMode.XiaoheYinXing };
    TypeAndCheck(cachedEngine, "dazz", "龘", "重新打开缓存后支持自定义音形选词");

    File.AppendAllText(customDict, "词库测试\tci ku ce shi\t10000\n");
    using var stopLookup = new CancellationTokenSource();
    var lookups = Task.Run(() =>
    {
        while (!stopLookup.IsCancellationRequested)
        {
            if (!cachedLexicon.LookupExact("da").Any(e => e.Text == "龘"))
                return false;
            Thread.Yield();
        }
        return true;
    });
    try
    {
        cachedLexicon.LoadDirectory(regressionDir.FullName);
    }
    finally
    {
        stopLookup.Cancel();
    }
    Assert(await lookups && cachedLexicon.LookupExact("ci ku ce shi").Any(e => e.Text == "词库测试"),
        "词库重建期间仍可查询，完成后新词生效");
}
finally
{
    foreach (var file in regressionDir.EnumerateFiles()) file.Delete();
    regressionDir.Delete();
}

byte[] updateContent = "ordinary update test data"u8.ToArray();
string updateHash = Convert.ToHexString(SHA256.HashData(updateContent));
const string releasePage = "https://github.com/EasonMW/XiaoShuangIme/releases/tag/v1.7.1";
const string versionedManifest = "https://github.com/EasonMW/XiaoShuangIme/releases/download/v1.7.1/update.json";
const string latestManifest = AppUpdater.ReleasesUrl + "/download/update.json";

int apiCalls = 0;
using (var withManifest = new HttpClient(new TestUpdateServer(request =>
    request.RequestUri!.AbsoluteUri switch
    {
        latestManifest => Redirect(versionedManifest),
        versionedManifest => Redirect("https://release-assets.githubusercontent.com/update.json"),
        "https://release-assets.githubusercontent.com/update.json" => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""
                {"version":"1.7.1","notes":"Test release","sha256":"{{updateHash}}","size":{{updateContent.Length}}}
                """)
        },
        _ => RateLimited()
    })))
{
    var update = await AppUpdater.CheckForUpdateAsync(withManifest, "1.7.0");
    Assert(update.Success && update.HasUpdate && update.CanInstall && update.InstallerSha256 == updateHash &&
        update.ReleasePageUrl == releasePage && update.DownloadUrl.EndsWith("/v1.7.1/XiaoShuangIme_Setup_1.7.1.exe") &&
        apiCalls == 0, "使用 GitHub Release 清单检测和校验升级，无需 API 配额");
    var current = await AppUpdater.CheckForUpdateAsync(withManifest, "1.7.1");
    Assert(current.Success && !current.HasUpdate, "升级到同一版本后不再提示更新");
}

HttpResponseMessage RateLimited()
{
    apiCalls++;
    return new HttpResponseMessage(HttpStatusCode.Forbidden);
}

static HttpResponseMessage Redirect(string url)
{
    var response = new HttpResponseMessage(HttpStatusCode.Found);
    response.Headers.Location = new Uri(url);
    return response;
}

using (var official = new HttpClient(new TestUpdateServer(request =>
    request.RequestUri!.AbsoluteUri == latestManifest ? new HttpResponseMessage(HttpStatusCode.NotFound)
        : request.RequestUri.Host == "api.github.com" ? new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""
                {"tag_name":"v1.7.1","assets":[{"name":"XiaoShuangIme_Setup_1.7.1.exe","digest":"sha256:{{updateHash}}","size":{{updateContent.Length}}}]}
                """),
        }
        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(updateContent) })))
{
    var update = await AppUpdater.CheckForUpdateAsync(official, "1.7.0");
    Assert(update.Success && update.HasUpdate && update.CanInstall && update.InstallerSha256 == updateHash,
        "软件更新使用 GitHub 官方资产的 SHA-256");

    var download = await AppUpdater.DownloadInstallerAsync(official, update);
    Assert(download.Success && download.InstallerPath is not null &&
        File.ReadAllBytes(download.InstallerPath).AsSpan().SequenceEqual(updateContent),
        "安装包校验通过后才生成可交付文件");
    if (download.InstallerPath is { } downloaded)
    {
        File.Delete(downloaded);
        Directory.Delete(Path.GetDirectoryName(downloaded)!);
    }

    var checksumMismatch = update with { InstallerSha256 = new string('0', 64) };
    var rejected = await AppUpdater.DownloadInstallerAsync(official, checksumMismatch);
    Assert(!rejected.Success && rejected.InstallerPath is null, "SHA-256 不符时中止一键升级");
}

using (var fallback = new HttpClient(new TestUpdateServer(request =>
    request.RequestUri!.AbsoluteUri switch
    {
        latestManifest => Redirect("https://example.test/update.json"),
        AppUpdater.ReleasesUrl => Redirect(releasePage),
        _ => RateLimited()
    })))
{
    var update = await AppUpdater.CheckForUpdateAsync(fallback, "1.7.0");
    var download = await AppUpdater.DownloadInstallerAsync(fallback, update);
    Assert(update.Success && update.HasUpdate && !update.CanInstall && !download.Success &&
        update.ReleasePageUrl == releasePage && apiCalls == 1, "拒绝非 GitHub 清单跳转并引导到官方发布页");
}

// 8. Real rime-ice 200k+ lexicon test
string dictsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "dicts"));
if (Directory.Exists(dictsDir))
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var bigLex = new LexiconStore();
    int added = bigLex.LoadDirectory(dictsDir);
    sw.Stop();
    Console.WriteLine($"[INFO] Loaded {added:N0} entries from rime-ice in {sw.ElapsedMilliseconds} ms (total={bigLex.TotalEntries:N0})");

    var bigEng = new ImeEngine(bigLex, xiaohe) { InputMode = InputMode.HybridShuangpinAndQuanpin };
    TypeAndCheck(bigEng, "nihao", "你好", "雾凇大词库(全拼)：nihao -> 你好");
    var stNihao = bigEng.GetViewState();
    Assert(stNihao.TotalCandidates >= 15, "雾凇大词库 nihao 多页候选词数量", $"total={stNihao.TotalCandidates}, page1={string.Join(",", stNihao.Candidates.Select(c => c.Text))}");
    Console.WriteLine($"[INFO] nihao page1: {string.Join(" | ", stNihao.Candidates.Select(c => c.Text))} (total={stNihao.TotalCandidates})");

    TypeAndCheck(bigEng, "nihc", "你好", "雾凇大词库(小鹤双拼)：nihc -> 你好");
    bigEng.Clear();
    foreach (char c in "ni") bigEng.ProcessChar(c);
    var stNi = bigEng.GetViewState();
    Assert(stNi.Candidates[0].Text == "你" && stNi.TotalCandidates >= 20, "雾凇大词库单音节 ni 首选与翻页", $"top={stNi.Candidates[0].Text}, total={stNi.TotalCandidates}");
    Console.WriteLine($"[INFO] ni page1: {string.Join(" | ", stNi.Candidates.Select(c => c.Text))} (total={stNi.TotalCandidates})");

    TypeAndCheck(bigEng, "womfjbtmtmqibuco", "我们今天天气不错", "雾凇大词库(小鹤整句)：womfjbtmtmqibuco -> 我们今天天气不错");
    TypeAndCheck(bigEng, "womenjintiantianqibucuo", "我们今天天气不错", "雾凇大词库(全拼整句)：womenjintiantianqibucuo -> 我们今天天气不错");
    TypeAndCheck(bigEng, "wotingtianyouming", "我听天由命", "雾凇大词库(全拼成语整句)：wotingtianyouming -> 我听天由命");
    TypeAndCheck(bigEng, "wotktmyzmk", "我听天由命", "雾凇大词库(小鹤成语整句)：wotktmyzmk -> 我听天由命");

    // Test automatic phrase learning from sequential partial selections
    bigEng.Clear();
    foreach (char c in "womfxk") bigEng.ProcessChar(c); // wo men + xiao/xiang
    bigEng.SelectCandidate(0); // commit first part or full
    bigEng.Clear();
    bigLex.RecordCommit("张三丰", "zhang san feng", null, boostWeight: 3);
    TypeAndCheck(bigEng, "zhangsanfeng", "张三丰", "自学习词组优先置顶：zhangsanfeng -> 张三丰");

    // Test Wubi 86 (lazy-loaded on demand!)
    bigLex.EnsureWubiLoaded();
    Assert(bigLex.WubiEntries > 50000, "五笔86按需加载大词库", $"wubiEntries={bigLex.WubiEntries}");
    bigEng.InputMode = InputMode.Wubi86;
    TypeAndCheck(bigEng, "a", "工", "五笔86一级简码：a -> 工");
    TypeAndCheck(bigEng, "khlg", "中国", "五笔86词组：khlg -> 中国");

    // Test all new mainstream Shuangpin schemes
    bigEng.InputMode = InputMode.ShuangpinOnly;
    bigEng.ActiveScheme = SchemeCatalog.CreateSmartAbc();
    TypeAndCheck(bigEng, "asgo", "中国", "智能ABC双拼：asgo -> 中国");
    bigEng.ActiveScheme = SchemeCatalog.CreateZiguang();
    TypeAndCheck(bigEng, "uhgo", "中国", "紫光双拼：uhgo -> 中国");
    bigEng.ActiveScheme = SchemeCatalog.CreatePinyinJiajia();
    TypeAndCheck(bigEng, "vygo", "中国", "拼音加加双拼：vygo -> 中国");

    // Test Quanpin 简拼 (shm/zhg) and mid-typing prefix completion (shenm/nih/zhongg)
    bigEng.InputMode = InputMode.QuanpinOnly;
    TypeAndCheck(bigEng, "shm", "什么", "全拼简拼(含sh)：shm -> 什么");
    TypeAndCheck(bigEng, "shenm", "什么", "全拼半输入补全：shenm -> 什么");
    TypeAndCheck(bigEng, "zhongg", "中国", "全拼半输入补全：zhongg -> 中国");

    bigEng.Clear(); foreach (char c in "nih") bigEng.ProcessChar(c);
    var stNih = bigEng.GetViewState().Candidates.Select(c => c.Text).ToList();
    Assert(stNih.Take(5).Contains("你好"), "全拼半输入补全：nih 首页含 你好", string.Join(",", stNih));

    bigEng.Clear(); foreach (char c in "zhg") bigEng.ProcessChar(c);
    var stZhg = bigEng.GetViewState().Candidates.Select(c => c.Text).ToList();
    Assert(stZhg.Take(5).Contains("这个") && stZhg.Count >= 5, "全拼简拼(含zh)：zhg 首页含 这个", string.Join(",", stZhg));

    // Test mixed full+initials (全简混拼)
    TypeAndCheck(bigEng, "zmyang", "怎么样", "全简混拼：zmyang -> 怎么样");
    TypeAndCheck(bigEng, "weishm", "为什么", "全简混拼：weishm -> 为什么");
    TypeAndCheck(bigEng, "zgren", "中国人", "全简混拼：zgren -> 中国人");
    TypeAndCheck(bigEng, "bjdaxue", "北京大学", "全简混拼：bjdaxue -> 北京大学");

    // Test long partial/mixed sentences (never empty, live sentence completion!)
    TypeAndCheck(bigEng, "nzmle", "你怎么了", "简拼整句：nzmle -> 你怎么了");
    TypeAndCheck(bigEng, "wxhn", "我喜欢你", "简拼整句：wxhn -> 我喜欢你");
    TypeAndCheck(bigEng, "jintiantianq", "今天天气", "长句半输入实时补全：jintiantianq -> 今天天气");
    TypeAndCheck(bigEng, "wmjttqbc", "我们今天天气不错", "纯简拼长句：wmjttqbc -> 我们今天天气不错");

    // Test odd-key Shuangpin live completion
    bigEng.InputMode = InputMode.ShuangpinOnly;
    bigEng.ActiveScheme = xiaohe;
    TypeAndCheck(bigEng, "vsg", "中国", "纯双拼奇数键补全：vsg -> 中国");
    TypeAndCheck(bigEng, "womfjbt", "我们今天", "纯双拼奇数键整句补全：womfjbt -> 我们今天");

    // Test Chinese punctuation, alternating quotes, full-width, and Traditional hook
    var tt = new ShuangpinIme.Core.Text.TextTransform();
    Assert(tt.MapChinesePunctuation(',') == "，" && tt.MapChinesePunctuation('.') == "。" && tt.MapChinesePunctuation('?') == "？", "中文标点映射");
    Assert(tt.MapChinesePunctuation('"') == "“" && tt.MapChinesePunctuation('"') == "”", "成对中文引号自动交替");
    Assert(ShuangpinIme.Core.Text.TextTransform.ToFullWidth("ABC123 ") == "ＡＢＣ１２３\u3000", "半角转全角");

    bigEng.TraditionalConverter = s => s.Replace("国", "國");
    bigEng.TraditionalChinese = true;
    TypeAndCheck(bigEng, "vsgo", "中國", "繁体输出转换钩子：vsgo -> 中國");
    bigEng.TraditionalChinese = false;

    // Test single-letter / single-initial high-frequency recall
    bigEng.InputMode = InputMode.QuanpinOnly;
    bigEng.Clear(); foreach (char c in "l") bigEng.ProcessChar(c);
    var stL = bigEng.GetViewState();
    Assert(stL.Candidates.Select(c => c.Text).Contains("了") && stL.TotalCandidates >= 20, "单字母 l 首页含 了 且多页候选", $"total={stL.TotalCandidates}, page1={string.Join(",", stL.Candidates.Select(c => c.Text))}");
    Console.WriteLine($"[INFO] l page1: {string.Join(" | ", stL.Candidates.Select(c => c.Text))} (total={stL.TotalCandidates})");
    TypeAndCheck(bigEng, "d", "的", "单字母高频召回：d -> 的");
    TypeAndCheck(bigEng, "w", "我", "单字母高频召回：w -> 我");
    bigEng.Clear(); foreach (char c in "sh") bigEng.ProcessChar(c);
    var stSh = bigEng.GetViewState();
    Assert(stSh.TotalCandidates >= 20, "双声母 sh 多页候选", $"total={stSh.TotalCandidates}, page1={string.Join(",", stSh.Candidates.Select(c => c.Text))}");

    // Test TypingStatsTracker speed, accuracy & rating
    var tracker = new ShuangpinIme.Core.Stats.TypingStatsTracker();
    for (int i = 0; i < 20; i++) tracker.RecordKeystroke();
    tracker.RecordBackspace();
    tracker.RecordCommit(10, isFirstChoice: true);
    var summary = tracker.GetSummary();
    Assert(summary.SessionChars == 10 && summary.AccuracyPercent > 90 && summary.FirstChoicePercent == 100 && summary.OverallScore > 0 && summary.Grade != "-",
        "打字速度与准确率评分系统", $"cpm={summary.CurrentCpm}, acc={summary.AccuracyPercent}, score={summary.OverallScore}, grade={summary.Grade}");

    bigEng.Clear();
    foreach (char key in "nihao") bigEng.ProcessChar(key);
    Assert(bigEng.SelectCandidate(bigEng.PageSize) is null && bigEng.GetViewState().RawInput == "nihao",
        "候选数字选择不能跨页");
    Assert(bigEng.NextPage() && bigEng.SelectCandidate(-1) is null && bigEng.GetViewState().PageIndex == 1 &&
        bigEng.SelectCandidate(0) is not null, "只允许选择当前页的候选");
}

long typingTime = 0;
var idleTracker = new ShuangpinIme.Core.Stats.TypingStatsTracker(() => typingTime);
for (int key = 0; key < 4; key++)
{
    idleTracker.RecordKeystroke();
    typingTime += 1_000;
}
idleTracker.RecordCommit(4, isFirstChoice: true);
var beforePause = idleTracker.GetSummary();
typingTime += 2_000;
bool shortPauseStable = idleTracker.GetSummary() == beforePause;
typingTime += 90_000;
Assert(shortPauseStable && idleTracker.GetSummary() == beforePause && beforePause.CurrentCpm == 60,
    "空闲时重绘不会改变字速、评分或历史最高值");

idleTracker.RecordKeystroke();
typingTime += 1_000;
idleTracker.RecordCommit(2, isFirstChoice: false);
var afterPause = idleTracker.GetSummary();
Assert(afterPause.CurrentCpm == 72 && afterPause.FirstChoicePercent == 50,
    "恢复打字后按实际输入时间和候选位置计算评分");

idleTracker.ResetSession();
var emptySession = idleTracker.GetSummary();
Assert(emptySession.Grade == "-" && emptySession.OverallScore == 0 && emptySession.TotalChars == 6 &&
    emptySession.PeakCpm == afterPause.PeakCpm, "重置会话后等待打字，保留累计字数和历史最高字速");

// 14. 外观主题、自定义颜色与缩放配置序列化测试
var legacyCfg = System.Text.Json.JsonSerializer.Deserialize("{}", CoreJsonContext.Default.AppConfig);
Assert(legacyCfg is not null && legacyCfg.ThemeMode == ThemeMode.FollowSystem &&
    legacyCfg.ThemePreset == "default" && legacyCfg.CornerStyle == CornerStyle.Standard &&
    legacyCfg.CandidateScalePercent == 100 && legacyCfg.CandidateOpacity == 248 &&
    legacyCfg.CandidateBgColor is null && legacyCfg.HudBgColor is null,
    "旧版 config.json 默认跟随系统主题与标准外观");

var customCfg = new AppConfig
{
    ThemeMode = ThemeMode.Light,
    ThemePreset = "sakura",
    CornerStyle = CornerStyle.Rounded,
    ScalePercent = 125,
    CandidateScalePercent = 115,
    CandidateOpacity = 230,
    CandidateBgColor = "#FFF8FA",
    CandidateTextColor = "#1E293B",
    CandidateAccentColor = "#EC4899",
    HudBgColor = "#F8FAFC",
    HudKeyColor = "#FFFFFF",
    HudAccentColor = "#DB2777"
};
string customCfgJson = System.Text.Json.JsonSerializer.Serialize(customCfg, CoreJsonContext.Default.AppConfig);
var parsedCfg = System.Text.Json.JsonSerializer.Deserialize(customCfgJson, CoreJsonContext.Default.AppConfig);
Assert(parsedCfg is not null && parsedCfg.ThemeMode == ThemeMode.Light &&
    parsedCfg.ThemePreset == "sakura" && parsedCfg.CornerStyle == CornerStyle.Rounded &&
    parsedCfg.ScalePercent == 125 && parsedCfg.CandidateScalePercent == 115 &&
    parsedCfg.CandidateOpacity == 230 && parsedCfg.CandidateBgColor == "#FFF8FA" &&
    parsedCfg.HudAccentColor == "#DB2777",
    "自定义主题、颜色与缩放配置完整持久化");

// 15. SchemeCatalog 跳过与内置重名的 *_example.json 模板文件
{
    string tmpSchemesDir = Path.Combine(Path.GetTempPath(), $"xs-schemes-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpSchemesDir);
    try
    {
        SchemeCatalog.ExportTemplate(Path.Combine(tmpSchemesDir, "sogou_example.json"), SchemeCatalog.CreateSogou());
        var customScheme = SchemeCatalog.CreateXiaohe();
        customScheme.Id = "my_custom";
        customScheme.Name = "我的自定义";
        SchemeCatalog.ExportTemplate(Path.Combine(tmpSchemesDir, "my_custom.json"), customScheme);

        var loaded = SchemeCatalog.LoadAll(tmpSchemesDir);
        int sogouCount = loaded.Count(s => s.Name == "搜狗双拼");
        Assert(sogouCount == 1 && loaded.Any(s => s.Id == "my_custom"),
            "SchemeCatalog.LoadAll 跳过内置重名 *_example.json 且保留自定义方案",
            $"sogouCount={sogouCount}");
    }
    finally
    {
        try { Directory.Delete(tmpSchemesDir, recursive: true); } catch { }
    }
}

// 16. 全拼半输入不退回纯首字母简拼误出词（如 zhileid 不应出「在伦敦」）
{
    string tmpDictDir = Path.Combine(Path.GetTempPath(), $"xs-partial-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDictDir);
    try
    {
        File.WriteAllText(Path.Combine(tmpDictDir, "test.dict.yaml"),
            "---\nname: test\n...\n之类\tzhi lei\t8000\n的\tde\t100000\n在伦敦\tzai lun dun\t500000\n");
        var partialLex = new LexiconStore();
        partialLex.LoadDirectory(tmpDictDir, loadWubiImmediately: false);
        var partialEng = new ImeEngine(partialLex, SchemeCatalog.CreateXiaohe()) { InputMode = InputMode.QuanpinOnly };
        foreach (char c in "zhileid") partialEng.ProcessChar(c);
        var partialView = partialEng.GetViewState();
        string top = partialView.Candidates.FirstOrDefault()?.Text ?? "";
        Assert(!partialView.Candidates.Any(c => c.Text == "在伦敦") && top == "之类的",
            "全拼半输入 zhileid 精确前缀匹配而不误出「在伦敦」",
            $"got top={top}, all={string.Join(",", partialView.Candidates.Select(c => c.Text))}");
    }
    finally
    {
        try { Directory.Delete(tmpDictDir, recursive: true); } catch { }
    }
}

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class TestUpdateServer(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}
