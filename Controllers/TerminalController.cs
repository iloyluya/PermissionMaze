using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Models;
using PermissionMaze.Services;

namespace PermissionMaze.Controllers;

[Route("api/terminal")]
public sealed class TerminalController : MazeControllerBase
{
    private readonly TerminalCommandService _terminal;

    public TerminalController(TerminalCommandService terminal)
    {
        _terminal = terminal;
    }

    /// <summary>Komut sanal kabukta yorumlanır; değişiklik olduysa güncel durum da döner (grafik anında yenilenir).</summary>
    [HttpPost]
    public object Execute([FromBody] TerminalRequest request) => Locked(() =>
    {
        var result = _terminal.Execute(Store.Session, request.Command ?? "");
        if (result.Changed)
        {
            Store.Normalize();
            Store.Touch();
        }
        return new { Result = result, State = result.Changed ? Snapshot() : null };
    });
}
