using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Domain;
using PermissionMaze.Models;
using PermissionMaze.Services;

namespace PermissionMaze.Controllers;

/// <summary>
/// İzin Denetçisi ve Senaryo Oluşturucu için yönetici düzeyi düğüm işlemleri.
/// Bunlar senaryo tasarlama araçlarıdır (root yetkisiyle); kullanıcı kimliğiyle yapılan işlemler terminalden geçer.
/// </summary>
[Route("api/nodes")]
public sealed class NodesController : MazeControllerBase
{
    [HttpPost]
    public StateView Create([FromBody] CreateNodeRequest request) => Mutate(() =>
    {
        var fs = Store.Fs;
        if (fs.Walk().Count() >= ScenarioService.MaxNodes)
        {
            throw new VfsException(VfsError.InvalidArgument, $"En fazla {ScenarioService.MaxNodes} düğüm oluşturulabilir.");
        }
        var parent = fs.GetDirectory(request.Parent);
        var owner = fs.GetUser(string.IsNullOrWhiteSpace(request.Owner) ? "root" : request.Owner);
        var group = string.IsNullOrWhiteSpace(request.Group) ? fs.FindGroup(owner.Gid) ?? fs.GetGroup("root") : fs.GetGroup(request.Group);
        var isDir = request.Type == "directory";
        var mode = isDir ? VirtualFileSystem.DefaultDirectoryMode : VirtualFileSystem.DefaultFileMode;
        if (!string.IsNullOrWhiteSpace(request.Mode))
        {
            mode = PermissionBits.Parse(request.Mode, mode, isDir);
        }
        var name = (request.Name ?? "").Trim();
        if (isDir) fs.CreateDirectory(parent, name, owner.Uid, group.Gid, mode);
        else fs.CreateFile(parent, name, owner.Uid, group.Gid, mode, request.Content ?? "", request.Sensitive);
    });

    [HttpDelete]
    public StateView Delete([FromQuery] string path, [FromQuery] bool recursive = false) => Mutate(() =>
        Store.Fs.Remove(Store.Fs.Get(path), recursive));

    [HttpPost("chmod")]
    public StateView Chmod([FromBody] ChmodRequest request) => Mutate(() =>
    {
        var node = Store.Fs.Get(request.Path);
        node.Mode = PermissionBits.Parse(request.Mode, node.Mode, node.IsDirectory);
    });

    [HttpPost("chown")]
    public StateView Chown([FromBody] ChownRequest request) => Mutate(() =>
    {
        var fs = Store.Fs;
        var node = fs.Get(request.Path);
        int? uid = string.IsNullOrWhiteSpace(request.Owner) ? null : fs.GetUser(request.Owner).Uid;
        int? gid = string.IsNullOrWhiteSpace(request.Group) ? null : fs.GetGroup(request.Group).Gid;
        foreach (var target in request.Recursive ? VirtualFileSystem.Walk(node) : new[] { node })
        {
            if (uid is not null) target.Uid = uid.Value;
            if (gid is not null) target.Gid = gid.Value;
        }
    });

    [HttpPost("sensitive")]
    public StateView Sensitive([FromBody] SensitiveRequest request) => Mutate(() =>
    {
        if (Store.Fs.Get(request.Path) is not VirtualFile file)
        {
            throw new VfsException(VfsError.IsADirectory, "Yalnızca dosyalar hassas olarak işaretlenebilir.");
        }
        file.Sensitive = request.Sensitive;
    });
}
