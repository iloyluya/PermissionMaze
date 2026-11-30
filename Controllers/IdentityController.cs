using Microsoft.AspNetCore.Mvc;
using PermissionMaze.Domain;
using PermissionMaze.Models;
using PermissionMaze.Services;

namespace PermissionMaze.Controllers;

/// <summary>Sanal /etc/passwd ve /etc/group yönetimi (useradd, userdel, usermod -G, groupadd, groupdel).</summary>
[Route("api")]
public sealed class IdentityController : MazeControllerBase
{
    [HttpPost("users")]
    public StateView CreateUser([FromBody] CreateUserRequest request) => Mutate(() =>
    {
        var fs = Store.Fs;
        EnsureCapacity(fs);
        var name = (request.Name ?? "").Trim();
        var fullName = string.IsNullOrWhiteSpace(request.FullName) ? null : request.FullName.Trim();
        var user = fs.AddUser(name, request.Uid, null, null, fullName);
        fs.SetSupplementaryGroups(user, request.Groups ?? Array.Empty<string>());

        // useradd -m: /home/<ad> 750 olarak oluşturulur (/home yoksa o da oluşturulur).
        if (request.CreateHome)
        {
            if (fs.Find("/home") is not VirtualDirectory home)
            {
                home = fs.CreateDirectory(fs.Root, "home", 0, 0, VirtualFileSystem.DefaultDirectoryMode);
            }
            if (home.Find(name) is null)
            {
                fs.CreateDirectory(home, name, user.Uid, user.Gid, 0b111_101_000);
            }
        }
    });

    [HttpDelete("users/{name}")]
    public StateView DeleteUser(string name) => Mutate(() => Store.Fs.RemoveUser(name));

    [HttpPut("users/{name}/groups")]
    public StateView SetGroups(string name, [FromBody] UserGroupsRequest request) => Mutate(() =>
        Store.Fs.SetSupplementaryGroups(Store.Fs.GetUser(name), request.Groups ?? Array.Empty<string>()));

    [HttpPost("groups")]
    public StateView CreateGroup([FromBody] CreateGroupRequest request) => Mutate(() =>
    {
        var fs = Store.Fs;
        EnsureCapacity(fs);
        var group = fs.AddGroup((request.Name ?? "").Trim(), request.Gid);
        foreach (var member in request.Members ?? Array.Empty<string>())
        {
            var user = fs.GetUser(member);
            if (user.Gid != group.Gid) group.Members.Add(user.Name);
        }
    });

    [HttpDelete("groups/{name}")]
    public StateView DeleteGroup(string name) => Mutate(() => Store.Fs.RemoveGroup(name));

    private static void EnsureCapacity(VirtualFileSystem fs)
    {
        if (fs.Users.Count() + fs.Groups.Count() >= ScenarioService.MaxIdentities)
        {
            throw new VfsException(VfsError.InvalidArgument, "Kimlik sınırına ulaşıldı.");
        }
    }
}
