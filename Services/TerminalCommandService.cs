using System.Globalization;
using System.Text;
using PermissionMaze.Domain;
using PermissionMaze.Engine;

namespace PermissionMaze.Services;

public enum LineKind
{
    Output,
    Error,
    Hint
}

public sealed record TerminalLine(string Text, LineKind Kind);

public sealed record TerminalResult(
    IReadOnlyList<TerminalLine> Lines,
    int ExitCode,
    string User,
    string Cwd,
    string Prompt,
    bool Changed,
    bool Clear);

/// <summary>
/// Sanal kabuk. Girdi hiçbir zaman gerçek bir sürece ya da işletim sistemi kabuğuna aktarılmaz;
/// her komut burada C# ile yorumlanır ve yalnızca oturumun VirtualFileSystem nesnesini değiştirir.
/// Yol çözümlemede her bileşen için çağıran kimliğin x (arama) izni denetlenir (çekirdekteki path walk).
/// </summary>
public sealed class TerminalCommandService
{
    private const int MaxInputLength = 512;
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static readonly IReadOnlyList<(string Usage, string Description)> Commands = new[]
    {
        ("ls [-l] [-a] [-d] [yol...]", "Dizin içeriğini listeler (r: adlar, x: ayrıntılar)"),
        ("chmod [-R] KİP yol...", "İzinleri değiştirir: 750, u+x, g-w, o=, a+rX"),
        ("chown [-R] KULLANICI[:GRUP] yol...", "Sahibi ve/veya grubu değiştirir (sahip değişimi yalnızca root)"),
        ("chgrp [-R] GRUP yol...", "Grubu değiştirir (sahip, üyesi olduğu gruba verebilir)"),
        ("id [kullanıcı]", "uid, gid ve grup üyeliklerini gösterir"),
        ("groups [kullanıcı...]", "Grup üyeliklerini listeler"),
        ("namei -l yol", "Yolun her bileşeninin izinlerini gösterir"),
        ("cd [yol] / pwd", "Dizin değiştirir / geçerli dizini yazdırır"),
        ("cat dosya", "Dosyayı okur (r gerekir)"),
        ("touch dosya / mkdir dizin", "Oluşturur (üst dizinde w + x gerekir)"),
        ("rm [-r] yol", "Siler (üst dizinde w + x gerekir)"),
        ("whoami / su [-] [kullanıcı] / exit", "Kimlik değiştirir (simülasyon: parola sorulmaz)"),
        ("sudo komut", "Komutu root olarak çalıştırır (sudo grubu üyeleri)"),
        ("umask / clear / help", "Varsayılan maske / ekranı temizle / bu yardım")
    };

    private readonly PermissionEngine _engine;

    public TerminalCommandService(PermissionEngine engine)
    {
        _engine = engine;
    }

    public static string Prompt(TerminalSession session)
    {
        var user = session.Fs.FindUser(session.User);
        var cwd = session.Cwd;
        if (user is not null && user.Home != "/" && (cwd == user.Home || cwd.StartsWith(user.Home + "/", StringComparison.Ordinal)))
        {
            cwd = "~" + cwd[user.Home.Length..];
        }
        return $"{session.User}@maze:{cwd}{(user?.IsRoot == true ? "#" : "$")}";
    }

    public TerminalResult Execute(TerminalSession session, string input)
    {
        var run = new Run(this, session);
        try
        {
            if (input.Length > MaxInputLength)
            {
                run.Error($"girdi çok uzun (en fazla {MaxInputLength} karakter)");
            }
            else
            {
                var tokens = Tokenize(input, out var tokenError);
                if (tokenError is not null) run.Error(tokenError);
                else if (tokens.Count > 0) run.Dispatch(session.Fs.FindUser(session.User) ?? session.Fs.GetUser("root"), tokens, allowSudo: true);
            }
        }
        catch (VfsException ex)
        {
            run.Error(ex.Message);
        }
        return new TerminalResult(run.Lines, run.ExitCode, session.User, session.Cwd, Prompt(session), run.Changed, run.Clear);
    }

