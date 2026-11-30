using System.Text.RegularExpressions;

namespace PermissionMaze.Domain;

/// <summary>
/// Tamamen bellekte yaşayan sanal Linux dosya sistemi: inode ağacı, /etc/passwd ve /etc/group.
/// Buradaki işlemler izin denetimi yapmaz (yönetici düzeyi); erişim kararları PermissionEngine'de verilir.
/// Gerçek işletim sisteminin dosyalarına hiçbir koşulda dokunulmaz.
/// </summary>
public sealed partial class VirtualFileSystem
{
    /// <summary>Yeni dosya ve dizinlerde kullanılan sabit umask (022).</summary>
    public const int DefaultFileMode = 0b110_100_100;      // 644
    public const int DefaultDirectoryMode = 0b111_101_101; // 755

    private readonly Dictionary<string, VirtualUser> _users = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VirtualGroup> _groups = new(StringComparer.Ordinal);
    private long _nextInode = 3;

    public VirtualFileSystem()
    {
        Root = new VirtualDirectory(2, "/", 0, 0, DefaultDirectoryMode);
        AddGroup("root", 0);
        _users.Add("root", new VirtualUser("root", 0, 0, "/root", "Sistem yöneticisi"));
    }

    public VirtualDirectory Root { get; }

    public IEnumerable<VirtualUser> Users => _users.Values.OrderBy(u => u.Uid);
    public IEnumerable<VirtualGroup> Groups => _groups.Values.OrderBy(g => g.Gid);

    // ---- Kimlikler -------------------------------------------------------

    public VirtualUser? FindUser(string name) => _users.GetValueOrDefault(name);
    public VirtualUser? FindUser(int uid) => _users.Values.FirstOrDefault(u => u.Uid == uid);
    public VirtualGroup? FindGroup(string name) => _groups.GetValueOrDefault(name);
    public VirtualGroup? FindGroup(int gid) => _groups.Values.FirstOrDefault(g => g.Gid == gid);

    public VirtualUser GetUser(string name) => FindUser(name)
        ?? throw new VfsException(VfsError.InvalidArgument, $"'{name}': böyle bir kullanıcı yok");

    public VirtualGroup GetGroup(string name) => FindGroup(name)
        ?? throw new VfsException(VfsError.InvalidArgument, $"'{name}': böyle bir grup yok");

    /// <summary>Silinmiş bir kullanıcıya ait dosyalarda Linux'taki gibi sayısal uid gösterilir.</summary>
    public string UserName(int uid) => FindUser(uid)?.Name ?? uid.ToString();
    public string GroupName(int gid) => FindGroup(gid)?.Name ?? gid.ToString();

    /// <summary>Birincil grup ya da ek üyelik: çekirdekteki in_group_p() karşılığı.</summary>
    public bool IsMember(VirtualUser user, int gid) =>
        user.Gid == gid || (FindGroup(gid)?.Members.Contains(user.Name) ?? false);

    /// <summary>id/groups sırası: önce birincil grup, sonra ek gruplar gid sırasıyla.</summary>
    public IReadOnlyList<VirtualGroup> GroupsOf(VirtualUser user)
    {
        var list = new List<VirtualGroup>();
        if (FindGroup(user.Gid) is { } primary) list.Add(primary);
        list.AddRange(Groups.Where(g => g.Gid != user.Gid && g.Members.Contains(user.Name)));
        return list;
    }

    public VirtualGroup AddGroup(string name, int? gid = null)
    {
        ValidateIdentityName(name, "grup");
        if (_groups.ContainsKey(name))
        {
            throw new VfsException(VfsError.AlreadyExists, $"'{name}' grubu zaten var");
        }
        var id = gid ?? NextId(_groups.Values.Select(g => g.Gid), 2000);
        if (FindGroup(id) is not null)
        {
            throw new VfsException(VfsError.AlreadyExists, $"gid {id} zaten kullanımda");
        }
        var group = new VirtualGroup(name, id);
        _groups.Add(name, group);
        return group;
    }

