using PermissionMaze.Domain;
using PermissionMaze.Models;

namespace PermissionMaze.Services;

/// <summary>ScenarioDocument ↔ VirtualFileSystem dönüşümü ve hazır senaryo kataloğu.</summary>
public sealed class ScenarioService
{
    public const int MaxNodes = 400;
    public const int MaxIdentities = 80;

    public IReadOnlyList<ScenarioPreset> Presets { get; } = ScenarioPresets.All;

    public ScenarioPreset? FindPreset(string id) => Presets.FirstOrDefault(p => p.Id == id);

    /// <summary>Belgeyi doğrulayarak yeni bir sanal dosya sistemi kurar. Hatalı belge mevcut durumu bozmaz.</summary>
    public VirtualFileSystem Build(ScenarioDocument doc)
    {
        if (doc.Nodes.Count > MaxNodes || doc.Users.Count + doc.Groups.Count > MaxIdentities)
        {
            throw new VfsException(VfsError.InvalidArgument, $"Senaryo çok büyük (en fazla {MaxNodes} düğüm, {MaxIdentities} kimlik).");
        }

        var fs = new VirtualFileSystem();

        foreach (var g in doc.Groups.Where(g => g.Name != "root"))
        {
            fs.AddGroup(g.Name, g.Gid);
        }
        foreach (var u in doc.Users.Where(u => u.Name != "root"))
        {
            fs.AddUser(u.Name, u.Uid, u.PrimaryGroup, u.Home, u.FullName);
        }
        foreach (var g in doc.Groups)
        {
            var group = fs.GetGroup(g.Name);
            foreach (var member in g.Members)
            {
                var user = fs.GetUser(member);
                if (user.Gid != group.Gid) group.Members.Add(member);
            }
        }

        // Üst dizinler önce oluşturulsun diye derinliğe göre sıralanır.
        foreach (var n in doc.Nodes.OrderBy(n => VirtualFileSystem.Combine("/", n.Path).Count(c => c == '/')).ThenBy(n => n.Path, StringComparer.Ordinal))
        {
            var path = VirtualFileSystem.Combine("/", n.Path);
            var uid = ResolveUid(fs, n.Owner);
            var gid = ResolveGid(fs, n.Group);
            var isDir = n.Type.Equals("directory", StringComparison.OrdinalIgnoreCase) || n.Type.Equals("dir", StringComparison.OrdinalIgnoreCase);
            if (!PermissionBits.TryParseOctal(n.Mode, out var mode))
            {
                throw new VfsException(VfsError.InvalidArgument, $"'{path}' için geçersiz kip: '{n.Mode}' (ör. 755)");
            }

            if (path == "/")
            {
                fs.Root.Uid = uid;
                fs.Root.Gid = gid;
                fs.Root.Mode = mode;
                continue;
            }

            var parent = fs.Find(VirtualFileSystem.ParentPath(path)) as VirtualDirectory
                ?? throw new VfsException(VfsError.NotFound, $"'{path}' için üst dizin senaryoda tanımlı değil");
            var name = VirtualFileSystem.BaseName(path);
            if (isDir) fs.CreateDirectory(parent, name, uid, gid, mode);
            else fs.CreateFile(parent, name, uid, gid, mode, n.Content ?? "", n.Sensitive);
        }

        foreach (var e in doc.Expectations)
        {
            fs.GetUser(e.User);
        }
        return fs;
    }

    public ScenarioDocument Export(VirtualFileSystem fs, string name, string? description, IEnumerable<ScenarioExpectation> expectations) => new()
    {
        Name = name,
        Description = description,
        Groups = fs.Groups.Select(g => new ScenarioGroup { Name = g.Name, Gid = g.Gid, Members = g.Members.ToList() }).ToList(),
        Users = fs.Users.Select(u => new ScenarioUser
        {
            Name = u.Name,
            Uid = u.Uid,
            PrimaryGroup = fs.GroupName(u.Gid),
            Home = u.Home,
            FullName = u.FullName
        }).ToList(),
        Nodes = fs.Walk().Select(n => new ScenarioNode
        {
            Path = n.Path,
            Type = n.IsDirectory ? "directory" : "file",
            Owner = fs.UserName(n.Uid),
            Group = fs.GroupName(n.Gid),
            Mode = PermissionBits.ToOctal(n.Mode),
            Content = n is VirtualFile f && f.Content.Length > 0 ? f.Content : null,
            Sensitive = n is VirtualFile { Sensitive: true }
        }).ToList(),
        Expectations = expectations.ToList()
    };

    /// <summary>Sahip ad ya da sayı olabilir; sahipsiz (orphan) düğümler sayısal uid ile korunur.</summary>
    private static int ResolveUid(VirtualFileSystem fs, string owner)
    {
        if (fs.FindUser(owner) is { } user) return user.Uid;
        if (int.TryParse(owner, out var uid) && uid >= 0) return uid;
        throw new VfsException(VfsError.InvalidArgument, $"'{owner}': böyle bir kullanıcı yok");
    }

    private static int ResolveGid(VirtualFileSystem fs, string group)
    {
        if (fs.FindGroup(group) is { } g) return g.Gid;
        if (int.TryParse(group, out var gid) && gid >= 0) return gid;
        throw new VfsException(VfsError.InvalidArgument, $"'{group}': böyle bir grup yok");
    }
}

public sealed record ScenarioPreset(string Id, string Title, string Description, Func<ScenarioDocument> Create);
