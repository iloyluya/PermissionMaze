using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Domain;
using PermissionMaze.Engine;
using PermissionMaze.Models;

namespace PermissionMaze.Controllers;

[Route("api/analysis")]
public sealed class AnalysisController : MazeControllerBase
{
    [HttpGet]
    public AnalysisReport Get() => Locked(() => Analyzer.Analyze(Store.Fs));

    /// <summary>Bulgunun önerdiği chmod değerini uygular.</summary>
    [HttpPost("fix")]
    public StateView Fix([FromBody] FixRequest request) => Mutate(() =>
    {
        var finding = Analyzer.Analyze(Store.Fs).Findings.FirstOrDefault(f => f.Id == request.Id)
            ?? throw new VfsException(VfsError.NotFound, "Bulgu artık geçerli değil; analiz yenilendi.");
        if (finding.SuggestedMode is null)
        {
            throw new VfsException(VfsError.InvalidArgument, "Bu bulgu için otomatik düzeltme yok; öneriyi elle uygulayın.");
        }
        var node = Store.Fs.Get(finding.Path);
        node.Mode = PermissionBits.Parse(finding.SuggestedMode, node.Mode, node.IsDirectory);
    });
}
