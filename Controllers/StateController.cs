using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Models;

namespace PermissionMaze.Controllers;

[Route("api/state")]
public sealed class StateController : MazeControllerBase
{
    [HttpGet]
    public StateView Get() => Locked(Snapshot);

    /// <summary>Terminal oturumunun ve erişim sorgularının varsayılan kullanıcısını değiştirir.</summary>
    [HttpPost("active-user")]
    public StateView SetActiveUser([FromBody] ActiveUserRequest request) => Mutate(() =>
    {
        var user = Store.Fs.GetUser(request.User);
        Store.Session.User = user.Name;
        Store.Session.UserStack.Clear();
    });
}
