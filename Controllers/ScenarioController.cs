using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Domain;
using PermissionMaze.Models;
using PermissionMaze.Services;

namespace PermissionMaze.Controllers;

[Route("api/scenario")]
public sealed class ScenarioController : MazeControllerBase
{
    private readonly ScenarioService _scenarios;

    public ScenarioController(ScenarioService scenarios)
    {
        _scenarios = scenarios;
    }

    [HttpGet("presets")]
    public object Presets() => _scenarios.Presets.Select(p => new { p.Id, p.Title, p.Description });

    [HttpPost("presets/{id}")]
    public ActionResult<StateView> LoadPreset(string id)
    {
        var preset = _scenarios.FindPreset(id);
        if (preset is null) return NotFound(new ApiError("Hazır senaryo bulunamadı."));
        return Mutate(() =>
        {
            Store.Load(preset.Create());
            Store.ActiveChallengeId = null;
        });
    }

    [HttpGet("export")]
    public ScenarioDocument Export() => Locked(Store.Export);

    /// <summary>Belge önce ayrı bir dosya sisteminde kurulur; hatalıysa mevcut durum değişmez.</summary>
    [HttpPost("import")]
    public StateView Import([FromBody] ScenarioDocument document) => Mutate(() =>
    {
        Store.Load(document);
        Store.ActiveChallengeId = null;
    });

    [HttpPut("meta")]
    public StateView Meta([FromBody] ScenarioMetaRequest request) => Mutate(() =>
    {
        var name = (request.Name ?? "").Trim();
        if (name.Length is 0 or > 80) throw new VfsException(VfsError.InvalidArgument, "Senaryo adı 1-80 karakter olmalı.");
        Store.ScenarioName = name;
        Store.ScenarioDescription = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
    });

    [HttpPost("expectations")]
    public StateView AddExpectation([FromBody] ScenarioExpectation expectation) => Mutate(() =>
    {
        Store.Fs.GetUser(expectation.User);
        expectation.Path = VirtualFileSystem.Combine("/", expectation.Path);
        Store.Fs.Get(expectation.Path);
        if (Store.Expectations.Count >= 50) throw new VfsException(VfsError.InvalidArgument, "En fazla 50 kural eklenebilir.");
        Store.Expectations.Add(expectation);
    });

    [HttpDelete("expectations/{index:int}")]
    public StateView RemoveExpectation(int index) => Mutate(() =>
    {
        if (index < 0 || index >= Store.Expectations.Count) throw new VfsException(VfsError.NotFound, "Kural bulunamadı.");
        Store.Expectations.RemoveAt(index);
    });

    /// <summary>Kullanıcının kendi kurallarını görev hedefleriyle aynı motorla doğrular.</summary>
    [HttpPost("verify")]
    public IReadOnlyList<GoalResult> Verify() => Locked(() => Challenges.VerifyExpectations(Store.Expectations));
}
