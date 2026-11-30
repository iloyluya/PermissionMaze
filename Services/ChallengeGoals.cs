using PermissionMaze.Domain;
using PermissionMaze.Engine;

namespace PermissionMaze.Services;

public sealed record GoalResult(string Label, bool Passed, string Detail, string? User, string? Path, AccessKind? Access, bool? ExpectAllowed);

/// <summary>
/// Görev hedefleri belirli bir chmod değerini değil, sonuçtaki davranışı doğrular.
/// Bu sayede 640 da 600 da kurala uyuyorsa ikisi de kabul edilir; doğrulama her seferinde PermissionEngine üzerinden yapılır.
/// </summary>
public abstract record ChallengeGoal(string Label)
{
    public abstract GoalResult Evaluate(VirtualFileSystem fs, PermissionEngine engine, SecurityAnalyzer analyzer);
}

public sealed record AccessGoal(string Label, string User, string Path, AccessKind Access, bool Allowed) : ChallengeGoal(Label)
{
    public override GoalResult Evaluate(VirtualFileSystem fs, PermissionEngine engine, SecurityAnalyzer analyzer)
    {
        var user = fs.FindUser(User);
        if (user is null)
        {
            return Result(false, $"'{User}' kullanıcısı artık yok; görev bu kullanıcıyla doğrulanır.");
        }
        var result = engine.Check(fs, user, Path, Access);
        if (!result.Exists)
        {
            return Result(false, $"'{Path}' bulunamadı. Dosyayı silmek ya da taşımak bir çözüm sayılmaz.");
        }
        if (result.Allowed == Allowed)
        {
            return Result(true, result.Allowed ? result.Summary : $"{result.Summary} {result.Reason}");
        }
        return Result(false, Allowed
            ? $"İzin verilmesi gerekiyordu ama engelleniyor. {result.Reason}"
            : $"Engellenmesi gerekiyordu ama şu an izin veriliyor: {result.Summary}");

        GoalResult Result(bool passed, string detail) => new(Label, passed, detail, User, Path, Access, Allowed);
    }
}

/// <summary>Belirli bir alt ağaçta, verilen eşikten daha ciddi bulgu kalmamasını ister.</summary>
public sealed record NoFindingsGoal(string Label, string Prefix, Severity Threshold, params string[] Rules) : ChallengeGoal(Label)
{
    public override GoalResult Evaluate(VirtualFileSystem fs, PermissionEngine engine, SecurityAnalyzer analyzer)
    {
        var offending = analyzer.FindingsUnder(fs, Prefix)
            .Where(f => f.Severity <= Threshold && (Rules.Length == 0 || Rules.Contains(f.Rule)))
            .ToList();
        var detail = offending.Count == 0
            ? $"'{Prefix}' altında bu türde bulgu kalmadı."
            : $"Kalan bulgular: {string.Join("; ", offending.Take(4).Select(f => $"{f.Path} — {f.Title}"))}{(offending.Count > 4 ? " …" : "")}";
        return new GoalResult(Label, offending.Count == 0, detail, null, Prefix, null, null);
    }
}
