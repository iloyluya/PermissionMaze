using PermissionMaze.Domain;

namespace PermissionMaze.Engine;

/// <summary>
/// POSIX isteğe bağlı erişim denetimi (DAC) modeli.
///
/// 1. Sınıf seçimi tek yönlüdür: uid sahibe eşitse yalnızca sahip üçlüsü, değilse kullanıcı dosyanın
///    grubunun (birincil ya da ek) üyesiyse yalnızca grup üçlüsü, aksi hâlde diğerleri üçlüsü uygulanır.
///    Eşleşen sınıfta izin yoksa sonraki sınıflara bakılmaz.
/// 2. Yol çözümlemede kökten hedefin üst dizinine kadar her dizinde x (arama) izni gerekir.
/// 3. Dizinlerde r = girdileri listeleme, w = girdi ekleme/silme (x ile birlikte), x = içinden geçme.
/// 4. Oluşturma ve silme, hedefin kendi izinlerine değil üst dizindeki w + x iznine bağlıdır.
/// 5. root (uid 0): okuma/yazma ve dizin araması her zaman serbesttir (CAP_DAC_OVERRIDE);
///    bir dosyayı çalıştırmak için ise en az bir sınıfta x biti bulunmalıdır.
///
/// Kapsam dışı: POSIX ACL'ler, setuid/setgid/sticky bitleri, yetenek (capability) ayrıntıları,
/// SELinux/AppArmor, sembolik/sabit bağlantılar ve bağlama (mount) seçenekleri.
/// </summary>
public sealed class PermissionEngine
{
    public PermissionClass ClassFor(VirtualFileSystem fs, VirtualUser user, VirtualNode node)
    {
        if (user.IsRoot) return PermissionClass.Root;
        if (node.Uid == user.Uid) return PermissionClass.Owner;
        if (fs.IsMember(user, node.Gid)) return PermissionClass.Group;
        return PermissionClass.Others;
    }

    /// <summary>Kullanıcıya uygulanan etkin üçlü (0-7).</summary>
    public int EffectiveBits(VirtualFileSystem fs, VirtualUser user, VirtualNode node)
    {
        var cls = ClassFor(fs, user, node);
        if (cls != PermissionClass.Root) return PermissionBits.Triplet(node.Mode, cls);
        if (node.IsDirectory) return 7;
        return PermissionBits.Read | PermissionBits.Write
            | ((node.Mode & PermissionBits.AnyExecute) != 0 ? PermissionBits.Execute : 0);
    }

    /// <summary>Kökten üst dizine kadar her dizinde x var mı? Yoksa ilk engelleyen dizini döndürür.</summary>
    public VirtualDirectory? FirstBlockingAncestor(VirtualFileSystem fs, VirtualUser user, VirtualNode node) =>
        node.Ancestors().FirstOrDefault(dir => (EffectiveBits(fs, user, dir) & PermissionBits.Execute) == 0);

    public bool IsReachable(VirtualFileSystem fs, VirtualUser user, VirtualNode node) =>
        FirstBlockingAncestor(fs, user, node) is null;

    public bool IsAllowed(VirtualFileSystem fs, VirtualUser user, string path, AccessKind access) =>
        Check(fs, user, path, access).Allowed;

    public static int RequiredBits(AccessKind access, bool isDirectory) => access switch
    {
        AccessKind.Read => PermissionBits.Read,
        AccessKind.Write => isDirectory ? PermissionBits.Write | PermissionBits.Execute : PermissionBits.Write,
        AccessKind.Execute => PermissionBits.Execute,
        AccessKind.Create => PermissionBits.Write | PermissionBits.Execute,
        _ => 0
    };

    public static string OperationName(AccessKind access, bool isDirectory) => access switch
    {
        AccessKind.Read => isDirectory ? "listeleme (ls)" : "okuma",
        AccessKind.Write => isDirectory ? "girdi ekleme/silme" : "yazma",
        AccessKind.Execute => isDirectory ? "dizine girme (cd)" : "çalıştırma",
        AccessKind.Create => "yeni dosya oluşturma",
        _ => "silme"
    };

