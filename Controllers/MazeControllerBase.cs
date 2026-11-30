using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Engine;
using PermissionMaze.Models;
using PermissionMaze.Services;

namespace PermissionMaze.Controllers;

/// <summary>
/// Tüm uç noktalar tek bir paylaşılan sanal dosya sistemi üzerinde çalışır. İşlemler Store.Gate kilidi altında
/// yürütülür; değişiklik yapan uç noktalar istemcinin ayrı bir istek atmaması için güncel durumu döndürür.
/// </summary>
[ApiController]
public abstract class MazeControllerBase : ControllerBase
{
    protected FileSystemStore Store => HttpContext.RequestServices.GetRequiredService<FileSystemStore>();
    protected PermissionEngine Engine => HttpContext.RequestServices.GetRequiredService<PermissionEngine>();
    protected SecurityAnalyzer Analyzer => HttpContext.RequestServices.GetRequiredService<SecurityAnalyzer>();
    protected ChallengeService Challenges => HttpContext.RequestServices.GetRequiredService<ChallengeService>();

    protected T Locked<T>(Func<T> action)
    {
        lock (Store.Gate) return action();
    }

    /// <summary>Kilit zaten tutulurken çağrılmalıdır.</summary>
    protected StateView Snapshot() => ViewMapper.State(Store, Analyzer.Analyze(Store.Fs), Challenges.CheckActive());

    /// <summary>Değişikliği uygular, oturumu tutarlı hâle getirir ve yeni durumu döndürür.</summary>
    protected StateView Mutate(Action action)
    {
        lock (Store.Gate)
        {
            action();
            Store.Normalize();
            Store.Touch();
            return Snapshot();
        }
    }
}