    /// <summary>useradd davranışı: birincil grup verilmezse kullanıcıyla aynı adlı özel grup oluşturulur.</summary>
    public VirtualUser AddUser(string name, int? uid = null, string? primaryGroup = null, string? home = null, string? fullName = null)
    {
        ValidateIdentityName(name, "kullanıcı");
        if (_users.ContainsKey(name))
        {
            throw new VfsException(VfsError.AlreadyExists, $"'{name}' kullanıcısı zaten var");
        }
        var id = uid ?? NextId(_users.Values.Select(u => u.Uid), 1000);
        if (FindUser(id) is not null)
        {
            throw new VfsException(VfsError.AlreadyExists, $"uid {id} zaten kullanımda");
        }

        VirtualGroup group;
        if (primaryGroup is null || primaryGroup == name)
        {
            group = FindGroup(name) ?? AddGroup(name, FindGroup(id) is null ? id : null);
        }
        else
        {
            group = GetGroup(primaryGroup);
        }

        var user = new VirtualUser(name, id, group.Gid, home ?? $"/home/{name}", fullName ?? name);
        _users.Add(name, user);
        return user;
    }

    public void RemoveUser(string name)
    {
        var user = GetUser(name);
        if (user.IsRoot)
        {
            throw new VfsException(VfsError.NotPermitted, "root kullanıcısı silinemez");
        }
        _users.Remove(name);
        foreach (var group in _groups.Values) group.Members.Remove(name);

        // userdel: kullanıcıyla aynı adlı özel grup başka kimse tarafından kullanılmıyorsa o da silinir.
        if (FindGroup(user.Gid) is { } own && own.Name == name && own.Members.Count == 0
            && _users.Values.All(u => u.Gid != own.Gid))
        {
            _groups.Remove(own.Name);
        }
    }

    public void RemoveGroup(string name)
    {
        var group = GetGroup(name);
        if (group.Gid == 0)
        {
            throw new VfsException(VfsError.NotPermitted, "root grubu silinemez");
        }
        var owner = _users.Values.FirstOrDefault(u => u.Gid == group.Gid);
        if (owner is not null)
        {
            throw new VfsException(VfsError.NotPermitted,
                $"'{name}' grubu '{owner.Name}' kullanıcısının birincil grubu olduğu için silinemez");
        }
        _groups.Remove(name);
    }

    /// <summary>Kullanıcının ek grup listesini verilen kümeye eşitler (usermod -G).</summary>
    public void SetSupplementaryGroups(VirtualUser user, IEnumerable<string> groupNames)
    {
        var wanted = groupNames.Select(GetGroup).Where(g => g.Gid != user.Gid).Select(g => g.Name).ToHashSet();
        foreach (var group in _groups.Values)
        {
            if (wanted.Contains(group.Name)) group.Members.Add(user.Name);
            else group.Members.Remove(user.Name);
        }
    }

    // ---- Yollar ---------------------------------------------------------

