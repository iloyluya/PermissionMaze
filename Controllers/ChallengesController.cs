using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Models;
using PermissionMaze.Services;

namespace PermissionMaze.Controllers;

[Route("api/challenges")]
public sealed class ChallengesController : MazeControllerBase
{
    [HttpGet]
    public IReadOnlyList<ChallengeInfo> List() => Locked(Challenges.List);

    /// <summary>Görevin senaryosunu yükler (mevcut senaryonun yerini alır).</summary>
    [HttpPost("{id}/start")]
    public ActionResult<StateView> Start(string id)
    {
        lock (Store.Gate)
        {
            return Challenges.Start(id) is null ? NotFound(new ApiError("Görev bulunamadı.")) : Snapshot();
        }
    }

    [HttpPost("{id}/check")]
    public ActionResult<ChallengeCheck> Check(string id)
    {
        lock (Store.Gate)
        {
            var result = Challenges.Check(id);
            return result is null ? NotFound(new ApiError("Görev bulunamadı.")) : result;
        }
    }

    /// <summary>Görev modundan çıkar; dosya sistemi olduğu gibi kalır.</summary>
    [HttpPost("stop")]
    public StateView Stop() => Mutate(Challenges.Stop);
}
