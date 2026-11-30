using PermissionMaze.Domain;
using PermissionMaze.Models;

namespace PermissionMaze.Services;

/// <summary>Bir kabuk oturumu: hangi kullanıcı adına, hangi dizinde, hangi dosya sistemi üzerinde.</summary>
public sealed class TerminalSession
{
    public TerminalSession(VirtualFileSystem fs, string user, string cwd)
    {
        Fs = fs;
        User = user;
        Cwd = cwd;
    }

    public VirtualFileSystem Fs { get; set; }
    public string User { get; set; }
    public string Cwd { get; set; }

    /// <summary>su ile girilen kimlikler; exit bir önceki kullanıcıya döner.</summary>
    public Stack<string> UserStack { get; } = new();
}

/// <summary>
/// Uygulamanın tek ve tutarlı durumu. Tüm okuma/yazma işlemleri Gate kilidi altında yapılır;
/// böylece terminal, denetçi ve senaryo oluşturucu aynı anda çağrılsa bile ağaç yarım kalmaz.
/// </summary>
public sealed class FileSystemStore
{
    private readonly ScenarioService _scenarios;

    public FileSystemStore(ScenarioService scenarios)
    {
        _scenarios = scenarios;
        var preset = scenarios.FindPreset(ScenarioPresets.DefaultId)!.Create();
        Session = new TerminalSession(scenarios.Build(preset), "ayse", "/home/ayse");
        Load(preset, Session.Fs, "ayse", "/home/ayse");
    }

    public object Gate { get; } = new();
    public TerminalSession Session { get; }
    public VirtualFileSystem Fs => Session.Fs;
    public string ScenarioName { get; set; } = "";
    public string? ScenarioDescription { get; set; }
    public List<ScenarioExpectation> Expectations { get; } = new();
    public string? ActiveChallengeId { get; set; }
    public HashSet<string> CompletedChallenges { get; } = new();

    /// <summary>Her değişiklikte artar; istemci gereksiz yeniden çizimleri bununla ayırt eder.</summary>
    public long Revision { get; private set; } = 1;

    public void Touch() => Revision++;

    public VirtualUser ActiveUser => Fs.FindUser(Session.User) ?? Fs.GetUser("root");

    public void Load(ScenarioDocument doc, VirtualFileSystem fs, string? user = null, string? cwd = null)
    {
        Session.Fs = fs;
        ScenarioName = doc.Name;
        ScenarioDescription = doc.Description;
        Expectations.Clear();
        Expectations.AddRange(doc.Expectations);

        var active = user is not null && fs.FindUser(user) is not null
            ? user
            : (fs.Users.FirstOrDefault(u => u.Uid >= 1000) ?? fs.Users.FirstOrDefault(u => !u.IsRoot))?.Name ?? "root";
        Session.User = active;
        Session.UserStack.Clear();
        Session.Cwd = cwd is not null && fs.Find(cwd) is VirtualDirectory ? cwd
            : fs.Find(fs.GetUser(active).Home) is VirtualDirectory ? fs.GetUser(active).Home : "/";
        Touch();
    }

    public void Load(ScenarioDocument doc, string? user = null, string? cwd = null) =>
        Load(doc, _scenarios.Build(doc), user, cwd);

    public ScenarioDocument Export() => _scenarios.Export(Fs, ScenarioName, ScenarioDescription, Expectations);

    /// <summary>Kimlik ya da düğüm silindikten sonra oturumun geçersiz kalmamasını sağlar.</summary>
    public void Normalize()
    {
        if (Fs.FindUser(Session.User) is null) Session.User = "root";
        if (Fs.Find(Session.Cwd) is not VirtualDirectory) Session.Cwd = "/";
    }
}
