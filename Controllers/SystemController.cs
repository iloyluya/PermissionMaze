using Microsoft.AspNetCore.Mvc;

namespace PermissionMaze.Controllers;

[ApiController]
[Route("api/system")]
public sealed class SystemController : ControllerBase
{
    [HttpGet("health")]
    public object Health() => new
    {
        Status = "ok",
        Application = "Permission Maze",
        Runtime = Environment.Version.ToString(),
        OutOfScope = new[]
        {
            "POSIX ACL (getfacl/setfacl)",
            "setuid, setgid ve sticky özel bitleri",
            "umask değişikliği (sabit 022)",
            "Yetenekler (capabilities), SELinux/AppArmor",
            "Sembolik ve sabit bağlantılar"
        }
    };
}
