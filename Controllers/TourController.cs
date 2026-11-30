using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Services;

namespace PermissionMaze.Controllers;

[ApiController]
[Route("api/tour")]
public sealed class TourController : ControllerBase
{
    private readonly DemoService _demo;

    public TourController(DemoService demo)
    {
        _demo = demo;
    }

    /// <summary>Hızlı demo adımları: izole bir dosya sisteminde gerçek komutlarla üretilir.</summary>
    [HttpGet("demo")]
    public IReadOnlyList<DemoStep> Demo() => _demo.Build();
}
