using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Engine;
using PermissionMaze.Models;

namespace PermissionMaze.Controllers;

[Route("api/access")]
public sealed class AccessController : MazeControllerBase
{
    /// <summary>Bir kullanıcının bir yol üzerindeki işlemini adım adım değerlendirir (labirent yolu).</summary>
    [HttpPost("check")]
    public AccessResult Check([FromBody] AccessCheckRequest request) => Locked(() =>
        Engine.Check(Store.Fs, Store.Fs.GetUser(request.User), request.Path, request.Access));

    /// <summary>Seçili düğüm için her kullanıcının etkin hakları.</summary>
    [HttpGet("matrix")]
    public object Matrix([FromQuery] string path) => Locked(() =>
    {
        var fs = Store.Fs;
        var node = fs.Get(path);
        return new
        {
            Node = ViewMapper.Node(fs, node),
            Entries = fs.Users.Select(u => Engine.Effective(fs, u, node)).ToList()
        };
    });

    /// <summary>Bir kullanıcının bakış açısından tüm ağaç: nereye ulaşabilir, neyi okuyabilir.</summary>
    [HttpGet("map")]
    public IReadOnlyList<AccessMapEntry> Map([FromQuery] string user) => Locked(() =>
        Engine.Map(Store.Fs, Store.Fs.GetUser(user)));
}
