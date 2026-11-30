using System.Text.RegularExpressions;
using PermissionMaze.Domain;

namespace PermissionMaze.Engine;

public enum Severity
{
    Critical,
    High,
    Medium,
    Low,
    Info
}

public sealed record SecurityFinding(
    string Id,
    string Rule,
    Severity Severity,
    string Path,
    string Title,
    string Detail,
    string Recommendation,
    string? SuggestedMode,
    string? SuggestedCommand,
    IReadOnlyList<string> AffectedUsers);

public sealed record AnalysisReport(
    int Score,
    string Grade,
    IReadOnlyDictionary<Severity, int> Counts,
    IReadOnlyList<SecurityFinding> Findings);

/// <summary>
/// Kural tabanlı izin denetçisi. Kurallar yalnızca kip bitlerine bakmaz; "kim fiilen erişebiliyor" sorusunu
/// PermissionEngine ile yanıtlar. Böylece kağıt üzerinde açık olup üst dizinler sayesinde ulaşılamayan
/// yetkiler (etkisiz/fazla) ile gerçekten sömürülebilir olanlar ayrılır.
/// </summary>
public sealed partial class SecurityAnalyzer
{
    private readonly PermissionEngine _engine;

    public SecurityAnalyzer(PermissionEngine engine)
    {
        _engine = engine;
    }

    public static bool IsSensitive(VirtualFile file) => file.Sensitive || SensitiveName().IsMatch(file.Name);

    public AnalysisReport Analyze(VirtualFileSystem fs)
    {
        var findings = new List<SecurityFinding>();
        var users = fs.Users.Where(u => !u.IsRoot).ToList();

        foreach (var node in fs.Walk())
        {
            if (node is VirtualFile file) AnalyzeFile(fs, users, file, findings);
            else AnalyzeDirectory(fs, users, (VirtualDirectory)node, findings);
            AnalyzeOwnership(fs, node, findings);
        }

        var ordered = findings.OrderBy(f => f.Severity).ThenBy(f => f.Path, StringComparer.Ordinal).ToList();
        var counts = Enum.GetValues<Severity>().ToDictionary(s => s, s => ordered.Count(f => f.Severity == s));
        var penalty = counts[Severity.Critical] * 25 + counts[Severity.High] * 12 + counts[Severity.Medium] * 6 + counts[Severity.Low] * 2;
        var score = Math.Clamp(100 - penalty, 0, 100);
        var grade = score switch { >= 90 => "A", >= 75 => "B", >= 55 => "C", >= 35 => "D", _ => "F" };
        return new AnalysisReport(score, grade, counts, ordered);
    }

    public IEnumerable<SecurityFinding> FindingsUnder(VirtualFileSystem fs, string prefix)
    {
        var root = VirtualFileSystem.Combine("/", prefix);
        return Analyze(fs).Findings.Where(f => f.Path == root || root == "/" || f.Path.StartsWith(root + "/", StringComparison.Ordinal));
    }

