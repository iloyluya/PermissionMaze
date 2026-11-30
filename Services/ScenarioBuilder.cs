using PermissionMaze.Engine;
using PermissionMaze.Models;

namespace PermissionMaze.Services;

/// <summary>Kod içinde senaryo tanımlamak için akıcı yardımcı. Kullanıcılar için useradd gibi özel grup oluşturur.</summary>
internal sealed class ScenarioBuilder
{
    private readonly ScenarioDocument _doc;

    public ScenarioBuilder(string name, string description)
    {
        _doc = new ScenarioDocument { Name = name, Description = description };
        Dir("/", "root", "root", "755");
    }

    public ScenarioBuilder Group(string name, int gid)
    {
        _doc.Groups.Add(new ScenarioGroup { Name = name, Gid = gid });
        return this;
    }

    public ScenarioBuilder User(string name, int uid, string fullName, params string[] groups)
    {
        _doc.Groups.Add(new ScenarioGroup { Name = name, Gid = uid });
        _doc.Users.Add(new ScenarioUser { Name = name, Uid = uid, PrimaryGroup = name, FullName = fullName, Home = $"/home/{name}" });
        foreach (var group in groups)
        {
            var g = _doc.Groups.FirstOrDefault(x => x.Name == group)
                ?? throw new InvalidOperationException($"Senaryo tanımı hatalı: '{group}' grubu önce eklenmeli.");
            g.Members.Add(name);
        }
        return this;
    }

    /// <summary>Servis hesapları: ev dizini yok, birincil grup kendisiyle aynı adlı.</summary>
    public ScenarioBuilder Service(string name, int uid, string fullName, string home)
    {
        _doc.Groups.Add(new ScenarioGroup { Name = name, Gid = uid });
        _doc.Users.Add(new ScenarioUser { Name = name, Uid = uid, PrimaryGroup = name, FullName = fullName, Home = home });
        return this;
    }

    public ScenarioBuilder Dir(string path, string owner, string group, string mode)
    {
        _doc.Nodes.RemoveAll(n => n.Path == path);
        _doc.Nodes.Add(new ScenarioNode { Path = path, Type = "directory", Owner = owner, Group = group, Mode = mode });
        return this;
    }

    public ScenarioBuilder File(string path, string owner, string group, string mode, string content = "", bool sensitive = false)
    {
        _doc.Nodes.Add(new ScenarioNode { Path = path, Type = "file", Owner = owner, Group = group, Mode = mode, Content = content, Sensitive = sensitive });
        return this;
    }

    public ScenarioBuilder Expect(string user, string path, AccessKind access, bool allowed, string label)
    {
        _doc.Expectations.Add(new ScenarioExpectation { User = user, Path = path, Access = access, Allowed = allowed, Label = label });
        return this;
    }

    public ScenarioDocument Build() => _doc;
}