    /// <summary>Basit kabuk ayrıştırması: boşlukla ayırma, tek/çift tırnak. Yönlendirme ve borular desteklenmez.</summary>
    public static List<string> Tokenize(string input, out string? error)
    {
        error = null;
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inToken = false;
        char quote = '\0';
        foreach (var c in input)
        {
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                else current.Append(c);
                continue;
            }
            if (c is '\'' or '"')
            {
                quote = c;
                inToken = true;
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                if (inToken) tokens.Add(current.ToString());
                current.Clear();
                inToken = false;
                continue;
            }
            if (c is '|' or '>' or '<' or ';' or '&' or '`' or '$')
            {
                error = $"'{c}' desteklenmiyor: bu sanal kabukta yönlendirme, boru ve değişken yoktur";
                return tokens;
            }
            current.Append(c);
            inToken = true;
        }
        if (quote != '\0')
        {
            error = "kapanmamış tırnak işareti";
            return tokens;
        }
        if (inToken) tokens.Add(current.ToString());
        return tokens;
    }

    /// <summary>Tek bir komut çalıştırmasının bağlamı.</summary>
    private sealed class Run
    {
        private readonly TerminalCommandService _svc;
        private readonly TerminalSession _s;
        private bool _hinted;

        public Run(TerminalCommandService svc, TerminalSession session)
        {
            _svc = svc;
            _s = session;
        }

        public List<TerminalLine> Lines { get; } = new();
        public int ExitCode { get; private set; }
        public bool Changed { get; private set; }
        public bool Clear { get; private set; }

        private VirtualFileSystem Fs => _s.Fs;
        private PermissionEngine Engine => _svc._engine;

        public void Out(string text) => Lines.Add(new TerminalLine(text, LineKind.Output));

        public void Error(string text, int code = 1)
        {
            Lines.Add(new TerminalLine(text, LineKind.Error));
            ExitCode = code;
        }

        private void Hint(string text)
        {
            if (_hinted) return;
            _hinted = true;
            Lines.Add(new TerminalLine("ipucu: " + text, LineKind.Hint));
        }

        public void Dispatch(VirtualUser actor, List<string> tokens, bool allowSudo)
        {
            var cmd = tokens[0];
            var args = tokens.Skip(1).ToList();
            switch (cmd)
            {
                case "help": Help(); break;
                case "clear": Clear = true; break;
                case "whoami": Out(actor.Name); break;
                case "pwd": Out(_s.Cwd); break;
                case "umask": Out("0022"); break;
                case "id": Id(actor, args); break;
                case "groups": Groups(actor, args); break;
                case "su": Su(actor, args); break;
                case "exit": Exit(); break;
                case "sudo" when allowSudo: Sudo(actor, args); break;
                case "cd": Cd(actor, args); break;
                case "ls": Ls(actor, args); break;
                case "cat": Cat(actor, args); break;
                case "touch": Touch(actor, args); break;
                case "mkdir": Mkdir(actor, args); break;
                case "rm": Rm(actor, args); break;
                case "chmod": Chmod(actor, args); break;
                case "chown": Chown(actor, args, groupOnly: false); break;
                case "chgrp": Chown(actor, args, groupOnly: true); break;
                case "namei": Namei(actor, args); break;
                default:
                    Error($"{cmd}: komut bulunamadı", 127);
                    Hint("desteklenen komutlar için 'help' yazın");
                    break;
            }
        }

        // ---- Yol çözümleme ------------------------------------------------

        private string Abs(string arg) => VirtualFileSystem.Combine(_s.Cwd, arg);

        /// <summary>Kökten başlayarak her dizinde x denetler; çekirdek gibi ilk hatada durur.</summary>
        private VirtualNode? Lookup(VirtualUser actor, string absPath, out VfsError error)
        {
            error = default;
            VirtualNode current = Fs.Root;
            foreach (var part in absPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (current is not VirtualDirectory dir)
                {
                    error = VfsError.NotADirectory;
                    return null;
                }
                if (!Has(actor, dir, PermissionBits.Execute))
                {
                    error = VfsError.AccessDenied;
                    return null;
                }
                var next = dir.Find(part);
                if (next is null)
                {
                    error = VfsError.NotFound;
                    return null;
                }
                current = next;
            }
            return current;
        }

        private VirtualNode? LookupOrReport(VirtualUser actor, string cmd, string arg, string verb = "erişilemiyor")
        {
            var abs = Abs(arg);
            var node = Lookup(actor, abs, out var error);
            if (node is null)
            {
                Error($"{cmd}: '{arg}' {verb}: {VfsException.Describe(error)}");
                if (error == VfsError.AccessDenied) Hint($"yol üzerindeki dizin izinlerini görmek için: namei -l {abs}");
            }
            return node;
        }

        private bool Has(VirtualUser actor, VirtualNode node, int bits) => (Engine.EffectiveBits(Fs, actor, node) & bits) == bits;

        private static (HashSet<char> Flags, List<string> Operands, char? Bad) SplitFlags(List<string> args, string allowed)
        {
            var flags = new HashSet<char>();
            var operands = new List<string>();
            var onlyOperands = false;
            foreach (var a in args)
            {
                if (!onlyOperands && a == "--") { onlyOperands = true; continue; }
                if (!onlyOperands && a.Length > 1 && a[0] == '-' && !char.IsDigit(a[1]) && a[1] != '-' && !IsSymbolicMode(a))
                {
                    foreach (var f in a[1..])
                    {
                        if (!allowed.Contains(f)) return (flags, operands, f);
                        flags.Add(f);
                    }
                    continue;
                }
                operands.Add(a);
            }
            return (flags, operands, null);
        }

        /// <summary>"-w", "-x" gibi ifadeler chmod için seçenek değil, sembolik kiptir.</summary>
        private static bool IsSymbolicMode(string a) => a.Length > 1 && a[0] == '-' && a[1..].All(c => "rwxX".Contains(c));

        // ---- Kimlik komutları --------------------------------------------

        private void Help()
        {
            Out("Permission Maze sanal kabuğu — komutlar yalnızca bellekteki sanal dosya sisteminde çalışır.");
            Out("");
            var width = Commands.Max(c => c.Usage.Length) + 2;
            foreach (var (usage, description) in Commands) Out(usage.PadRight(width) + description);
        }

        private VirtualUser? UserArg(List<string> args, string cmd)
        {
            if (args.Count == 0) return null;
            var user = Fs.FindUser(args[0]) ?? (int.TryParse(args[0], out var uid) ? Fs.FindUser(uid) : null);
            if (user is null) Error($"{cmd}: '{args[0]}': böyle bir kullanıcı yok");
            return user;
        }

        private void Id(VirtualUser actor, List<string> args)
        {
            var user = args.Count == 0 ? actor : UserArg(args, "id");
            if (user is null) return;
            var groups = Fs.GroupsOf(user);
            var primary = Fs.GroupName(user.Gid);
            Out($"uid={user.Uid}({user.Name}) gid={user.Gid}({primary}) gruplar=" +
                string.Join(',', groups.Select(g => $"{g.Gid}({g.Name})")));
        }

        private void Groups(VirtualUser actor, List<string> args)
        {
            if (args.Count == 0)
            {
                Out(string.Join(' ', Fs.GroupsOf(actor).Select(g => g.Name)));
                return;
            }
            foreach (var name in args)
            {
                var user = Fs.FindUser(name);
                if (user is null) Error($"groups: '{name}': böyle bir kullanıcı yok");
                else Out($"{user.Name} : {string.Join(' ', Fs.GroupsOf(user).Select(g => g.Name))}");
            }
        }

        private void Su(VirtualUser actor, List<string> args)
        {
            var login = args.Remove("-") | args.Remove("-l") | args.Remove("--login");
            var target = args.Count == 0 ? Fs.GetUser("root") : UserArg(args, "su");
            if (target is null) return;

            _s.UserStack.Push(_s.User);
            _s.User = target.Name;
            if (login)
            {
                _s.Cwd = Lookup(target, target.Home, out _) is VirtualDirectory home && Has(target, home, PermissionBits.Execute) ? target.Home : "/";
            }
            Changed = true;
            if (!actor.IsRoot)
            {
                Lines.Add(new TerminalLine($"(simülasyon: {target.Name} için parola sorulmadı)", LineKind.Hint));
            }
        }

        private void Exit()
        {
            if (_s.UserStack.Count == 0)
            {
                Error("exit: bu ana oturumdur; kullanıcı değiştirmek için 'su KULLANICI' kullanın");
                return;
            }
            var previous = _s.UserStack.Pop();
            _s.User = Fs.FindUser(previous) is null ? "root" : previous;
            Changed = true;
        }

        private void Sudo(VirtualUser actor, List<string> args)
        {
            if (args.Count == 0)
            {
                Error("kullanım: sudo KOMUT [ARGÜMAN...]");
                return;
            }
            var allowed = actor.IsRoot || Fs.GroupsOf(actor).Any(g => g.Name is "sudo" or "wheel");
            if (!allowed)
            {
                Error($"{actor.Name} sudoers dosyasında bulunmuyor. Bu olay raporlanacak.");
                Hint("yalnızca 'sudo' grubunun üyeleri sudo kullanabilir");
                return;
            }
            if (args[0] is "cd" or "exit")
            {
                Error($"sudo: {args[0]}: komut bulunamadı");
                return;
            }
            Dispatch(Fs.GetUser("root"), args, allowSudo: false);
        }

        // ---- Dosya sistemi komutları -------------------------------------

        private void Cd(VirtualUser actor, List<string> args)
        {
            var arg = args.Count == 0 ? actor.Home : args[0];
            var node = LookupOrReport(actor, "cd", arg);
            if (node is null) return;
            if (node is not VirtualDirectory)
            {
                Error($"cd: '{arg}': {VfsException.Describe(VfsError.NotADirectory)}");
                return;
            }
            if (!Has(actor, node, PermissionBits.Execute))
            {
                Error($"cd: '{arg}': {VfsException.Describe(VfsError.AccessDenied)}");
                Hint("bir dizine girmek için o dizinde x (arama) izni gerekir");
                return;
            }
            _s.Cwd = node.Path;
        }

        private void Ls(VirtualUser actor, List<string> args)
        {
            var (flags, operands, bad) = SplitFlags(args, "ladR1h");
            if (bad is not null)
            {
                Error($"ls: geçersiz seçenek -- '{bad}'", 2);
                return;
            }
            var longFormat = flags.Contains('l');
            var all = flags.Contains('a');
            var self = flags.Contains('d');
            if (operands.Count == 0) operands.Add(".");

            for (var i = 0; i < operands.Count; i++)
            {
                var arg = operands[i];
                var node = LookupOrReport(actor, "ls", arg);
                if (node is null)
                {
                    ExitCode = 2;
                    continue;
                }

                if (node is not VirtualDirectory dir || self)
                {
                    if (longFormat) WriteLong(new[] { (node, arg) }, false);
                    else Out(arg);
                    continue;
                }

                if (operands.Count > 1)
                {
                    if (i > 0) Out("");
                    Out($"{arg}:");
                }
                if (!Has(actor, dir, PermissionBits.Read))
                {
                    Error($"ls: '{arg}' dizini açılamıyor: {VfsException.Describe(VfsError.AccessDenied)}", 2);
                    Hint("dizin içeriğini listelemek için r izni gerekir");
                    continue;
                }

                var entries = new List<(VirtualNode Node, string Name)>();
                if (all)
                {
                    entries.Add((dir, "."));
                    entries.Add((dir.Parent ?? dir, ".."));
                }
                entries.AddRange(dir.Children.Where(c => all || !c.Name.StartsWith('.')).Select(c => (c, c.Name)));

                var canStat = Has(actor, dir, PermissionBits.Execute);
                if (!longFormat)
                {
                    if (entries.Count > 0) Out(string.Join("  ", entries.Select(e => e.Name)));
                    continue;
                }
                if (!canStat)
                {
                    // r var, x yok: adlar okunur ama inode bilgisi alınamaz (gerçek ls çıktısıyla aynı).
                    Out("toplam 0");
                    foreach (var (n, name) in entries)
                    {
                        Error($"ls: '{VirtualFileSystem.Combine(arg, name)}' erişilemiyor: {VfsException.Describe(VfsError.AccessDenied)}");
                    }
                    foreach (var (n, name) in entries)
                    {
                        Out($"{(n.IsDirectory ? 'd' : '-')}????????? ? ? ? ?            ? {name}");
                    }
                    Hint("dizinde r var ama x yok: adlar görünür, izinler ve içerik görünmez");
                    continue;
                }
                WriteLong(entries, true);
            }
        }

        private void WriteLong(IReadOnlyCollection<(VirtualNode Node, string Name)> entries, bool total)
        {
            var rows = entries.Select(e => new
            {
                Mode = PermissionBits.ToLsString(e.Node.Mode, e.Node.IsDirectory),
                Links = (e.Node as VirtualDirectory)?.LinkCount ?? 1,
                Owner = Fs.UserName(e.Node.Uid),
                Group = Fs.GroupName(e.Node.Gid),
                e.Node.Size,
                Date = e.Node.Modified.ToString("MMM dd HH:mm", Turkish),
                e.Name
            }).ToList();
            if (total)
            {
                Out($"toplam {rows.Sum(r => r.Size == 0 ? 0 : (r.Size + 4095) / 4096 * 4)}");
            }
            if (rows.Count == 0) return;
            var lw = rows.Max(r => r.Links.ToString().Length);
            var ow = rows.Max(r => r.Owner.Length);
            var gw = rows.Max(r => r.Group.Length);
            var sw = rows.Max(r => r.Size.ToString().Length);
            foreach (var r in rows)
            {
                Out($"{r.Mode} {r.Links.ToString().PadLeft(lw)} {r.Owner.PadRight(ow)} {r.Group.PadRight(gw)} {r.Size.ToString().PadLeft(sw)} {r.Date} {r.Name}");
            }
        }

        private void Cat(VirtualUser actor, List<string> args)
        {
            if (args.Count == 0)
            {
                Error("cat: dosya adı belirtilmedi");
                return;
            }
            foreach (var arg in args)
            {
                var node = LookupOrReport(actor, "cat", arg);
                if (node is null) continue;
                if (node is not VirtualFile file)
                {
                    Error($"cat: '{arg}': {VfsException.Describe(VfsError.IsADirectory)}");
                    continue;
                }
                if (!Has(actor, file, PermissionBits.Read))
                {
                    Error($"cat: '{arg}': {VfsException.Describe(VfsError.AccessDenied)}");
                    Hint($"neden engellendiğini görmek için haritada '{file.Path}' için okuma sınaması yapın");
                    continue;
                }
                foreach (var line in file.Content.Split('\n')) Out(line);
            }
        }

        /// <summary>Üst dizini çözer ve içinde girdi oluşturma (w + x) iznini denetler.</summary>
        private VirtualDirectory? WritableParent(VirtualUser actor, string cmd, string arg, string verb)
        {
            var abs = Abs(arg);
            var parentPath = VirtualFileSystem.ParentPath(abs);
            var parent = Lookup(actor, parentPath, out var error);
            if (parent is null)
            {
                Error($"{cmd}: '{arg}' {verb}: {VfsException.Describe(error)}");
                return null;
            }
            if (parent is not VirtualDirectory dir)
            {
                Error($"{cmd}: '{arg}' {verb}: {VfsException.Describe(VfsError.NotADirectory)}");
                return null;
            }
            if (!Has(actor, dir, PermissionBits.Write | PermissionBits.Execute))
            {
                Error($"{cmd}: '{arg}' {verb}: {VfsException.Describe(VfsError.AccessDenied)}");
                Hint($"'{dir.Path}' dizininde girdi eklemek/silmek için w ve x birlikte gerekir");
                return null;
            }
            return dir;
        }

        private void Touch(VirtualUser actor, List<string> args)
        {
            if (args.Count == 0)
            {
                Error("touch: dosya adı belirtilmedi");
                return;
            }
            foreach (var arg in args)
            {
                var abs = Abs(arg);
                var existing = Lookup(actor, abs, out var lookupError);
                if (existing is not null)
                {
                    // utimensat(NULL): sahip ya da yazma izni olan zaman damgasını güncelleyebilir.
                    if (actor.IsRoot || existing.Uid == actor.Uid || Has(actor, existing, PermissionBits.Write))
                    {
                        existing.Modified = DateTime.Now;
                        Changed = true;
                    }
                    else
                    {
                        Error($"touch: '{arg}' zaman damgası ayarlanamıyor: {VfsException.Describe(VfsError.AccessDenied)}");
                    }
                    continue;
                }
                if (lookupError != VfsError.NotFound)
                {
                    Error($"touch: '{arg}' dokunulamıyor: {VfsException.Describe(lookupError)}");
                    continue;
                }
                var parent = WritableParent(actor, "touch", arg, "dokunulamıyor");
                if (parent is null) continue;
                Fs.CreateFile(parent, VirtualFileSystem.BaseName(abs), actor.Uid, actor.Gid, VirtualFileSystem.DefaultFileMode);
                Changed = true;
            }
        }

        private void Mkdir(VirtualUser actor, List<string> args)
        {
            if (args.Count == 0)
            {
                Error("mkdir: dizin adı belirtilmedi");
                return;
            }
            foreach (var arg in args)
            {
                var abs = Abs(arg);
                if (Fs.Find(abs) is not null && Lookup(actor, abs, out _) is not null)
                {
                    Error($"mkdir: '{arg}' dizini oluşturulamıyor: {VfsException.Describe(VfsError.AlreadyExists)}");
                    continue;
                }
                var parent = WritableParent(actor, "mkdir", arg, "dizini oluşturulamıyor");
                if (parent is null) continue;
                Fs.CreateDirectory(parent, VirtualFileSystem.BaseName(abs), actor.Uid, actor.Gid, VirtualFileSystem.DefaultDirectoryMode);
                Changed = true;
            }
        }

        private void Rm(VirtualUser actor, List<string> args)
        {
            var (flags, operands, bad) = SplitFlags(args, "rRfdv");
            if (bad is not null)
            {
                Error($"rm: geçersiz seçenek -- '{bad}'");
                return;
            }
            if (operands.Count == 0)
            {
                Error("rm: eksik terim");
                return;
            }
            var recursive = flags.Contains('r') || flags.Contains('R');
            foreach (var arg in operands)
            {
                var abs = Abs(arg);
                if (abs == "/")
                {
                    Error("rm: '/' üzerinde özyinelemeli işlem yapmak tehlikelidir");
                    continue;
                }
                var node = LookupOrReport(actor, "rm", arg, "silinemiyor");
                if (node is null) continue;
                // -d yalnızca boş dizinleri siler; dolu dizin için -r gerekir.
                if (node is VirtualDirectory dir && !recursive && !(flags.Contains('d') && dir.Children.Count == 0))
                {
                    Error($"rm: '{arg}' silinemiyor: {VfsException.Describe(dir.Children.Count > 0 && flags.Contains('d') ? VfsError.NotEmpty : VfsError.IsADirectory)}");
                    continue;
                }
                if (!Has(actor, node.Parent!, PermissionBits.Write | PermissionBits.Execute))
                {
                    Error($"rm: '{arg}' silinemiyor: {VfsException.Describe(VfsError.AccessDenied)}");
                    Hint($"silme, dosyanın değil üst dizinin ('{node.Parent!.Path}') w + x iznine bağlıdır");
                    continue;
                }
                if (node is VirtualDirectory tree && FirstUnremovable(actor, tree) is { } blocker)
                {
                    Error($"rm: '{blocker.Path}' boşaltılamıyor: {VfsException.Describe(VfsError.AccessDenied)} (hiçbir şey silinmedi)");
                    continue;
                }
                Fs.Remove(node, recursive: true);
                Changed = true;
            }
        }

        /// <summary>İçi dolu bir dizini boşaltmak için r (listele), w ve x gerekir; alt dizinler için özyinelemeli.</summary>
        private VirtualDirectory? FirstUnremovable(VirtualUser actor, VirtualDirectory dir)
        {
            if (dir.Children.Count == 0) return null;
            if (!Has(actor, dir, PermissionBits.Read | PermissionBits.Write | PermissionBits.Execute)) return dir;
            foreach (var child in dir.Children.OfType<VirtualDirectory>())
            {
                if (FirstUnremovable(actor, child) is { } blocker) return blocker;
            }
            return null;
        }

        private void Chmod(VirtualUser actor, List<string> args)
        {
            var (flags, operands, bad) = SplitFlags(args, "Rv");
            if (bad is not null)
            {
                Error($"chmod: geçersiz seçenek -- '{bad}'");
                return;
            }
            if (operands.Count < 2)
            {
                Error(operands.Count == 0 ? "chmod: eksik terim" : $"chmod: '{operands[0]}' sonrasında eksik terim");
                Hint("örnek: chmod 640 dosya   ya da   chmod g-w,o= dosya");
                return;
            }
            var mode = operands[0];
            try
            {
                PermissionBits.Parse(mode, 0, false);
            }
            catch (VfsException ex)
            {
                Error(ex.Message.StartsWith('\'') ? $"chmod: {ex.Message}" : $"chmod: geçersiz kip: '{mode}'");
                return;
            }

            foreach (var arg in operands.Skip(1))
            {
                var node = LookupOrReport(actor, "chmod", arg);
                if (node is null) continue;
                ApplyChmod(actor, node, arg, mode, flags.Contains('R'));
            }
        }

        private void ApplyChmod(VirtualUser actor, VirtualNode node, string display, string mode, bool recursive)
        {
            if (!actor.IsRoot && node.Uid != actor.Uid)
            {
                Error($"chmod: '{display}' dosyasının izinleri değiştirilemiyor: {VfsException.Describe(VfsError.NotPermitted)}");
                Hint("izinleri yalnızca dosyanın sahibi ya da root değiştirebilir");
            }
            else
            {
                node.Mode = PermissionBits.Parse(mode, node.Mode, node.IsDirectory);
                Changed = true;
            }

            if (!recursive || node is not VirtualDirectory dir) return;
            if (!Has(actor, dir, PermissionBits.Read | PermissionBits.Execute))
            {
                Error($"chmod: '{display}' dizini okunamıyor: {VfsException.Describe(VfsError.AccessDenied)}");
                return;
            }
            foreach (var child in dir.Children.ToList())
            {
                ApplyChmod(actor, child, child.Path, mode, true);
            }
        }

        private void Chown(VirtualUser actor, List<string> args, bool groupOnly)
        {
            var cmd = groupOnly ? "chgrp" : "chown";
            var (flags, operands, bad) = SplitFlags(args, "Rv");
            if (bad is not null)
            {
                Error($"{cmd}: geçersiz seçenek -- '{bad}'");
                return;
            }
            if (operands.Count < 2)
            {
                Error(operands.Count == 0 ? $"{cmd}: eksik terim" : $"{cmd}: '{operands[0]}' sonrasında eksik terim");
                Hint(groupOnly ? "örnek: chgrp dev dosya" : "örnek: chown ayse:dev dosya   ya da   chown :dev dosya");
                return;
            }

            int? newUid = null;
            int? newGid = null;
            var spec = operands[0];
            if (groupOnly)
            {
                newGid = ResolveGroup(cmd, spec);
                if (newGid is null) return;
            }
            else
            {
                var colon = spec.IndexOfAny(new[] { ':', '.' });
                var userPart = colon < 0 ? spec : spec[..colon];
                var groupPart = colon < 0 ? null : spec[(colon + 1)..];
                if (userPart.Length > 0)
                {
                    var user = Fs.FindUser(userPart) ?? (int.TryParse(userPart, out var uid) ? Fs.FindUser(uid) : null);
                    if (user is null)
                    {
                        Error($"chown: geçersiz kullanıcı: '{spec}'");
                        return;
                    }
                    newUid = user.Uid;
                    // "kullanıcı:" biçimi: grup, kullanıcının oturum (birincil) grubu olur.
                    if (groupPart is { Length: 0 }) newGid = user.Gid;
                }
                if (groupPart is { Length: > 0 })
                {
                    newGid = ResolveGroup(cmd, groupPart);
                    if (newGid is null) return;
                }
                if (newUid is null && newGid is null)
                {
                    Error($"chown: geçersiz belirtim: '{spec}'");
                    return;
                }
            }

            foreach (var arg in operands.Skip(1))
            {
                var node = LookupOrReport(actor, cmd, arg);
                if (node is null) continue;
                foreach (var target in flags.Contains('R') ? VirtualFileSystem.Walk(node).ToList() : new List<VirtualNode> { node })
                {
                    ApplyChown(actor, target, target == node ? arg : target.Path, newUid, newGid, cmd);
                }
            }
        }

        private int? ResolveGroup(string cmd, string name)
        {
            var group = Fs.FindGroup(name) ?? (int.TryParse(name, out var gid) ? Fs.FindGroup(gid) : null);
            if (group is null) Error($"{cmd}: geçersiz grup: '{name}'");
            return group?.Gid;
        }

        /// <summary>
        /// chown(2) kuralları: sahibi yalnızca root değiştirir (CAP_CHOWN). Sahip, dosyanın grubunu
        /// yalnızca kendisinin üyesi olduğu bir gruba değiştirebilir.
        /// </summary>
        private void ApplyChown(VirtualUser actor, VirtualNode node, string display, int? newUid, int? newGid, string cmd)
        {
            var uidChange = newUid is not null && newUid != node.Uid;
            var gidChange = newGid is not null && newGid != node.Gid;
            if (!actor.IsRoot)
            {
                var denied = uidChange
                    || (gidChange && (node.Uid != actor.Uid || !Fs.IsMember(actor, newGid!.Value)))
                    || (!uidChange && !gidChange && node.Uid != actor.Uid);
                if (denied)
                {
                    var what = cmd == "chgrp" || !uidChange ? "grubu" : "sahipliği";
                    Error($"{cmd}: '{display}' {what} değiştirilemiyor: {VfsException.Describe(VfsError.NotPermitted)}");
                    Hint(uidChange
                        ? "dosyanın sahibini yalnızca root değiştirebilir: sudo chown ..."
                        : "sahip, dosyayı yalnızca üyesi olduğu bir gruba devredebilir");
                    return;
                }
            }
            if (newUid is not null) node.Uid = newUid.Value;
            if (newGid is not null) node.Gid = newGid.Value;
            Changed = true;
        }

        private void Namei(VirtualUser actor, List<string> args)
        {
            var (flags, operands, bad) = SplitFlags(args, "lmo");
            if (bad is not null)
            {
                Error($"namei: geçersiz seçenek -- '{bad}'");
                return;
            }
            if (operands.Count == 0)
            {
                Error("namei: yol adı belirtilmedi");
                return;
            }
            var longFormat = flags.Contains('l') || flags.Contains('m') || flags.Contains('o');

            foreach (var arg in operands)
            {
                Out($"f: {arg}");
                var abs = Abs(arg);
                var parts = abs.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var rows = new List<(string Mode, string Owner, string Group, string Name)>();
                string? failure = null;
                VirtualNode current = Fs.Root;
                rows.Add(Row(current, "/"));
                foreach (var part in parts)
                {
                    if (current is not VirtualDirectory dir)
                    {
                        failure = $"{part} - {VfsException.Describe(VfsError.NotADirectory)}";
                        break;
                    }
                    if (!Has(actor, dir, PermissionBits.Execute))
                    {
                        failure = $"{part} - {VfsException.Describe(VfsError.AccessDenied)}";
                        break;
                    }
                    var next = dir.Find(part);
                    if (next is null)
                    {
                        failure = $"{part} - {VfsException.Describe(VfsError.NotFound)}";
                        break;
                    }
                    current = next;
                    rows.Add(Row(current, part));
                }

                var ow = rows.Max(r => r.Owner.Length);
                var gw = rows.Max(r => r.Group.Length);
                foreach (var r in rows)
                {
                    Out(longFormat ? $" {r.Mode} {r.Owner.PadRight(ow)} {r.Group.PadRight(gw)} {r.Name}" : $" {r.Mode[0]} {r.Name}");
                }
                if (failure is not null)
                {
                    // " drwxr-xr-x sahip grup ad" satırındaki ad sütununa hizalanır.
                    var pad = longFormat ? new string(' ', 14 + ow + gw) : "   ";
                    Error(pad + failure);
                }
            }

            (string, string, string, string) Row(VirtualNode n, string name) =>
                (PermissionBits.ToLsString(n.Mode, n.IsDirectory), Fs.UserName(n.Uid), Fs.GroupName(n.Gid), name);
        }
    }
}