    /// <summary>Göreli yolu çalışma dizinine göre mutlak ve normalize hâle getirir (".", ".." ve çift "/").</summary>
    public static string Combine(string cwd, string path)
    {
        var full = path.StartsWith('/') ? path : cwd.TrimEnd('/') + "/" + path;
        var parts = new List<string>();
        foreach (var part in full.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return "/" + string.Join('/', parts);
    }

    public static string ParentPath(string path)
    {
        var normalized = Combine("/", path);
        if (normalized == "/") return "/";
        var idx = normalized.LastIndexOf('/');
        return idx == 0 ? "/" : normalized[..idx];
    }

    public static string BaseName(string path)
    {
        var normalized = Combine("/", path);
        return normalized == "/" ? "/" : normalized[(normalized.LastIndexOf('/') + 1)..];
    }

    /// <summary>İzin denetimi yapmadan yolu çözer; ara bileşen dosya ise null döner.</summary>
    public VirtualNode? Find(string path)
    {
        VirtualNode current = Root;
        foreach (var part in Combine("/", path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current is not VirtualDirectory dir) return null;
            var next = dir.Find(part);
            if (next is null) return null;
            current = next;
        }
        return current;
    }

    public VirtualNode Get(string path) => Find(path)
        ?? throw new VfsException(VfsError.NotFound, $"'{path}': {VfsException.Describe(VfsError.NotFound)}");

    public VirtualDirectory GetDirectory(string path) => Get(path) as VirtualDirectory
        ?? throw new VfsException(VfsError.NotADirectory, $"'{path}': {VfsException.Describe(VfsError.NotADirectory)}");

    /// <summary>Ağacın tamamını önce-kök (preorder) sırasıyla dolaşır.</summary>
    public IEnumerable<VirtualNode> Walk() => Walk(Root);

    public static IEnumerable<VirtualNode> Walk(VirtualNode start)
    {
        var stack = new Stack<VirtualNode>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            if (node is VirtualDirectory dir)
            {
                foreach (var child in dir.Children.Reverse()) stack.Push(child);
            }
        }
    }

    // ---- Düğüm işlemleri (yönetici düzeyi) -------------------------------

    public VirtualFile CreateFile(VirtualDirectory parent, string name, int uid, int gid, int mode, string content = "", bool sensitive = false)
    {
        EnsureFreeName(parent, name);
        var file = new VirtualFile(_nextInode++, name, uid, gid, mode, content, sensitive);
        parent.Add(file);
        parent.Modified = DateTime.Now;
        return file;
    }

    public VirtualDirectory CreateDirectory(VirtualDirectory parent, string name, int uid, int gid, int mode)
    {
        EnsureFreeName(parent, name);
        var dir = new VirtualDirectory(_nextInode++, name, uid, gid, mode);
        parent.Add(dir);
        parent.Modified = DateTime.Now;
        return dir;
    }

    public void Remove(VirtualNode node, bool recursive)
    {
        if (node.Parent is null)
        {
            throw new VfsException(VfsError.NotPermitted, "kök dizin (/) silinemez");
        }
        if (node is VirtualDirectory { Children.Count: > 0 } && !recursive)
        {
            throw new VfsException(VfsError.NotEmpty, $"'{node.Path}': {VfsException.Describe(VfsError.NotEmpty)}");
        }
        var parent = node.Parent;
        parent.Remove(node);
        parent.Modified = DateTime.Now;
    }

    private static void EnsureFreeName(VirtualDirectory parent, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.Length > 64 || !NodeNamePattern().IsMatch(name))
        {
            throw new VfsException(VfsError.InvalidArgument,
                $"'{name}' geçerli bir dosya adı değil (en fazla 64 karakter; '/' ve boşluk içeremez)");
        }
        if (parent.Find(name) is not null)
        {
            throw new VfsException(VfsError.AlreadyExists, $"'{Combine(parent.Path, name)}': {VfsException.Describe(VfsError.AlreadyExists)}");
        }
    }

    private static void ValidateIdentityName(string name, string kind)
    {
        if (!IdentityNamePattern().IsMatch(name))
        {
            throw new VfsException(VfsError.InvalidArgument,
                $"'{name}' geçerli bir {kind} adı değil (küçük harf ile başlamalı; a-z, 0-9, '-' ve '_' kullanılabilir)");
        }
    }

    private static int NextId(IEnumerable<int> used, int floor)
    {
        var set = used.ToHashSet();
        var id = Math.Max(floor, set.Where(i => i >= floor && i < 60000).DefaultIfEmpty(floor - 1).Max() + 1);
        while (set.Contains(id)) id++;
        return id;
    }

    [GeneratedRegex("^[a-z_][a-z0-9_-]{0,31}$")]
    private static partial Regex IdentityNamePattern();

    [GeneratedRegex(@"^[^/\s\x00-\x1f]+$")]
    private static partial Regex NodeNamePattern();
}