    private void AnalyzeFile(VirtualFileSystem fs, List<VirtualUser> users, VirtualFile file, List<SecurityFinding> findings)
    {
        var mode = file.Mode;
        var path = file.Path;
        var sensitive = IsSensitive(file);
        var executable = (mode & PermissionBits.AnyExecute) != 0 || ScriptName().IsMatch(file.Name);

        // Sınıf dışı (diğerleri) olup fiilen erişebilen kullanıcılar
        var outsiders = users.Where(u => _engine.ClassFor(fs, u, file) == PermissionClass.Others).ToList();
        var outsideReaders = outsiders.Where(u => _engine.IsAllowed(fs, u, path, AccessKind.Read)).Select(u => u.Name).ToList();
        var outsideWriters = outsiders.Where(u => _engine.IsAllowed(fs, u, path, AccessKind.Write)).Select(u => u.Name).ToList();

        if ((mode & PermissionBits.OthersWrite) != 0)
        {
            var severity = sensitive || executable ? Severity.Critical : Severity.High;
            var exposed = outsideWriters.Count > 0
                ? $"Şu anda {Join(outsideWriters)} bu dosyayı değiştirebiliyor."
                : "Üst dizinler şimdilik erişimi kesiyor, ancak tek bir dizin izni değiştiğinde dosya herkese açılır.";
            findings.Add(Finding("world-writable-file", severity, file,
                "Herkes tarafından yazılabilir dosya",
                $"Diğerleri sınıfında w biti var ({PermissionBits.ToSymbolic(mode)}). {exposed}" +
                (executable ? " Çalıştırılabilir bir dosyanın içeriğini değiştirebilen herkes, onu çalıştıranın yetkisiyle kod çalıştırır." : ""),
                "Diğerleri sınıfından yazma iznini kaldırın.",
                mode & ~PermissionBits.OthersWrite, outsideWriters));
        }

        if (sensitive && (mode & PermissionBits.OthersRead) != 0)
        {
            findings.Add(outsideReaders.Count > 0
                ? Finding("sensitive-world-readable", Severity.Critical, file,
                    "Gizli veri herkese açık",
                    $"Hassas olarak işaretlenen dosya diğerleri sınıfına r veriyor ve {Join(outsideReaders)} yolu sonuna kadar geçip içeriği okuyabiliyor.",
                    "Diğerleri sınıfının tüm izinlerini kaldırın; erişimi sahip ve gerekirse ilgili grupla sınırlayın.",
                    mode & ~0b111, outsideReaders)
                : Finding("sensitive-world-readable-latent", Severity.Low, file,
                    "Gizli veride gereksiz okuma izni",
                    "Dosya diğerleri sınıfına r veriyor; şu an üst dizinlerdeki eksik x izinleri sayesinde kimse ulaşamıyor. Bu koruma kırılgandır (derinlemesine savunma).",
                    "Dosyanın kendi izinlerinde de diğerleri sınıfını kapatın.",
                    mode & ~0b111, Array.Empty<string>()));
        }

        if (sensitive && (mode & PermissionBits.GroupWrite) != 0)
        {
            findings.Add(Finding("sensitive-group-writable", Severity.Medium, file,
                "Gizli veri grup tarafından değiştirilebilir",
                $"'{fs.GroupName(file.Gid)}' grubunun tüm üyeleri bu dosyanın içeriğini değiştirebilir.",
                "Grubun yalnızca okuması gerekiyorsa w bitini kaldırın.",
                mode & ~PermissionBits.GroupWrite, GroupMembers(fs, file.Gid, file.Uid)));
        }

        if (executable && (mode & PermissionBits.AnyExecute) != 0 && (mode & PermissionBits.GroupWrite) != 0)
        {
            findings.Add(Finding("group-writable-executable", Severity.Medium, file,
                "Grup tarafından değiştirilebilen çalıştırılabilir dosya",
                $"'{fs.GroupName(file.Gid)}' grubundaki herhangi biri betiği değiştirip başkalarının onu çalıştırmasını bekleyebilir.",
                "Betiği yalnızca sahibi yazabilmeli; grup için r-x yeterlidir.",
                mode & ~(PermissionBits.GroupWrite | PermissionBits.OthersWrite), GroupMembers(fs, file.Gid, file.Uid)));
        }

        if ((mode & PermissionBits.AnyExecute) != 0 && DataName().IsMatch(file.Name))
        {
            findings.Add(Finding("exec-on-data", Severity.Low, file,
                "Veri dosyasında gereksiz çalıştırma izni",
                $"'{file.Name}' bir veri/belge dosyası ama x biti taşıyor ({PermissionBits.ToSymbolic(mode)}).",
                "Tüm sınıflardan x bitini kaldırın.",
                mode & ~PermissionBits.AnyExecute, Array.Empty<string>()));
        }

        InvertedOwner(file, findings);
        UnreachableGroupGrant(fs, file, findings);
    }