    /// <summary>
    /// Çekirdeğin path_lookup + inode_permission akışını adım adım izler.
    /// İlk engelde durur; sonraki adımlar "ulaşılamadı" olarak işaretlenir.
    /// </summary>
    public AccessResult Check(VirtualFileSystem fs, VirtualUser user, string path, AccessKind access)
    {
        var normalized = VirtualFileSystem.Combine("/", path);
        var target = fs.Find(normalized);
        if (target is null)
        {
            return NotFound(fs, user, normalized, access);
        }

        var operation = OperationName(access, target.IsDirectory);
        if (access == AccessKind.Create && !target.IsDirectory)
        {
            return new AccessResult(user.Name, normalized, access, operation, false, true,
                $"'{normalized}' bir dizin değil; yeni girdi yalnızca bir dizinin içinde oluşturulabilir.",
                normalized, "Hedef bir dosya (ENOTDIR).", Array.Empty<AccessStep>());
        }
        if (access == AccessKind.Delete && target.Parent is null)
        {
            return new AccessResult(user.Name, normalized, access, operation, false, true,
                "Kök dizin silinemez.", normalized, "Kök dizinin üst dizini yoktur.", Array.Empty<AccessStep>());
        }

        var steps = new List<AccessStep>();
        string? deniedAt = null;
        string? reason = null;

        var ancestors = target.Ancestors();
        for (var i = 0; i < ancestors.Count; i++)
        {
            var dir = ancestors[i];
            var isParentOfDelete = access == AccessKind.Delete && i == ancestors.Count - 1;
            var role = isParentOfDelete ? StepRole.Parent : StepRole.Traverse;
            var required = isParentOfDelete ? PermissionBits.Write | PermissionBits.Execute : PermissionBits.Execute;
            var step = Evaluate(fs, user, dir, role, required, deniedAt is not null, access, target);
            steps.Add(step);
            if (step.Status == StepStatus.Denied)
            {
                deniedAt = dir.Path;
                reason = Explain(fs, user, dir, role, required, access, target);
            }
        }

        if (access == AccessKind.Delete)
        {
            // Silmede hedefin kendi kipine bakılmaz; yalnızca bilgilendirme amaçlı gösterilir.
            steps.Add(Describe(fs, user, target, StepRole.Target, 0, deniedAt is null ? StepStatus.Granted : StepStatus.NotReached,
                deniedAt is null ? "Silme kararı hedefin kendi izinlerine değil, üst dizinin w + x iznine bağlıdır." : "Üst dizinde engellendiği için değerlendirilmedi."));
        }
        else
        {
            var required = RequiredBits(access, target.IsDirectory);
            var step = Evaluate(fs, user, target, StepRole.Target, required, deniedAt is not null, access, target);
            steps.Add(step);
            if (step.Status == StepStatus.Denied)
            {
                deniedAt = target.Path;
                reason = Explain(fs, user, target, StepRole.Target, required, access, target);
            }
        }

        var allowed = deniedAt is null;
        var summary = allowed
            ? $"{user.Name}, '{normalized}' üzerinde {operation} işlemini gerçekleştirebilir."
            : $"{user.Name}, '{normalized}' üzerinde {operation} işlemini gerçekleştiremez: '{deniedAt}' noktasında engellendi.";
        return new AccessResult(user.Name, normalized, access, operation, allowed, true, summary, deniedAt, reason, steps);
    }

    /// <summary>Bir düğüm için kullanıcının tüm pratik haklarını tek seferde hesaplar.</summary>
    public EffectiveAccess Effective(VirtualFileSystem fs, VirtualUser user, VirtualNode node)
    {
        var cls = ClassFor(fs, user, node);
        var bits = EffectiveBits(fs, user, node);
        var blocked = FirstBlockingAncestor(fs, user, node);
        var path = node.Path;
        return new EffectiveAccess(
            user.Name,
            cls,
            PermissionBits.TripletString(bits),
            blocked is null,
            blocked?.Path,
            IsAllowed(fs, user, path, AccessKind.Read),
            IsAllowed(fs, user, path, AccessKind.Write),
            IsAllowed(fs, user, path, AccessKind.Execute),
            node.Parent is not null && IsAllowed(fs, user, path, AccessKind.Delete),
            node.IsDirectory ? IsAllowed(fs, user, path, AccessKind.Create) : null);
    }

    /// <summary>Kullanıcının bakış açısından tüm ağacın erişim haritası (tek geçişte, üstten aşağı).</summary>
    public IReadOnlyList<AccessMapEntry> Map(VirtualFileSystem fs, VirtualUser user)
    {
        var result = new List<AccessMapEntry>();
        Visit(fs.Root, true);
        return result;

        void Visit(VirtualNode node, bool reachable)
        {
            var bits = EffectiveBits(fs, user, node);
            var read = reachable && (bits & PermissionBits.Read) != 0;
            var write = reachable && (bits & RequiredBits(AccessKind.Write, node.IsDirectory)) == RequiredBits(AccessKind.Write, node.IsDirectory);
            var exec = reachable && (bits & PermissionBits.Execute) != 0;
            result.Add(new AccessMapEntry(node.Path, ClassFor(fs, user, node), PermissionBits.TripletString(bits), reachable, read, write, exec));
            if (node is VirtualDirectory dir)
            {
                var childReachable = reachable && (bits & PermissionBits.Execute) != 0;
                foreach (var child in dir.Children) Visit(child, childReachable);
            }
        }
    }

