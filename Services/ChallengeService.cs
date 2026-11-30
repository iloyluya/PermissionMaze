using PermissionMaze.Engine;
using PermissionMaze.Models;

namespace PermissionMaze.Services;

public sealed record ChallengeInfo(
    string Id,
    int Number,
    string Title,
    string Difficulty,
    string Story,
    string Objective,
    IReadOnlyList<string> Concepts,
    IReadOnlyList<string> Hints,
    IReadOnlyList<string> Goals,
    string StartUser,
    bool Completed,
    bool Active);

public sealed record ChallengeCheck(
    string ChallengeId,
    bool Passed,
    int PassedCount,
    int Total,
    bool NewlyCompleted,
    IReadOnlyList<GoalResult> Goals);

/// <summary>Görevleri başlatır ve hedefleri gerçek erişim denetimi algoritmasıyla doğrular.</summary>
public sealed class ChallengeService
{
    private readonly FileSystemStore _store;
    private readonly PermissionEngine _engine;
    private readonly SecurityAnalyzer _analyzer;

    public ChallengeService(FileSystemStore store, PermissionEngine engine, SecurityAnalyzer analyzer)
    {
        _store = store;
        _engine = engine;
        _analyzer = analyzer;
    }

    public IReadOnlyList<ChallengeInfo> List() => ChallengeCatalog.All.Select(Info).ToList();

    public ChallengeDefinition? Find(string id) => ChallengeCatalog.All.FirstOrDefault(c => c.Id == id);

    /// <summary>Görevin senaryosunu yükler. Mevcut senaryo tamamen değiştirilir.</summary>
    public ChallengeInfo? Start(string id)
    {
        var challenge = Find(id);
        if (challenge is null) return null;
        _store.Load(challenge.Scenario(), challenge.StartUser, challenge.StartCwd);
        _store.ActiveChallengeId = challenge.Id;
        return Info(challenge);
    }

    public void Stop() => _store.ActiveChallengeId = null;

    public ChallengeCheck? Check(string id)
    {
        var challenge = Find(id);
        if (challenge is null) return null;

        // Görev etkin değilse hedefler başka bir senaryoya karşı değerlendirilmesin.
        if (_store.ActiveChallengeId != id)
        {
            var pending = challenge.Goals.Select(g => new GoalResult(g.Label, false, "Görev başlatılmadı. Önce 'Görevi başlat' ile senaryoyu yükleyin.", null, null, null, null)).ToList();
            return new ChallengeCheck(id, false, 0, pending.Count, false, pending);
        }

        var results = challenge.Goals.Select(g => g.Evaluate(_store.Fs, _engine, _analyzer)).ToList();
        var passed = results.All(r => r.Passed);
        var newly = passed && _store.CompletedChallenges.Add(id);
        return new ChallengeCheck(id, passed, results.Count(r => r.Passed), results.Count, newly, results);
    }

    public ChallengeCheck? CheckActive() => _store.ActiveChallengeId is { } id ? Check(id) : null;

    /// <summary>Kullanıcının kendi senaryosuna eklediği beklentiler, görev hedefleriyle aynı motorla doğrulanır.</summary>
    public IReadOnlyList<GoalResult> VerifyExpectations(IEnumerable<ScenarioExpectation> expectations) =>
        expectations.Select(e => new AccessGoal(
                e.Label ?? $"{e.User}: {e.Path} — {PermissionEngine.OperationName(e.Access, false)} {(e.Allowed ? "izinli" : "engelli")}",
                e.User, e.Path, e.Access, e.Allowed)
            .Evaluate(_store.Fs, _engine, _analyzer))
            .ToList();

    private ChallengeInfo Info(ChallengeDefinition c) => new(
        c.Id, c.Number, c.Title, c.Difficulty, c.Story, c.Objective, c.Concepts, c.Hints,
        c.Goals.Select(g => g.Label).ToList(), c.StartUser,
        _store.CompletedChallenges.Contains(c.Id), _store.ActiveChallengeId == c.Id);
}