    private void AnalyzeDirectory(VirtualFileSystem fs, List<VirtualUser> users, VirtualDirectory dir, List<SecurityFinding> findings)
    {
        var mode = dir.Mode;
        var path = dir.Path;

        if ((mode & PermissionBits.OthersWrite) != 0)
        {
            var creators = users.Where(u => _engine.ClassFor(fs, u, dir) == PermissionClass.Others && _engine.IsAllowed(fs, u, path, AccessKind.Create))
                .Select(u => u.Name).ToList();
            var victims = dir.Children.Count;
            findings.Add(Finding("world-writable-dir", Severity.High, dir,
                "Herkes tarafından yazılabilir dizin",
                $"Diğerleri sınıfında w biti var. Bu dizindeki {victims} girdinin her biri, kendi izinleri ne olursa olsun, " +
                "dizine w + x ile ulaşan herkes tarafından silinebilir ya da yeniden adlandırılabilir. " +
                "(Gerçek sistemlerde /tmp bunu sticky bit ile engeller; sticky bit bu modelde kapsam dışıdır.)" +
                (creators.Count > 0 ? $" Şu anda {Join(creators)} bu dizinde girdi oluşturup silebiliyor." : ""),
                "Diğerleri sınıfından yazma iznini kaldırın; ortak çalışma için bir grup kullanın.",
                mode & ~PermissionBits.OthersWrite, creators));
        }

        var groupBits = PermissionBits.Triplet(mode, PermissionClass.Group);
        var othersBits = PermissionBits.Triplet(mode, PermissionClass.Others);
        var groupReadOnly = (groupBits & PermissionBits.Read) != 0 && (groupBits & PermissionBits.Execute) == 0;
        var othersReadOnly = (othersBits & PermissionBits.Read) != 0 && (othersBits & PermissionBits.Execute) == 0;
        if (groupReadOnly || othersReadOnly)
        {
            var suggested = mode;
            if (groupReadOnly) suggested |= PermissionBits.GroupExecute;
            if (othersReadOnly) suggested &= ~PermissionBits.OthersRead;
            var classes = groupReadOnly && othersReadOnly ? "grup ve diğerleri" : groupReadOnly ? "grup" : "diğerleri";
            findings.Add(Finding("dir-read-without-search", Severity.Low, dir,
                "Dizinde x olmadan r izni",
                $"{classes} sınıfı dizindeki adları listeleyebiliyor ama içeri giremiyor (r var, x yok). " +
                "Bu çoğunlukla hatalı bir yapılandırmadır: ad bilgisi sızar, ancak dosyalara erişilemez.",
                "Grup için içeri geçişe izin verin (x ekleyin); diğerleri için listeleme iznini kaldırın.",
                suggested, Array.Empty<string>()));
        }

        // /home/<kullanıcı> dizinleri
        if (dir.Parent?.Path == "/home" && (mode & PermissionBits.OthersRead) != 0)
        {
            var listers = users.Where(u => _engine.ClassFor(fs, u, dir) == PermissionClass.Others && _engine.IsAllowed(fs, u, path, AccessKind.Read))
                .Select(u => u.Name).ToList();
            findings.Add(Finding("home-world-readable", Severity.Medium, dir,
                "Ev dizini herkese açık",
                $"Ev dizininin içeriği diğer kullanıcılar tarafından listelenebiliyor{(listers.Count > 0 ? $" ({Join(listers)})" : "")}. " +
                "Dizinde yanlışlıkla 644 bırakılan her dosya okunabilir hâle gelir.",
                "Ev dizinini 750 ya da 700 yapın.",
                mode & ~0b111, listers));
        }

        InvertedOwner(dir, findings);
    }

    private static void AnalyzeOwnership(VirtualFileSystem fs, VirtualNode node, List<SecurityFinding> findings)
    {
        if (fs.FindUser(node.Uid) is null)
        {
            findings.Add(new SecurityFinding($"orphan-owner:{node.Path}", "orphan-owner", Severity.Medium, node.Path,
                "Sahibi olmayan düğüm",
                $"Düğümün sahibi uid {node.Uid}, ancak bu uid'ye sahip bir kullanıcı yok. Bu uid ileride başka bir hesaba verilirse o hesap düğümün sahibi olur.",
                "Düğümü var olan bir kullanıcıya devredin.",
                null, $"chown root {Quote(node.Path)}", Array.Empty<string>()));
        }
        if (fs.FindGroup(node.Gid) is null)
        {
            findings.Add(new SecurityFinding($"orphan-group:{node.Path}", "orphan-group", Severity.Medium, node.Path,
                "Grubu olmayan düğüm",
                $"Düğümün grubu gid {node.Gid}, ancak bu gid'ye sahip bir grup yok.",
                "Düğümü var olan bir gruba atayın.",
                null, $"chgrp root {Quote(node.Path)}", Array.Empty<string>()));
        }
    }