    private AccessStep Evaluate(VirtualFileSystem fs, VirtualUser user, VirtualNode node, StepRole role, int required,
        bool alreadyBlocked, AccessKind access, VirtualNode target)
    {
        if (alreadyBlocked)
        {
            return Describe(fs, user, node, role, required, StepStatus.NotReached, "Önceki bir dizinde engellendiği için bu noktaya ulaşılamadı.");
        }

        var bits = EffectiveBits(fs, user, node);
        var missing = required & ~bits;
        var status = missing == 0 ? StepStatus.Granted : StepStatus.Denied;
        var note = status == StepStatus.Granted
            ? GrantedNote(role, access, target)
            : $"Eksik izin: {PermissionBits.DescribeBits(missing)}";
        return Describe(fs, user, node, role, required, status, note);
    }

    private AccessStep Describe(VirtualFileSystem fs, VirtualUser user, VirtualNode node, StepRole role, int required, StepStatus status, string note)
    {
        var cls = ClassFor(fs, user, node);
        var bits = EffectiveBits(fs, user, node);
        return new AccessStep(
            node.Path,
            node.Parent is null ? "/" : node.Name,
            node.IsDirectory,
            fs.UserName(node.Uid),
            fs.GroupName(node.Gid),
            PermissionBits.ToLsString(node.Mode, node.IsDirectory),
            PermissionBits.ToOctal(node.Mode),
            role,
            cls,
            PermissionBits.TripletString(bits),
            required == 0 ? "-" : PermissionBits.TripletString(required),
            status == StepStatus.Denied ? PermissionBits.TripletString(required & ~bits) : "",
            status,
            note);
    }

    private static string GrantedNote(StepRole role, AccessKind access, VirtualNode target) => role switch
    {
        StepRole.Traverse => "x (arama) izni var; dizinin içinden geçilebilir.",
        StepRole.Parent => "Üst dizinde w + x var; girdi kaldırılabilir.",
        _ => access switch
        {
            AccessKind.Create => "Dizinde w + x var; yeni girdi eklenebilir.",
            AccessKind.Write when target.IsDirectory => "Dizinde w + x var; girdiler değiştirilebilir.",
            _ => "Gerekli izin mevcut."
        }
    };

    private string Explain(VirtualFileSystem fs, VirtualUser user, VirtualNode node, StepRole role, int required,
        AccessKind access, VirtualNode target)
    {
        var cls = ClassFor(fs, user, node);
        var bits = EffectiveBits(fs, user, node);
        var missing = PermissionBits.DescribeBits(required & ~bits);
        var where = node.IsDirectory ? "dizininde" : "dosyasında";
        var text = cls == PermissionClass.Root
            ? $"root bile '{node.Path}' dosyasını çalıştıramaz: hiçbir sınıfta x biti yok."
            : $"{user.Name}, '{node.Path}' {where} {PermissionBits.ClassName(cls)} sınıfında değerlendirildi " +
              $"(izinler: {PermissionBits.TripletString(bits)}). ";

        if (cls != PermissionClass.Root)
        {
            text += role switch
            {
                StepRole.Traverse => $"Bir dizinin içinden geçmek için x (arama) izni gerekir; bu yüzden '{target.Path}' yoluna ulaşılamıyor.",
                StepRole.Parent => $"Bir girdiyi silmek için üst dizinde w ve x birlikte gerekir; eksik: {missing}.",
                _ => $"{OperationName(access, node.IsDirectory)} işlemi için {PermissionBits.DescribeBits(required)} gerekir; eksik: {missing}."
            };

            // Klasik tuzak: sahip ya da grup sınıfına düşen kullanıcı, daha cömert olan sınıfı kullanamaz.
            var others = PermissionBits.Triplet(node.Mode, PermissionClass.Others);
            var group = PermissionBits.Triplet(node.Mode, PermissionClass.Group);
            if (cls == PermissionClass.Owner && ((group | others) & required & ~bits) != 0)
            {
                text += " Dikkat: grup ya da diğerleri sınıfında bu izin var, ancak Linux yalnızca eşleşen ilk sınıfı (sahip) uygular.";
            }
            else if (cls == PermissionClass.Group && (others & required & ~bits) != 0)
            {
                text += " Dikkat: diğerleri sınıfında bu izin var, ancak kullanıcı grup üyesi olduğu için yalnızca grup üçlüsü uygulanır.";
            }

            if (role == StepRole.Traverse && (bits & PermissionBits.Read) != 0)
            {
                text += " Dizinde r olması yalnızca adların listelenmesine izin verir; içeriye erişim x ister.";
            }
        }
        return text;
    }

    private static AccessResult NotFound(VirtualFileSystem fs, VirtualUser user, string path, AccessKind access)
    {
        var parentPath = VirtualFileSystem.ParentPath(path);
        var operation = OperationName(access, false);
        return new AccessResult(user.Name, path, access, operation, false, false,
            $"'{path}' bulunamadı (ENOENT).", null,
            fs.Find(parentPath) is null ? "Üst dizin de mevcut değil." : "Üst dizin var ama bu adda bir girdi yok.",
            Array.Empty<AccessStep>());
    }
}
