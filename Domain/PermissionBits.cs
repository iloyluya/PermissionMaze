using System.Text;
using System.Text.RegularExpressions;

namespace PermissionMaze.Domain;

/// <summary>Bir sürecin bir düğüm karşısında hangi izin üçlüsüyle değerlendirildiği.</summary>
public enum PermissionClass
{
    Root,
    Owner,
    Group,
    Others
}

/// <summary>
/// st_mode'un izin kısmı (alt 9 bit). Özel bitler (setuid 04000, setgid 02000, sticky 01000)
/// bu modelde kapsam dışıdır; dört haneli sayısal modlarda ilk hane yalnızca 0 olabilir.
/// </summary>
public static partial class PermissionBits
{
    public const int Read = 4;
    public const int Write = 2;
    public const int Execute = 1;
    public const int Mask = 0b111_111_111;

    public const int OwnerRead = 0b100_000_000;
    public const int OwnerWrite = 0b010_000_000;
    public const int OwnerExecute = 0b001_000_000;
    public const int GroupRead = 0b000_100_000;
    public const int GroupWrite = 0b000_010_000;
    public const int GroupExecute = 0b000_001_000;
    public const int OthersRead = 0b000_000_100;
    public const int OthersWrite = 0b000_000_010;
    public const int OthersExecute = 0b000_000_001;
    public const int AnyExecute = OwnerExecute | GroupExecute | OthersExecute;

    public static int Shift(PermissionClass cls) => cls switch
    {
        PermissionClass.Owner => 6,
        PermissionClass.Group => 3,
        PermissionClass.Others => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(cls))
    };

    /// <summary>Sınıfın 0-7 arası üçlüsü (r=4, w=2, x=1).</summary>
    public static int Triplet(int mode, PermissionClass cls) => (mode >> Shift(cls)) & 7;

    public static string ToOctal(int mode) => Convert.ToString(mode & Mask, 8).PadLeft(3, '0');

    public static string TripletString(int bits) =>
        new(new[] { (bits & Read) != 0 ? 'r' : '-', (bits & Write) != 0 ? 'w' : '-', (bits & Execute) != 0 ? 'x' : '-' });

    /// <summary>ls -l biçimi, tür karakteri olmadan: rwxr-x---</summary>
    public static string ToSymbolic(int mode) =>
        TripletString(mode >> 6 & 7) + TripletString(mode >> 3 & 7) + TripletString(mode & 7);

    public static string ToLsString(int mode, bool isDirectory) => (isDirectory ? "d" : "-") + ToSymbolic(mode);

    /// <summary>Eksik bitleri okunur biçimde verir: Read|Execute → "r, x".</summary>
    public static string DescribeBits(int bits)
    {
        var parts = new List<string>();
        if ((bits & Read) != 0) parts.Add("r");
        if ((bits & Write) != 0) parts.Add("w");
        if ((bits & Execute) != 0) parts.Add("x");
        return parts.Count == 0 ? "-" : string.Join(", ", parts);
    }

    public static string ClassName(PermissionClass cls) => cls switch
    {
        PermissionClass.Root => "root",
        PermissionClass.Owner => "sahip",
        PermissionClass.Group => "grup",
        _ => "diğerleri"
    };

    public static bool TryParseOctal(string text, out int mode)
    {
        mode = 0;
        if (!OctalPattern().IsMatch(text)) return false;
        if (text.Length == 4 && text[0] != '0')
        {
            throw new VfsException(VfsError.InvalidArgument,
                $"'{text}': setuid, setgid ve sticky özel bitleri bu simülasyonda kapsam dışıdır");
        }
        mode = Convert.ToInt32(text, 8) & Mask;
        return true;
    }

    /// <summary>
    /// chmod sembolik söz dizimi: [ugoa]*([-+=][rwxX]*)+ ifadelerinin virgülle ayrılmış listesi.
    /// Kimlik verilmezse 'a' kabul edilir (umask uygulanmaz; umask sabit 022 olarak yalnızca yeni dosyalarda kullanılır).
    /// </summary>
    public static int ApplySymbolic(int mode, string expression, bool isDirectory)
    {
        var result = mode & Mask;
        foreach (var clause in expression.Split(','))
        {
            var match = SymbolicClause().Match(clause);
            if (!match.Success)
            {
                throw new VfsException(VfsError.InvalidArgument, $"geçersiz kip: '{expression}'");
            }

            var who = match.Groups["who"].Value;
            if (who.Length == 0 || who.Contains('a')) who = "ugo";

            foreach (Capture opCapture in match.Groups["op"].Captures)
            {
                var op = opCapture.Value[0];
                var perms = opCapture.Value[1..];
                var bits = 0;
                foreach (var p in perms)
                {
                    bits |= p switch
                    {
                        'r' => Read,
                        'w' => Write,
                        'x' => Execute,
                        // X: dizinlerde ya da zaten bir x biti varsa çalıştırma ver
                        'X' => isDirectory || (result & AnyExecute) != 0 ? Execute : 0,
                        _ => 0
                    };
                }

                foreach (var w in who.Distinct())
                {
                    var shift = w switch { 'u' => 6, 'g' => 3, _ => 0 };
                    var classMask = 7 << shift;
                    var shifted = bits << shift;
                    result = op switch
                    {
                        '+' => result | shifted,
                        '-' => result & ~shifted,
                        _ => (result & ~classMask) | shifted
                    };
                }
            }
        }
        return result & Mask;
    }

    /// <summary>Sayısal ya da sembolik kip ifadesini uygular.</summary>
    public static int Parse(string expression, int currentMode, bool isDirectory)
    {
        expression = expression.Trim();
        if (TryParseOctal(expression, out var octal)) return octal;
        return ApplySymbolic(currentMode, expression, isDirectory);
    }

    public static string Describe(int mode) => new StringBuilder()
        .Append(ToOctal(mode)).Append(" (").Append(ToSymbolic(mode)).Append(')').ToString();

    [GeneratedRegex("^[0-7]{3,4}$")]
    private static partial Regex OctalPattern();

    [GeneratedRegex("^(?<who>[ugoa]*)(?<op>[-+=][rwxX]*)+$")]
    private static partial Regex SymbolicClause();
}