    private static void InvertedOwner(VirtualNode node, List<SecurityFinding> findings)
    {
        var owner = PermissionBits.Triplet(node.Mode, PermissionClass.Owner);
        var group = PermissionBits.Triplet(node.Mode, PermissionClass.Group);
        var others = PermissionBits.Triplet(node.Mode, PermissionClass.Others);
        var missing = (group | others) & ~owner;
        if (missing == 0) return;

        findings.Add(Finding("owner-less-than-others", Severity.Medium, node,
            "Sahip, başkalarından daha az yetkili",
            $"Sahip üçlüsü ({PermissionBits.TripletString(owner)}) grup ya da diğerlerinde bulunan {PermissionBits.DescribeBits(missing)} iznini içermiyor. " +
            "Linux yalnızca eşleşen ilk sınıfı uyguladığından sahip bu izinleri kullanamaz; bu genellikle yanlış hesaplanmış bir chmod değeridir.",
            "Sahibin izinlerini en az diğer sınıflar kadar geniş tutun.",
            node.Mode | (missing << 6), Array.Empty<string>()));
    }

    /// <summary>Gruba verilmiş ama üst dizinler yüzünden hiçbir grup üyesinin kullanamadığı izinler (etkisiz yetki).</summary>
    private void UnreachableGroupGrant(VirtualFileSystem fs, VirtualFile file, List<SecurityFinding> findings)
    {
        if ((PermissionBits.Triplet(file.Mode, PermissionClass.Group) & PermissionBits.Read) == 0) return;
        var members = fs.Users.Where(u => !u.IsRoot && u.Uid != file.Uid && fs.IsMember(u, file.Gid)).ToList();
        if (members.Count == 0) return;
        var blocked = members.Where(u => !_engine.IsReachable(fs, u, file)).ToList();
        if (blocked.Count != members.Count) return;

        var at = _engine.FirstBlockingAncestor(fs, blocked[0], file)!.Path;
        findings.Add(new SecurityFinding($"unreachable-group-grant:{file.Path}", "unreachable-group-grant", Severity.Info, file.Path,
            "Etkisiz grup izni",
            $"Dosya '{fs.GroupName(file.Gid)}' grubuna okuma izni veriyor, ancak hiçbir grup üyesi ({Join(blocked.Select(u => u.Name))}) " +
            $"'{at}' dizinini geçemediği için dosyaya ulaşamıyor. Ya izin gereksiz ya da üst dizinde x eksik.",
            "Grubun gerçekten erişmesi gerekiyorsa yol üzerindeki dizinlere grup için x verin; gerekmiyorsa grup izinlerini kaldırın.",
            null, $"namei -l {Quote(file.Path)}", blocked.Select(u => u.Name).ToList()));
    }

    private static SecurityFinding Finding(string rule, Severity severity, VirtualNode node, string title, string detail,
        string recommendation, int suggestedMode, IReadOnlyList<string> affected)
    {
        var octal = PermissionBits.ToOctal(suggestedMode);
        return new SecurityFinding($"{rule}:{node.Path}", rule, severity, node.Path, title, detail, recommendation,
            octal, $"chmod {octal} {Quote(node.Path)}", affected);
    }

    private static IReadOnlyList<string> GroupMembers(VirtualFileSystem fs, int gid, int ownerUid) =>
        fs.Users.Where(u => !u.IsRoot && u.Uid != ownerUid && fs.IsMember(u, gid)).Select(u => u.Name).ToList();

    private static string Join(IEnumerable<string> names) => string.Join(", ", names);

    private static string Quote(string path) => path.Contains(' ') ? $"'{path}'" : path;

    [GeneratedRegex(@"(?i)(shadow|secret|gizli|id_rsa|id_ed25519|\.pem$|\.key$|\.env$|password|parola|sifre|şifre|credential|token|maas|maaş|salar|personel|api[-_]?keys?)")]
    private static partial Regex SensitiveName();

    [GeneratedRegex(@"(?i)\.(sh|py|pl|rb|bin|run)$")]
    private static partial Regex ScriptName();

    [GeneratedRegex(@"(?i)\.(txt|md|csv|json|log|conf|cfg|ini|xml|yml|yaml|pdf|xlsx|docx|html|css|env|pem|key)$")]
    private static partial Regex DataName();
}
