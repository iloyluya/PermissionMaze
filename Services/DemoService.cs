using PermissionMaze.Domain;
using PermissionMaze.Engine;

namespace PermissionMaze.Services;

public sealed record DemoNodeState(string Path, string Octal, string Mode, string Owner, string Group);

public sealed record DemoAccessRow(string User, string Role, string Class, bool Read, bool Write, bool Delete);

public sealed record DemoFinding(Severity Severity, string Title, string Path);

public sealed record DemoStep(
    string Title,
    string Narration,
    string Prompt,
    string Command,
    IReadOnlyList<TerminalLine> Output,
    DemoNodeState File,
    DemoNodeState Directory,
    IReadOnlyList<DemoAccessRow> Rows,
    IReadOnlyList<DemoFinding> Findings,
    int Score,
    string Grade);

/// <summary>
/// Hızlı demo: kendi sanal dosya sistemi üzerinde gerçek terminal komutlarını sırayla çalıştırır
/// ve her adımdan sonra erişim tablosunu ile analiz sonucunu yeniden hesaplar. Kullanıcının durumuna dokunmaz.
/// </summary>
public sealed class DemoService
{
    private const string FilePath = "/srv/finans/maaslar.csv";
    private const string DirPath = "/srv/finans";

    private static readonly (string User, string Role)[] Audience =
    {
        ("zeynep", "Sahip"),
        ("emre", "finans grubu"),
        ("mehmet", "Diğer çalışan"),
        ("stajyer", "Stajyer")
    };

    private readonly ScenarioService _scenarios;
    private readonly TerminalCommandService _terminal;
    private readonly PermissionEngine _engine;
    private readonly SecurityAnalyzer _analyzer;

    public DemoService(ScenarioService scenarios, TerminalCommandService terminal, PermissionEngine engine, SecurityAnalyzer analyzer)
    {
        _scenarios = scenarios;
        _terminal = terminal;
        _engine = engine;
        _analyzer = analyzer;
    }

    public IReadOnlyList<DemoStep> Build()
    {
        var doc = ScenarioPresets.Staff("Demo", "Hızlı demo senaryosu")
            .Dir("/srv", "root", "root", "755")
            .Dir(DirPath, "zeynep", "finans", "777")
            .File(FilePath, "zeynep", "finans", "666", "ad,maas\nayse,95000\nmehmet,82000", sensitive: true)
            .Build();
        var session = new TerminalSession(_scenarios.Build(doc), "zeynep", DirPath);

        var steps = new List<DemoStep>
        {
            Step(session, "Başlangıç: yanlış izinler",
                "Maaş tablosu 666, bulunduğu dizin 777. Herkes dosyayı okuyabiliyor, değiştirebiliyor ve hatta silebiliyor. Önce durumu ls -l ile görelim.",
                "ls -l"),
            Step(session, "1. Adım: herkesin yazma iznini kaldır",
                "o-w, diğerleri sınıfından yazma bitini kaldırır: 666 → 664. Mehmet ve stajyer artık içeriği değiştiremiyor, ama hâlâ okuyabiliyor.",
                "chmod o-w maaslar.csv"),
            Step(session, "2. Adım: gizli veriyi ekip dışına kapat",
                "640: sahip okur-yazar, finans grubu yalnızca okur, diğerleri hiçbir şey yapamaz. Emre (finans) tabloyu okumaya devam ediyor.",
                "chmod 640 maaslar.csv"),
            Step(session, "3. Adım: dizini düzelt",
                "Dosya artık korunuyor ama dikkat: Sil sütunu hâlâ açık. Silme hakkı dosyanın değil dizinin w + x iznidir. 777 olan dizini 750 yapıyoruz.",
                "chmod 750 /srv/finans"),
        };

        // Son adım: aynı yola stajyerin gözünden bakılır.
        session.User = "stajyer";
        session.Cwd = "/";
        steps.Add(Step(session, "Sonuç: stajyerin gözünden",
            "namei -l yolu bileşen bileşen çözer. Stajyer /srv/finans dizininde diğerleri sınıfına düşüyor ve x izni olmadığı için daha dosyaya varamadan duruyor.",
            "namei -l /srv/finans/maaslar.csv"));
        return steps;
    }

    private DemoStep Step(TerminalSession session, string title, string narration, string command)
    {
        var prompt = TerminalCommandService.Prompt(session);
        var result = _terminal.Execute(session, command);
        var fs = session.Fs;

        var rows = Audience.Select(a =>
        {
            var user = fs.GetUser(a.User);
            var file = fs.Get(FilePath);
            return new DemoAccessRow(a.User, a.Role,
                PermissionBits.ClassName(_engine.ClassFor(fs, user, file)),
                _engine.IsAllowed(fs, user, FilePath, AccessKind.Read),
                _engine.IsAllowed(fs, user, FilePath, AccessKind.Write),
                _engine.IsAllowed(fs, user, FilePath, AccessKind.Delete));
        }).ToList();

        var report = _analyzer.Analyze(fs);
        return new DemoStep(title, narration, prompt, command, result.Lines,
            State(fs, FilePath), State(fs, DirPath), rows,
            report.Findings.Where(f => f.Severity != Severity.Info).Select(f => new DemoFinding(f.Severity, f.Title, f.Path)).ToList(),
            report.Score, report.Grade);
    }

    private static DemoNodeState State(VirtualFileSystem fs, string path)
    {
        var node = fs.Get(path);
        return new DemoNodeState(path, PermissionBits.ToOctal(node.Mode), PermissionBits.ToLsString(node.Mode, node.IsDirectory),
            fs.UserName(node.Uid), fs.GroupName(node.Gid));
    }
}
