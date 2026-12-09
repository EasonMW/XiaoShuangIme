using System.Text;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Schemes;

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
}

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
